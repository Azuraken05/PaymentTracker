using System.Text.Json;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using SQLite;

namespace PaymentTracker.Data.Cloud;

[Table("CloudUsers")]
public sealed class CloudUserRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    [Indexed(Unique = true)] public string Email { get; set; } = string.Empty;
    public string PasswordSalt { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public bool EmailVerified { get; set; }
    public string VerificationCode { get; set; } = "123456";
    public long CreatedAt { get; set; }
}

[Table("CloudRooms")]
public sealed class CloudRoomRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    [Indexed(Unique = true)] public string RoomKey { get; set; } = string.Empty;
    public string OwnerUserId { get; set; } = string.Empty;
    public string SigningSecret { get; set; } = string.Empty;
    public string RoomJson { get; set; } = string.Empty;
    public long UpdatedAt { get; set; }
    public bool IsDeleted { get; set; }
}

[Table("CloudMembers")]
public sealed class CloudMemberRow
{
    [PrimaryKey] public string Key { get; set; } = string.Empty; // roomId:userId
    [Indexed] public string RoomId { get; set; } = string.Empty;
    [Indexed] public string UserId { get; set; } = string.Empty;
    public string MemberJson { get; set; } = string.Empty;
    public long UpdatedAt { get; set; }
}

[Table("CloudRecords")]
public sealed class CloudRecordRow
{
    [PrimaryKey] public string Key { get; set; } = string.Empty; // roomId:entityType:entityId
    [Indexed] public string RoomId { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public long UpdatedAt { get; set; }
}

[Table("CloudEntitlements")]
public sealed class CloudEntitlementRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    [Indexed] public string UserId { get; set; } = string.Empty;
    public string EntitlementJson { get; set; } = string.Empty;
}

public sealed class SimulatedRealtimeBus : IRoomRealtimeClient
{
    public event EventHandler<string>? RoomChanged;
    public event EventHandler<string>? MemberRevoked;
    public event EventHandler<string>? RoomDeleted;

    public Task ConnectAsync(string? accessToken, IEnumerable<string> roomIds, CancellationToken ct = default) => Task.CompletedTask;
    public Task DisconnectAsync() => Task.CompletedTask;

    public void PublishRoomChanged(string roomId) => RoomChanged?.Invoke(this, roomId);
    public void PublishMemberRevoked(string roomId) => MemberRevoked?.Invoke(this, roomId);
    public void PublishRoomDeleted(string roomId) => RoomDeleted?.Invoke(this, roomId);
}

/// <summary>
/// Persisted in-process Cloud simulator backed by simulated_cloud.db so Cloud mode,
/// auth, room keys, approvals, sync outbox, and test billing work offline until Phase 2 backend is live.
/// </summary>
public sealed class SimulatedCloudApi : ICloudApi
{
    private readonly string _cloudDbPath;
    private readonly ISessionService _session;
    private readonly SimulatedRealtimeBus _realtime;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private SQLiteAsyncConnection? _db;

    public bool IsSimulated => true;

    public SimulatedCloudApi(string cloudDbPath, ISessionService session, SimulatedRealtimeBus realtime)
    {
        _cloudDbPath = cloudDbPath;
        _session = session;
        _realtime = realtime;
    }

    private async Task<SQLiteAsyncConnection> GetDbAsync()
    {
        if (_db is not null) return _db;
        await _initLock.WaitAsync();
        try
        {
            if (_db is null)
            {
                var dir = Path.GetDirectoryName(_cloudDbPath);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                var conn = new SQLiteAsyncConnection(_cloudDbPath);
                await conn.CreateTableAsync<CloudUserRow>();
                await conn.CreateTableAsync<CloudRoomRow>();
                await conn.CreateTableAsync<CloudMemberRow>();
                await conn.CreateTableAsync<CloudRecordRow>();
                await conn.CreateTableAsync<CloudEntitlementRow>();
                _db = conn;
            }
            return _db;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public async Task<AuthResult> RegisterAsync(string fullName, string email, string password, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var cleanEmail = email.Trim().ToLowerInvariant();
        var existing = await db.Table<CloudUserRow>().Where(u => u.Email == cleanEmail).FirstOrDefaultAsync();
        if (existing is not null)
        {
            return new AuthResult(false, null, null, null, false, null, null, "An account with this email already exists.");
        }

        var salt = RoomSecurityService.GenerateSaltBase64();
        var user = new CloudUserRow
        {
            Id = "USR-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant(),
            FullName = fullName.Trim(),
            Email = cleanEmail,
            PasswordSalt = salt,
            PasswordHash = RoomSecurityService.HashPasswordPbkdf2(password, salt),
            EmailVerified = false,
            VerificationCode = "123456",
            CreatedAt = DateTime.UtcNow.Ticks
        };
        await db.InsertAsync(user);

        return new AuthResult(
            true,
            user.Id,
            user.FullName,
            user.Email,
            user.EmailVerified,
            $"sim-access-{user.Id}",
            $"sim-refresh-{user.Id}");
    }

    public async Task<AuthResult> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var cleanEmail = email.Trim().ToLowerInvariant();
        var user = await db.Table<CloudUserRow>().Where(u => u.Email == cleanEmail).FirstOrDefaultAsync();
        if (user is null || !RoomSecurityService.VerifyPassword(password, user.PasswordHash, user.PasswordSalt))
        {
            return new AuthResult(false, null, null, null, false, null, null, "Invalid email or password.");
        }

        return new AuthResult(
            true,
            user.Id,
            user.FullName,
            user.Email,
            user.EmailVerified,
            $"sim-access-{user.Id}",
            $"sim-refresh-{user.Id}");
    }

    public async Task<AuthResult> RefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var uid = refreshToken.Replace("sim-refresh-", string.Empty, StringComparison.Ordinal);
        var user = await db.Table<CloudUserRow>().Where(u => u.Id == uid).FirstOrDefaultAsync();
        if (user is null)
        {
            return new AuthResult(false, null, null, null, false, null, null, "Session expired.");
        }
        return new AuthResult(true, user.Id, user.FullName, user.Email, user.EmailVerified, $"sim-access-{user.Id}", refreshToken);
    }

    public async Task<bool> VerifyEmailAsync(string email, string code, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var cleanEmail = email.Trim().ToLowerInvariant();
        var user = await db.Table<CloudUserRow>().Where(u => u.Email == cleanEmail).FirstOrDefaultAsync();
        if (user is null) return false;
        if (code.Trim() != "123456" && code.Trim() != user.VerificationCode) return false;
        user.EmailVerified = true;
        await db.UpdateAsync(user);
        return true;
    }

    public Task<bool> ResendVerificationEmailAsync(CancellationToken ct = default) => Task.FromResult(true);

    public Task<bool> ForgotPasswordAsync(string email, CancellationToken ct = default) => Task.FromResult(true);

    public async Task<bool> UpdateProfileAsync(string fullName, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var user = await db.Table<CloudUserRow>().Where(u => u.Id == _session.Current.UserId).FirstOrDefaultAsync();
        if (user is null) return false;
        user.FullName = fullName.Trim();
        await db.UpdateAsync(user);
        return true;
    }

    public async Task<bool> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var user = await db.Table<CloudUserRow>().Where(u => u.Id == _session.Current.UserId).FirstOrDefaultAsync();
        if (user is null || !RoomSecurityService.VerifyPassword(currentPassword, user.PasswordHash, user.PasswordSalt))
        {
            return false;
        }
        var salt = RoomSecurityService.GenerateSaltBase64();
        user.PasswordSalt = salt;
        user.PasswordHash = RoomSecurityService.HashPasswordPbkdf2(newPassword, salt);
        await db.UpdateAsync(user);
        return true;
    }

    public async Task<bool> DeleteAccountAsync(string password, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var user = await db.Table<CloudUserRow>().Where(u => u.Id == _session.Current.UserId).FirstOrDefaultAsync();
        if (user is null || !RoomSecurityService.VerifyPassword(password, user.PasswordHash, user.PasswordSalt))
        {
            return false;
        }
        await db.DeleteAsync(user);
        return true;
    }

    public async Task<IReadOnlyList<(Room Room, RoomMember Membership, string SigningSecret)>> GetRoomsAsync(CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var uid = _session.Current.UserId;
        var memberships = await db.Table<CloudMemberRow>().Where(m => m.UserId == uid).ToListAsync();
        var results = new List<(Room, RoomMember, string)>();
        foreach (var mRow in memberships)
        {
            var rRow = await db.Table<CloudRoomRow>().Where(r => r.Id == mRow.RoomId && !r.IsDeleted).FirstOrDefaultAsync();
            if (rRow is null) continue;
            var room = JsonSerializer.Deserialize<Room>(rRow.RoomJson);
            var member = JsonSerializer.Deserialize<RoomMember>(mRow.MemberJson);
            if (room is not null && member is not null && !member.IsDeleted && member.Status != MemberStatus.Banned)
            {
                results.Add((room, member, rRow.SigningSecret));
            }
        }
        return results;
    }

    public async Task<CloudRoomJoinResult> CreateRoomAsync(Room room, string signingSecret, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var now = DateTime.UtcNow.Ticks;
        var rRow = new CloudRoomRow
        {
            Id = room.Id,
            RoomKey = room.RoomKey.ToUpperInvariant(),
            OwnerUserId = room.OwnerUserId,
            SigningSecret = signingSecret,
            RoomJson = JsonSerializer.Serialize(room),
            UpdatedAt = now
        };
        await db.InsertOrReplaceAsync(rRow);

        var ownerMember = new RoomMember
        {
            RoomId = room.Id,
            UserId = room.OwnerUserId,
            UserName = room.OwnerName,
            UserEmail = _session.Current.Email,
            Role = RoomRole.Owner,
            Status = MemberStatus.Active,
            DeviceInfo = "Simulator",
            JoinedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = SyncState.Synced
        };

        await db.InsertOrReplaceAsync(new CloudMemberRow
        {
            Key = $"{room.Id}:{ownerMember.UserId}",
            RoomId = room.Id,
            UserId = ownerMember.UserId,
            MemberJson = JsonSerializer.Serialize(ownerMember),
            UpdatedAt = now
        });

        return new CloudRoomJoinResult(true, room, ownerMember, signingSecret);
    }

    public async Task<bool> UpdateRoomAsync(Room room, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var existing = await db.Table<CloudRoomRow>().Where(r => r.Id == room.Id).FirstOrDefaultAsync();
        if (existing is null) return false;
        existing.RoomKey = room.RoomKey.ToUpperInvariant();
        existing.RoomJson = JsonSerializer.Serialize(room);
        existing.UpdatedAt = DateTime.UtcNow.Ticks;
        await db.UpdateAsync(existing);
        _realtime.PublishRoomChanged(room.Id);
        return true;
    }

    public async Task<bool> DeleteRoomAsync(string roomId, string password, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var user = await db.Table<CloudUserRow>().Where(u => u.Id == _session.Current.UserId).FirstOrDefaultAsync();
        if (user is null || !RoomSecurityService.VerifyPassword(password, user.PasswordHash, user.PasswordSalt))
        {
            return false;
        }
        var existing = await db.Table<CloudRoomRow>().Where(r => r.Id == roomId).FirstOrDefaultAsync();
        if (existing is null) return false;
        existing.IsDeleted = true;
        existing.UpdatedAt = DateTime.UtcNow.Ticks;
        await db.UpdateAsync(existing);
        _realtime.PublishRoomDeleted(roomId);
        return true;
    }

    public async Task<CloudRoomJoinResult> JoinRoomAsync(string roomKey, string password, string deviceInfo, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var cleanKey = roomKey.Trim().ToUpperInvariant();
        var rRow = await db.Table<CloudRoomRow>().Where(r => r.RoomKey == cleanKey && !r.IsDeleted).FirstOrDefaultAsync();
        if (rRow is null)
        {
            return new CloudRoomJoinResult(false, null, null, null, "Invalid Room Key or Password.");
        }

        var room = JsonSerializer.Deserialize<Room>(rRow.RoomJson);
        if (room is null || !RoomSecurityService.VerifyPassword(password, room.PasswordHash, room.PasswordSalt))
        {
            return new CloudRoomJoinResult(false, null, null, null, "Invalid Room Key or Password.");
        }

        var uid = _session.Current.UserId;
        var isOwner = string.Equals(uid, room.OwnerUserId, StringComparison.Ordinal);
        var mKey = $"{room.Id}:{uid}";
        var existingMemRow = await db.Table<CloudMemberRow>().Where(m => m.Key == mKey).FirstOrDefaultAsync();
        var existingMem = existingMemRow is not null ? JsonSerializer.Deserialize<RoomMember>(existingMemRow.MemberJson) : null;

        if (existingMem is { Status: MemberStatus.Banned } && !isOwner)
        {
            return new CloudRoomJoinResult(false, null, null, null, "Your account has been banned from this room.");
        }

        var alreadyActive = existingMem is { Status: MemberStatus.Active };
        if (room.IsLocked && !isOwner && !alreadyActive)
        {
            return new CloudRoomJoinResult(false, null, null, null, "This room is currently locked by the Owner.");
        }
        if (room.IsKeyExpired(DateTime.UtcNow.Ticks) && !isOwner && !alreadyActive)
        {
            return new CloudRoomJoinResult(false, null, null, null, "This room key has expired.");
        }

        var now = DateTime.UtcNow.Ticks;
        var member = existingMem ?? new RoomMember
        {
            RoomId = room.Id,
            UserId = uid,
            UserName = _session.Current.DisplayName,
            UserEmail = _session.Current.Email,
            Role = isOwner ? RoomRole.Owner : room.DefaultJoinRole,
            Status = isOwner || !room.RequireApproval ? MemberStatus.Active : MemberStatus.PendingApproval,
            DeviceInfo = deviceInfo,
            JoinedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = SyncState.Synced
        };

        await db.InsertOrReplaceAsync(new CloudMemberRow
        {
            Key = mKey,
            RoomId = room.Id,
            UserId = uid,
            MemberJson = JsonSerializer.Serialize(member),
            UpdatedAt = now
        });

        var secretToShare = member.Status == MemberStatus.Active ? rRow.SigningSecret : null;
        _realtime.PublishRoomChanged(room.Id);
        return new CloudRoomJoinResult(true, room, member, secretToShare);
    }

    public async Task<bool> RotateRoomCredentialsAsync(
        string roomId,
        string? newKey,
        string? newPasswordHash,
        string? newSalt,
        string? newSigningSecret,
        long? keyExpiresAt,
        CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var rRow = await db.Table<CloudRoomRow>().Where(r => r.Id == roomId).FirstOrDefaultAsync();
        if (rRow is null) return false;
        var room = JsonSerializer.Deserialize<Room>(rRow.RoomJson);
        if (room is null) return false;

        if (!string.IsNullOrWhiteSpace(newKey))
        {
            room.RoomKey = newKey.ToUpperInvariant();
            rRow.RoomKey = room.RoomKey;
        }
        if (!string.IsNullOrWhiteSpace(newPasswordHash))
        {
            room.PasswordHash = newPasswordHash;
            room.PasswordSalt = newSalt ?? string.Empty;
        }
        if (!string.IsNullOrWhiteSpace(newSigningSecret))
        {
            rRow.SigningSecret = newSigningSecret;
        }
        room.KeyExpiresAt = keyExpiresAt;
        room.UpdatedAt = DateTime.UtcNow.Ticks;
        rRow.RoomJson = JsonSerializer.Serialize(room);
        rRow.UpdatedAt = room.UpdatedAt;

        await db.UpdateAsync(rRow);
        _realtime.PublishRoomChanged(roomId);
        return true;
    }

    public async Task<IReadOnlyList<RoomMember>> GetMembersAsync(string roomId, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<CloudMemberRow>().Where(m => m.RoomId == roomId).ToListAsync();
        return rows
            .Select(r => JsonSerializer.Deserialize<RoomMember>(r.MemberJson))
            .Where(m => m is not null && !m.IsDeleted)
            .Cast<RoomMember>()
            .ToList();
    }

    public async Task<bool> UpdateMemberAsync(string roomId, string userId, RoomRole role, MemberStatus status, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var key = $"{roomId}:{userId}";
        var row = await db.Table<CloudMemberRow>().Where(m => m.Key == key).FirstOrDefaultAsync();
        if (row is null) return false;
        var member = JsonSerializer.Deserialize<RoomMember>(row.MemberJson);
        if (member is null) return false;

        member.Role = role;
        member.Status = status;
        member.UpdatedAt = DateTime.UtcNow.Ticks;
        row.MemberJson = JsonSerializer.Serialize(member);
        row.UpdatedAt = member.UpdatedAt;
        await db.UpdateAsync(row);

        if (status == MemberStatus.Banned)
        {
            _realtime.PublishMemberRevoked(roomId);
        }
        else
        {
            _realtime.PublishRoomChanged(roomId);
        }
        return true;
    }

    public async Task<bool> RemoveMemberAsync(string roomId, string userId, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var key = $"{roomId}:{userId}";
        await db.ExecuteAsync("DELETE FROM \"CloudMembers\" WHERE \"Key\" = ?", key);
        _realtime.PublishMemberRevoked(roomId);
        return true;
    }

    public async Task<SyncPushResult> PushOutboxAsync(string roomId, IReadOnlyList<SyncOutboxItem> items, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var now = DateTime.UtcNow.Ticks;
        foreach (var item in items)
        {
            var key = $"{roomId}:{item.EntityType}:{item.EntityId}";
            await db.InsertOrReplaceAsync(new CloudRecordRow
            {
                Key = key,
                RoomId = roomId,
                EntityType = item.EntityType,
                EntityId = item.EntityId,
                PayloadJson = item.PayloadJson,
                UpdatedAt = now
            });
        }

        _realtime.PublishRoomChanged(roomId);
        return new SyncPushResult(items.Count, 0, now.ToString(), Array.Empty<string>());
    }

    public async Task<SyncPullResult> PullChangesAsync(string roomId, string? sinceCursor, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var sinceTicks = long.TryParse(sinceCursor, out var parsed) ? parsed : 0L;

        var rooms = new List<Room>();
        var rRow = await db.Table<CloudRoomRow>().Where(r => r.Id == roomId).FirstOrDefaultAsync();
        var revoked = new List<string>();
        if (rRow is null || rRow.IsDeleted)
        {
            revoked.Add(roomId);
        }
        else
        {
            var room = JsonSerializer.Deserialize<Room>(rRow.RoomJson);
            if (room is not null) rooms.Add(room);
        }

        var memRow = await db.Table<CloudMemberRow>().Where(m => m.Key == $"{roomId}:{_session.Current.UserId}").FirstOrDefaultAsync();
        var currentMem = memRow is not null ? JsonSerializer.Deserialize<RoomMember>(memRow.MemberJson) : null;
        if (currentMem is null || currentMem.Status == MemberStatus.Banned || currentMem.IsDeleted)
        {
            if (!revoked.Contains(roomId)) revoked.Add(roomId);
        }

        var memberRows = await db.Table<CloudMemberRow>().Where(m => m.RoomId == roomId && m.UpdatedAt > sinceTicks).ToListAsync();
        var members = memberRows
            .Select(r => JsonSerializer.Deserialize<RoomMember>(r.MemberJson))
            .Where(m => m is not null)
            .Cast<RoomMember>()
            .ToList();

        var records = await db.Table<CloudRecordRow>().Where(r => r.RoomId == roomId && r.UpdatedAt > sinceTicks).ToListAsync();
        var sections = new List<Section>();
        var payments = new List<Payment>();
        var expenses = new List<Expense>();
        var roster = new List<RosterStudent>();
        var turnovers = new List<CashTurnover>();
        var audits = new List<AuditLog>();
        var disbursements = new List<Disbursement>();
        var changeLogs = new List<ChangeLogEntry>();

        foreach (var rec in records)
        {
            switch (rec.EntityType)
            {
                case "Section":
                    if (JsonSerializer.Deserialize<Section>(rec.PayloadJson) is { } s) sections.Add(s);
                    break;
                case "Payment":
                    if (JsonSerializer.Deserialize<Payment>(rec.PayloadJson) is { } p) payments.Add(p);
                    break;
                case "Expense":
                    if (JsonSerializer.Deserialize<Expense>(rec.PayloadJson) is { } e) expenses.Add(e);
                    break;
                case "RosterStudent":
                    if (JsonSerializer.Deserialize<RosterStudent>(rec.PayloadJson) is { } rs) roster.Add(rs);
                    break;
                case "CashTurnover":
                    if (JsonSerializer.Deserialize<CashTurnover>(rec.PayloadJson) is { } t) turnovers.Add(t);
                    break;
                case "AuditLog":
                    if (JsonSerializer.Deserialize<AuditLog>(rec.PayloadJson) is { } a) audits.Add(a);
                    break;
                case "Disbursement":
                    if (JsonSerializer.Deserialize<Disbursement>(rec.PayloadJson) is { } d) disbursements.Add(d);
                    break;
                case "ChangeLog":
                    if (JsonSerializer.Deserialize<ChangeLogEntry>(rec.PayloadJson) is { } cl) changeLogs.Add(cl);
                    break;
            }
        }

        return new SyncPullResult(
            DateTime.UtcNow.Ticks.ToString(),
            rooms,
            members,
            sections,
            payments,
            expenses,
            roster,
            turnovers,
            audits,
            revoked,
            disbursements,
            changeLogs);
    }

    public Task<MediaUploadUrlResult> RequestUploadUrlAsync(string roomId, string fileName, string contentType, CancellationToken ct = default)
    {
        return Task.FromResult(new MediaUploadUrlResult(
            $"sim://upload/{roomId}/{fileName}",
            $"sim://media/{roomId}/{fileName}"));
    }

    public Task<bool> UploadMediaAsync(string uploadUrl, Stream content, string contentType, CancellationToken ct = default) =>
        Task.FromResult(true);

    public Task<string?> UploadProofAsync(string roomId, string fileName, Stream content, string contentType, CancellationToken ct = default) =>
        Task.FromResult<string?>($"sim://media/{roomId}/{fileName}");

    public async Task<BillingVerifyResult> VerifyPurchaseAsync(BillingVerifyRequest request, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var uid = _session.Current.UserId;
        var now = DateTime.UtcNow.Ticks;

        var entitlement = request.ProductId switch
        {
            MonetizationOptions.ProductRoomProSemester when !string.IsNullOrWhiteSpace(request.RoomId) => new Entitlement
            {
                Id = $"ENT-{uid}-ROOM-{request.RoomId}",
                Scope = Entitlement.RoomScope(request.RoomId),
                Plan = PlanTier.RoomPro,
                HasRemoveAds = true,
                Source = EntitlementSource.Store,
                ExpiresAt = DateTime.UtcNow.AddMonths(5).Ticks,
                LastVerifiedAt = now
            },
            MonetizationOptions.ProductProMonthly => new Entitlement
            {
                Id = $"ENT-{uid}-MONTHLY",
                Scope = "User",
                Plan = PlanTier.ProMonthly,
                HasRemoveAds = true,
                Source = EntitlementSource.Store,
                ExpiresAt = DateTime.UtcNow.AddMonths(1).Ticks,
                LastVerifiedAt = now
            },
            MonetizationOptions.ProductRemoveAds => new Entitlement
            {
                Id = $"ENT-{uid}-NOADS",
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
            return new BillingVerifyResult(false, null, "Unknown product or missing room selection.");
        }

        await db.InsertOrReplaceAsync(new CloudEntitlementRow
        {
            Id = entitlement.Id,
            UserId = uid,
            EntitlementJson = JsonSerializer.Serialize(entitlement)
        });

        return new BillingVerifyResult(true, entitlement);
    }

    public async Task<IReadOnlyList<Entitlement>> GetEntitlementsAsync(CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        var uid = _session.Current.UserId;
        var rows = await db.Table<CloudEntitlementRow>().Where(e => e.UserId == uid).ToListAsync();
        return rows
            .Select(r => JsonSerializer.Deserialize<Entitlement>(r.EntitlementJson))
            .Where(e => e is not null)
            .Cast<Entitlement>()
            .ToList();
    }

    private async Task EnsureOrgTablesAsync(SQLiteAsyncConnection db)
    {
        await db.ExecuteAsync("CREATE TABLE IF NOT EXISTS \"SimOrgs\" (\"Id\" TEXT PRIMARY KEY, \"PayloadJson\" TEXT NOT NULL);");
        await db.ExecuteAsync("CREATE TABLE IF NOT EXISTS \"SimOrgMembers\" (\"Key\" TEXT PRIMARY KEY, \"OrgId\" TEXT NOT NULL, \"PayloadJson\" TEXT NOT NULL);");
        await db.ExecuteAsync("CREATE TABLE IF NOT EXISTS \"SimOrgPolicies\" (\"OrgId\" TEXT PRIMARY KEY, \"PayloadJson\" TEXT NOT NULL);");
        await db.ExecuteAsync("CREATE TABLE IF NOT EXISTS \"SimOrgCatalogs\" (\"OrgId\" TEXT PRIMARY KEY, \"PayloadJson\" TEXT NOT NULL);");
    }

    public async Task<IReadOnlyList<Org>> GetOrgsAsync(CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        await EnsureOrgTablesAsync(db);
        var rows = await db.QueryAsync<SimplePayloadRow>("SELECT \"Id\", \"PayloadJson\" FROM \"SimOrgs\";");
        return rows.Select(r => JsonSerializer.Deserialize<Org>(r.PayloadJson)).Where(x => x is not null).Cast<Org>().ToList();
    }

    public async Task<Org?> CreateOrUpdateOrgAsync(Org org, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        await EnsureOrgTablesAsync(db);
        org.UpdatedAt = DateTime.UtcNow.Ticks;
        await db.ExecuteAsync("INSERT OR REPLACE INTO \"SimOrgs\" (\"Id\", \"PayloadJson\") VALUES (?, ?);", org.Id, JsonSerializer.Serialize(org));
        return org;
    }

    public async Task<IReadOnlyList<OrgMember>> GetOrgMembersAsync(string orgId, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        await EnsureOrgTablesAsync(db);
        var rows = await db.QueryAsync<SimplePayloadRow>("SELECT \"Key\" AS \"Id\", \"PayloadJson\" FROM \"SimOrgMembers\" WHERE \"OrgId\" = ?;", orgId);
        return rows.Select(r => JsonSerializer.Deserialize<OrgMember>(r.PayloadJson)).Where(x => x is not null).Cast<OrgMember>().ToList();
    }

    public async Task<OrgMember?> RequestJoinOrgAsync(string orgId, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        await EnsureOrgTablesAsync(db);
        var mem = new OrgMember
        {
            OrgId = orgId,
            UserId = _session.Current.UserId,
            UserName = _session.Current.DisplayName,
            UserEmail = _session.Current.Email,
            Role = OrgRole.Pending
        };
        await db.ExecuteAsync("INSERT OR REPLACE INTO \"SimOrgMembers\" (\"Key\", \"OrgId\", \"PayloadJson\") VALUES (?, ?, ?);", $"{orgId}:{mem.UserId}", orgId, JsonSerializer.Serialize(mem));
        return mem;
    }

    public async Task<bool> UpdateOrgMemberRoleAsync(string orgId, string userId, OrgRole role, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        await EnsureOrgTablesAsync(db);
        var rows = await db.QueryAsync<SimplePayloadRow>("SELECT \"Key\" AS \"Id\", \"PayloadJson\" FROM \"SimOrgMembers\" WHERE \"Key\" = ?;", $"{orgId}:{userId}");
        var mem = rows.FirstOrDefault() is { } r ? JsonSerializer.Deserialize<OrgMember>(r.PayloadJson) : null;
        if (mem is null) return false;
        mem.Role = role;
        mem.ApprovedBy = _session.Current.UserId;
        mem.ApprovedAt = DateTime.UtcNow.Ticks;
        mem.UpdatedAt = mem.ApprovedAt.Value;
        await db.ExecuteAsync("INSERT OR REPLACE INTO \"SimOrgMembers\" (\"Key\", \"OrgId\", \"PayloadJson\") VALUES (?, ?, ?);", $"{orgId}:{userId}", orgId, JsonSerializer.Serialize(mem));
        return true;
    }

    public async Task<IdentityFormatPolicy?> GetIdentityPolicyAsync(string orgId, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        await EnsureOrgTablesAsync(db);
        var rows = await db.QueryAsync<SimplePayloadRow>("SELECT \"OrgId\" AS \"Id\", \"PayloadJson\" FROM \"SimOrgPolicies\" WHERE \"OrgId\" = ?;", orgId);
        return rows.FirstOrDefault() is { } r ? JsonSerializer.Deserialize<IdentityFormatPolicy>(r.PayloadJson) : IdentityFormatPolicy.CreateDefaultSti(orgId);
    }

    public async Task<bool> SaveIdentityPolicyAsync(string orgId, IdentityFormatPolicy policy, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        await EnsureOrgTablesAsync(db);
        policy.OrgId = orgId;
        policy.UpdatedAt = DateTime.UtcNow.Ticks;
        await db.ExecuteAsync("INSERT OR REPLACE INTO \"SimOrgPolicies\" (\"OrgId\", \"PayloadJson\") VALUES (?, ?);", orgId, JsonSerializer.Serialize(policy));
        return true;
    }

    public async Task<(IReadOnlyList<Category> Categories, IReadOnlyList<CatalogItem> Items)> GetCatalogAsync(string orgId, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        await EnsureOrgTablesAsync(db);
        var rows = await db.QueryAsync<SimplePayloadRow>("SELECT \"OrgId\" AS \"Id\", \"PayloadJson\" FROM \"SimOrgCatalogs\" WHERE \"OrgId\" = ?;", orgId);
        if (rows.FirstOrDefault() is { } r && JsonSerializer.Deserialize<CatalogBundle>(r.PayloadJson) is { } bundle)
        {
            return (bundle.Categories, bundle.Items);
        }
        return ([], []);
    }

    public async Task<bool> SaveCatalogAsync(string orgId, IReadOnlyList<Category> categories, IReadOnlyList<CatalogItem> items, CancellationToken ct = default)
    {
        var db = await GetDbAsync();
        await EnsureOrgTablesAsync(db);
        await db.ExecuteAsync("INSERT OR REPLACE INTO \"SimOrgCatalogs\" (\"OrgId\", \"PayloadJson\") VALUES (?, ?);", orgId, JsonSerializer.Serialize(new CatalogBundle(categories, items)));
        return true;
    }

    private sealed class SimplePayloadRow
    {
        public string Id { get; set; } = string.Empty;
        public string PayloadJson { get; set; } = string.Empty;
    }

    private sealed record CatalogBundle(IReadOnlyList<Category> Categories, IReadOnlyList<CatalogItem> Items);
}
