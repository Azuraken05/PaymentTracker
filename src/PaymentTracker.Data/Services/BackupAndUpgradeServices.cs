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
    IReadOnlyList<AuditLog> AuditLogs,
    IReadOnlyList<PaymentItem>? PaymentItems = null,
    IReadOnlyList<PaymentBatch>? PaymentBatches = null,
    IReadOnlyList<Disbursement>? Disbursements = null,
    IReadOnlyList<Category>? Categories = null,
    IReadOnlyList<CatalogItem>? CatalogItems = null,
    IdentityFormatPolicy? IdentityPolicy = null,
    IReadOnlyList<ChangeLogEntry>? ChangeLogs = null,
    IReadOnlyList<ReconciliationPeriod>? Reconciliations = null);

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
        var items = await _store.GetPaymentItemsByRoomAsync(roomId);
        var batches = await _store.GetPaymentBatchesByRoomAsync(roomId);
        var disbs = await _store.GetDisbursementsByRoomAsync(roomId);
        var cats = await _store.GetCategoriesAsync(room.OrgId, roomId);
        var catItems = await _store.GetAllCatalogItemsAsync();
        var policy = await _store.GetIdentityPolicyAsync(room.OrgId, roomId);
        var changeLogs = await _store.GetChangeLogsAsync(roomId);
        var reconciliations = await _store.GetReconciliationsByRoomAsync(roomId);

        var bundle = new WorkspaceBackupBundle(
            BackupVersion: 4,
            ExportedAt: DateTime.UtcNow.Ticks,
            RoomSigningSecret: secret,
            Room: room,
            Sections: sections,
            Payments: payments,
            Expenses: expenses,
            RosterStudents: roster,
            CashTurnovers: turnovers,
            AuditLogs: logs,
            PaymentItems: items,
            PaymentBatches: batches,
            Disbursements: disbs,
            Categories: cats,
            CatalogItems: catItems,
            IdentityPolicy: policy,
            ChangeLogs: changeLogs,
            Reconciliations: reconciliations);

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
        if (bundle.PaymentItems is not null)
        {
            foreach (var grp in bundle.PaymentItems.GroupBy(i => i.PaymentId))
            {
                await _store.UpsertPaymentItemsAsync(grp.Key, grp);
            }
        }
        if (bundle.PaymentBatches is not null)
        {
            foreach (var b in bundle.PaymentBatches) await _store.UpsertPaymentBatchAsync(b);
        }
        if (bundle.Disbursements is not null)
        {
            foreach (var d in bundle.Disbursements) await _store.UpsertDisbursementAsync(d);
        }
        if (bundle.Categories is not null)
        {
            foreach (var c in bundle.Categories) await _store.UpsertCategoryAsync(c);
        }
        if (bundle.CatalogItems is not null)
        {
            foreach (var ci in bundle.CatalogItems) await _store.UpsertCatalogItemAsync(ci);
        }
        if (bundle.IdentityPolicy is not null)
        {
            await _store.UpsertIdentityPolicyAsync(bundle.IdentityPolicy);
        }
        if (bundle.ChangeLogs is not null)
        {
            foreach (var cl in bundle.ChangeLogs) await _store.AppendChangeLogAsync(cl);
        }
        if (bundle.Reconciliations is not null)
        {
            foreach (var rc in bundle.Reconciliations) await _store.UpsertReconciliationAsync(rc);
        }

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
