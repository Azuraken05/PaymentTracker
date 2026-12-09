using System.Text.Json;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Data.Sync;

public sealed record SyncStatusSnapshot(
    bool IsSyncing,
    int PendingCount,
    long? LastSyncedAt,
    string? LastError);

public interface ISyncCursorStore
{
    string? GetCursor(string roomId);
    void SetCursor(string roomId, string cursor);
}

public sealed class SyncEngine
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ICloudApi _cloudApi;
    private readonly ISessionService _session;
    private readonly ISecretStore _secretStore;
    private readonly ISyncCursorStore _cursors;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    public SyncStatusSnapshot Status { get; private set; } = new(false, 0, null, null);
    public event EventHandler<SyncStatusSnapshot>? StatusChanged;
    public event EventHandler<string>? ActiveRoomRevoked;

    public SyncEngine(
        ILocalWorkspaceStore store,
        ICloudApi cloudApi,
        ISessionService session,
        ISecretStore secretStore,
        ISyncCursorStore cursors)
    {
        _store = store;
        _cloudApi = cloudApi;
        _session = session;
        _secretStore = secretStore;
        _cursors = cursors;
    }

    public async Task RefreshPendingCountAsync()
    {
        var pending = await _store.GetPendingOutboxAsync(200);
        UpdateStatus(Status with { PendingCount = pending.Count });
    }

    public async Task SynchronizeAsync(bool isOnline, CancellationToken ct = default)
    {
        _session.SetConnectivity(isOnline ? ConnectivityState.Online : ConnectivityState.Offline);
        if (!_session.Current.IsAuthenticated || string.IsNullOrWhiteSpace(_session.Current.UserId))
        {
            UpdateStatus(new SyncStatusSnapshot(false, 0, Status.LastSyncedAt, null));
            return;
        }

        if (!isOnline)
        {
            var pendingOffline = await _store.GetPendingOutboxAsync(200);
            UpdateStatus(Status with { IsSyncing = false, PendingCount = pendingOffline.Count });
            return;
        }

        if (!await _syncLock.WaitAsync(0, ct))
        {
            return;
        }

        try
        {
            UpdateStatus(Status with { IsSyncing = true, LastError = null });

            // 1. Upload pending proof media & push batched outbox items per room with exponential backoff
            var pending = await _store.GetPendingOutboxAsync(100);
            foreach (var group in pending.GroupBy(p => p.RoomId))
            {
                var batch = group.ToList();
                try
                {
                    await UploadProofMediaIfNeededAsync(group.Key, batch, ct);
                    var pushRes = await _cloudApi.PushOutboxAsync(group.Key, batch, ct);
                    var rejected = pushRes.RejectedOutboxIds.ToHashSet(StringComparer.Ordinal);
                    var acked = batch.Where(i => !rejected.Contains(i.Id)).Select(i => i.Id).ToList();
                    if (acked.Count > 0)
                    {
                        await _store.RemoveOutboxItemsAsync(acked);
                    }
                }
                catch (Exception ex)
                {
                    foreach (var item in batch)
                    {
                        item.Attempts++;
                        item.LastError = ex.Message;
                        var backoffSec = Math.Min(300, Math.Pow(2, Math.Min(8, item.Attempts)) * 5);
                        item.NextAttemptAt = DateTime.UtcNow.AddSeconds(backoffSec).Ticks;
                        await _store.UpdateOutboxItemAsync(item);
                    }
                }
            }

            // 2. Discover cloud rooms & pull incremental updates
            var remoteRooms = await _cloudApi.GetRoomsAsync(ct);
            var remoteRoomIds = new HashSet<string>(StringComparer.Ordinal);
            var activeRemoteRooms = new List<Room>();
            foreach (var (room, membership, secret) in remoteRooms)
            {
                remoteRoomIds.Add(room.Id);
                if (room.IsDeleted)
                {
                    await _secretStore.RemoveAsync(LedgerWorkspaceService.SecretKeyForRoom(room.Id));
                    await _store.DeleteRoomDataLocallyAsync(room.Id);
                    if (string.Equals(_session.Current.ActiveRoomId, room.Id, StringComparison.Ordinal))
                    {
                        await _session.SetActiveRoomIdAsync(null);
                    }
                    continue;
                }

                activeRemoteRooms.Add(room);
                await _store.UpsertRoomAsync(room);
                await _store.UpsertMemberAsync(membership);
                if (!string.IsNullOrWhiteSpace(secret))
                {
                    await _secretStore.SetAsync(LedgerWorkspaceService.SecretKeyForRoom(room.Id), secret);
                }
            }

            // Push any local cloud-eligible rooms missing from remote (e.g., created locally before first sync)
            var localRooms = (await _store.GetRoomsAsync()).Where(r => !r.IsLocalWorkspace && !r.IsDeleted).ToList();
            var roomsToPull = new List<Room>();
            foreach (var localRoom in localRooms)
            {
                if (!remoteRoomIds.Contains(localRoom.Id))
                {
                    // Skip pushing an untouched auto-created "Personal Ledger" duplicate when remote rooms already exist
                    if (activeRemoteRooms.Count > 0 &&
                        string.Equals(localRoom.Name?.Trim(), "Personal Ledger", StringComparison.OrdinalIgnoreCase))
                    {
                        var hasSections = (await _store.GetSectionsAsync(localRoom.Id)).Any(s => !s.IsDeleted);
                        var hasPayments = (await _store.GetPaymentsByRoomAsync(localRoom.Id)).Any(p => !p.IsDeleted);
                        var hasExpenses = (await _store.GetExpensesByRoomAsync(localRoom.Id)).Any(e => !e.IsDeleted);
                        var hasDisbursements = (await _store.GetDisbursementsByRoomAsync(localRoom.Id)).Any(d => !d.IsDeleted);
                        if (!hasSections && !hasPayments && !hasExpenses && !hasDisbursements)
                        {
                            await _secretStore.RemoveAsync(LedgerWorkspaceService.SecretKeyForRoom(localRoom.Id));
                            await _store.DeleteRoomDataLocallyAsync(localRoom.Id);
                            if (string.Equals(_session.Current.ActiveRoomId, localRoom.Id, StringComparison.Ordinal))
                            {
                                await _session.SetActiveRoomIdAsync(activeRemoteRooms[0].Id);
                            }
                            continue;
                        }
                    }

                    var secret = await _secretStore.GetAsync(LedgerWorkspaceService.SecretKeyForRoom(localRoom.Id))
                                 ?? RoomSecurityService.GenerateSigningSecretHex();
                    await _secretStore.SetAsync(LedgerWorkspaceService.SecretKeyForRoom(localRoom.Id), secret);
                    await _cloudApi.CreateRoomAsync(localRoom, secret, ct);
                }

                roomsToPull.Add(localRoom);
            }

            if (string.IsNullOrWhiteSpace(_session.Current.ActiveRoomId) && activeRemoteRooms.Count > 0)
            {
                await _session.SetActiveRoomIdAsync(activeRemoteRooms[0].Id);
            }

            foreach (var room in roomsToPull)
            {
                var cursor = _cursors.GetCursor(room.Id);
                var pull = await _cloudApi.PullChangesAsync(room.Id, cursor, ct);

                if (pull.RevokedRoomIds.Contains(room.Id))
                {
                    await WipeRevokedRoomAsync(room.Id);
                    continue;
                }

                await ApplyPullChangesAsync(pull);
                _cursors.SetCursor(room.Id, pull.Cursor);

                // Reconcile any local non-deleted folders/subfolders missing from remote
                var pulledSectionIds = pull.Sections.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
                var missingSections = (await _store.GetSectionsAsync(room.Id))
                    .Where(s => !s.IsDeleted && !pulledSectionIds.Contains(s.Id))
                    .Select(s => new SyncOutboxItem
                    {
                        RoomId = room.Id,
                        EntityType = "Section",
                        EntityId = s.Id,
                        Operation = SyncOperation.Upsert,
                        PayloadJson = JsonSerializer.Serialize(s)
                    })
                    .ToList();
                if (missingSections.Count > 0)
                {
                    await _cloudApi.PushOutboxAsync(room.Id, missingSections, ct);
                }
            }

            var entitlements = await _cloudApi.GetEntitlementsAsync(ct);
            if (entitlements.Count > 0)
            {
                await _store.ReplaceEntitlementsAsync(entitlements);
            }

            var remaining = await _store.GetPendingOutboxAsync(200);
            UpdateStatus(new SyncStatusSnapshot(false, remaining.Count, DateTime.UtcNow.Ticks, null));
        }
        catch (Exception ex)
        {
            var remaining = await _store.GetPendingOutboxAsync(200);
            UpdateStatus(new SyncStatusSnapshot(false, remaining.Count, Status.LastSyncedAt, ex.Message));
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task WipeRevokedRoomAsync(string roomId)
    {
        await _secretStore.RemoveAsync(LedgerWorkspaceService.SecretKeyForRoom(roomId));
        await _store.DeleteRoomDataLocallyAsync(roomId);
        if (string.Equals(_session.Current.ActiveRoomId, roomId, StringComparison.Ordinal))
        {
            await _session.SetActiveRoomIdAsync(null);
        }
        ActiveRoomRevoked?.Invoke(this, roomId);
    }

    private async Task ApplyPullChangesAsync(SyncPullResult pull)
    {
        foreach (var room in pull.Rooms)
        {
            if (room.IsDeleted)
            {
                await _secretStore.RemoveAsync(LedgerWorkspaceService.SecretKeyForRoom(room.Id));
                await _store.DeleteRoomDataLocallyAsync(room.Id);
                if (string.Equals(_session.Current.ActiveRoomId, room.Id, StringComparison.Ordinal))
                {
                    await _session.SetActiveRoomIdAsync(null);
                }
                continue;
            }
            var local = await _store.GetRoomAsync(room.Id);
            if (local is null || room.UpdatedAt >= local.UpdatedAt)
            {
                room.SyncState = SyncState.Synced;
                await _store.UpsertRoomAsync(room);
            }
        }

        foreach (var mem in pull.Members)
        {
            mem.SyncState = SyncState.Synced;
            await _store.UpsertMemberAsync(mem);
        }

        foreach (var sec in pull.Sections)
        {
            var local = await _store.GetSectionAsync(sec.Id);
            if (local is null || sec.UpdatedAt >= local.UpdatedAt)
            {
                sec.SyncState = SyncState.Synced;
                await _store.UpsertSectionAsync(sec);
            }
        }

        foreach (var pay in pull.Payments)
        {
            var local = await _store.GetPaymentByIdAsync(pay.Id);
            if (local is null)
            {
                pay.SyncState = SyncState.Synced;
                await _store.UpsertPaymentAsync(pay);
                continue;
            }
            // Conflict resolution: void ALWAYS wins, otherwise last-writer-wins on UpdatedAt
            if (local.IsVoided && !pay.IsVoided)
            {
                continue;
            }
            if (pay.IsVoided || pay.UpdatedAt >= local.UpdatedAt)
            {
                pay.SyncState = SyncState.Synced;
                await _store.UpsertPaymentAsync(pay);
            }
        }

        foreach (var exp in pull.Expenses)
        {
            var local = await _store.GetExpenseByIdAsync(exp.Id);
            if (local is null)
            {
                exp.SyncState = SyncState.Synced;
                await _store.UpsertExpenseAsync(exp);
                continue;
            }
            if (local.IsVoided && !exp.IsVoided)
            {
                continue;
            }
            if (exp.IsVoided || exp.UpdatedAt >= local.UpdatedAt)
            {
                exp.SyncState = SyncState.Synced;
                await _store.UpsertExpenseAsync(exp);
            }
        }

        foreach (var rs in pull.RosterStudents)
        {
            rs.SyncState = SyncState.Synced;
            await _store.UpsertRosterStudentAsync(rs);
        }

        foreach (var trn in pull.Turnovers)
        {
            var local = await _store.GetTurnoverByIdAsync(trn.Id);
            if (local is null || trn.UpdatedAt >= local.UpdatedAt)
            {
                trn.SyncState = SyncState.Synced;
                await _store.UpsertTurnoverAsync(trn);
            }
        }

        // AuditLogs are strictly append-only
        foreach (var log in pull.AuditLogs)
        {
            log.SyncState = SyncState.Synced;
            await _store.AppendAuditLogAsync(log);
        }

        // Disbursements: LWW, void ALWAYS wins
        if (pull.Disbursements is not null)
        {
            foreach (var d in pull.Disbursements)
            {
                var local = await _store.GetDisbursementByIdAsync(d.Id);
                if (local is null || d.IsVoided || (!local.IsVoided && d.UpdatedAt >= local.UpdatedAt))
                {
                    d.SyncState = SyncState.Synced;
                    await _store.UpsertDisbursementAsync(d);
                }
            }
        }

        // ChangeLogs are append-only
        if (pull.ChangeLogs is not null)
        {
            foreach (var cl in pull.ChangeLogs)
            {
                await _store.AppendChangeLogAsync(cl);
            }
        }
    }

    private async Task UploadProofMediaIfNeededAsync(string roomId, List<SyncOutboxItem> batch, CancellationToken ct)
    {
        foreach (var item in batch)
        {
            if (string.Equals(item.EntityType, "Payment", StringComparison.Ordinal))
            {
                var payment = System.Text.Json.JsonSerializer.Deserialize<Payment>(item.PayloadJson);
                if (payment is not null &&
                    string.IsNullOrWhiteSpace(payment.RemoteProofUrl) &&
                    !string.IsNullOrWhiteSpace(payment.LocalProofPath) &&
                    File.Exists(payment.LocalProofPath))
                {
                    try
                    {
                        await using var fs = File.OpenRead(payment.LocalProofPath);
                        var remoteUrl = await _cloudApi.UploadProofAsync(
                            roomId, Path.GetFileName(payment.LocalProofPath), fs, "image/jpeg", ct);
                        if (!string.IsNullOrWhiteSpace(remoteUrl))
                        {
                            payment.RemoteProofUrl = remoteUrl;
                            await _store.UpsertPaymentAsync(payment);
                            item.PayloadJson = System.Text.Json.JsonSerializer.Serialize(payment);
                            await _store.UpdateOutboxItemAsync(item);
                        }
                    }
                    catch
                    {
                        // Leave RemoteProofUrl empty so it retries on the next sync cycle
                    }
                }
            }
            else if (string.Equals(item.EntityType, "Expense", StringComparison.Ordinal))
            {
                var expense = System.Text.Json.JsonSerializer.Deserialize<Expense>(item.PayloadJson);
                if (expense is not null &&
                    string.IsNullOrWhiteSpace(expense.RemoteProofUrl) &&
                    !string.IsNullOrWhiteSpace(expense.LocalProofPath) &&
                    File.Exists(expense.LocalProofPath))
                {
                    try
                    {
                        await using var fs = File.OpenRead(expense.LocalProofPath);
                        var remoteUrl = await _cloudApi.UploadProofAsync(
                            roomId, Path.GetFileName(expense.LocalProofPath), fs, "image/jpeg", ct);
                        if (!string.IsNullOrWhiteSpace(remoteUrl))
                        {
                            expense.RemoteProofUrl = remoteUrl;
                            await _store.UpsertExpenseAsync(expense);
                            item.PayloadJson = System.Text.Json.JsonSerializer.Serialize(expense);
                            await _store.UpdateOutboxItemAsync(item);
                        }
                    }
                    catch
                    {
                        // Leave RemoteProofUrl empty so it retries on the next sync cycle
                    }
                }
            }
        }
    }

    private void UpdateStatus(SyncStatusSnapshot next)
    {
        Status = next;
        StatusChanged?.Invoke(this, next);
    }
}
