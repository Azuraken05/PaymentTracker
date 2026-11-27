using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Server.Data;

namespace PaymentTracker.Server.Services;

public sealed class StoreBillingValidator
{
    private readonly ServerOptions _options;
    private readonly ServerDatabase _db;

    public StoreBillingValidator(IOptions<ServerOptions> options, ServerDatabase db)
    {
        _options = options.Value;
        _db = db;
    }

    public async Task<BillingVerifyResult> VerifyAndGrantAsync(
        string userId,
        BillingVerifyRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.PurchaseToken))
        {
            return new BillingVerifyResult(false, null, "Purchase token is required.");
        }

        // In Development/Testing mode sandbox/debug tokens are accepted; in Production wire Google Play / App Store / MS Store API calls here.
        if (!_options.AllowSandboxBillingTokens && request.PurchaseToken.StartsWith("debug-test-token-", StringComparison.OrdinalIgnoreCase))
        {
            return new BillingVerifyResult(false, null, "Sandbox/debug tokens are rejected in production.");
        }

        var now = DateTime.UtcNow.Ticks;
        Entitlement? entitlement = request.ProductId switch
        {
            MonetizationOptions.ProductRoomProSemester when !string.IsNullOrWhiteSpace(request.RoomId) => new Entitlement
            {
                Id = $"ENT-{userId}-ROOM-{request.RoomId}",
                Scope = Entitlement.RoomScope(request.RoomId),
                Plan = PlanTier.RoomPro,
                HasRemoveAds = true,
                Source = EntitlementSource.Store,
                ExpiresAt = DateTime.UtcNow.AddMonths(5).Ticks,
                LastVerifiedAt = now
            },
            MonetizationOptions.ProductProMonthly => new Entitlement
            {
                Id = $"ENT-{userId}-MONTHLY",
                Scope = "User",
                Plan = PlanTier.ProMonthly,
                HasRemoveAds = true,
                Source = EntitlementSource.Store,
                ExpiresAt = DateTime.UtcNow.AddMonths(1).Ticks,
                LastVerifiedAt = now
            },
            MonetizationOptions.ProductRemoveAds => new Entitlement
            {
                Id = $"ENT-{userId}-NOADS",
                Scope = "User",
                Plan = PlanTier.Free,
                HasRemoveAds = true,
                Source = EntitlementSource.Store,
                ExpiresAt = null,
                LastVerifiedAt = now
            },
            _ => null
        };

        if (entitlement is null)
        {
            return new BillingVerifyResult(false, null, "Unsupported product ID or missing roomId for Room Pro Pass.");
        }

        var tokenHash = RoomSecurityService.Sha256Hex($"{request.Platform}:{request.PurchaseToken}");

        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var dupCheck = conn.CreateCommand();
        dupCheck.CommandText = "SELECT UserId FROM Entitlements WHERE PurchaseTokenHash = $hash LIMIT 1;";
        dupCheck.Parameters.AddWithValue("$hash", tokenHash);
        var existingUser = await dupCheck.ExecuteScalarAsync(ct) as string;
        if (!string.IsNullOrWhiteSpace(existingUser) && !string.Equals(existingUser, userId, StringComparison.Ordinal))
        {
            return new BillingVerifyResult(false, null, "Purchase token has already been claimed by another account.");
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Entitlements (Id, UserId, RoomId, Scope, Plan, HasRemoveAds, OrganizationName, Source, PurchaseTokenHash, Platform, ExpiresAt, LastVerifiedAt)
            VALUES ($id, $uid, $rid, $scope, $plan, $noAds, $org, $src, $tokenHash, $platform, $exp, $now)
            ON CONFLICT(Id) DO UPDATE SET
                Plan = excluded.Plan,
                HasRemoveAds = excluded.HasRemoveAds,
                ExpiresAt = excluded.ExpiresAt,
                LastVerifiedAt = excluded.LastVerifiedAt,
                PurchaseTokenHash = excluded.PurchaseTokenHash;
            """;
        cmd.Parameters.AddWithValue("$id", entitlement.Id);
        cmd.Parameters.AddWithValue("$uid", userId);
        cmd.Parameters.AddWithValue("$rid", (object?)request.RoomId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$scope", entitlement.Scope);
        cmd.Parameters.AddWithValue("$plan", (int)entitlement.Plan);
        cmd.Parameters.AddWithValue("$noAds", entitlement.HasRemoveAds ? 1 : 0);
        cmd.Parameters.AddWithValue("$org", (object?)entitlement.OrganizationName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$src", (int)entitlement.Source);
        cmd.Parameters.AddWithValue("$tokenHash", tokenHash);
        cmd.Parameters.AddWithValue("$platform", request.Platform);
        cmd.Parameters.AddWithValue("$exp", (object?)entitlement.ExpiresAt ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", now);
        await cmd.ExecuteNonQueryAsync(ct);

        return new BillingVerifyResult(true, entitlement);
    }

    public async Task<IReadOnlyList<Entitlement>> GetEffectiveEntitlementsForUserAsync(
        string userId,
        string userEmail,
        CancellationToken ct = default)
    {
        var results = new List<Entitlement>();
        var now = DateTime.UtcNow.Ticks;

        await using var conn = await _db.OpenConnectionAsync(ct);

        // 1. Direct user entitlements + RoomPro entitlements for rooms the user belongs to
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT DISTINCT e.Id, e.Scope, e.Plan, e.HasRemoveAds, e.OrganizationName, e.Source, e.ExpiresAt, e.LastVerifiedAt
                FROM Entitlements e
                LEFT JOIN RoomMembers rm ON rm.RoomId = e.RoomId AND rm.UserId = $uid AND rm.IsDeleted = 0 AND rm.Status = 0
                WHERE e.UserId = $uid OR (e.RoomId IS NOT NULL AND rm.UserId IS NOT NULL);
                """;
            cmd.Parameters.AddWithValue("$uid", userId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                results.Add(new Entitlement
                {
                    Id = reader.GetString(0),
                    Scope = reader.GetString(1),
                    Plan = (PlanTier)reader.GetInt32(2),
                    HasRemoveAds = reader.GetInt32(3) == 1,
                    OrganizationName = reader.IsDBNull(4) ? null : reader.GetString(4),
                    Source = (EntitlementSource)reader.GetInt32(5),
                    ExpiresAt = reader.IsDBNull(6) ? null : reader.GetInt64(6),
                    LastVerifiedAt = reader.GetInt64(7)
                });
            }
        }

        // 2. Campus / Org Licenses matched by user's email domain (e.g. @sti.edu.ph)
        var atIdx = userEmail.IndexOf('@');
        if (atIdx > 0 && atIdx < userEmail.Length - 1)
        {
            var domain = userEmail[(atIdx + 1)..].Trim().ToLowerInvariant();
            await using var orgCmd = conn.CreateCommand();
            orgCmd.CommandText = """
                SELECT Id, OrganizationName, ExpiresAt
                FROM OrgLicenses
                WHERE EmailDomain = $domain AND IsActive = 1 AND (ExpiresAt IS NULL OR ExpiresAt > $now)
                LIMIT 1;
                """;
            orgCmd.Parameters.AddWithValue("$domain", domain);
            orgCmd.Parameters.AddWithValue("$now", now);
            await using var orgReader = await orgCmd.ExecuteReaderAsync(ct);
            if (await orgReader.ReadAsync(ct))
            {
                results.Add(new Entitlement
                {
                    Id = $"ORG-{orgReader.GetString(0)}-{userId}",
                    Scope = "User",
                    Plan = PlanTier.OrgLicense,
                    HasRemoveAds = true,
                    OrganizationName = orgReader.GetString(1),
                    Source = EntitlementSource.OrgLicense,
                    ExpiresAt = orgReader.IsDBNull(2) ? null : orgReader.GetInt64(2),
                    LastVerifiedAt = now
                });
            }
        }

        return results;
    }
}
