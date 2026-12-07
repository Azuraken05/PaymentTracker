using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Database;
using SQLite;
using Xunit;

namespace PaymentTracker.Core.Tests;

public sealed class Revision2DomainTests
{
    private sealed class StubSecretStore : ISecretStore
    {
        private readonly Dictionary<string, string> _map = new(StringComparer.Ordinal);
        public Task SetAsync(string key, string value) { _map[key] = value; return Task.CompletedTask; }
        public Task<string?> GetAsync(string key) => Task.FromResult(_map.TryGetValue(key, out var v) ? v : null);
        public Task RemoveAsync(string key) { _map.Remove(key); return Task.CompletedTask; }
    }

    private sealed class StubSession : ISessionService
    {
        public UserSessionState Current { get; private set; } = new(ConnectivityState.Online, "u-owner", "Owner Officer", "owner@school.edu.ph", true, null, true);
        public event EventHandler<UserSessionState>? SessionChanged;
        public Task InitializeAsync() => Task.CompletedTask;
        public Task SetCloudSessionAsync(AuthResult auth, string? activeRoomId = null) => Task.CompletedTask;
        public Task UpdateDisplayNameAsync(string newName) => Task.CompletedTask;
        public Task SetActiveRoomIdAsync(string? roomId) { Current = Current with { ActiveRoomId = roomId }; SessionChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public void SetConnectivity(ConnectivityState connectivity) => Current = Current with { Connectivity = connectivity };
        public void SetActiveOrg(string? orgId, OrgRole? role) => Current = Current with { ActiveOrgId = orgId, OrgRole = role };
        public Task<string?> GetAccessTokenAsync() => Task.FromResult<string?>("tok");
        public Task<string?> GetRefreshTokenAsync() => Task.FromResult<string?>("ref");
        public Task SignOutAsync() => Task.CompletedTask;
    }

    private sealed class StubDeviceInfo : IDeviceInfoService
    {
        public string GetDeviceSummary() => "xUnit Test Runner";
    }

    [Fact]
    public void IdentityFormatPolicy_ValidatesCustomAndDefaultRules()
    {
        var custom = new IdentityFormatPolicy
        {
            Label = "Employee ID",
            Prefix = "EMP-",
            BodyLength = 4,
            CharSet = IdentityCharSet.Alnum,
            Required = true,
            Example = "EMP-A12B"
        };

        Assert.False(PaymentValidationHelper.ValidateAndNormalizeIdentity("", custom).IsValid);
        var autoPrefixed = PaymentValidationHelper.ValidateAndNormalizeIdentity("A12B", custom);
        Assert.True(autoPrefixed.IsValid);
        Assert.Equal("EMP-A12B", autoPrefixed.NormalizedIdentity);

        var regexPolicy = new IdentityFormatPolicy { Label = "School ID", Regex = @"^2026-\d{5}$", Required = true, Example = "2026-00123" };
        Assert.True(PaymentValidationHelper.ValidateAndNormalizeIdentity("2026-00123", regexPolicy).IsValid);
        Assert.False(PaymentValidationHelper.ValidateAndNormalizeIdentity("2025-00123", regexPolicy).IsValid);
    }

    [Fact]
    public void MultiItem_And_DuplicatePerItemGuard_BehaveCorrectly()
    {
        var propsPom = new PaymentItem { Id = "i1", PaymentId = "p1", CategoryId = "props", CategoryName = "Props", ItemName = "Pom-poms", Quantity = 2, UnitPrice = 150m, LineTotal = 300m };
        var shirtM = new PaymentItem { Id = "i2", PaymentId = "p2", CategoryId = "shirt", CategoryName = "Division Shirt", ItemName = "Shirt M", Quantity = 1, UnitPrice = 350m, LineTotal = 350m };
        var existingPay = new Payment { Id = "p1", SectionId = "s1", FirstName = "Ana", LastName = "Reyes", StudentNumber = "02000123456", Amount = 300m, CreatedAt = DateTime.UtcNow.Ticks };
        existingPay.ItemsHash = SignatureService.ComputeItemsHash([propsPom]);
        existingPay.Signature = SignatureService.ComputePaymentSignature("secret123", existingPay);

        Assert.True(SignatureService.VerifyPaymentSignature(existingPay, existingPay.Signature, ["secret123"]));

        var map = new Dictionary<string, IReadOnlyList<PaymentItem>> { ["p1"] = [propsPom] };
        var sameItemDup = DuplicatePaymentGuard.CheckItemDuplicate([existingPay], map, "s1", "02000123456", "Ana", "Reyes", "props", "Pom-poms");
        var diffItemCheck = DuplicatePaymentGuard.CheckItemDuplicate([existingPay], map, "s1", "02000123456", "Ana", "Reyes", "shirt", shirtM.ItemName);

        Assert.True(sameItemDup.HasDuplicate);
        Assert.False(diffItemCheck.HasDuplicate);
    }

    [Fact]
    public async Task BulkBatch_CreatesNUniqueSignedReceipts_WithUniqueQrPayloads()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pt_bulk_{Guid.NewGuid():N}.db");
        try
        {
            using var store = new SqliteWorkspaceStore(dbPath);
            var session = new StubSession();
            var secrets = new StubSecretStore();
            var ws = new LedgerWorkspaceService(store, session, secrets, new FeatureGate(), new StubDeviceInfo());
            var room = await ws.EnsureDefaultPersonalRoomAsync();
            var sec = await ws.CreateSectionAsync(room.Id, "Varsity", "Shirts", 350m);

            var sharedItem = new List<PaymentItem>
            {
                new() { CategoryId = "shirt", CategoryName = "Division Shirt", ItemName = "Shirt M", Quantity = 1, UnitPrice = 350m, LineTotal = 350m }
            };
            var players = new List<(string, string, string?, IReadOnlyList<PaymentItem>)>
            {
                ("Player", "One", "02000111111", sharedItem),
                ("Player", "Two", "02000222222", sharedItem),
                ("Player", "Three", "02000333333", sharedItem)
            };

            var (batch, children) = await ws.RecordBulkBatchPaymentsAsync(room.Id, sec.Id, "Team Captain", "Cash", null, null, players);
            Assert.Equal(3, children.Count);
            Assert.Equal(1050m, batch.TotalAmount);
            Assert.Equal(3, children.Select(c => c.QrPayload).Distinct(StringComparer.Ordinal).Count());
            foreach (var child in children)
            {
                var verify = await ws.VerifyQrPayloadAsync(child.QrPayload);
                Assert.Equal(QrVerificationVerdict.AuthenticAndValid, verify.Verdict);
            }
        }
        finally
        {
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }

    [Fact]
    public void NetBalance_And_CashOnHand_SubtractDisbursements()
    {
        var sec = new Section { Id = "s1", RoomId = "r1", Name = "Sportsfest" };
        var pays = new List<Payment> { new() { Id = "p1", RoomId = "r1", SectionId = "s1", Amount = 1000m, PaymentMode = "Cash", ActorUserId = "u1" } };
        var exps = new List<Expense> { new() { Id = "e1", RoomId = "r1", SectionId = "s1", Amount = 200m, PaidFromCash = true, ActorUserId = "u1" } };
        var disbs = new List<Disbursement>
        {
            new() { Id = "d1", RoomId = "r1", SectionId = "s1", Type = DisbursementType.Refund, Amount = 150m, PaymentMode = "Cash", Status = DisbursementStatus.Released, ActorUserId = "u1" },
            new() { Id = "d2", RoomId = "r1", SectionId = "s1", Type = DisbursementType.Refund, Amount = 999m, PaymentMode = "Cash", Status = DisbursementStatus.Voided, ActorUserId = "u1" }
        };

        var summary = SectionFinancialCalculator.CalculateSummary(sec, [sec], pays, exps, disbs);
        Assert.Equal(150m, summary.TotalDisbursements);
        Assert.Equal(650m, summary.NetBalance);

        var collectorCash = CashTurnoverService.CalculateCollectorCashOnHand("r1", "u1", pays, exps, [], disbs);
        Assert.Equal(650m, collectorCash);
    }

    [Fact]
    public void ChangeLogService_VerifiesHashChain_DetectsTamper_AndFormatsMoneyDiffs()
    {
        var e1 = ChangeLogService.BuildEntry("r1", "org1", "Payment", "p1", ChangeOperation.Create, null, new { Amount = 250m }, "Created", "u1", "Ana", RoomRole.Owner, "Win11", null, 1000);
        var e2 = ChangeLogService.BuildEntry("r1", "org1", "Payment", "p1", ChangeOperation.Update, new { Amount = 250m }, new { Amount = 500m }, "Updated", "u1", "Ana", RoomRole.Owner, "Win11", e1.RowHash, 2000);

        Assert.True(ChangeLogService.VerifyChain([e1, e2]).IsValid);
        var diffs = ChangeLogService.ComputeDiffs(e2.BeforeJson, e2.AfterJson);
        Assert.Single(diffs);
        Assert.Equal("₱250.00", diffs[0].BeforeValue);
        Assert.Equal("₱500.00", diffs[0].AfterValue);

        e2.AfterJson = "{\"Amount\":9999}";
        var tampered = ChangeLogService.VerifyChain([e1, e2]);
        Assert.False(tampered.IsValid);
        Assert.Equal(1, tampered.BrokenIndex);
    }

    [Fact]
    public void RolePermissionMatrix_Dues_Reconciliation_RosterImport_Responsive_And_MigV3()
    {
        Assert.True(RolePermissionMatrix.CanManageOrg(OrgRole.CoAdmin));
        Assert.False(RolePermissionMatrix.CanManageOrg(OrgRole.OfficerApproved));
        Assert.True(RolePermissionMatrix.CanReleaseCash(RoomRole.Collector));
        Assert.False(RolePermissionMatrix.CanReleaseCash(RoomRole.Auditor));

        Assert.Equal(ResponsiveBreakpoint.Compact, ResponsiveLayoutHelper.ClassifyWidth(360));
        Assert.Equal(ResponsiveBreakpoint.Medium, ResponsiveLayoutHelper.ClassifyWidth(768));
        Assert.Equal(ResponsiveBreakpoint.Expanded, ResponsiveLayoutHelper.ClassifyWidth(1024));
        Assert.Equal(ResponsiveBreakpoint.Large, ResponsiveLayoutHelper.ClassifyWidth(1920));

        var policy = IdentityFormatPolicy.CreateDefaultSti();
        var import = RosterImportService.ParseCsv("FirstName,LastName,StudentNumber\nJuan,Dela Cruz,123456\nBad,Row,ABC", "r1", "s1", policy);
        Assert.Single(import.ValidStudents);
        Assert.Equal("02000123456", import.ValidStudents[0].StudentNumber);
        Assert.Single(import.RowErrors);

        var sec = new Section { Id = "s1", TargetFeeAmount = 300m };
        var dues = DuesCalculator.ComputeFolderDues(sec, import.ValidStudents, [new Payment { SectionId = "s1", FirstName = "Juan", LastName = "Dela Cruz", Amount = 100m }]);
        Assert.Equal(DuesStatus.Partial, dues[0].Status);
        Assert.Equal(200m, dues[0].BalanceDue);

        var recon = ReconciliationService.BuildPeriodClose("r1", "Week 1", 0, 0m,
            [new Payment { Amount = 500m, CreatedAt = 10 }],
            [new Expense { Amount = 100m, CreatedAt = 10 }],
            [new Disbursement { Amount = 50m, Status = DisbursementStatus.Released, CreatedAt = 10 }],
            350m, "u1", "Owner");
        Assert.Equal(0m, recon.Variance);
        Assert.Equal(350m, recon.CarryForwardBalance);

        var dbPath = Path.Combine(Path.GetTempPath(), $"pt_mig3_{Guid.NewGuid():N}.db");
        try
        {
            using var conn = new SQLiteConnection(dbPath);
            DatabaseMigrationRunner.MigrateToLatest(conn);
            Assert.Equal(3, DatabaseMigrationRunner.LatestVersion);
            Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(1) FROM \"Disbursements\";"));
            Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(1) FROM \"ChangeLogs\";"));
        }
        finally
        {
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }
}
