using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;

namespace PaymentTracker.Core.Services;

public sealed class DomainRuleException : Exception
{
    public FeatureGateResult? GateFailure { get; }

    public DomainRuleException(string message, FeatureGateResult? gateFailure = null) : base(message)
    {
        GateFailure = gateFailure;
    }
}

public interface ILocalWorkspaceStore
{
    // Rooms & Members
    Task<IReadOnlyList<Room>> GetRoomsAsync();
    Task<Room?> GetRoomAsync(string roomId);
    Task<Room?> GetRoomByKeyAsync(string roomKey);
    Task UpsertRoomAsync(Room room);
    Task DeleteRoomDataLocallyAsync(string roomId);

    Task<IReadOnlyList<RoomMember>> GetMembersAsync(string roomId);
    Task<RoomMember?> GetMemberAsync(string roomId, string userId);
    Task UpsertMemberAsync(RoomMember member);

    // Sections
    Task<IReadOnlyList<Section>> GetSectionsAsync(string roomId);
    Task<Section?> GetSectionAsync(string sectionId);
    Task UpsertSectionAsync(Section section);

    // Payments
    Task<IReadOnlyList<Payment>> GetPaymentsByRoomAsync(string roomId);
    Task<IReadOnlyList<Payment>> GetPaymentsBySectionAsync(string sectionId);
    Task<Payment?> GetPaymentByIdAsync(string paymentId);
    Task<Payment?> GetPaymentByReceiptNoAsync(string receiptNo);
    Task UpsertPaymentAsync(Payment payment);

    // Expenses
    Task<IReadOnlyList<Expense>> GetExpensesByRoomAsync(string roomId);
    Task<IReadOnlyList<Expense>> GetExpensesBySectionAsync(string sectionId);
    Task<Expense?> GetExpenseByIdAsync(string expenseId);
    Task UpsertExpenseAsync(Expense expense);

    // Roster
    Task<IReadOnlyList<RosterStudent>> GetRosterBySectionAsync(string sectionId);
    Task<IReadOnlyList<RosterStudent>> GetRosterByRoomAsync(string roomId);
    Task UpsertRosterStudentAsync(RosterStudent student);

    // Audit Logs
    Task<IReadOnlyList<AuditLog>> GetAuditLogsAsync(string roomId);
    Task AppendAuditLogAsync(AuditLog log);

    // Cash Turnovers
    Task<IReadOnlyList<CashTurnover>> GetTurnoversByRoomAsync(string roomId);
    Task<CashTurnover?> GetTurnoverByIdAsync(string turnoverId);
    Task<CashTurnover?> GetTurnoverBySlipNoAsync(string slipNo);
    Task UpsertTurnoverAsync(CashTurnover turnover);

    // Outbox & Entitlements
    Task EnqueueOutboxAsync(SyncOutboxItem item);
    Task<IReadOnlyList<SyncOutboxItem>> GetPendingOutboxAsync(int maxItems = 50);
    Task UpdateOutboxItemAsync(SyncOutboxItem item);
    Task RemoveOutboxItemsAsync(IEnumerable<string> ids);
    Task<IReadOnlyList<Entitlement>> GetEntitlementsAsync();
    Task ReplaceEntitlementsAsync(IEnumerable<Entitlement> entitlements);
    Task UpsertEntitlementAsync(Entitlement entitlement);

    // Revision 2: Orgs, Policies, Catalog, Multi-Item/Batch Payments, Disbursements, ChangeLog & Reconciliation
    Task<IReadOnlyList<Org>> GetOrgsAsync();
    Task<Org?> GetOrgAsync(string orgId);
    Task UpsertOrgAsync(Org org);
    Task<IReadOnlyList<OrgMember>> GetOrgMembersAsync(string orgId);
    Task UpsertOrgMemberAsync(OrgMember member);

    Task<IdentityFormatPolicy?> GetIdentityPolicyAsync(string? orgId, string? roomId);
    Task UpsertIdentityPolicyAsync(IdentityFormatPolicy policy);

    Task<IReadOnlyList<Category>> GetCategoriesAsync(string? orgId, string? roomId);
    Task UpsertCategoryAsync(Category category);
    Task<IReadOnlyList<CatalogItem>> GetCatalogItemsAsync(string categoryId);
    Task<IReadOnlyList<CatalogItem>> GetAllCatalogItemsAsync();
    Task UpsertCatalogItemAsync(CatalogItem item);

    Task<IReadOnlyList<PaymentItem>> GetPaymentItemsAsync(string paymentId);
    Task<IReadOnlyList<PaymentItem>> GetPaymentItemsByRoomAsync(string roomId);
    Task UpsertPaymentItemsAsync(string paymentId, IEnumerable<PaymentItem> items);

    Task<IReadOnlyList<PaymentBatch>> GetPaymentBatchesByRoomAsync(string roomId);
    Task<PaymentBatch?> GetPaymentBatchAsync(string batchId);
    Task UpsertPaymentBatchAsync(PaymentBatch batch);

    Task<IReadOnlyList<Disbursement>> GetDisbursementsByRoomAsync(string roomId);
    Task<IReadOnlyList<Disbursement>> GetDisbursementsBySectionAsync(string sectionId);
    Task<Disbursement?> GetDisbursementByIdAsync(string disbursementId);
    Task UpsertDisbursementAsync(Disbursement disbursement);

    Task<IReadOnlyList<ChangeLogEntry>> GetChangeLogsAsync(string? roomId = null, string? orgId = null);
    Task<string?> GetLatestChangeLogHashAsync();
    Task AppendChangeLogAsync(ChangeLogEntry entry);

    Task<IReadOnlyList<ReconciliationPeriod>> GetReconciliationsByRoomAsync(string roomId);
    Task UpsertReconciliationAsync(ReconciliationPeriod period);
}
