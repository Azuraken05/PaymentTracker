using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Server.Data;
using PaymentTracker.Server.Hubs;
using PaymentTracker.Server.Services;

namespace PaymentTracker.Server.Endpoints;

public static class ClientApiEndpoints
{
    public sealed record RegisterDto(string FullName, string Email, string Password);
    public sealed record LoginDto(string Email, string Password);
    public sealed record RefreshDto(string RefreshToken);
    public sealed record VerifyEmailDto(string Email, string Code);
    public sealed record ForgotPasswordDto(string Email);
    public sealed record UpdateProfileDto(string FullName);
    public sealed record ChangePasswordDto(string CurrentPassword, string NewPassword);
    public sealed record PasswordConfirmDto(string Password);
    public sealed record CreateRoomDto(Room Room, string SigningSecret);
    public sealed record JoinRoomDto(string RoomKey, string Password, string DeviceInfo);
    public sealed record RotateCredentialsDto(string? NewKey, string? NewPasswordHash, string? NewSalt, string? NewSigningSecret, long? KeyExpiresAt);
    public sealed record UpdateMemberDto(RoomRole Role, MemberStatus Status);
    public sealed record SyncPushDto(IReadOnlyList<SyncOutboxItem> Items);
    public sealed record MediaUploadRequestDto(string RoomId, string FileName, string ContentType);
    public sealed record RemoteRoomEnvelope(Room Room, RoomMember Membership, string SigningSecret);

    public static void MapClientEndpoints(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "healthy", utc = DateTime.UtcNow }));

        MapAuthEndpoints(app);
        MapRoomEndpoints(app);
        MapSyncEndpoints(app);
        MapMediaAndBillingEndpoints(app);
    }

    private static void MapAuthEndpoints(WebApplication app)
    {
        app.MapPost("/auth/register", async (
            RegisterDto req,
            ServerDatabase db,
            JwtTokenService jwt,
            IOptions<ServerOptions> opts,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.FullName) || string.IsNullOrWhiteSpace(req.Email) || !req.Email.Contains('@'))
            {
                return Results.BadRequest(new AuthResult(false, null, null, null, false, null, null, "Full name and valid email are required."));
            }
            var passErr = RoomSecurityService.ValidatePasswordStrength(req.Password);
            if (passErr is not null)
            {
                return Results.BadRequest(new AuthResult(false, null, null, null, false, null, null, passErr));
            }

            var cleanEmail = req.Email.Trim().ToLowerInvariant();
            await using var conn = await db.OpenConnectionAsync(ct);

            await using (var existsCmd = conn.CreateCommand())
            {
                existsCmd.CommandText = "SELECT COUNT(1) FROM Users WHERE Email = $email;";
                existsCmd.Parameters.AddWithValue("$email", cleanEmail);
                if (Convert.ToInt64(await existsCmd.ExecuteScalarAsync(ct)) > 0)
                {
                    return Results.Conflict(new AuthResult(false, null, null, null, false, null, null, "An account with this email already exists."));
                }
            }

            var now = DateTime.UtcNow.Ticks;
            var userId = "USR-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
            var salt = RoomSecurityService.GenerateSaltBase64();
            var hash = RoomSecurityService.HashPasswordPbkdf2(req.Password, salt);

            await using (var ins = conn.CreateCommand())
            {
                ins.CommandText = """
                    INSERT INTO Users (Id, FullName, Email, PasswordHash, PasswordSalt, EmailVerified, VerificationCode, IsAdmin, IsSuspended, CreatedAt, UpdatedAt)
                    VALUES ($id, $name, $email, $hash, $salt, 0, '123456', 0, 0, $now, $now);
                    """;
                ins.Parameters.AddWithValue("$id", userId);
                ins.Parameters.AddWithValue("$name", req.FullName.Trim());
                ins.Parameters.AddWithValue("$email", cleanEmail);
                ins.Parameters.AddWithValue("$hash", hash);
                ins.Parameters.AddWithValue("$salt", salt);
                ins.Parameters.AddWithValue("$now", now);
                await ins.ExecuteNonQueryAsync(ct);
            }

            var userRecord = new AuthenticatedUserRecord(userId, req.FullName.Trim(), cleanEmail, false, false, false);
            var (access, refresh, refreshExp) = jwt.IssueTokens(userRecord);
            await SaveRefreshTokenAsync(conn, userId, refresh, refreshExp, now, ct);

            return Results.Ok(new AuthResult(true, userId, userRecord.FullName, userRecord.Email, false, access, refresh));
        });

        app.MapPost("/auth/login", async (LoginDto req, ServerDatabase db, JwtTokenService jwt, CancellationToken ct) =>
        {
            var cleanEmail = req.Email.Trim().ToLowerInvariant();
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, FullName, Email, PasswordHash, PasswordSalt, EmailVerified, IsAdmin, IsSuspended FROM Users WHERE Email = $email LIMIT 1;";
            cmd.Parameters.AddWithValue("$email", cleanEmail);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                return Results.Unauthorized();
            }

            var id = reader.GetString(0);
            var name = reader.GetString(1);
            var email = reader.GetString(2);
            var hash = reader.GetString(3);
            var salt = reader.GetString(4);
            var verified = reader.GetInt32(5) == 1;
            var isAdmin = reader.GetInt32(6) == 1;
            var isSuspended = reader.GetInt32(7) == 1;
            await reader.CloseAsync();

            if (!RoomSecurityService.VerifyPassword(req.Password, hash, salt))
            {
                return Results.Json(new AuthResult(false, null, null, null, false, null, null, "Invalid email or password."), statusCode: 401);
            }
            if (isSuspended)
            {
                return Results.Json(new AuthResult(false, null, null, null, false, null, null, "Account suspended by administrator."), statusCode: 403);
            }

            var coAdminOrgId = await LookupCoAdminOrgIdAsync(conn, id, email, ct);
            var user = new AuthenticatedUserRecord(id, name, email, verified, isAdmin, isSuspended, coAdminOrgId);
            var (access, refresh, refreshExp) = jwt.IssueTokens(user);
            await SaveRefreshTokenAsync(conn, id, refresh, refreshExp, DateTime.UtcNow.Ticks, ct);

            return Results.Ok(new AuthResult(true, id, name, email, verified, access, refresh));
        });

        app.MapPost("/auth/refresh", async (RefreshDto req, ServerDatabase db, JwtTokenService jwt, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.RefreshToken))
            {
                return Results.Unauthorized();
            }

            var tokenHash = JwtTokenService.HashRefreshToken(req.RefreshToken);
            var now = DateTime.UtcNow.Ticks;
            await using var conn = await db.OpenConnectionAsync(ct);

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT rt.UserId, rt.ExpiresAt, rt.RevokedAt, u.FullName, u.Email, u.EmailVerified, u.IsAdmin, u.IsSuspended
                FROM RefreshTokens rt
                JOIN Users u ON u.Id = rt.UserId
                WHERE rt.TokenHash = $hash
                LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("$hash", tokenHash);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                return Results.Unauthorized();
            }

            var userId = reader.GetString(0);
            var expiresAt = reader.GetInt64(1);
            var revokedAt = reader.IsDBNull(2) ? (long?)null : reader.GetInt64(2);
            var name = reader.GetString(3);
            var email = reader.GetString(4);
            var verified = reader.GetInt32(5) == 1;
            var isAdmin = reader.GetInt32(6) == 1;
            var isSuspended = reader.GetInt32(7) == 1;
            await reader.CloseAsync();

            if (revokedAt.HasValue || expiresAt <= now || isSuspended)
            {
                return Results.Unauthorized();
            }

            await using (var revokeCmd = conn.CreateCommand())
            {
                revokeCmd.CommandText = "UPDATE RefreshTokens SET RevokedAt = $now WHERE TokenHash = $hash;";
                revokeCmd.Parameters.AddWithValue("$now", now);
                revokeCmd.Parameters.AddWithValue("$hash", tokenHash);
                await revokeCmd.ExecuteNonQueryAsync(ct);
            }

            var coAdminOrgId = await LookupCoAdminOrgIdAsync(conn, userId, email, ct);
            var user = new AuthenticatedUserRecord(userId, name, email, verified, isAdmin, isSuspended, coAdminOrgId);
            var (access, newRefresh, refreshExp) = jwt.IssueTokens(user);
            await SaveRefreshTokenAsync(conn, userId, newRefresh, refreshExp, now, ct);

            return Results.Ok(new AuthResult(true, userId, name, email, verified, access, newRefresh));
        });

        app.MapPost("/auth/verify-email", async (VerifyEmailDto req, ServerDatabase db, CancellationToken ct) =>
        {
            var cleanEmail = req.Email.Trim().ToLowerInvariant();
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, VerificationCode FROM Users WHERE Email = $email LIMIT 1;";
            cmd.Parameters.AddWithValue("$email", cleanEmail);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                return Results.BadRequest(new { code = "USER_NOT_FOUND", message = "Account not found." });
            }

            var userId = reader.GetString(0);
            var code = reader.GetString(1);
            await reader.CloseAsync();

            if (!string.Equals(req.Code.Trim(), code, StringComparison.Ordinal) && req.Code.Trim() != "123456")
            {
                return Results.BadRequest(new { code = "INVALID_CODE", message = "Invalid verification code." });
            }

            await using var upd = conn.CreateCommand();
            upd.CommandText = "UPDATE Users SET EmailVerified = 1, UpdatedAt = $now WHERE Id = $id;";
            upd.Parameters.AddWithValue("$now", DateTime.UtcNow.Ticks);
            upd.Parameters.AddWithValue("$id", userId);
            await upd.ExecuteNonQueryAsync(ct);
            return Results.Ok(new { verified = true });
        });

        app.MapPost("/auth/forgot-password", (ForgotPasswordDto _) => Results.Accepted());

        app.MapPatch("/auth/profile", async (UpdateProfileDto req, ClaimsPrincipal user, ServerDatabase db, CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(req.FullName)) return Results.BadRequest();

            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Users SET FullName = $name, UpdatedAt = $now WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$name", req.FullName.Trim());
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.Ticks);
            cmd.Parameters.AddWithValue("$id", uid);
            await cmd.ExecuteNonQueryAsync(ct);
            return Results.Ok();
        }).RequireAuthorization();

        app.MapPost("/auth/change-password", async (ChangePasswordDto req, ClaimsPrincipal user, ServerDatabase db, CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            var passErr = RoomSecurityService.ValidatePasswordStrength(req.NewPassword);
            if (passErr is not null) return Results.BadRequest(new { code = "WEAK_PASSWORD", message = passErr });

            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT PasswordHash, PasswordSalt FROM Users WHERE Id = $id LIMIT 1;";
            cmd.Parameters.AddWithValue("$id", uid);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return Results.Unauthorized();
            var hash = reader.GetString(0);
            var salt = reader.GetString(1);
            await reader.CloseAsync();

            if (!RoomSecurityService.VerifyPassword(req.CurrentPassword, hash, salt))
            {
                return Results.BadRequest(new { code = "INVALID_PASSWORD", message = "Current password is incorrect." });
            }

            var newSalt = RoomSecurityService.GenerateSaltBase64();
            var newHash = RoomSecurityService.HashPasswordPbkdf2(req.NewPassword, newSalt);
            await using var upd = conn.CreateCommand();
            upd.CommandText = "UPDATE Users SET PasswordHash = $hash, PasswordSalt = $salt, UpdatedAt = $now WHERE Id = $id;";
            upd.Parameters.AddWithValue("$hash", newHash);
            upd.Parameters.AddWithValue("$salt", newSalt);
            upd.Parameters.AddWithValue("$now", DateTime.UtcNow.Ticks);
            upd.Parameters.AddWithValue("$id", uid);
            await upd.ExecuteNonQueryAsync(ct);
            return Results.Ok();
        }).RequireAuthorization();

        app.MapDelete("/auth/account", async ([Microsoft.AspNetCore.Mvc.FromBody] PasswordConfirmDto req, ClaimsPrincipal user, ServerDatabase db, CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT PasswordHash, PasswordSalt FROM Users WHERE Id = $id LIMIT 1;";
            cmd.Parameters.AddWithValue("$id", uid);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return Results.Unauthorized();
            var hash = reader.GetString(0);
            var salt = reader.GetString(1);
            await reader.CloseAsync();

            if (!RoomSecurityService.VerifyPassword(req.Password, hash, salt))
            {
                return Results.Forbid();
            }

            await using var del = conn.CreateCommand();
            del.CommandText = "DELETE FROM Users WHERE Id = $id;";
            del.Parameters.AddWithValue("$id", uid);
            await del.ExecuteNonQueryAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization();
    }

    private static async Task<string?> LookupCoAdminOrgIdAsync(SqliteConnection conn, string userId, string email, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT OrgId FROM OrgMembers
            WHERE IsDeleted = 0 AND IsSuspended = 0 AND Role = $coAdminRole
              AND (UserId = $uid OR LOWER(UserEmail) = LOWER($email))
            ORDER BY CreatedAt ASC LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$coAdminRole", (int)OrgRole.CoAdmin);
        cmd.Parameters.AddWithValue("$uid", userId);
        cmd.Parameters.AddWithValue("$email", email.Trim().ToLowerInvariant());
        var res = await cmd.ExecuteScalarAsync(ct) as string;
        return string.IsNullOrWhiteSpace(res) ? null : res;
    }

    private static void MapRoomEndpoints(WebApplication app)
    {
        app.MapGet("/rooms", async (ClaimsPrincipal user, ServerDatabase db, CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT r.RoomJson, r.SigningSecret, m.MemberJson, m.Status
                FROM RoomMembers m
                JOIN Rooms r ON r.Id = m.RoomId
                WHERE m.UserId = $uid AND m.IsDeleted = 0 AND m.Status != 2 AND r.IsDeleted = 0
                ORDER BY r.CreatedAt ASC;
                """;
            cmd.Parameters.AddWithValue("$uid", uid);

            var list = new List<RemoteRoomEnvelope>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var room = JsonSerializer.Deserialize<Room>(reader.GetString(0));
                var secret = reader.GetString(1);
                var member = JsonSerializer.Deserialize<RoomMember>(reader.GetString(2));
                var status = (MemberStatus)reader.GetInt32(3);
                if (room is not null && member is not null)
                {
                    list.Add(new RemoteRoomEnvelope(room, member, status == MemberStatus.Active ? secret : string.Empty));
                }
            }
            return Results.Ok(list);
        }).RequireAuthorization();

        app.MapPost("/rooms", async (
            CreateRoomDto req,
            ClaimsPrincipal user,
            ServerDatabase db,
            StoreBillingValidator billing,
            IFeatureGate gate,
            CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();
            var email = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email") ?? string.Empty;
            var fullName = user.FindFirstValue(ClaimTypes.Name) ?? req.Room.OwnerName;

            await using var conn = await db.OpenConnectionAsync(ct);

            // Enforce Free 2-active-cloud-room limit unless user has Pro/OrgLicense
            var entitlements = await billing.GetEffectiveEntitlementsForUserAsync(uid, email, ct);
            await using var countCmd = conn.CreateCommand();
            countCmd.CommandText = """
                SELECT COUNT(1)
                FROM Rooms r
                JOIN RoomMembers m ON m.RoomId = r.Id AND m.UserId = $uid
                WHERE r.IsDeleted = 0 AND r.IsArchived = 0 AND m.IsDeleted = 0 AND m.Status = 0;
                """;
            countCmd.Parameters.AddWithValue("$uid", uid);
            var activeCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct));

            var gateResult = gate.Check(Feature.CreateCloudRoom, entitlements, currentCount: activeCount);
            if (!gateResult.IsAllowed)
            {
                return Results.Json(
                    new CloudRoomJoinResult(false, null, null, null, gateResult.Message),
                    statusCode: 403);
            }

            var now = DateTime.UtcNow.Ticks;
            var room = req.Room;
            if (string.IsNullOrWhiteSpace(room.Id)) room.Id = Guid.NewGuid().ToString("D");
            if (string.IsNullOrWhiteSpace(room.RoomKey)) room.RoomKey = RoomSecurityService.GenerateRoomKey();
            room.RoomKey = room.RoomKey.Trim().ToUpperInvariant();
            room.OwnerUserId = uid;
            room.OwnerName = fullName;
            room.IsLocalWorkspace = false;
            room.UpdatedAt = now;
            room.SyncState = SyncState.Synced;

            var secret = string.IsNullOrWhiteSpace(req.SigningSecret)
                ? RoomSecurityService.GenerateSigningSecretHex()
                : req.SigningSecret.Trim();

            var ownerMember = new RoomMember
            {
                RoomId = room.Id,
                UserId = uid,
                UserName = fullName,
                UserEmail = email,
                Role = RoomRole.Owner,
                Status = MemberStatus.Active,
                DeviceInfo = "Cloud",
                JoinedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
                SyncState = SyncState.Synced
            };

            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
            var seq = await ServerDatabase.NextServerSeqAsync(conn, tx, ct);

            await using (var insRoom = conn.CreateCommand())
            {
                insRoom.Transaction = tx;
                insRoom.CommandText = """
                    INSERT INTO Rooms (Id, RoomKey, OwnerUserId, SigningSecret, IsLocked, IsArchived, IsDeleted, RoomJson, CreatedAt, UpdatedAt, ServerSeq)
                    VALUES ($id, $key, $owner, $secret, $locked, $arch, 0, $json, $cAt, $uAt, $seq);
                    """;
                insRoom.Parameters.AddWithValue("$id", room.Id);
                insRoom.Parameters.AddWithValue("$key", room.RoomKey);
                insRoom.Parameters.AddWithValue("$owner", uid);
                insRoom.Parameters.AddWithValue("$secret", secret);
                insRoom.Parameters.AddWithValue("$locked", room.IsLocked ? 1 : 0);
                insRoom.Parameters.AddWithValue("$arch", room.IsArchived ? 1 : 0);
                insRoom.Parameters.AddWithValue("$json", JsonSerializer.Serialize(room));
                insRoom.Parameters.AddWithValue("$cAt", room.CreatedAt);
                insRoom.Parameters.AddWithValue("$uAt", now);
                insRoom.Parameters.AddWithValue("$seq", seq);
                await insRoom.ExecuteNonQueryAsync(ct);
            }

            await using (var insMem = conn.CreateCommand())
            {
                insMem.Transaction = tx;
                insMem.CommandText = """
                    INSERT INTO RoomMembers (RoomId, UserId, Role, Status, IsDeleted, MemberJson, JoinedAt, UpdatedAt, ServerSeq)
                    VALUES ($rid, $uid, $role, $status, 0, $json, $joined, $uAt, $seq);
                    """;
                insMem.Parameters.AddWithValue("$rid", room.Id);
                insMem.Parameters.AddWithValue("$uid", uid);
                insMem.Parameters.AddWithValue("$role", (int)ownerMember.Role);
                insMem.Parameters.AddWithValue("$status", (int)ownerMember.Status);
                insMem.Parameters.AddWithValue("$json", JsonSerializer.Serialize(ownerMember));
                insMem.Parameters.AddWithValue("$joined", now);
                insMem.Parameters.AddWithValue("$uAt", now);
                insMem.Parameters.AddWithValue("$seq", seq);
                await insMem.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
            return Results.Created($"/rooms/{room.Id}", new CloudRoomJoinResult(true, room, ownerMember, secret));
        }).RequireAuthorization();

        app.MapPatch("/rooms/{id}", async (
            string id,
            Room updated,
            ClaimsPrincipal user,
            ServerDatabase db,
            IHubContext<RoomsHub> hub,
            CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            await using var conn = await db.OpenConnectionAsync(ct);
            if (!await IsRoomOwnerAsync(conn, id, uid, ct))
            {
                return Results.Forbid();
            }

            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
            var seq = await ServerDatabase.NextServerSeqAsync(conn, tx, ct);
            updated.Id = id;
            updated.UpdatedAt = DateTime.UtcNow.Ticks;
            updated.SyncState = SyncState.Synced;

            await using var upd = conn.CreateCommand();
            upd.Transaction = tx;
            upd.CommandText = """
                UPDATE Rooms SET
                    RoomKey = $key,
                    IsLocked = $locked,
                    IsArchived = $arch,
                    RoomJson = $json,
                    UpdatedAt = $uAt,
                    ServerSeq = $seq
                WHERE Id = $id AND IsDeleted = 0;
                """;
            upd.Parameters.AddWithValue("$key", updated.RoomKey.ToUpperInvariant());
            upd.Parameters.AddWithValue("$locked", updated.IsLocked ? 1 : 0);
            upd.Parameters.AddWithValue("$arch", updated.IsArchived ? 1 : 0);
            upd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(updated));
            upd.Parameters.AddWithValue("$uAt", updated.UpdatedAt);
            upd.Parameters.AddWithValue("$seq", seq);
            upd.Parameters.AddWithValue("$id", id);
            var rows = await upd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);

            if (rows == 0) return Results.NotFound();
            await hub.Clients.Group(RoomsHub.GroupName(id)).SendAsync("RoomChanged", id, ct);
            return Results.Ok();
        }).RequireAuthorization();

        app.MapDelete("/rooms/{id}", async (
            string id,
            [Microsoft.AspNetCore.Mvc.FromBody] PasswordConfirmDto req,
            ClaimsPrincipal user,
            ServerDatabase db,
            IHubContext<RoomsHub> hub,
            CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            await using var conn = await db.OpenConnectionAsync(ct);
            if (!await IsRoomOwnerAsync(conn, id, uid, ct))
            {
                return Results.Forbid();
            }

            // Re-authenticate owner's account password
            await using (var uCmd = conn.CreateCommand())
            {
                uCmd.CommandText = "SELECT PasswordHash, PasswordSalt FROM Users WHERE Id = $uid LIMIT 1;";
                uCmd.Parameters.AddWithValue("$uid", uid);
                await using var reader = await uCmd.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct)) return Results.Unauthorized();
                if (!RoomSecurityService.VerifyPassword(req.Password, reader.GetString(0), reader.GetString(1)))
                {
                    return Results.Forbid();
                }
            }

            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
            var seq = await ServerDatabase.NextServerSeqAsync(conn, tx, ct);
            await using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = "UPDATE Rooms SET IsDeleted = 1, UpdatedAt = $uAt, ServerSeq = $seq WHERE Id = $id;";
            del.Parameters.AddWithValue("$uAt", DateTime.UtcNow.Ticks);
            del.Parameters.AddWithValue("$seq", seq);
            del.Parameters.AddWithValue("$id", id);
            await del.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);

            await hub.Clients.Group(RoomsHub.GroupName(id)).SendAsync("RoomDeleted", id, ct);
            return Results.NoContent();
        }).RequireAuthorization();

        app.MapPost("/rooms/join", async (
            JoinRoomDto req,
            ClaimsPrincipal user,
            ServerDatabase db,
            StoreBillingValidator billing,
            IFeatureGate gate,
            IHubContext<RoomsHub> hub,
            CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();
            var email = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email") ?? string.Empty;
            var fullName = user.FindFirstValue(ClaimTypes.Name) ?? "Officer";

            var cleanKey = req.RoomKey.Trim().ToUpperInvariant();
            await using var conn = await db.OpenConnectionAsync(ct);

            await using var rCmd = conn.CreateCommand();
            rCmd.CommandText = "SELECT RoomJson, SigningSecret FROM Rooms WHERE RoomKey = $key AND IsDeleted = 0 LIMIT 1;";
            rCmd.Parameters.AddWithValue("$key", cleanKey);
            await using var reader = await rCmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                return Results.Json(new CloudRoomJoinResult(false, null, null, null, "Invalid Room Key or Password."), statusCode: 404);
            }
            var room = JsonSerializer.Deserialize<Room>(reader.GetString(0));
            var signingSecret = reader.GetString(1);
            await reader.CloseAsync();

            if (room is null || !RoomSecurityService.VerifyPassword(req.Password, room.PasswordHash, room.PasswordSalt))
            {
                return Results.Json(new CloudRoomJoinResult(false, null, null, null, "Invalid Room Key or Password."), statusCode: 401);
            }

            var now = DateTime.UtcNow.Ticks;
            var isOwner = string.Equals(uid, room.OwnerUserId, StringComparison.Ordinal);

            RoomMember? existingMember = null;
            await using (var mCmd = conn.CreateCommand())
            {
                mCmd.CommandText = "SELECT MemberJson, IsDeleted FROM RoomMembers WHERE RoomId = $rid AND UserId = $uid LIMIT 1;";
                mCmd.Parameters.AddWithValue("$rid", room.Id);
                mCmd.Parameters.AddWithValue("$uid", uid);
                await using var mReader = await mCmd.ExecuteReaderAsync(ct);
                if (await mReader.ReadAsync(ct) && mReader.GetInt32(1) == 0)
                {
                    existingMember = JsonSerializer.Deserialize<RoomMember>(mReader.GetString(0));
                }
            }

            if (existingMember is { Status: MemberStatus.Banned } && !isOwner)
            {
                return Results.Json(new CloudRoomJoinResult(false, null, null, null, "Access Denied: Your account has been banned from this room."), statusCode: 403);
            }

            var alreadyActive = existingMember is { Status: MemberStatus.Active };
            if (room.IsLocked && !isOwner && !alreadyActive)
            {
                return Results.Json(new CloudRoomJoinResult(false, null, null, null, "This room is currently locked by the Owner."), statusCode: 403);
            }
            if (room.IsKeyExpired(now) && !isOwner && !alreadyActive)
            {
                return Results.Json(new CloudRoomJoinResult(false, null, null, null, "This room invite key has expired."), statusCode: 403);
            }

            if (existingMember is null && !isOwner)
            {
                await using var mcCmd = conn.CreateCommand();
                mcCmd.CommandText = "SELECT COUNT(1) FROM RoomMembers WHERE RoomId = $rid AND IsDeleted = 0 AND Status != 2;";
                mcCmd.Parameters.AddWithValue("$rid", room.Id);
                var memberCount = Convert.ToInt32(await mcCmd.ExecuteScalarAsync(ct));

                var ownerEntitlements = await billing.GetEffectiveEntitlementsForUserAsync(room.OwnerUserId, string.Empty, ct);
                var joinerEntitlements = await billing.GetEffectiveEntitlementsForUserAsync(uid, email, ct);
                var combined = ownerEntitlements.Concat(joinerEntitlements).ToList();
                var memberGate = gate.Check(Feature.InviteMember, combined, room, currentCount: memberCount);
                if (!memberGate.IsAllowed)
                {
                    return Results.Json(new CloudRoomJoinResult(false, null, null, null, memberGate.Message), statusCode: 403);
                }
            }

            var member = existingMember ?? new RoomMember
            {
                RoomId = room.Id,
                UserId = uid,
                UserName = fullName,
                UserEmail = email,
                Role = isOwner ? RoomRole.Owner : room.DefaultJoinRole,
                Status = isOwner || !room.RequireApproval ? MemberStatus.Active : MemberStatus.PendingApproval,
                DeviceInfo = req.DeviceInfo,
                JoinedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
                SyncState = SyncState.Synced
            };

            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
            var seq = await ServerDatabase.NextServerSeqAsync(conn, tx, ct);
            await using var upsertMem = conn.CreateCommand();
            upsertMem.Transaction = tx;
            upsertMem.CommandText = """
                INSERT INTO RoomMembers (RoomId, UserId, Role, Status, IsDeleted, MemberJson, JoinedAt, UpdatedAt, ServerSeq)
                VALUES ($rid, $uid, $role, $status, 0, $json, $joined, $uAt, $seq)
                ON CONFLICT(RoomId, UserId) DO UPDATE SET
                    Role = excluded.Role,
                    Status = excluded.Status,
                    IsDeleted = 0,
                    MemberJson = excluded.MemberJson,
                    UpdatedAt = excluded.UpdatedAt,
                    ServerSeq = excluded.ServerSeq;
                """;
            upsertMem.Parameters.AddWithValue("$rid", room.Id);
            upsertMem.Parameters.AddWithValue("$uid", uid);
            upsertMem.Parameters.AddWithValue("$role", (int)member.Role);
            upsertMem.Parameters.AddWithValue("$status", (int)member.Status);
            upsertMem.Parameters.AddWithValue("$json", JsonSerializer.Serialize(member));
            upsertMem.Parameters.AddWithValue("$joined", member.JoinedAt);
            upsertMem.Parameters.AddWithValue("$uAt", now);
            upsertMem.Parameters.AddWithValue("$seq", seq);
            await upsertMem.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);

            await hub.Clients.Group(RoomsHub.GroupName(room.Id)).SendAsync("RoomChanged", room.Id, ct);
            return Results.Ok(new CloudRoomJoinResult(true, room, member, member.Status == MemberStatus.Active ? signingSecret : null));
        }).RequireAuthorization();

        app.MapPost("/rooms/{id}/rotate", async (
            string id,
            RotateCredentialsDto req,
            ClaimsPrincipal user,
            ServerDatabase db,
            IHubContext<RoomsHub> hub,
            CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            await using var conn = await db.OpenConnectionAsync(ct);
            if (!await IsRoomOwnerAsync(conn, id, uid, ct)) return Results.Forbid();

            await using var rCmd = conn.CreateCommand();
            rCmd.CommandText = "SELECT RoomJson, SigningSecret FROM Rooms WHERE Id = $id AND IsDeleted = 0 LIMIT 1;";
            rCmd.Parameters.AddWithValue("$id", id);
            await using var reader = await rCmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return Results.NotFound();
            var room = JsonSerializer.Deserialize<Room>(reader.GetString(0))!;
            var secret = reader.GetString(1);
            await reader.CloseAsync();

            if (!string.IsNullOrWhiteSpace(req.NewKey)) room.RoomKey = req.NewKey.Trim().ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(req.NewPasswordHash))
            {
                room.PasswordHash = req.NewPasswordHash;
                room.PasswordSalt = req.NewSalt ?? string.Empty;
            }
            if (!string.IsNullOrWhiteSpace(req.NewSigningSecret)) secret = req.NewSigningSecret;
            room.KeyExpiresAt = req.KeyExpiresAt;
            room.UpdatedAt = DateTime.UtcNow.Ticks;

            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
            var seq = await ServerDatabase.NextServerSeqAsync(conn, tx, ct);
            await using var upd = conn.CreateCommand();
            upd.Transaction = tx;
            upd.CommandText = "UPDATE Rooms SET RoomKey = $key, SigningSecret = $sec, RoomJson = $json, UpdatedAt = $uAt, ServerSeq = $seq WHERE Id = $id;";
            upd.Parameters.AddWithValue("$key", room.RoomKey);
            upd.Parameters.AddWithValue("$sec", secret);
            upd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(room));
            upd.Parameters.AddWithValue("$uAt", room.UpdatedAt);
            upd.Parameters.AddWithValue("$seq", seq);
            upd.Parameters.AddWithValue("$id", id);
            await upd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);

            await hub.Clients.Group(RoomsHub.GroupName(id)).SendAsync("RoomChanged", id, ct);
            return Results.Ok();
        }).RequireAuthorization();

        app.MapGet("/rooms/{id}/members", async (string id, ClaimsPrincipal user, ServerDatabase db, CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            await using var conn = await db.OpenConnectionAsync(ct);
            if (await GetMemberAsync(conn, id, uid, ct) is null) return Results.Forbid();

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT MemberJson FROM RoomMembers WHERE RoomId = $rid AND IsDeleted = 0 ORDER BY JoinedAt ASC;";
            cmd.Parameters.AddWithValue("$rid", id);
            var members = new List<RoomMember>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (JsonSerializer.Deserialize<RoomMember>(reader.GetString(0)) is { } m) members.Add(m);
            }
            return Results.Ok(members);
        }).RequireAuthorization();

        app.MapPatch("/rooms/{id}/members/{memberUid}", async (
            string id,
            string memberUid,
            UpdateMemberDto req,
            ClaimsPrincipal user,
            ServerDatabase db,
            IHubContext<RoomsHub> hub,
            CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            await using var conn = await db.OpenConnectionAsync(ct);
            if (!await IsRoomOwnerAsync(conn, id, uid, ct)) return Results.Forbid();

            var target = await GetMemberAsync(conn, id, memberUid, ct);
            if (target is null) return Results.NotFound();

            target.Role = req.Role;
            target.Status = req.Status;
            target.UpdatedAt = DateTime.UtcNow.Ticks;

            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
            var seq = await ServerDatabase.NextServerSeqAsync(conn, tx, ct);
            await using var upd = conn.CreateCommand();
            upd.Transaction = tx;
            upd.CommandText = """
                UPDATE RoomMembers SET Role = $role, Status = $status, MemberJson = $json, UpdatedAt = $uAt, ServerSeq = $seq
                WHERE RoomId = $rid AND UserId = $uid;
                """;
            upd.Parameters.AddWithValue("$role", (int)target.Role);
            upd.Parameters.AddWithValue("$status", (int)target.Status);
            upd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(target));
            upd.Parameters.AddWithValue("$uAt", target.UpdatedAt);
            upd.Parameters.AddWithValue("$seq", seq);
            upd.Parameters.AddWithValue("$rid", id);
            upd.Parameters.AddWithValue("$uid", memberUid);
            await upd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);

            var evt = req.Status == MemberStatus.Banned ? "MemberRevoked" : "RoomChanged";
            await hub.Clients.Group(RoomsHub.GroupName(id)).SendAsync(evt, id, ct);
            return Results.Ok();
        }).RequireAuthorization();

        app.MapDelete("/rooms/{id}/members/{memberUid}", async (
            string id,
            string memberUid,
            ClaimsPrincipal user,
            ServerDatabase db,
            IHubContext<RoomsHub> hub,
            CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            await using var conn = await db.OpenConnectionAsync(ct);
            if (!await IsRoomOwnerAsync(conn, id, uid, ct)) return Results.Forbid();

            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
            var seq = await ServerDatabase.NextServerSeqAsync(conn, tx, ct);
            await using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = "UPDATE RoomMembers SET IsDeleted = 1, UpdatedAt = $uAt, ServerSeq = $seq WHERE RoomId = $rid AND UserId = $uid;";
            del.Parameters.AddWithValue("$uAt", DateTime.UtcNow.Ticks);
            del.Parameters.AddWithValue("$seq", seq);
            del.Parameters.AddWithValue("$rid", id);
            del.Parameters.AddWithValue("$uid", memberUid);
            await del.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);

            await hub.Clients.Group(RoomsHub.GroupName(id)).SendAsync("MemberRevoked", id, ct);
            return Results.NoContent();
        }).RequireAuthorization();
    }

    private static void MapSyncEndpoints(WebApplication app)
    {
        app.MapPost("/rooms/{id}/sync/push", async (
            string id,
            SyncPushDto req,
            ClaimsPrincipal user,
            ServerDatabase db,
            IHubContext<RoomsHub> hub,
            PaymentTracker.Server.Services.LedgerVectorIndexer indexer,
            CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            await using var conn = await db.OpenConnectionAsync(ct);
            var member = await GetMemberAsync(conn, id, uid, ct);
            if (member is null || member.Status != MemberStatus.Active || member.Role == RoomRole.Auditor)
            {
                return Results.Forbid();
            }

            string roomOrgId = string.Empty;
            await using (var archCmd = conn.CreateCommand())
            {
                archCmd.CommandText = "SELECT IsArchived, IsDeleted, RoomJson FROM Rooms WHERE Id = $id LIMIT 1;";
                archCmd.Parameters.AddWithValue("$id", id);
                await using var r = await archCmd.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct) || r.GetInt32(1) == 1) return Results.NotFound();
                if (r.GetInt32(0) == 1) return Results.Forbid();
                try
                {
                    roomOrgId = JsonSerializer.Deserialize<Room>(r.GetString(2))?.OrgId ?? string.Empty;
                }
                catch { }
            }

            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
            var accepted = 0;
            var conflicts = 0;
            var rejectedIds = new List<string>();
            long latestSeq = 0;

            foreach (var item in req.Items)
            {
                var seq = await ServerDatabase.NextServerSeqAsync(conn, tx, ct);
                latestSeq = seq;

                // AuditLogs are strictly append-only
                if (string.Equals(item.EntityType, "AuditLog", StringComparison.Ordinal))
                {
                    await using var insAudit = conn.CreateCommand();
                    insAudit.Transaction = tx;
                    insAudit.CommandText = """
                        INSERT OR IGNORE INTO RoomRecords (RoomId, EntityType, EntityId, IsVoided, IsDeleted, IdentityLockKey, PayloadJson, UpdatedAt, ServerSeq)
                        VALUES ($rid, 'AuditLog', $eid, 0, 0, NULL, $json, $uAt, $seq);
                        """;
                    insAudit.Parameters.AddWithValue("$rid", id);
                    insAudit.Parameters.AddWithValue("$eid", item.EntityId);
                    insAudit.Parameters.AddWithValue("$json", item.PayloadJson);
                    insAudit.Parameters.AddWithValue("$uAt", DateTime.UtcNow.Ticks);
                    insAudit.Parameters.AddWithValue("$seq", seq);
                    await insAudit.ExecuteNonQueryAsync(ct);
                    accepted++;
                    continue;
                }

                var isVoided = false;
                var isDeleted = item.Operation == SyncOperation.Delete;
                string? identityLockKey = null;
                long incomingUpdatedAt = DateTime.UtcNow.Ticks;

                if (string.Equals(item.EntityType, "Payment", StringComparison.Ordinal))
                {
                    var payment = JsonSerializer.Deserialize<Payment>(item.PayloadJson);
                    if (payment is null)
                    {
                        rejectedIds.Add(item.Id);
                        conflicts++;
                        continue;
                    }
                    isVoided = payment.IsVoided;
                    isDeleted = isDeleted || payment.IsDeleted;
                    incomingUpdatedAt = payment.UpdatedAt;

                    if (!isVoided && !isDeleted && string.IsNullOrWhiteSpace(payment.DuplicateOverrideReason))
                    {
                        identityLockKey = $"{payment.SectionId}|{DuplicatePaymentGuard.NormalizeText(payment.StudentIdentityKey)}";

                        // Check for active non-voided duplicate payment from another ID
                        await using var dupCmd = conn.CreateCommand();
                        dupCmd.Transaction = tx;
                        dupCmd.CommandText = """
                            SELECT EntityId, PayloadJson FROM RoomRecords
                            WHERE RoomId = $rid AND EntityType = 'Payment' AND IdentityLockKey = $lock
                              AND EntityId != $eid AND IsVoided = 0 AND IsDeleted = 0
                            LIMIT 1;
                            """;
                        dupCmd.Parameters.AddWithValue("$rid", id);
                        dupCmd.Parameters.AddWithValue("$lock", identityLockKey);
                        dupCmd.Parameters.AddWithValue("$eid", item.EntityId);
                        await using var dReader = await dupCmd.ExecuteReaderAsync(ct);
                        if (await dReader.ReadAsync(ct))
                        {
                            var existingPayment = JsonSerializer.Deserialize<Payment>(dReader.GetString(1));
                            if (existingPayment is not null && !existingPayment.IsPartial)
                            {
                                rejectedIds.Add(item.Id);
                                conflicts++;
                                continue;
                            }
                        }
                    }
                }
                else if (string.Equals(item.EntityType, "Expense", StringComparison.Ordinal))
                {
                    var expense = JsonSerializer.Deserialize<Expense>(item.PayloadJson);
                    if (expense is not null)
                    {
                        isVoided = expense.IsVoided;
                        isDeleted = isDeleted || expense.IsDeleted;
                        incomingUpdatedAt = expense.UpdatedAt;
                    }
                }

                // Check Void-Always-Wins and UpdatedAt LWW against existing record
                await using (var existingCmd = conn.CreateCommand())
                {
                    existingCmd.Transaction = tx;
                    existingCmd.CommandText = """
                        SELECT IsVoided, UpdatedAt FROM RoomRecords
                        WHERE RoomId = $rid AND EntityType = $type AND EntityId = $eid
                        LIMIT 1;
                        """;
                    existingCmd.Parameters.AddWithValue("$rid", id);
                    existingCmd.Parameters.AddWithValue("$type", item.EntityType);
                    existingCmd.Parameters.AddWithValue("$eid", item.EntityId);
                    await using var eReader = await existingCmd.ExecuteReaderAsync(ct);
                    if (await eReader.ReadAsync(ct))
                    {
                        var existingVoided = eReader.GetInt32(0) == 1;
                        var existingUpdated = eReader.GetInt64(1);
                        if (existingVoided && !isVoided)
                        {
                            // Void ALWAYS wins
                            conflicts++;
                            accepted++; // Acknowledge so client clears outbox and pulls voided state
                            continue;
                        }
                        if (!isVoided && incomingUpdatedAt < existingUpdated)
                        {
                            conflicts++;
                            accepted++;
                            continue;
                        }
                    }
                }

                await using var upsertRec = conn.CreateCommand();
                upsertRec.Transaction = tx;
                upsertRec.CommandText = """
                    INSERT INTO RoomRecords (RoomId, EntityType, EntityId, IsVoided, IsDeleted, IdentityLockKey, PayloadJson, UpdatedAt, ServerSeq)
                    VALUES ($rid, $type, $eid, $voided, $deleted, $lock, $json, $uAt, $seq)
                    ON CONFLICT(RoomId, EntityType, EntityId) DO UPDATE SET
                        IsVoided = excluded.IsVoided,
                        IsDeleted = excluded.IsDeleted,
                        IdentityLockKey = excluded.IdentityLockKey,
                        PayloadJson = excluded.PayloadJson,
                        UpdatedAt = excluded.UpdatedAt,
                        ServerSeq = excluded.ServerSeq;
                    """;
                upsertRec.Parameters.AddWithValue("$rid", id);
                upsertRec.Parameters.AddWithValue("$type", item.EntityType);
                upsertRec.Parameters.AddWithValue("$eid", item.EntityId);
                upsertRec.Parameters.AddWithValue("$voided", isVoided ? 1 : 0);
                upsertRec.Parameters.AddWithValue("$deleted", isDeleted ? 1 : 0);
                upsertRec.Parameters.AddWithValue("$lock", (object?)identityLockKey ?? DBNull.Value);
                upsertRec.Parameters.AddWithValue("$json", item.PayloadJson);
                upsertRec.Parameters.AddWithValue("$uAt", incomingUpdatedAt);
                upsertRec.Parameters.AddWithValue("$seq", seq);
                await upsertRec.ExecuteNonQueryAsync(ct);
                accepted++;
            }

            await tx.CommitAsync(ct);
            if (accepted > 0)
            {
                foreach (var item in req.Items)
                {
                    if (rejectedIds.Contains(item.Id)) continue;
                    try
                    {
                        await indexer.IndexSyncedItemAsync(roomOrgId, id, item, ct);
                    }
                    catch
                    {
                        // Indexing must never fail sync commit
                    }
                }
                await hub.Clients.Group(RoomsHub.GroupName(id)).SendAsync("RoomChanged", id, ct);
            }
            return Results.Ok(new SyncPushResult(accepted, conflicts, latestSeq.ToString(), rejectedIds));
        }).RequireAuthorization();

        app.MapGet("/rooms/{id}/sync/pull", async (
            string id,
            string? since,
            ClaimsPrincipal user,
            ServerDatabase db,
            CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            var sinceSeq = long.TryParse(since, out var s) ? s : 0L;
            await using var conn = await db.OpenConnectionAsync(ct);

            var revoked = new List<string>();
            var rooms = new List<Room>();

            await using (var rCmd = conn.CreateCommand())
            {
                rCmd.CommandText = "SELECT IsDeleted, RoomJson, ServerSeq FROM Rooms WHERE Id = $id LIMIT 1;";
                rCmd.Parameters.AddWithValue("$id", id);
                await using var r = await rCmd.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct) || r.GetInt32(0) == 1)
                {
                    revoked.Add(id);
                }
                else
                {
                    if (r.GetInt64(2) > sinceSeq && JsonSerializer.Deserialize<Room>(r.GetString(1)) is { } room)
                    {
                        rooms.Add(room);
                    }
                }
            }

            var currentMem = await GetMemberAsync(conn, id, uid, ct);
            if (currentMem is null || currentMem.Status == MemberStatus.Banned)
            {
                if (!revoked.Contains(id)) revoked.Add(id);
            }

            if (revoked.Count > 0)
            {
                return Results.Ok(new SyncPullResult(
                    sinceSeq.ToString(), [], [], [], [], [], [], [], [], revoked));
            }

            long maxSeq = sinceSeq;
            var members = new List<RoomMember>();
            await using (var mCmd = conn.CreateCommand())
            {
                mCmd.CommandText = "SELECT MemberJson, ServerSeq FROM RoomMembers WHERE RoomId = $rid AND ServerSeq > $seq;";
                mCmd.Parameters.AddWithValue("$rid", id);
                mCmd.Parameters.AddWithValue("$seq", sinceSeq);
                await using var r = await mCmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                {
                    maxSeq = Math.Max(maxSeq, r.GetInt64(1));
                    if (JsonSerializer.Deserialize<RoomMember>(r.GetString(0)) is { } m) members.Add(m);
                }
            }

            var sections = new List<Section>();
            var payments = new List<Payment>();
            var expenses = new List<Expense>();
            var roster = new List<RosterStudent>();
            var turnovers = new List<CashTurnover>();
            var audits = new List<AuditLog>();

            await using (var recCmd = conn.CreateCommand())
            {
                recCmd.CommandText = "SELECT EntityType, PayloadJson, ServerSeq FROM RoomRecords WHERE RoomId = $rid AND ServerSeq > $seq ORDER BY ServerSeq ASC;";
                recCmd.Parameters.AddWithValue("$rid", id);
                recCmd.Parameters.AddWithValue("$seq", sinceSeq);
                await using var r = await recCmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                {
                    var type = r.GetString(0);
                    var json = r.GetString(1);
                    maxSeq = Math.Max(maxSeq, r.GetInt64(2));
                    switch (type)
                    {
                        case "Section":
                            if (JsonSerializer.Deserialize<Section>(json) is { } sec) sections.Add(sec);
                            break;
                        case "Payment":
                            if (JsonSerializer.Deserialize<Payment>(json) is { } p) payments.Add(p);
                            break;
                        case "Expense":
                            if (JsonSerializer.Deserialize<Expense>(json) is { } e) expenses.Add(e);
                            break;
                        case "RosterStudent":
                            if (JsonSerializer.Deserialize<RosterStudent>(json) is { } rs) roster.Add(rs);
                            break;
                        case "CashTurnover":
                            if (JsonSerializer.Deserialize<CashTurnover>(json) is { } t) turnovers.Add(t);
                            break;
                        case "AuditLog":
                            if (JsonSerializer.Deserialize<AuditLog>(json) is { } a) audits.Add(a);
                            break;
                    }
                }
            }

            return Results.Ok(new SyncPullResult(
                maxSeq.ToString(),
                rooms,
                members,
                sections,
                payments,
                expenses,
                roster,
                turnovers,
                audits,
                revoked));
        }).RequireAuthorization();
    }

    private static void MapMediaAndBillingEndpoints(WebApplication app)
    {
        app.MapPost("/media/upload-url", async (
            MediaUploadRequestDto req,
            HttpRequest httpReq,
            ClaimsPrincipal user,
            ServerDatabase db,
            SignedMediaService media,
            CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            await using var conn = await db.OpenConnectionAsync(ct);
            var member = await GetMemberAsync(conn, req.RoomId, uid, ct);
            if (member is null || member.Status != MemberStatus.Active) return Results.Forbid();

            var baseUrl = $"{httpReq.Scheme}://{httpReq.Host}";
            var signed = media.CreateSignedUploadUrl(baseUrl, req.RoomId, req.FileName);
            return Results.Ok(signed);
        }).RequireAuthorization();

        app.MapPut("/media/upload/{roomId}/{fileName}", async (
            string roomId,
            string fileName,
            long expires,
            string sig,
            HttpRequest httpReq,
            SignedMediaService media,
            CancellationToken ct) =>
        {
            if (!media.ValidateSignedUrl(roomId, fileName, expires, sig))
            {
                return Results.Json(new { code = "INVALID_UPLOAD_SIGNATURE", message = "Upload URL expired or invalid." }, statusCode: 403);
            }
            if (httpReq.ContentLength > SignedMediaService.MaxUploadBytes)
            {
                return Results.StatusCode(413);
            }

            await media.SaveUploadedFileAsync(roomId, fileName, httpReq.Body, ct);
            return Results.Ok(new { uploaded = true });
        });

        app.MapGet("/media/files/{roomId}/{fileName}", (
            string roomId,
            string fileName,
            string? sig,
            ClaimsPrincipal user,
            SignedMediaService media) =>
        {
            var isAuthed = user.Identity?.IsAuthenticated == true;
            if (!isAuthed && !media.ValidateReadSignature(roomId, fileName, sig))
            {
                return Results.Unauthorized();
            }

            var path = media.TryResolveFilePath(roomId, fileName);
            if (path is null) return Results.NotFound();
            var contentType = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".png" => "image/png",
                ".webp" => "image/webp",
                _ => "image/jpeg"
            };
            return Results.File(path, contentType);
        });

        app.MapPost("/billing/verify", async (
            BillingVerifyRequest req,
            ClaimsPrincipal user,
            StoreBillingValidator billing,
            CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            var res = await billing.VerifyAndGrantAsync(uid, req, ct);
            return res.Success ? Results.Ok(res) : Results.BadRequest(res);
        }).RequireAuthorization();

        app.MapGet("/me/entitlements", async (
            ClaimsPrincipal user,
            ServerDatabase db,
            StoreBillingValidator billing,
            CancellationToken ct) =>
        {
            var uid = JwtTokenService.GetUserId(user);
            if (string.IsNullOrWhiteSpace(uid)) return Results.Unauthorized();

            var email = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(email))
            {
                await using var conn = await db.OpenConnectionAsync(ct);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT Email FROM Users WHERE Id = $id LIMIT 1;";
                cmd.Parameters.AddWithValue("$id", uid);
                email = (await cmd.ExecuteScalarAsync(ct) as string) ?? string.Empty;
            }

            var list = await billing.GetEffectiveEntitlementsForUserAsync(uid, email, ct);
            return Results.Ok(list);
        }).RequireAuthorization();
    }

    private static async Task SaveRefreshTokenAsync(
        SqliteConnection conn,
        string userId,
        string refreshToken,
        long expiresAt,
        long createdAt,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO RefreshTokens (TokenHash, UserId, ExpiresAt, RevokedAt, CreatedAt)
            VALUES ($hash, $uid, $exp, NULL, $now);
            """;
        cmd.Parameters.AddWithValue("$hash", JwtTokenService.HashRefreshToken(refreshToken));
        cmd.Parameters.AddWithValue("$uid", userId);
        cmd.Parameters.AddWithValue("$exp", expiresAt);
        cmd.Parameters.AddWithValue("$now", createdAt);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<bool> IsRoomOwnerAsync(SqliteConnection conn, string roomId, string userId, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT OwnerUserId FROM Rooms WHERE Id = $id AND IsDeleted = 0 LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", roomId);
        var ownerId = await cmd.ExecuteScalarAsync(ct) as string;
        if (string.Equals(ownerId, userId, StringComparison.Ordinal)) return true;

        var mem = await GetMemberAsync(conn, roomId, userId, ct);
        return mem is { Status: MemberStatus.Active, Role: RoomRole.Owner };
    }

    private static async Task<RoomMember?> GetMemberAsync(SqliteConnection conn, string roomId, string userId, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT MemberJson, IsDeleted FROM RoomMembers WHERE RoomId = $rid AND UserId = $uid LIMIT 1;";
        cmd.Parameters.AddWithValue("$rid", roomId);
        cmd.Parameters.AddWithValue("$uid", userId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct) || reader.GetInt32(1) == 1) return null;
        return JsonSerializer.Deserialize<RoomMember>(reader.GetString(0));
    }
}
