using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Cloud;
using Xunit;

namespace PaymentTracker.Server.Tests;

public sealed class ServerTestFactory : WebApplicationFactory<Program>, IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"pt_srv_test_{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_tempDir);
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ServerOptions:DatabasePath"] = Path.Combine(_tempDir, "server_test.db"),
                ["ServerOptions:MediaRootPath"] = Path.Combine(_tempDir, "uploads"),
                ["ServerOptions:JwtSigningSecret"] = "integration-test-jwt-secret-key-minimum-32bytes!",
                ["ServerOptions:AllowSandboxBillingTokens"] = "true",
                ["AdminSeed:Email"] = "admin@paymenttracker.local",
                ["AdminSeed:Password"] = "AdminPass2026!"
            });
        });
    }

    public new void Dispose()
    {
        base.Dispose();
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Ignore cleanup locks on Windows
        }
    }
}

internal sealed class TestSession : ISessionService
{
    private string? _access;
    private string? _refresh;

    public UserSessionState Current { get; private set; } = new(ConnectivityState.Online, "", "", "", false, null, false);
    public event EventHandler<UserSessionState>? SessionChanged;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task SetCloudSessionAsync(AuthResult auth, string? activeRoomId = null)
    {
        _access = auth.AccessToken;
        _refresh = auth.RefreshToken;
        Current = new UserSessionState(
            ConnectivityState.Online,
            auth.UserId ?? "",
            auth.DisplayName ?? "",
            auth.Email ?? "",
            auth.EmailVerified,
            activeRoomId ?? Current.ActiveRoomId,
            true);
        SessionChanged?.Invoke(this, Current);
        return Task.CompletedTask;
    }

    public Task UpdateDisplayNameAsync(string newName) => Task.CompletedTask;
    public Task SetActiveRoomIdAsync(string? roomId)
    {
        Current = Current with { ActiveRoomId = roomId };
        return Task.CompletedTask;
    }
    public void SetConnectivity(ConnectivityState connectivity) => Current = Current with { Connectivity = connectivity };
    public void SetActiveOrg(string? orgId, OrgRole? role) => Current = Current with { ActiveOrgId = orgId, OrgRole = role };

    public Task<string?> GetAccessTokenAsync() => Task.FromResult(_access);
    public Task<string?> GetRefreshTokenAsync() => Task.FromResult(_refresh);
    public Task SignOutAsync() => Task.CompletedTask;
}

public sealed class ServerIntegrationTests
{
    [Fact]
    public async Task EndToEnd_AuthRoomSyncMediaDuplicateLockAndAdminOrgLicense_Works()
    {
        using var factory = new ServerTestFactory();
        var options = new CloudOptions { BaseUrl = factory.Server.BaseAddress.ToString() };

        var ownerHttp = factory.CreateClient();
        var ownerSession = new TestSession();
        var ownerApi = new HttpCloudApi(ownerHttp, ownerSession, options);

        // 1. Register + Verify + Refresh Token
        var regOwner = await ownerApi.RegisterAsync("Maria Clara", "maria@sti.edu.ph", "OwnerPass1!");
        Assert.True(regOwner.Success);
        await ownerSession.SetCloudSessionAsync(regOwner);
        Assert.True(await ownerApi.VerifyEmailAsync("maria@sti.edu.ph", "123456"));

        var refreshed = await ownerApi.RefreshTokenAsync(regOwner.RefreshToken!);
        Assert.True(refreshed.Success);
        Assert.NotEqual(regOwner.AccessToken, refreshed.AccessToken);
        await ownerSession.SetCloudSessionAsync(refreshed);

        // 2. Create Room
        var salt = RoomSecurityService.GenerateSaltBase64();
        var room = new Room
        {
            Id = Guid.NewGuid().ToString("D"),
            Name = "STI Student Council",
            RoomKey = RoomSecurityService.GenerateRoomKey(),
            PasswordSalt = salt,
            PasswordHash = RoomSecurityService.HashPasswordPbkdf2("RoomPass2026!", salt),
            RequireApproval = true,
            DefaultJoinRole = RoomRole.Collector
        };
        var secret = RoomSecurityService.GenerateSigningSecretHex();
        var createRes = await ownerApi.CreateRoomAsync(room, secret);
        Assert.True(createRes.Success);

        // 3. Collector registers and joins (starts PendingApproval with no secret)
        var collectorHttp = factory.CreateClient();
        var collectorSession = new TestSession();
        var collectorApi = new HttpCloudApi(collectorHttp, collectorSession, options);

        var regCol = await collectorApi.RegisterAsync("Juan Officer", "juan@sti.edu.ph", "Collector1!");
        Assert.True(regCol.Success);
        await collectorSession.SetCloudSessionAsync(regCol);

        var joinRes = await collectorApi.JoinRoomAsync(room.RoomKey, "RoomPass2026!", "TestPhone");
        Assert.True(joinRes.Success);
        Assert.Equal(MemberStatus.PendingApproval, joinRes.Membership!.Status);
        Assert.True(string.IsNullOrEmpty(joinRes.SigningSecret));

        // 4. Owner approves Collector -> Collector gets signing secret on GetRoomsAsync
        Assert.True(await ownerApi.UpdateMemberAsync(room.Id, regCol.UserId!, RoomRole.Collector, MemberStatus.Active));
        var colRooms = await collectorApi.GetRoomsAsync();
        Assert.Single(colRooms);
        Assert.Equal(secret, colRooms[0].SigningSecret);

        // 5. Signed Media Upload -> PUT -> GET
        var uploadUrl = await collectorApi.RequestUploadUrlAsync(room.Id, "proof.jpg", "image/jpeg");
        await using var imgStream = new MemoryStream(Encoding.UTF8.GetBytes("fake-jpeg-bytes"));
        Assert.True(await collectorApi.UploadMediaAsync(uploadUrl.UploadUrl, imgStream, "image/jpeg"));

        var dlResp = await collectorHttp.GetAsync(uploadUrl.PublicUrl);
        Assert.Equal(HttpStatusCode.OK, dlResp.StatusCode);

        // 6. Sync Push + Server Duplicate Guard + Void-Always-Wins + Pull
        var sec = new Section { Id = "sec-1", RoomId = room.Id, Name = "BSIT 3A", TargetFeeAmount = 250m };
        var p1 = new Payment
        {
            Id = "pay-1",
            RoomId = room.Id,
            SectionId = sec.Id,
            SectionName = sec.Name,
            ReceiptNo = "RCP-20261127-111111",
            FirstName = "Ana",
            LastName = "Reyes",
            StudentIdentityKey = "sec-1|NAME|ana reyes",
            Purpose = "Org Fee",
            Amount = 250m,
            PaymentMode = "GCash",
            RemoteProofUrl = uploadUrl.PublicUrl,
            Status = PaymentStatus.Paid,
            UpdatedAt = 1000
        };
        var dupPayment = new Payment
        {
            Id = "pay-dup",
            RoomId = room.Id,
            SectionId = sec.Id,
            SectionName = sec.Name,
            ReceiptNo = "RCP-20261127-222222",
            FirstName = "Ana",
            LastName = "Reyes",
            StudentIdentityKey = "sec-1|NAME|ana reyes",
            Purpose = "Org Fee",
            Amount = 250m,
            PaymentMode = "Cash",
            Status = PaymentStatus.Paid,
            UpdatedAt = 1001
        };

        var push1 = await collectorApi.PushOutboxAsync(room.Id, [
            new SyncOutboxItem { RoomId = room.Id, EntityType = "Section", EntityId = sec.Id, PayloadJson = JsonSerializer.Serialize(sec) },
            new SyncOutboxItem { RoomId = room.Id, EntityType = "Payment", EntityId = p1.Id, PayloadJson = JsonSerializer.Serialize(p1) },
            new SyncOutboxItem { RoomId = room.Id, EntityType = "Payment", EntityId = dupPayment.Id, PayloadJson = JsonSerializer.Serialize(dupPayment) }
        ]);
        Assert.Equal(2, push1.AcceptedCount);
        Assert.Equal(1, push1.ConflictCount);
        Assert.Contains(push1.RejectedOutboxIds, id => id != null);

        // Void p1, then try pushing an edit with higher UpdatedAt -> Void must win
        p1.Status = PaymentStatus.Voided;
        p1.VoidReason = "Test void";
        p1.UpdatedAt = 2000;
        await ownerApi.PushOutboxAsync(room.Id, [
            new SyncOutboxItem { RoomId = room.Id, EntityType = "Payment", EntityId = p1.Id, Operation = SyncOperation.Void, PayloadJson = JsonSerializer.Serialize(p1) }
        ]);

        var unvoidAttempt = new Payment
        {
            Id = p1.Id,
            RoomId = room.Id,
            SectionId = sec.Id,
            SectionName = sec.Name,
            ReceiptNo = p1.ReceiptNo,
            FirstName = "Ana",
            LastName = "Reyes",
            StudentIdentityKey = p1.StudentIdentityKey,
            Amount = 250m,
            Status = PaymentStatus.Paid,
            UpdatedAt = 99999
        };
        await collectorApi.PushOutboxAsync(room.Id, [
            new SyncOutboxItem { RoomId = room.Id, EntityType = "Payment", EntityId = p1.Id, PayloadJson = JsonSerializer.Serialize(unvoidAttempt) }
        ]);

        var pull = await collectorApi.PullChangesAsync(room.Id, null);
        var pulledP1 = Assert.Single(pull.Payments);
        Assert.Equal(PaymentStatus.Voided, pulledP1.Status);

        // 7. Admin Web UI + OrgLicense provisioning -> verified on officer GET /me/entitlements
        var htmlResp = await ownerHttp.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, htmlResp.StatusCode);
        var html = await htmlResp.Content.ReadAsStringAsync();
        Assert.Contains("Ledger Admin Console", html);

        var adminHttp = factory.CreateClient();
        var adminLoginResp = await adminHttp.PostAsJsonAsync("/api/admin/login", new
        {
            email = "admin@paymenttracker.local",
            password = "AdminPass2026!"
        });
        Assert.Equal(HttpStatusCode.OK, adminLoginResp.StatusCode);
        var adminLoginJson = await adminLoginResp.Content.ReadFromJsonAsync<JsonElement>();
        var adminToken = adminLoginJson.GetProperty("accessToken").GetString()!;
        adminHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var licResp = await adminHttp.PostAsJsonAsync("/api/admin/org-licenses", new
        {
            organizationName = "STI College",
            emailDomain = "sti.edu.ph",
            contactEmail = "treasury@sti.edu.ph",
            maxSeats = 500,
            durationDays = 365,
            notes = "PO-2026"
        });
        Assert.Equal(HttpStatusCode.OK, licResp.StatusCode);

        var entitlements = await collectorApi.GetEntitlementsAsync();
        Assert.Contains(entitlements, e =>
            e.Source == EntitlementSource.OrgLicense &&
            e.OrganizationName == "STI College" &&
            e.Plan == PlanTier.OrgLicense);

        var overviewResp = await adminHttp.GetAsync("/api/admin/overview");
        Assert.Equal(HttpStatusCode.OK, overviewResp.StatusCode);

        // 8. Banning collector triggers RevokedRoomIds on pull
        Assert.True(await ownerApi.UpdateMemberAsync(room.Id, regCol.UserId!, RoomRole.Collector, MemberStatus.Banned));
        var pullAfterBan = await collectorApi.PullChangesAsync(room.Id, pull.Cursor);
        Assert.Contains(room.Id, pullAfterBan.RevokedRoomIds);
    }
}
