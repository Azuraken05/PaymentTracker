using System.Text.Json;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Data.Services;

public sealed record WorkspaceBackupBundle(
    int BackupVersion,
    long ExportedAt,
    string RoomSigningSecret,
    Room Room,
    IReadOnlyList<Section> Sections,
    IReadOnlyList<Payment> Payments,
    IReadOnlyList<Expense> Expenses,
    IReadOnlyList<RosterStudent> RosterStudents,
    IReadOnlyList<CashTurnover> CashTurnovers,
    IReadOnlyList<AuditLog> AuditLogs);

public sealed class JsonBackupService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly ILocalWorkspaceStore _store;
    private readonly ISecretStore _secretStore;
    private readonly LedgerWorkspaceService _workspaceService;

    public JsonBackupService(
        ILocalWorkspaceStore store,
        ISecretStore secretStore,
        LedgerWorkspaceService workspaceService)
    {
        _store = store;
        _secretStore = secretStore;
        _workspaceService = workspaceService;
    }

    public async Task<string> ExportRoomJsonAsync(string roomId)
    {
        var room = await _store.GetRoomAsync(roomId)
                   ?? throw new DomainRuleException("Room not found.");

        var secret = await _secretStore.GetAsync(LedgerWorkspaceService.SecretKeyForRoom(roomId)) ?? string.Empty;
        var sections = await _store.GetSectionsAsync(roomId);
        var payments = await _store.GetPaymentsByRoomAsync(roomId);
        var expenses = await _store.GetExpensesByRoomAsync(roomId);
        var roster = await _store.GetRosterByRoomAsync(roomId);
        var turnovers = await _store.GetTurnoversByRoomAsync(roomId);
        var logs = await _store.GetAuditLogsAsync(roomId);

        var bundle = new WorkspaceBackupBundle(
            BackupVersion: 3,
            ExportedAt: DateTime.UtcNow.Ticks,
            RoomSigningSecret: secret,
            Room: room,
            Sections: sections,
            Payments: payments,
            Expenses: expenses,
            RosterStudents: roster,
            CashTurnovers: turnovers,
            AuditLogs: logs);

        await _workspaceService.AppendCustomAuditAsync(
            room,
            AuditActions.DatabaseBackup,
            null,
            room.Name,
            null,
            $"Exported JSON backup ({sections.Count} folders, {payments.Count} receipts, {expenses.Count} expenses).");

        return JsonSerializer.Serialize(bundle, JsonOpts);
    }

    public async Task<(Room RestoredRoom, int PaymentCount)> ImportRoomJsonAsync(string json)
    {
        var bundle = JsonSerializer.Deserialize<WorkspaceBackupBundle>(json)
                     ?? throw new DomainRuleException("Invalid JSON backup file.");

        var room = bundle.Room ?? throw new DomainRuleException("Backup file contains no workspace data.");
        await _store.UpsertRoomAsync(room);
        if (!string.IsNullOrWhiteSpace(bundle.RoomSigningSecret))
        {
            await _secretStore.SetAsync(LedgerWorkspaceService.SecretKeyForRoom(room.Id), bundle.RoomSigningSecret);
        }

        foreach (var s in bundle.Sections) await _store.UpsertSectionAsync(s);
        foreach (var p in bundle.Payments) await _store.UpsertPaymentAsync(p);
        foreach (var e in bundle.Expenses) await _store.UpsertExpenseAsync(e);
        foreach (var r in bundle.RosterStudents) await _store.UpsertRosterStudentAsync(r);
        foreach (var t in bundle.CashTurnovers) await _store.UpsertTurnoverAsync(t);
        foreach (var l in bundle.AuditLogs) await _store.AppendAuditLogAsync(l);

        await _workspaceService.AppendCustomAuditAsync(
            room,
            AuditActions.DatabaseBackup,
            null,
            room.Name,
            null,
            $"Restored JSON backup ({bundle.Payments.Count} receipts imported).");

        return (room, bundle.Payments.Count);
    }
}

/// <summary>
/// Migrates a Guest local workspace into a Cloud room after sign-up:
/// backfills RoomId, ActorUserId, ActorName, ActorRole = Owner, marks rows Pending,
/// enqueues SyncOutbox items, and never deletes local data until server acknowledges.
/// </summary>
public sealed class AccountUpgradeService
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ISessionService _session;
    private readonly ISecretStore _secretStore;
    private readonly ICloudApi _cloudApi;
    private readonly IDeviceInfoService _deviceInfo;

    public AccountUpgradeService(
        ILocalWorkspaceStore store,
        ISessionService session,
        ISecretStore secretStore,
        ICloudApi cloudApi,
        IDeviceInfoService deviceInfo)
    {
        _store = store;
        _session = session;
        _secretStore = secretStore;
        _cloudApi = cloudApi;
        _deviceInfo = deviceInfo;
    }

    public async Task<Room?> MigrateGuestWorkspaceToCloudAsync(string roomPassword)
    {
        var rooms = await _store.GetRoomsAsync();
        var guestRoom = rooms.FirstOrDefault(r => !r.IsDeleted && r.IsLocalWorkspace);
        if (guestRoom is null)
        {
            return null;
        }

        var userId = _session.Current.UserId;
        var userName = _session.Current.DisplayName;
        var userEmail = _session.Current.Email;
        var now = DateTime.UtcNow.Ticks;

        var salt = RoomSecurityService.GenerateSaltBase64();
        var hash = RoomSecurityService.HashPasswordPbkdf2(roomPassword, salt);
        var secret = await _secretStore.GetAsync(LedgerWorkspaceService.SecretKeyForRoom(guestRoom.Id))
                     ?? RoomSecurityService.GenerateSigningSecretHex();
        await _secretStore.SetAsync(LedgerWorkspaceService.SecretKeyForRoom(guestRoom.Id), secret);

        guestRoom.OwnerUserId = userId;
        guestRoom.OwnerName = userName;
        guestRoom.PasswordSalt = salt;
        guestRoom.PasswordHash = hash;
        guestRoom.IsLocalWorkspace = false;
        guestRoom.UpdatedAt = now;
        guestRoom.SyncState = SyncState.Pending;

        var createResult = await _cloudApi.CreateRoomAsync(guestRoom, secret);
        if (!createResult.Success)
        {
            throw new DomainRuleException(createResult.ErrorMessage ?? "Failed to create cloud room during migration.");
        }

        await _store.UpsertRoomAsync(guestRoom);
        await _store.UpsertMemberAsync(new RoomMember
        {
            RoomId = guestRoom.Id,
            UserId = userId,
            UserName = userName,
            UserEmail = userEmail,
            Role = RoomRole.Owner,
            Status = MemberStatus.Active,
            DeviceInfo = _deviceInfo.GetDeviceSummary(),
            JoinedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = SyncState.Synced
        });

        var outboxItems = new List<SyncOutboxItem>();

        foreach (var s in await _store.GetSectionsAsync(guestRoom.Id))
        {
            s.RoomId = guestRoom.Id;
            s.SyncState = SyncState.Pending;
            s.UpdatedAt = now;
            await _store.UpsertSectionAsync(s);
            outboxItems.Add(MakeOutbox(guestRoom.Id, "Section", s.Id, SyncOperation.Upsert, s));
        }

        foreach (var p in await _store.GetPaymentsByRoomAsync(guestRoom.Id))
        {
            p.RoomId = guestRoom.Id;
            p.ActorUserId = userId;
            p.ActorName = userName;
            p.ActorRole = RoomRole.Owner;
            p.SyncState = SyncState.Pending;
            p.UpdatedAt = now;
            await _store.UpsertPaymentAsync(p);
            outboxItems.Add(MakeOutbox(guestRoom.Id, "Payment", p.Id, SyncOperation.Upsert, p));
        }

        foreach (var e in await _store.GetExpensesByRoomAsync(guestRoom.Id))
        {
            e.RoomId = guestRoom.Id;
            e.ActorUserId = userId;
            e.ActorName = userName;
            e.ActorRole = RoomRole.Owner;
            e.SyncState = SyncState.Pending;
            e.UpdatedAt = now;
            await _store.UpsertExpenseAsync(e);
            outboxItems.Add(MakeOutbox(guestRoom.Id, "Expense", e.Id, SyncOperation.Upsert, e));
        }

        foreach (var r in await _store.GetRosterByRoomAsync(guestRoom.Id))
        {
            r.RoomId = guestRoom.Id;
            r.SyncState = SyncState.Pending;
            r.UpdatedAt = now;
            await _store.UpsertRosterStudentAsync(r);
            outboxItems.Add(MakeOutbox(guestRoom.Id, "RosterStudent", r.Id, SyncOperation.Upsert, r));
        }

        foreach (var t in await _store.GetTurnoversByRoomAsync(guestRoom.Id))
        {
            t.RoomId = guestRoom.Id;
            t.OwnerId = userId;
            t.OwnerName = userName;
            t.SyncState = SyncState.Pending;
            t.UpdatedAt = now;
            await _store.UpsertTurnoverAsync(t);
            outboxItems.Add(MakeOutbox(guestRoom.Id, "CashTurnover", t.Id, SyncOperation.Upsert, t));
        }

        foreach (var a in await _store.GetAuditLogsAsync(guestRoom.Id))
        {
            outboxItems.Add(MakeOutbox(guestRoom.Id, "AuditLog", a.Id, SyncOperation.AppendAudit, a));
        }

        foreach (var item in outboxItems)
        {
            await _store.EnqueueOutboxAsync(item);
        }

        await _session.SetActiveRoomIdAsync(guestRoom.Id);
        return guestRoom;
    }

    private static SyncOutboxItem MakeOutbox<T>(string roomId, string entityType, string entityId, SyncOperation op, T payload) =>
        new()
        {
            RoomId = roomId,
            EntityType = entityType,
            EntityId = entityId,
            Operation = op,
            PayloadJson = JsonSerializer.Serialize(payload),
            CreatedAt = DateTime.UtcNow.Ticks,
            NextAttemptAt = DateTime.UtcNow.Ticks
        };
}
