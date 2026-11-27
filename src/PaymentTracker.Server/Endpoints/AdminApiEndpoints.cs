using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Server.Data;
using PaymentTracker.Server.Hubs;
using PaymentTracker.Server.Services;

namespace PaymentTracker.Server.Endpoints;

public static class AdminApiEndpoints
{
    public sealed record AdminLoginDto(string Email, string Password);
    public sealed record GrantPromoDto(int Days = 30);
    public sealed record CreateOrgLicenseDto(string OrganizationName, string EmailDomain, string ContactEmail, int MaxSeats, int DurationDays, string Notes);
    public sealed record ToggleOrgLicenseDto(bool IsActive);

    public static void MapAdminEndpoints(this WebApplication app)
    {
        app.MapPost("/api/admin/login", async (AdminLoginDto req, ServerDatabase db, JwtTokenService jwt, CancellationToken ct) =>
        {
            var cleanEmail = req.Email.Trim().ToLowerInvariant();
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, FullName, Email, PasswordHash, PasswordSalt, EmailVerified, IsAdmin, IsSuspended FROM Users WHERE Email = $email LIMIT 1;";
            cmd.Parameters.AddWithValue("$email", cleanEmail);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return Results.Unauthorized();

            var id = reader.GetString(0);
            var name = reader.GetString(1);
            var email = reader.GetString(2);
            var hash = reader.GetString(3);
            var salt = reader.GetString(4);
            var verified = reader.GetInt32(5) == 1;
            var isAdmin = reader.GetInt32(6) == 1;
            var isSuspended = reader.GetInt32(7) == 1;
            await reader.CloseAsync();

            if (!isAdmin || isSuspended || !RoomSecurityService.VerifyPassword(req.Password, hash, salt))
            {
                return Results.Unauthorized();
            }

            var (access, refresh, _) = jwt.IssueTokens(new AuthenticatedUserRecord(id, name, email, verified, true, false));
            return Results.Ok(new { accessToken = access, refreshToken = refresh, fullName = name, email });
        });

        var admin = app.MapGroup("/api/admin").RequireAuthorization(p => p.RequireRole("Admin"));

        admin.MapGet("/overview", async (ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);

            long totalUsers = await ScalarCountAsync(conn, "SELECT COUNT(1) FROM Users;", ct);
            long totalRooms = await ScalarCountAsync(conn, "SELECT COUNT(1) FROM Rooms WHERE IsDeleted = 0;", ct);
            long activeOrgLicenses = await ScalarCountAsync(conn, "SELECT COUNT(1) FROM OrgLicenses WHERE IsActive = 1;", ct);
            long activeEntitlements = await ScalarCountAsync(conn, "SELECT COUNT(1) FROM Entitlements;", ct);

            decimal totalPhpVolume = 0m;
            long activeReceipts = 0;
            await using (var pCmd = conn.CreateCommand())
            {
                pCmd.CommandText = "SELECT PayloadJson FROM RoomRecords WHERE EntityType = 'Payment' AND IsDeleted = 0 AND IsVoided = 0;";
                await using var reader = await pCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    if (JsonSerializer.Deserialize<Payment>(reader.GetString(0)) is { } p && !p.IsVoided)
                    {
                        activeReceipts++;
                        totalPhpVolume += p.Amount;
                    }
                }
            }

            var recentAudits = new List<object>();
            await using (var aCmd = conn.CreateCommand())
            {
                aCmd.CommandText = "SELECT RoomId, PayloadJson, ServerSeq FROM RoomRecords WHERE EntityType = 'AuditLog' ORDER BY ServerSeq DESC LIMIT 25;";
                await using var reader = await aCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    if (JsonSerializer.Deserialize<AuditLog>(reader.GetString(1)) is { } log)
                    {
                        recentAudits.Add(new
                        {
                            log.RoomId,
                            log.ActionType,
                            log.Details,
                            log.ActorName,
                            ActorRole = log.ActorRole.ToString(),
                            log.CreatedAt
                        });
                    }
                }
            }

            return Results.Ok(new
            {
                totalUsers,
                totalRooms,
                activeReceipts,
                totalPhpVolume,
                totalPhpFormatted = CurrencyFormatter.FormatPhp(totalPhpVolume),
                activeOrgLicenses,
                activeEntitlements,
                recentAudits
            });
        });

        admin.MapGet("/users", async (string? q, ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT Id, FullName, Email, EmailVerified, IsAdmin, IsSuspended, CreatedAt
                FROM Users
                WHERE ($q IS NULL OR FullName LIKE $like OR Email LIKE $like)
                ORDER BY CreatedAt DESC;
                """;
            var clean = string.IsNullOrWhiteSpace(q) ? null : q.Trim();
            cmd.Parameters.AddWithValue("$q", (object?)clean ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$like", clean is null ? string.Empty : $"%{clean}%");

            var users = new List<object>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                users.Add(new
                {
                    id = reader.GetString(0),
                    fullName = reader.GetString(1),
                    email = reader.GetString(2),
                    emailVerified = reader.GetInt32(3) == 1,
                    isAdmin = reader.GetInt32(4) == 1,
                    isSuspended = reader.GetInt32(5) == 1,
                    createdAt = reader.GetInt64(6)
                });
            }
            return Results.Ok(users);
        });

        admin.MapPost("/users/{id}/toggle-suspend", async (string id, ClaimsPrincipal adminUser, ServerDatabase db, CancellationToken ct) =>
        {
            if (string.Equals(id, JwtTokenService.GetUserId(adminUser), StringComparison.Ordinal))
            {
                return Results.BadRequest(new { message = "Cannot suspend your own admin account." });
            }
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Users SET IsSuspended = CASE WHEN IsSuspended = 1 THEN 0 ELSE 1 END, UpdatedAt = $now WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.Ticks);
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync(ct);
            return Results.Ok();
        });

        admin.MapPost("/users/{id}/grant-promo", async (string id, GrantPromoDto req, ServerDatabase db, CancellationToken ct) =>
        {
            var days = Math.Clamp(req.Days, 1, 3650);
            var now = DateTime.UtcNow.Ticks;
            var exp = DateTime.UtcNow.AddDays(days).Ticks;

            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Entitlements (Id, UserId, RoomId, Scope, Plan, HasRemoveAds, OrganizationName, Source, PurchaseTokenHash, Platform, ExpiresAt, LastVerifiedAt)
                VALUES ($id, $uid, NULL, 'User', $plan, 1, 'Admin Promo Grant', $src, NULL, 'AdminWeb', $exp, $now)
                ON CONFLICT(Id) DO UPDATE SET ExpiresAt = excluded.ExpiresAt, LastVerifiedAt = excluded.LastVerifiedAt;
                """;
            cmd.Parameters.AddWithValue("$id", $"PROMO-{id}");
            cmd.Parameters.AddWithValue("$uid", id);
            cmd.Parameters.AddWithValue("$plan", (int)PlanTier.ProMonthly);
            cmd.Parameters.AddWithValue("$src", (int)EntitlementSource.Promo);
            cmd.Parameters.AddWithValue("$exp", exp);
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync(ct);
            return Results.Ok(new { grantedUntil = exp });
        });

        admin.MapGet("/rooms", async (ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT r.Id, r.RoomKey, r.RoomJson, r.IsLocked, r.IsArchived, r.CreatedAt,
                       (SELECT COUNT(1) FROM RoomMembers m WHERE m.RoomId = r.Id AND m.IsDeleted = 0 AND m.Status != 2) AS MemberCount,
                       (SELECT COUNT(1) FROM RoomRecords p WHERE p.RoomId = r.Id AND p.EntityType = 'Payment' AND p.IsDeleted = 0) AS ReceiptCount
                FROM Rooms r
                WHERE r.IsDeleted = 0
                ORDER BY r.CreatedAt DESC;
                """;
            var list = new List<object>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var room = JsonSerializer.Deserialize<Room>(reader.GetString(2));
                list.Add(new
                {
                    id = reader.GetString(0),
                    roomKey = reader.GetString(1),
                    name = room?.Name ?? "Room",
                    ownerName = room?.OwnerName ?? string.Empty,
                    organizationSubtitle = room?.OrganizationSubtitle ?? string.Empty,
                    isLocked = reader.GetInt32(3) == 1,
                    isArchived = reader.GetInt32(4) == 1,
                    createdAt = reader.GetInt64(5),
                    memberCount = reader.GetInt64(6),
                    receiptCount = reader.GetInt64(7)
                });
            }
            return Results.Ok(list);
        });

        admin.MapGet("/rooms/{id}/details", async (string id, ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            var members = new List<RoomMember>();
            await using (var mCmd = conn.CreateCommand())
            {
                mCmd.CommandText = "SELECT MemberJson FROM RoomMembers WHERE RoomId = $rid AND IsDeleted = 0;";
                mCmd.Parameters.AddWithValue("$rid", id);
                await using var r = await mCmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                {
                    if (JsonSerializer.Deserialize<RoomMember>(r.GetString(0)) is { } m) members.Add(m);
                }
            }

            var audits = new List<AuditLog>();
            await using (var aCmd = conn.CreateCommand())
            {
                aCmd.CommandText = "SELECT PayloadJson FROM RoomRecords WHERE RoomId = $rid AND EntityType = 'AuditLog' ORDER BY ServerSeq DESC LIMIT 50;";
                aCmd.Parameters.AddWithValue("$rid", id);
                await using var r = await aCmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                {
                    if (JsonSerializer.Deserialize<AuditLog>(r.GetString(0)) is { } a) audits.Add(a);
                }
            }

            return Results.Ok(new { members, audits });
        });

        admin.MapPost("/rooms/{id}/toggle-lock", async (string id, ServerDatabase db, IHubContext<RoomsHub> hub, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var rCmd = conn.CreateCommand();
            rCmd.CommandText = "SELECT RoomJson FROM Rooms WHERE Id = $id AND IsDeleted = 0 LIMIT 1;";
            rCmd.Parameters.AddWithValue("$id", id);
            var json = await rCmd.ExecuteScalarAsync(ct) as string;
            if (string.IsNullOrWhiteSpace(json)) return Results.NotFound();

            var room = JsonSerializer.Deserialize<Room>(json)!;
            room.IsLocked = !room.IsLocked;
            room.UpdatedAt = DateTime.UtcNow.Ticks;

            await using var tx = (Microsoft.Data.Sqlite.SqliteTransaction)await conn.BeginTransactionAsync(ct);
            var seq = await ServerDatabase.NextServerSeqAsync(conn, tx, ct);
            await using var upd = conn.CreateCommand();
            upd.Transaction = tx;
            upd.CommandText = "UPDATE Rooms SET IsLocked = $locked, RoomJson = $json, UpdatedAt = $uAt, ServerSeq = $seq WHERE Id = $id;";
            upd.Parameters.AddWithValue("$locked", room.IsLocked ? 1 : 0);
            upd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(room));
            upd.Parameters.AddWithValue("$uAt", room.UpdatedAt);
            upd.Parameters.AddWithValue("$seq", seq);
            upd.Parameters.AddWithValue("$id", id);
            await upd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);

            await hub.Clients.Group(RoomsHub.GroupName(id)).SendAsync("RoomChanged", id, ct);
            return Results.Ok(new { isLocked = room.IsLocked });
        });

        admin.MapPost("/rooms/{id}/grant-pro", async (string id, GrantPromoDto req, ServerDatabase db, CancellationToken ct) =>
        {
            var days = Math.Clamp(req.Days, 1, 3650);
            var now = DateTime.UtcNow.Ticks;
            var exp = DateTime.UtcNow.AddDays(days).Ticks;

            await using var conn = await db.OpenConnectionAsync(ct);
            await using var ownerCmd = conn.CreateCommand();
            ownerCmd.CommandText = "SELECT OwnerUserId FROM Rooms WHERE Id = $id AND IsDeleted = 0 LIMIT 1;";
            ownerCmd.Parameters.AddWithValue("$id", id);
            var ownerId = await ownerCmd.ExecuteScalarAsync(ct) as string;
            if (string.IsNullOrWhiteSpace(ownerId)) return Results.NotFound();

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Entitlements (Id, UserId, RoomId, Scope, Plan, HasRemoveAds, OrganizationName, Source, PurchaseTokenHash, Platform, ExpiresAt, LastVerifiedAt)
                VALUES ($id, $uid, $rid, $scope, $plan, 1, 'Admin Room Pro Grant', $src, NULL, 'AdminWeb', $exp, $now)
                ON CONFLICT(Id) DO UPDATE SET ExpiresAt = excluded.ExpiresAt, LastVerifiedAt = excluded.LastVerifiedAt;
                """;
            cmd.Parameters.AddWithValue("$id", $"ROOMPRO-ADMIN-{id}");
            cmd.Parameters.AddWithValue("$uid", ownerId);
            cmd.Parameters.AddWithValue("$rid", id);
            cmd.Parameters.AddWithValue("$scope", Entitlement.RoomScope(id));
            cmd.Parameters.AddWithValue("$plan", (int)PlanTier.RoomPro);
            cmd.Parameters.AddWithValue("$src", (int)EntitlementSource.Promo);
            cmd.Parameters.AddWithValue("$exp", exp);
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync(ct);
            return Results.Ok(new { grantedUntil = exp });
        });

        admin.MapGet("/org-licenses", async (ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, OrganizationName, EmailDomain, ContactEmail, MaxSeats, IsActive, ExpiresAt, Notes, CreatedAt FROM OrgLicenses ORDER BY CreatedAt DESC;";
            var list = new List<object>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                list.Add(new
                {
                    id = reader.GetString(0),
                    organizationName = reader.GetString(1),
                    emailDomain = reader.GetString(2),
                    contactEmail = reader.GetString(3),
                    maxSeats = reader.GetInt32(4),
                    isActive = reader.GetInt32(5) == 1,
                    expiresAt = reader.IsDBNull(6) ? (long?)null : reader.GetInt64(6),
                    notes = reader.GetString(7),
                    createdAt = reader.GetInt64(8)
                });
            }
            return Results.Ok(list);
        });

        admin.MapPost("/org-licenses", async (CreateOrgLicenseDto req, ServerDatabase db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.OrganizationName) || string.IsNullOrWhiteSpace(req.EmailDomain))
            {
                return Results.BadRequest(new { message = "Organization name and email domain are required." });
            }

            var cleanDomain = req.EmailDomain.Trim().TrimStart('@').ToLowerInvariant();
            var id = "LIC-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            var now = DateTime.UtcNow.Ticks;
            long? exp = req.DurationDays > 0 ? DateTime.UtcNow.AddDays(req.DurationDays).Ticks : null;

            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO OrgLicenses (Id, OrganizationName, EmailDomain, ContactEmail, MaxSeats, IsActive, ExpiresAt, Notes, CreatedAt)
                VALUES ($id, $org, $domain, $contact, $seats, 1, $exp, $notes, $now)
                ON CONFLICT(EmailDomain) DO UPDATE SET
                    OrganizationName = excluded.OrganizationName,
                    ContactEmail = excluded.ContactEmail,
                    MaxSeats = excluded.MaxSeats,
                    IsActive = 1,
                    ExpiresAt = excluded.ExpiresAt,
                    Notes = excluded.Notes;
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$org", req.OrganizationName.Trim());
            cmd.Parameters.AddWithValue("$domain", cleanDomain);
            cmd.Parameters.AddWithValue("$contact", req.ContactEmail?.Trim() ?? string.Empty);
            cmd.Parameters.AddWithValue("$seats", Math.Max(1, req.MaxSeats));
            cmd.Parameters.AddWithValue("$exp", (object?)exp ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$notes", req.Notes?.Trim() ?? string.Empty);
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync(ct);

            return Results.Ok(new { id, emailDomain = cleanDomain, organizationName = req.OrganizationName.Trim() });
        });

        admin.MapPatch("/org-licenses/{id}", async (string id, ToggleOrgLicenseDto req, ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE OrgLicenses SET IsActive = $active WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$active", req.IsActive ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync(ct);
            return Results.Ok();
        });

        admin.MapDelete("/org-licenses/{id}", async (string id, ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM OrgLicenses WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync(ct);
            return Results.NoContent();
        });

        admin.MapGet("/entitlements", async (ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT e.Id, e.UserId, COALESCE(u.Email, e.UserId) AS UserEmail, e.Scope, e.Plan, e.Source, e.Platform, e.ExpiresAt, e.LastVerifiedAt
                FROM Entitlements e
                LEFT JOIN Users u ON u.Id = e.UserId
                ORDER BY e.LastVerifiedAt DESC;
                """;
            var list = new List<object>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                list.Add(new
                {
                    id = reader.GetString(0),
                    userId = reader.GetString(1),
                    userEmail = reader.GetString(2),
                    scope = reader.GetString(3),
                    plan = ((PlanTier)reader.GetInt32(4)).ToString(),
                    source = ((EntitlementSource)reader.GetInt32(5)).ToString(),
                    platform = reader.IsDBNull(6) ? "Admin" : reader.GetString(6),
                    expiresAt = reader.IsDBNull(7) ? (long?)null : reader.GetInt64(7),
                    lastVerifiedAt = reader.GetInt64(8)
                });
            }
            return Results.Ok(list);
        });
    }

    private static async Task<long> ScalarCountAsync(Microsoft.Data.Sqlite.SqliteConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }
}
