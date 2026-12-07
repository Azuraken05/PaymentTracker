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
    public sealed record CreateOrgDto(string? Id, string Name, string? Subtitle, string? PrimaryColorHex, int Seats, string? EmailDomains, string? OwnerEmail);
    public sealed record UpdateOrgStatusDto(OrgLicenseStatus? LicenseStatus, int? Seats, string? Name, string? Subtitle);
    public sealed record AssignCoAdminDto(string Email, string? FullName);
    public sealed record EditPlatformUserDto(string? FullName, string? Email, bool? EmailVerified, bool? IsSuspended, bool? ForcePasswordReset, bool? GrantPlatformAdmin, string? AssignCoAdminOrgId);
    public sealed record AddOrgMemberDto(string? UserId, string FullName, string Email, OrgRole Role = OrgRole.OfficerApproved);
    public sealed record EditOrgMemberDto(string? FullName, string? Email, OrgRole? Role, bool? IsSuspended, bool? TriggerPasswordReset);
    public sealed record UpdateBrandingDto(string? Name, string? Subtitle, string? LogoUrl, string? PrimaryColorHex, string? EmailDomains);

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

            var coAdminOrgId = await LookupCoAdminOrgIdAsync(conn, id, email, ct);
            var (access, refresh, _) = jwt.IssueTokens(new AuthenticatedUserRecord(id, name, email, verified, isAdmin, false, coAdminOrgId));
            return Results.Ok(new { accessToken = access, refreshToken = refresh, fullName = name, email, isPlatformAdmin = isAdmin, coAdminOrgId });
        });

        var admin = app.MapGroup("/api/admin").RequireAuthorization(AdminTierPolicy.PlatformAdminPolicy);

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

        /* ---------- Platform Admin Endpoints (PlatformAdminOnly) ---------- */
        admin.MapGet("/platform/orgs", async (ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, Name, Subtitle, LogoUrl, PrimaryColorHex, LicenseStatus, Seats, SeatsUsed, EmailDomains, OwnerUserId, CreatedAt FROM Orgs WHERE IsDeleted = 0 ORDER BY CreatedAt DESC;";
            var orgs = new List<object>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                orgs.Add(new
                {
                    id = reader.GetString(0),
                    name = reader.GetString(1),
                    subtitle = reader.GetString(2),
                    logoUrl = reader.GetString(3),
                    primaryColorHex = reader.GetString(4),
                    licenseStatus = ((OrgLicenseStatus)reader.GetInt32(5)).ToString(),
                    seats = reader.GetInt32(6),
                    seatsUsed = reader.GetInt32(7),
                    emailDomains = reader.GetString(8),
                    ownerUserId = reader.GetString(9),
                    createdAt = reader.GetInt64(10)
                });
            }
            return Results.Ok(orgs);
        });

        admin.MapPost("/platform/orgs", async (CreateOrgDto req, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Name)) return Results.BadRequest(new { message = "Organization name is required." });
            var id = string.IsNullOrWhiteSpace(req.Id) ? $"org-{Guid.NewGuid().ToString("N")[..8]}" : req.Id.Trim();
            var now = DateTime.UtcNow.Ticks;
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Orgs (Id, Name, Subtitle, LogoUrl, PrimaryColorHex, LicenseStatus, Seats, SeatsUsed, EmailDomains, OwnerUserId, IsDeleted, CreatedAt, UpdatedAt)
                VALUES ($id, $name, $sub, '', $color, 0, $seats, 0, $domains, $owner, 0, $now, $now)
                ON CONFLICT(Id) DO UPDATE SET Name = excluded.Name, Subtitle = excluded.Subtitle, PrimaryColorHex = excluded.PrimaryColorHex, Seats = excluded.Seats, EmailDomains = excluded.EmailDomains, UpdatedAt = excluded.UpdatedAt;
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$name", req.Name.Trim());
            cmd.Parameters.AddWithValue("$sub", req.Subtitle?.Trim() ?? "Org Console");
            cmd.Parameters.AddWithValue("$color", string.IsNullOrWhiteSpace(req.PrimaryColorHex) ? "#047857" : req.PrimaryColorHex.Trim());
            cmd.Parameters.AddWithValue("$seats", Math.Max(1, req.Seats));
            cmd.Parameters.AddWithValue("$domains", req.EmailDomains?.Trim() ?? string.Empty);
            cmd.Parameters.AddWithValue("$owner", JwtTokenService.GetUserId(caller) ?? string.Empty);
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync(ct);

            await AppendChangeLogAsync(conn, id, "Org", id, "Create", string.Empty, JsonSerializer.Serialize(new { req.Name, req.Seats }), "Name,Seats", caller, null, ct);
            return Results.Ok(new { id, name = req.Name.Trim(), seats = Math.Max(1, req.Seats) });
        });

        admin.MapPatch("/platform/orgs/{orgId}", async (string orgId, UpdateOrgStatusDto req, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Orgs
                SET LicenseStatus = COALESCE($st, LicenseStatus),
                    Seats = COALESCE($seats, Seats),
                    Name = COALESCE($name, Name),
                    Subtitle = COALESCE($sub, Subtitle),
                    UpdatedAt = $now
                WHERE Id = $id AND IsDeleted = 0;
                """;
            cmd.Parameters.AddWithValue("$st", req.LicenseStatus.HasValue ? (int)req.LicenseStatus.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$seats", req.Seats.HasValue ? Math.Max(1, req.Seats.Value) : DBNull.Value);
            cmd.Parameters.AddWithValue("$name", string.IsNullOrWhiteSpace(req.Name) ? DBNull.Value : req.Name.Trim());
            cmd.Parameters.AddWithValue("$sub", req.Subtitle is null ? DBNull.Value : req.Subtitle.Trim());
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.Ticks);
            cmd.Parameters.AddWithValue("$id", orgId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) return Results.NotFound();

            await AppendChangeLogAsync(conn, orgId, "Org", orgId, "Update", string.Empty, JsonSerializer.Serialize(req), "LicenseStatus,Seats,Name", caller, null, ct);
            return Results.Ok();
        });

        admin.MapPost("/platform/orgs/{orgId}/assign-coadmin", async (string orgId, AssignCoAdminDto req, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Email) || !req.Email.Contains('@'))
                return Results.BadRequest(new { message = "Valid email is required." });

            var cleanEmail = req.Email.Trim().ToLowerInvariant();
            var now = DateTime.UtcNow.Ticks;
            await using var conn = await db.OpenConnectionAsync(ct);
            string uid = string.Empty;
            string userName = string.IsNullOrWhiteSpace(req.FullName) ? cleanEmail.Split('@')[0] : req.FullName.Trim();

            await using (var uCmd = conn.CreateCommand())
            {
                uCmd.CommandText = "SELECT Id, FullName FROM Users WHERE LOWER(Email) = $email LIMIT 1;";
                uCmd.Parameters.AddWithValue("$email", cleanEmail);
                await using var r = await uCmd.ExecuteReaderAsync(ct);
                if (await r.ReadAsync(ct))
                {
                    uid = r.GetString(0);
                    if (string.IsNullOrWhiteSpace(req.FullName)) userName = r.GetString(1);
                }
                else
                {
                    uid = "USR-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
                }
            }

            await UpsertOrgMemberSqlAsync(conn, orgId, uid, userName, cleanEmail, OrgRole.CoAdmin, false, JwtTokenService.GetUserId(caller), now, ct);
            await RecomputeOrgSeatsUsedAsync(conn, orgId, ct);
            await AppendChangeLogAsync(conn, orgId, "OrgMember", uid, "Update", string.Empty, JsonSerializer.Serialize(new { Email = cleanEmail, Role = "CoAdmin" }), "Role", caller, null, ct);
            return Results.Ok(new { orgId, userId = uid, email = cleanEmail, role = "CoAdmin" });
        });

        admin.MapGet("/platform/metrics", async (ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            return Results.Ok(new
            {
                totalOrgs = await ScalarCountAsync(conn, "SELECT COUNT(1) FROM Orgs WHERE IsDeleted = 0;", ct),
                totalUsers = await ScalarCountAsync(conn, "SELECT COUNT(1) FROM Users;", ct),
                totalLicenses = await ScalarCountAsync(conn, "SELECT COUNT(1) FROM OrgLicenses WHERE IsActive = 1;", ct),
                totalEntitlements = await ScalarCountAsync(conn, "SELECT COUNT(1) FROM Entitlements;", ct),
                totalChangeLogs = await ScalarCountAsync(conn, "SELECT COUNT(1) FROM ChangeLogs;", ct)
            });
        });

        admin.MapGet("/platform/billing", async (ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            return Results.Ok(new
            {
                activeOrgLicenses = await ScalarCountAsync(conn, "SELECT COUNT(1) FROM OrgLicenses WHERE IsActive = 1;", ct),
                activeEntitlements = await ScalarCountAsync(conn, "SELECT COUNT(1) FROM Entitlements;", ct),
                totalSeatsIssued = await ScalarCountAsync(conn, "SELECT COALESCE(SUM(MaxSeats), 0) FROM OrgLicenses WHERE IsActive = 1;", ct)
            });
        });

        admin.MapPatch("/users/{uid}", async (string uid, EditPlatformUserDto req, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            string? oldName, oldEmail;
            bool oldVerified, oldIsAdmin, oldSusp;
            await using (var sel = conn.CreateCommand())
            {
                sel.CommandText = "SELECT FullName, Email, EmailVerified, IsAdmin, IsSuspended FROM Users WHERE Id = $id LIMIT 1;";
                sel.Parameters.AddWithValue("$id", uid);
                await using var r = await sel.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) return Results.NotFound();
                oldName = r.GetString(0);
                oldEmail = r.GetString(1);
                oldVerified = r.GetInt32(2) == 1;
                oldIsAdmin = r.GetInt32(3) == 1;
                oldSusp = r.GetInt32(4) == 1;
            }

            var newName = string.IsNullOrWhiteSpace(req.FullName) ? oldName : req.FullName.Trim();
            var newEmail = string.IsNullOrWhiteSpace(req.Email) ? oldEmail : req.Email.Trim().ToLowerInvariant();
            var emailChanged = !string.Equals(newEmail, oldEmail, StringComparison.OrdinalIgnoreCase);
            var newVerified = emailChanged ? false : (req.EmailVerified ?? oldVerified);
            var newAdmin = req.GrantPlatformAdmin ?? oldIsAdmin;
            var newSusp = req.IsSuspended ?? oldSusp;
            var now = DateTime.UtcNow.Ticks;

            await using (var upd = conn.CreateCommand())
            {
                upd.CommandText = "UPDATE Users SET FullName = $name, Email = $email, EmailVerified = $ver, IsAdmin = $adm, IsSuspended = $susp, UpdatedAt = $now WHERE Id = $id;";
                upd.Parameters.AddWithValue("$name", newName);
                upd.Parameters.AddWithValue("$email", newEmail);
                upd.Parameters.AddWithValue("$ver", newVerified ? 1 : 0);
                upd.Parameters.AddWithValue("$adm", newAdmin ? 1 : 0);
                upd.Parameters.AddWithValue("$susp", newSusp ? 1 : 0);
                upd.Parameters.AddWithValue("$now", now);
                upd.Parameters.AddWithValue("$id", uid);
                await upd.ExecuteNonQueryAsync(ct);
            }

            if (!string.IsNullOrWhiteSpace(req.AssignCoAdminOrgId))
            {
                await UpsertOrgMemberSqlAsync(conn, req.AssignCoAdminOrgId.Trim(), uid, newName, newEmail, OrgRole.CoAdmin, false, JwtTokenService.GetUserId(caller), now, ct);
                await RecomputeOrgSeatsUsedAsync(conn, req.AssignCoAdminOrgId.Trim(), ct);
            }

            var beforeJson = JsonSerializer.Serialize(new { FullName = oldName, Email = oldEmail, EmailVerified = oldVerified, IsAdmin = oldIsAdmin, IsSuspended = oldSusp });
            var afterJson = JsonSerializer.Serialize(new { FullName = newName, Email = newEmail, EmailVerified = newVerified, IsAdmin = newAdmin, IsSuspended = newSusp, PasswordResetTriggered = req.ForcePasswordReset == true });
            await AppendChangeLogAsync(conn, null, "User", uid, "Update", beforeJson, afterJson, "FullName,Email,EmailVerified,IsAdmin,IsSuspended", caller, null, ct);

            return Results.Ok(new { id = uid, fullName = newName, email = newEmail, emailVerified = newVerified, isAdmin = newAdmin, isSuspended = newSusp });
        });

        admin.MapDelete("/users/{uid}", async (string uid, string? reason, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            string targetEmail;
            bool targetIsAdmin;
            await using (var sel = conn.CreateCommand())
            {
                sel.CommandText = "SELECT Email, IsAdmin FROM Users WHERE Id = $id LIMIT 1;";
                sel.Parameters.AddWithValue("$id", uid);
                await using var r = await sel.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) return Results.NotFound();
                targetEmail = r.GetString(0);
                targetIsAdmin = r.GetInt32(1) == 1;
            }

            bool isSoleCoAdmin = false;
            await using (var coCmd = conn.CreateCommand())
            {
                coCmd.CommandText = """
                    SELECT m.OrgId,
                           (SELECT COUNT(1) FROM OrgMembers m2
                            WHERE m2.OrgId = m.OrgId AND m2.Role = $co AND m2.IsDeleted = 0 AND m2.IsSuspended = 0) AS Cnt
                    FROM OrgMembers m
                    WHERE (m.UserId = $uid OR LOWER(m.UserEmail) = LOWER($email))
                      AND m.Role = $co AND m.IsDeleted = 0 AND m.IsSuspended = 0;
                    """;
                coCmd.Parameters.AddWithValue("$co", (int)OrgRole.CoAdmin);
                coCmd.Parameters.AddWithValue("$uid", uid);
                coCmd.Parameters.AddWithValue("$email", targetEmail);
                await using var cr = await coCmd.ExecuteReaderAsync(ct);
                while (await cr.ReadAsync(ct))
                {
                    if (cr.GetInt32(1) <= 1)
                    {
                        isSoleCoAdmin = true;
                        break;
                    }
                }
            }

            var callerId = JwtTokenService.GetUserId(caller) ?? string.Empty;
            var guard = AdminUserGuardRails.ValidateDeleteUser(
                callerId, true, uid, targetIsAdmin, isSoleCoAdmin, isSoleCoAdmin ? 1 : 99);
            if (!guard.Allowed) return Results.BadRequest(new { message = guard.Error });

            var now = DateTime.UtcNow.Ticks;
            await using (var del = conn.CreateCommand())
            {
                del.CommandText = """
                    UPDATE OrgMembers SET IsDeleted = 1, UpdatedAt = $now WHERE UserId = $uid OR LOWER(UserEmail) = LOWER($email);
                    UPDATE RefreshTokens SET RevokedAt = $now WHERE UserId = $uid;
                    DELETE FROM Users WHERE Id = $uid;
                    """;
                del.Parameters.AddWithValue("$now", now);
                del.Parameters.AddWithValue("$uid", uid);
                del.Parameters.AddWithValue("$email", targetEmail);
                await del.ExecuteNonQueryAsync(ct);
            }

            await AppendChangeLogAsync(conn, null, "User", uid, "Delete", JsonSerializer.Serialize(new { Email = targetEmail }), string.Empty, "AccountDeleted", caller, reason, ct);
            return Results.NoContent();
        });

        /* ---------- Org Co-Admin Endpoints (/orgs/{orgId}/...) ---------- */
        var orgGroup = app.MapGroup("/orgs/{orgId}").RequireAuthorization();

        orgGroup.MapGet("/overview", async (string orgId, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            if (!JwtTokenService.CanAccessOrg(caller, orgId)) return Results.Json(new { message = "Forbidden: scoped to another org." }, statusCode: 403);
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, Name, Subtitle, LogoUrl, PrimaryColorHex, LicenseStatus, Seats, SeatsUsed, EmailDomains FROM Orgs WHERE Id = $id AND IsDeleted = 0 LIMIT 1;";
            cmd.Parameters.AddWithValue("$id", orgId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return Results.NotFound();
            return Results.Ok(new
            {
                id = reader.GetString(0),
                name = reader.GetString(1),
                subtitle = reader.GetString(2),
                logoUrl = reader.GetString(3),
                primaryColorHex = reader.GetString(4),
                licenseStatus = ((OrgLicenseStatus)reader.GetInt32(5)).ToString(),
                seats = reader.GetInt32(6),
                seatsUsed = reader.GetInt32(7),
                emailDomains = reader.GetString(8)
            });
        });

        orgGroup.MapGet("/members", async (string orgId, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            if (!JwtTokenService.CanAccessOrg(caller, orgId)) return Results.Json(new { message = "Forbidden: scoped to another org." }, statusCode: 403);
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, OrgId, UserId, UserName, UserEmail, Role, IsSuspended, ApprovedBy, ApprovedAt FROM OrgMembers WHERE OrgId = $orgId AND IsDeleted = 0 ORDER BY CreatedAt ASC;";
            cmd.Parameters.AddWithValue("$orgId", orgId);
            var list = new List<object>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                list.Add(new
                {
                    id = reader.GetString(0),
                    orgId = reader.GetString(1),
                    userId = reader.GetString(2),
                    userName = reader.GetString(3),
                    userEmail = reader.GetString(4),
                    role = ((OrgRole)reader.GetInt32(5)).ToString(),
                    isSuspended = reader.GetInt32(6) == 1,
                    approvedBy = reader.IsDBNull(7) ? null : reader.GetString(7),
                    approvedAt = reader.IsDBNull(8) ? (long?)null : reader.GetInt64(8)
                });
            }
            return Results.Ok(list);
        });

        orgGroup.MapPost("/members", async (string orgId, AddOrgMemberDto req, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            if (!JwtTokenService.CanAccessOrg(caller, orgId)) return Results.Json(new { message = "Forbidden: scoped to another org." }, statusCode: 403);
            var roleCheck = AdminUserGuardRails.ValidateRoleChange(JwtTokenService.IsPlatformAdmin(caller), req.Role);
            if (!roleCheck.Allowed) return Results.Json(new { message = roleCheck.Error }, statusCode: 403);

            var uid = string.IsNullOrWhiteSpace(req.UserId) ? "MEM-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant() : req.UserId.Trim();
            var now = DateTime.UtcNow.Ticks;
            await using var conn = await db.OpenConnectionAsync(ct);
            await UpsertOrgMemberSqlAsync(conn, orgId, uid, req.FullName.Trim(), req.Email.Trim().ToLowerInvariant(), req.Role, false, JwtTokenService.GetUserId(caller), now, ct);
            await RecomputeOrgSeatsUsedAsync(conn, orgId, ct);
            await AppendChangeLogAsync(conn, orgId, "OrgMember", uid, "Create", string.Empty, JsonSerializer.Serialize(new { req.FullName, Email = req.Email.Trim().ToLowerInvariant(), Role = req.Role.ToString() }), "UserName,UserEmail,Role", caller, null, ct);
            return Results.Ok(new { orgId, userId = uid, role = req.Role.ToString() });
        });

        orgGroup.MapPatch("/members/{uid}", async (string orgId, string uid, EditOrgMemberDto req, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            if (!JwtTokenService.CanAccessOrg(caller, orgId)) return Results.Json(new { message = "Forbidden: scoped to another org." }, statusCode: 403);
            if (req.Role.HasValue)
            {
                var roleCheck = AdminUserGuardRails.ValidateRoleChange(JwtTokenService.IsPlatformAdmin(caller), req.Role.Value);
                if (!roleCheck.Allowed) return Results.Json(new { message = roleCheck.Error }, statusCode: 403);
            }

            await using var conn = await db.OpenConnectionAsync(ct);
            string? oldName, oldEmail;
            OrgRole oldRole;
            bool oldSusp;
            await using (var sel = conn.CreateCommand())
            {
                sel.CommandText = "SELECT UserName, UserEmail, Role, IsSuspended FROM OrgMembers WHERE OrgId = $orgId AND (UserId = $uid OR Id = $uid) AND IsDeleted = 0 LIMIT 1;";
                sel.Parameters.AddWithValue("$orgId", orgId);
                sel.Parameters.AddWithValue("$uid", uid);
                await using var r = await sel.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) return Results.NotFound();
                oldName = r.GetString(0);
                oldEmail = r.GetString(1);
                oldRole = (OrgRole)r.GetInt32(2);
                oldSusp = r.GetInt32(3) == 1;
            }

            if (oldRole == OrgRole.CoAdmin && req.Role.HasValue && req.Role.Value != OrgRole.CoAdmin && !JwtTokenService.IsPlatformAdmin(caller))
            {
                return Results.Json(new { message = "Only a Platform Admin can demote a Co-Admin." }, statusCode: 403);
            }

            var newName = string.IsNullOrWhiteSpace(req.FullName) ? oldName : req.FullName.Trim();
            var newEmail = string.IsNullOrWhiteSpace(req.Email) ? oldEmail : req.Email.Trim().ToLowerInvariant();
            var newRole = req.Role ?? oldRole;
            var newSusp = req.IsSuspended ?? oldSusp;
            var now = DateTime.UtcNow.Ticks;

            await using (var upd = conn.CreateCommand())
            {
                upd.CommandText = "UPDATE OrgMembers SET UserName = $name, UserEmail = $email, Role = $role, IsSuspended = $susp, UpdatedAt = $now WHERE OrgId = $orgId AND (UserId = $uid OR Id = $uid) AND IsDeleted = 0;";
                upd.Parameters.AddWithValue("$name", newName);
                upd.Parameters.AddWithValue("$email", newEmail);
                upd.Parameters.AddWithValue("$role", (int)newRole);
                upd.Parameters.AddWithValue("$susp", newSusp ? 1 : 0);
                upd.Parameters.AddWithValue("$now", now);
                upd.Parameters.AddWithValue("$orgId", orgId);
                upd.Parameters.AddWithValue("$uid", uid);
                await upd.ExecuteNonQueryAsync(ct);
            }

            await RecomputeOrgSeatsUsedAsync(conn, orgId, ct);
            var beforeJson = JsonSerializer.Serialize(new { UserName = oldName, UserEmail = oldEmail, Role = oldRole.ToString(), IsSuspended = oldSusp });
            var afterJson = JsonSerializer.Serialize(new { UserName = newName, UserEmail = newEmail, Role = newRole.ToString(), IsSuspended = newSusp, PasswordResetTriggered = req.TriggerPasswordReset == true });
            await AppendChangeLogAsync(conn, orgId, "OrgMember", uid, "Update", beforeJson, afterJson, "UserName,UserEmail,Role,IsSuspended", caller, null, ct);

            return Results.Ok(new { orgId, userId = uid, userName = newName, userEmail = newEmail, role = newRole.ToString(), isSuspended = newSusp });
        });

        orgGroup.MapDelete("/members/{uid}", async (string orgId, string uid, string? reason, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            if (!JwtTokenService.CanAccessOrg(caller, orgId)) return Results.Json(new { message = "Forbidden: scoped to another org." }, statusCode: 403);

            await using var conn = await db.OpenConnectionAsync(ct);
            string targetUserId, targetEmail;
            OrgRole targetRole;
            await using (var sel = conn.CreateCommand())
            {
                sel.CommandText = "SELECT UserId, UserEmail, Role FROM OrgMembers WHERE OrgId = $orgId AND (UserId = $uid OR Id = $uid) AND IsDeleted = 0 LIMIT 1;";
                sel.Parameters.AddWithValue("$orgId", orgId);
                sel.Parameters.AddWithValue("$uid", uid);
                await using var r = await sel.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) return Results.NotFound();
                targetUserId = r.GetString(0);
                targetEmail = r.GetString(1);
                targetRole = (OrgRole)r.GetInt32(2);
            }

            bool targetIsPlatformAdmin = false;
            await using (var admSel = conn.CreateCommand())
            {
                admSel.CommandText = "SELECT IsAdmin FROM Users WHERE Id = $uid OR LOWER(Email) = LOWER($email) LIMIT 1;";
                admSel.Parameters.AddWithValue("$uid", targetUserId);
                admSel.Parameters.AddWithValue("$email", targetEmail);
                var scalar = await admSel.ExecuteScalarAsync(ct);
                if (scalar is not null && scalar != DBNull.Value) targetIsPlatformAdmin = Convert.ToInt64(scalar) == 1;
            }

            int activeCoAdminCount = 0;
            await using (var cntCmd = conn.CreateCommand())
            {
                cntCmd.CommandText = "SELECT COUNT(1) FROM OrgMembers WHERE OrgId = $orgId AND Role = $co AND IsDeleted = 0 AND IsSuspended = 0;";
                cntCmd.Parameters.AddWithValue("$orgId", orgId);
                cntCmd.Parameters.AddWithValue("$co", (int)OrgRole.CoAdmin);
                activeCoAdminCount = Convert.ToInt32(await cntCmd.ExecuteScalarAsync(ct));
            }

            var guard = AdminUserGuardRails.ValidateDeleteUser(
                JwtTokenService.GetUserId(caller) ?? string.Empty,
                JwtTokenService.IsPlatformAdmin(caller),
                targetUserId,
                targetIsPlatformAdmin,
                targetRole == OrgRole.CoAdmin,
                activeCoAdminCount);
            if (!guard.Allowed)
            {
                var statusCode = targetIsPlatformAdmin && !JwtTokenService.IsPlatformAdmin(caller) ? 403 : 400;
                return Results.Json(new { message = guard.Error }, statusCode: statusCode);
            }

            var now = DateTime.UtcNow.Ticks;
            await using (var del = conn.CreateCommand())
            {
                del.CommandText = """
                    UPDATE OrgMembers SET IsDeleted = 1, UpdatedAt = $now WHERE OrgId = $orgId AND (UserId = $uid OR Id = $uid);
                    UPDATE RefreshTokens SET RevokedAt = $now WHERE UserId = $targetUid;
                    """;
                del.Parameters.AddWithValue("$now", now);
                del.Parameters.AddWithValue("$orgId", orgId);
                del.Parameters.AddWithValue("$uid", uid);
                del.Parameters.AddWithValue("$targetUid", targetUserId);
                await del.ExecuteNonQueryAsync(ct);
            }

            await RecomputeOrgSeatsUsedAsync(conn, orgId, ct);
            await AppendChangeLogAsync(conn, orgId, "OrgMember", targetUserId, "Delete", JsonSerializer.Serialize(new { UserEmail = targetEmail, Role = targetRole.ToString() }), string.Empty, "RemovedFromOrg", caller, reason, ct);
            return Results.NoContent();
        });

        orgGroup.MapPut("/policy", async (string orgId, JsonElement body, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            if (!JwtTokenService.CanAccessOrg(caller, orgId)) return Results.Json(new { message = "Forbidden: scoped to another org." }, statusCode: 403);
            await using var conn = await db.OpenConnectionAsync(ct);
            var json = body.GetRawText();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Orgs SET IdentityPolicyJson = $json, UpdatedAt = $now WHERE Id = $id AND IsDeleted = 0;";
            cmd.Parameters.AddWithValue("$json", json);
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.Ticks);
            cmd.Parameters.AddWithValue("$id", orgId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) return Results.NotFound();
            await AppendChangeLogAsync(conn, orgId, "IdentityPolicy", orgId, "Update", string.Empty, json, "IdentityPolicyJson", caller, null, ct);
            return Results.Ok();
        });

        orgGroup.MapPut("/catalog", async (string orgId, JsonElement body, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            if (!JwtTokenService.CanAccessOrg(caller, orgId)) return Results.Json(new { message = "Forbidden: scoped to another org." }, statusCode: 403);
            await using var conn = await db.OpenConnectionAsync(ct);
            var json = body.GetRawText();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Orgs SET CatalogJson = $json, UpdatedAt = $now WHERE Id = $id AND IsDeleted = 0;";
            cmd.Parameters.AddWithValue("$json", json);
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.Ticks);
            cmd.Parameters.AddWithValue("$id", orgId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) return Results.NotFound();
            await AppendChangeLogAsync(conn, orgId, "Catalog", orgId, "Update", string.Empty, json, "CatalogJson", caller, null, ct);
            return Results.Ok();
        });

        orgGroup.MapPatch("/branding", async (string orgId, UpdateBrandingDto req, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            if (!JwtTokenService.CanAccessOrg(caller, orgId)) return Results.Json(new { message = "Forbidden: scoped to another org." }, statusCode: 403);
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Orgs SET
                    Name = COALESCE($name, Name),
                    Subtitle = COALESCE($sub, Subtitle),
                    LogoUrl = COALESCE($logo, LogoUrl),
                    PrimaryColorHex = COALESCE($color, PrimaryColorHex),
                    EmailDomains = COALESCE($domains, EmailDomains),
                    UpdatedAt = $now
                WHERE Id = $id AND IsDeleted = 0;
                """;
            cmd.Parameters.AddWithValue("$name", string.IsNullOrWhiteSpace(req.Name) ? DBNull.Value : req.Name.Trim());
            cmd.Parameters.AddWithValue("$sub", req.Subtitle is null ? DBNull.Value : req.Subtitle.Trim());
            cmd.Parameters.AddWithValue("$logo", req.LogoUrl is null ? DBNull.Value : req.LogoUrl.Trim());
            cmd.Parameters.AddWithValue("$color", string.IsNullOrWhiteSpace(req.PrimaryColorHex) ? DBNull.Value : req.PrimaryColorHex.Trim());
            cmd.Parameters.AddWithValue("$domains", req.EmailDomains is null ? DBNull.Value : req.EmailDomains.Trim());
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.Ticks);
            cmd.Parameters.AddWithValue("$id", orgId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) return Results.NotFound();
            await AppendChangeLogAsync(conn, orgId, "OrgBranding", orgId, "Update", string.Empty, JsonSerializer.Serialize(req), "Name,Subtitle,PrimaryColorHex", caller, null, ct);
            return Results.Ok();
        });

        orgGroup.MapGet("/change-history", async (string orgId, ClaimsPrincipal caller, ServerDatabase db, CancellationToken ct) =>
        {
            if (!JwtTokenService.CanAccessOrg(caller, orgId)) return Results.Json(new { message = "Forbidden: scoped to another org." }, statusCode: 403);
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, Seq, EntityType, EntityId, Operation, BeforeJson, AfterJson, ChangedFields, ActorName, ActorRole, Reason, RowHash, CreatedAt FROM ChangeLogs WHERE OrgId = $orgId ORDER BY Seq DESC LIMIT 200;";
            cmd.Parameters.AddWithValue("$orgId", orgId);
            var list = new List<object>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                list.Add(new
                {
                    id = r.GetString(0),
                    seq = r.GetInt64(1),
                    entityType = r.GetString(2),
                    entityId = r.GetString(3),
                    operation = r.GetString(4),
                    beforeJson = r.GetString(5),
                    afterJson = r.GetString(6),
                    changedFields = r.GetString(7),
                    actorName = r.GetString(8),
                    actorRole = r.GetString(9),
                    reason = r.IsDBNull(10) ? null : r.GetString(10),
                    rowHash = r.GetString(11),
                    createdAt = r.GetInt64(12)
                });
            }
            return Results.Ok(list);
        });
    }

    private static async Task<string?> LookupCoAdminOrgIdAsync(Microsoft.Data.Sqlite.SqliteConnection conn, string userId, string email, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT OrgId FROM OrgMembers WHERE IsDeleted = 0 AND IsSuspended = 0 AND Role = $co AND (UserId = $uid OR LOWER(UserEmail) = LOWER($email)) LIMIT 1;";
        cmd.Parameters.AddWithValue("$co", (int)OrgRole.CoAdmin);
        cmd.Parameters.AddWithValue("$uid", userId);
        cmd.Parameters.AddWithValue("$email", email.Trim().ToLowerInvariant());
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    private static async Task UpsertOrgMemberSqlAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        string orgId,
        string userId,
        string userName,
        string userEmail,
        OrgRole role,
        bool isSuspended,
        string? approvedBy,
        long now,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO OrgMembers (Id, OrgId, UserId, UserName, UserEmail, Role, IsSuspended, ApprovedBy, ApprovedAt, IsDeleted, CreatedAt, UpdatedAt)
            VALUES ($id, $orgId, $uid, $name, $email, $role, $susp, $appBy, $now, 0, $now, $now)
            ON CONFLICT(OrgId, UserEmail) DO UPDATE SET
                UserId = excluded.UserId,
                UserName = excluded.UserName,
                Role = excluded.Role,
                IsSuspended = excluded.IsSuspended,
                ApprovedBy = excluded.ApprovedBy,
                IsDeleted = 0,
                UpdatedAt = excluded.UpdatedAt;
            """;
        cmd.Parameters.AddWithValue("$id", $"{orgId}_{userEmail}");
        cmd.Parameters.AddWithValue("$orgId", orgId);
        cmd.Parameters.AddWithValue("$uid", userId);
        cmd.Parameters.AddWithValue("$name", userName);
        cmd.Parameters.AddWithValue("$email", userEmail);
        cmd.Parameters.AddWithValue("$role", (int)role);
        cmd.Parameters.AddWithValue("$susp", isSuspended ? 1 : 0);
        cmd.Parameters.AddWithValue("$appBy", (object?)approvedBy ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task RecomputeOrgSeatsUsedAsync(Microsoft.Data.Sqlite.SqliteConnection conn, string orgId, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Orgs
            SET SeatsUsed = (
                SELECT COUNT(1) FROM OrgMembers
                WHERE OrgId = $orgId AND IsDeleted = 0 AND IsSuspended = 0 AND Role != $banned
            )
            WHERE Id = $orgId;
            """;
        cmd.Parameters.AddWithValue("$orgId", orgId);
        cmd.Parameters.AddWithValue("$banned", (int)OrgRole.Banned);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task AppendChangeLogAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        string? orgId,
        string entityType,
        string entityId,
        string operation,
        string beforeJson,
        string afterJson,
        string changedFields,
        ClaimsPrincipal caller,
        string? reason,
        CancellationToken ct)
    {
        var lastSeq = await ScalarCountAsync(conn, "SELECT COALESCE(MAX(Seq), 0) FROM ChangeLogs;", ct);
        string prevHash = "GENESIS";
        if (lastSeq > 0)
        {
            await using var hCmd = conn.CreateCommand();
            hCmd.CommandText = "SELECT RowHash FROM ChangeLogs WHERE Seq = $seq LIMIT 1;";
            hCmd.Parameters.AddWithValue("$seq", lastSeq);
            prevHash = (await hCmd.ExecuteScalarAsync(ct) as string) ?? "GENESIS";
        }
        var seq = lastSeq + 1;
        var now = DateTime.UtcNow.Ticks;
        var id = "CHG-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        var actorId = JwtTokenService.GetUserId(caller) ?? string.Empty;
        var actorName = JwtTokenService.GetUserName(caller) ?? JwtTokenService.GetEmail(caller) ?? "Admin";
        var actorRole = JwtTokenService.IsPlatformAdmin(caller) ? AdminTierPolicy.PlatformAdminRole : AdminTierPolicy.CoAdminRole;
        var rowHash = RoomSecurityService.Sha256Hex($"{id}|{seq}|{entityType}|{entityId}|{operation}|{beforeJson}|{afterJson}|{changedFields}|{actorName}|{actorRole}|{now}|{prevHash}");

        await using var ins = conn.CreateCommand();
        ins.CommandText = """
            INSERT INTO ChangeLogs (Id, Seq, OrgId, RoomId, EntityType, EntityId, Operation, BeforeJson, AfterJson, ChangedFields, ActorUserId, ActorName, ActorRole, Reason, PrevHash, RowHash, CreatedAt)
            VALUES ($id, $seq, $orgId, NULL, $et, $eid, $op, $before, $after, $fields, $aid, $aname, $arole, $reason, $prev, $hash, $now);
            """;
        ins.Parameters.AddWithValue("$id", id);
        ins.Parameters.AddWithValue("$seq", seq);
        ins.Parameters.AddWithValue("$orgId", (object?)orgId ?? DBNull.Value);
        ins.Parameters.AddWithValue("$et", entityType);
        ins.Parameters.AddWithValue("$eid", entityId);
        ins.Parameters.AddWithValue("$op", operation);
        ins.Parameters.AddWithValue("$before", beforeJson);
        ins.Parameters.AddWithValue("$after", afterJson);
        ins.Parameters.AddWithValue("$fields", changedFields);
        ins.Parameters.AddWithValue("$aid", actorId);
        ins.Parameters.AddWithValue("$aname", actorName);
        ins.Parameters.AddWithValue("$arole", actorRole);
        ins.Parameters.AddWithValue("$reason", (object?)reason ?? DBNull.Value);
        ins.Parameters.AddWithValue("$prev", prevHash);
        ins.Parameters.AddWithValue("$hash", rowHash);
        ins.Parameters.AddWithValue("$now", now);
        await ins.ExecuteNonQueryAsync(ct);
    }

    private static async Task<long> ScalarCountAsync(Microsoft.Data.Sqlite.SqliteConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }
}
