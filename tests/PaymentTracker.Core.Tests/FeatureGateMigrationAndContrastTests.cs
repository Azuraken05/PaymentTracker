using PaymentTracker.Core.Design;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Database;
using SQLite;
using Xunit;

namespace PaymentTracker.Core.Tests;

public sealed class FeatureGateMigrationAndContrastTests
{
    [Fact]
    public void FeatureGate_EnforcesGuestFreeAndProMatrix()
    {
        var gate = new FeatureGate();
        var room1 = new Room { Id = "r1", CreatedAt = 1 };
        var room2 = new Room { Id = "r2", CreatedAt = 2 };
        var room3 = new Room { Id = "r3", CreatedAt = 3 };

        // Free Cloud account: 2 active rooms allowed, 3rd hits limit; Excel requires Pro
        Assert.True(gate.ShouldShowAds([], room1));
        Assert.Equal(FeatureGateStatus.Allowed, gate.Check(Feature.CreateCloudRoom, [], currentCount: 1).Status);
        Assert.Equal(FeatureGateStatus.LimitReached, gate.Check(Feature.CreateCloudRoom, [], currentCount: 2).Status);
        Assert.Equal(FeatureGateStatus.Allowed, gate.Check(Feature.InviteMember, [], room1, currentCount: 2).Status);
        Assert.Equal(FeatureGateStatus.LimitReached, gate.Check(Feature.InviteMember, [], room1, currentCount: 3).Status);
        Assert.Equal(FeatureGateStatus.RequiresPro, gate.Check(Feature.ExcelExport, [], room1).Status);

        // Room Pro unlocks room1 only & hides ads in room1
        var roomPro = new Entitlement
        {
            Scope = Entitlement.RoomScope("r1"),
            Plan = PlanTier.RoomPro,
            HasRemoveAds = true,
            ExpiresAt = DateTime.UtcNow.AddDays(30).Ticks
        };
        Assert.Equal(FeatureGateStatus.Allowed, gate.Check(Feature.ExcelExport, [roomPro], room1).Status);
        Assert.Equal(FeatureGateStatus.RequiresPro, gate.Check(Feature.ExcelExport, [roomPro], room2).Status);
        Assert.False(gate.ShouldShowAds([roomPro], room1));
        Assert.True(gate.ShouldShowAds([roomPro], room2));

        // Expired entitlement safely falls back to read-only for over-limit 3rd room
        var expiredMonthly = new Entitlement
        {
            Scope = "User",
            Plan = PlanTier.ProMonthly,
            ExpiresAt = DateTime.UtcNow.AddDays(-1).Ticks
        };
        Assert.False(gate.IsRoomOverLimitReadOnly([expiredMonthly], room1, [room1, room2, room3]));
        Assert.True(gate.IsRoomOverLimitReadOnly([expiredMonthly], room3, [room1, room2, room3]));

        // Ledger Assistant quota tiers: Free=20, Pro=500, OrgLicense=5000
        Assert.Equal(FeatureGateStatus.Allowed, gate.Check(Feature.LedgerAssistant, [], room1, currentCount: 19).Status);
        Assert.Equal(FeatureGateStatus.LimitReached, gate.Check(Feature.LedgerAssistant, [], room1, currentCount: 20).Status);
        Assert.Equal(FeatureGateStatus.Allowed, gate.Check(Feature.LedgerAssistant, [roomPro], room1, currentCount: 20).Status);
        Assert.Equal(FeatureGateStatus.LimitReached, gate.Check(Feature.LedgerAssistant, [roomPro], room1, currentCount: 500).Status);

        var orgLicense = new Entitlement
        {
            Scope = "Org:org-sti",
            Plan = PlanTier.OrgLicense,
            Source = EntitlementSource.OrgLicense
        };
        Assert.Equal(FeatureGateStatus.Allowed, gate.Check(Feature.LedgerAssistant, [orgLicense], room1, currentCount: 500).Status);
        Assert.Equal(FeatureGateStatus.LimitReached, gate.Check(Feature.LedgerAssistant, [orgLicense], room1, currentCount: 5000).Status);
    }

    [Fact]
    public void DatabaseMigration_UpgradesV1ToLatest_WithZeroDataLoss()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"pt_mig_test_{Guid.NewGuid():N}.db");
        try
        {
            using (var conn = new SQLiteConnection(tempDb))
            {
                conn.RunInTransaction(() =>
                {
                    new Migration_001_Initial().Apply(conn);
                    conn.Execute("PRAGMA user_version = 1;");
                });

                conn.Execute(
                    "INSERT INTO \"Rooms\" (\"Id\", \"CreatedAt\", \"UpdatedAt\", \"Name\", \"RoomKey\") VALUES (?, ?, ?, ?, ?)",
                    "room-v1", 100, 100, "Legacy Room", "KEY-LEGACY");
                conn.Execute(
                    "INSERT INTO \"Sections\" (\"Id\", \"CreatedAt\", \"UpdatedAt\", \"RoomId\", \"Name\", \"TargetFeeAmount\") VALUES (?, ?, ?, ?, ?, ?)",
                    "sec-v1", 100, 100, "room-v1", "BSCS 1A", "250");
                conn.Execute(
                    "INSERT INTO \"Payments\" (\"Id\", \"CreatedAt\", \"UpdatedAt\", \"RoomId\", \"SectionId\", \"SectionName\", \"ReceiptNo\", \"FirstName\", \"LastName\", \"Amount\") VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                    "pay-v1", 100, 100, "room-v1", "sec-v1", "BSCS 1A", "RCP-20260101-AAAAAA", "Test", "Student", "250");
            }

            using (var conn = new SQLiteConnection(tempDb))
            {
                DatabaseMigrationRunner.MigrateToLatest(conn);

                var version = conn.ExecuteScalar<int>("PRAGMA user_version;");
                Assert.Equal(DatabaseMigrationRunner.LatestVersion, version);
                Assert.Equal(1, conn.Table<RoomRow>().Count());
                Assert.Equal(1, conn.Table<SectionRow>().Count());
                Assert.Equal(1, conn.Table<PaymentRow>().Count());

                // New v2 tables must exist and work
                Assert.Equal(0, conn.Table<CashTurnoverRow>().Count());
                Assert.Equal(0, conn.Table<SyncOutboxRow>().Count());
            }
        }
        finally
        {
            if (File.Exists(tempDb))
            {
                File.Delete(tempDb);
            }
        }
    }

    [Fact]
    public void AllThemePalettes_PassWcagAaContrast_AcrossLightDarkAndAmoled()
    {
        foreach (var palette in ThemeCatalog.Palettes)
        {
            foreach (var tokens in new[] { palette.Light, palette.Dark, palette.AmoledDark })
            {
                Assert.True(ContrastCalculator.GetContrastRatio(tokens.OnSurfaceColor, tokens.SurfaceColor) >= 4.5,
                    $"{palette.Name}: OnSurfaceColor vs SurfaceColor failed WCAG AA");
                Assert.True(ContrastCalculator.GetContrastRatio(tokens.OnSurfaceColor, tokens.SurfaceContainerColor) >= 4.5,
                    $"{palette.Name}: OnSurfaceColor vs SurfaceContainerColor failed WCAG AA");
                Assert.True(ContrastCalculator.GetContrastRatio(tokens.OnPrimaryColor, tokens.PrimaryColor) >= 4.5,
                    $"{palette.Name}: OnPrimaryColor vs PrimaryColor failed WCAG AA");
                Assert.True(ContrastCalculator.GetContrastRatio(tokens.OnHeroSurfaceColor, tokens.HeroSurfaceColor) >= 4.5,
                    $"{palette.Name}: OnHeroSurfaceColor vs HeroSurfaceColor failed WCAG AA");
            }
        }
    }
}
