using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using SQLite;

namespace PaymentTracker.Data.Database;

public sealed class SqliteWorkspaceStore : ILocalWorkspaceStore, IDisposable
{
    private static int _sqliteInitialized;
    private readonly string _dbPath;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private SQLiteAsyncConnection? _conn;
    private bool _initialized;

    public SqliteWorkspaceStore(string dbPath)
    {
        _dbPath = dbPath;
    }

    private static void EnsureSqliteInitialized()
    {
        if (Interlocked.Exchange(ref _sqliteInitialized, 1) == 0)
        {
            try
            {
                SQLitePCL.Batteries_V2.Init();
            }
            catch
            {
                // Platform may have already initialized SQLitePCL provider
            }
        }
    }

    private async Task<SQLiteAsyncConnection> GetDbAsync()
    {
        if (_initialized && _conn is not null)
        {
            return _conn;
        }

        await _initLock.WaitAsync();
        try
        {
            if (!_initialized)
            {
                var dir = Path.GetDirectoryName(_dbPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                EnsureSqliteInitialized();
                using (var syncConn = new SQLiteConnection(_dbPath))
                {
                    syncConn.ExecuteScalar<string>("PRAGMA journal_mode = WAL;");
                    syncConn.Execute("PRAGMA synchronous = NORMAL;");
                    syncConn.Execute("PRAGMA temp_store = MEMORY;");
                    syncConn.Execute("PRAGMA cache_size = -4000;");
                    DatabaseMigrationRunner.MigrateToLatest(syncConn);
                }

                _conn = new SQLiteAsyncConnection(_dbPath);
                _initialized = true;
            }
            return _conn!;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public async Task<IReadOnlyList<Room>> GetRoomsAsync()
    {
        var db = await GetDbAsync();
        var rows = await db.Table<RoomRow>().Where(r => !r.IsDeleted).ToListAsync();
        return rows.Select(r => r.ToDomain()).OrderBy(r => r.CreatedAt).ToList();
    }

    public async Task<Room?> GetRoomAsync(string roomId)
    {
        var db = await GetDbAsync();
        var row = await db.Table<RoomRow>().Where(r => r.Id == roomId && !r.IsDeleted).FirstOrDefaultAsync();
        return row?.ToDomain();
    }

    public async Task<Room?> GetRoomByKeyAsync(string roomKey)
    {
        var db = await GetDbAsync();
        var clean = roomKey.Trim().ToUpperInvariant();
        var row = await db.Table<RoomRow>().Where(r => r.RoomKey == clean && !r.IsDeleted).FirstOrDefaultAsync();
        return row?.ToDomain();
    }

    public async Task UpsertRoomAsync(Room room)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(RoomRow.FromDomain(room));
    }

    public async Task DeleteRoomDataLocallyAsync(string roomId)
    {
        var db = await GetDbAsync();
        await db.RunInTransactionAsync(tran =>
        {
            tran.Execute("DELETE FROM \"SyncOutbox\" WHERE \"RoomId\" = ?", roomId);
            tran.Execute("DELETE FROM \"AuditLogs\" WHERE \"RoomId\" = ?", roomId);
            tran.Execute("DELETE FROM \"CashTurnovers\" WHERE \"RoomId\" = ?", roomId);
            tran.Execute("DELETE FROM \"RosterStudents\" WHERE \"RoomId\" = ?", roomId);
            tran.Execute("DELETE FROM \"Expenses\" WHERE \"RoomId\" = ?", roomId);
            tran.Execute("DELETE FROM \"Payments\" WHERE \"RoomId\" = ?", roomId);
            tran.Execute("DELETE FROM \"Sections\" WHERE \"RoomId\" = ?", roomId);
            tran.Execute("DELETE FROM \"RoomMembers\" WHERE \"RoomId\" = ?", roomId);
            tran.Execute("DELETE FROM \"Rooms\" WHERE \"Id\" = ?", roomId);
        });
    }

    public async Task<IReadOnlyList<RoomMember>> GetMembersAsync(string roomId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<RoomMemberRow>().Where(m => m.RoomId == roomId && !m.IsDeleted).ToListAsync();
        return rows.Select(m => m.ToDomain()).OrderBy(m => m.JoinedAt).ToList();
    }

    public async Task<RoomMember?> GetMemberAsync(string roomId, string userId)
    {
        var db = await GetDbAsync();
        var row = await db.Table<RoomMemberRow>()
            .Where(m => m.RoomId == roomId && m.UserId == userId && !m.IsDeleted)
            .FirstOrDefaultAsync();
        return row?.ToDomain();
    }

    public async Task UpsertMemberAsync(RoomMember member)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(RoomMemberRow.FromDomain(member));
    }

    public async Task<IReadOnlyList<Section>> GetSectionsAsync(string roomId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<SectionRow>().Where(s => s.RoomId == roomId && !s.IsDeleted).ToListAsync();
        return rows.Select(s => s.ToDomain()).OrderBy(s => s.Name).ToList();
    }

    public async Task<Section?> GetSectionAsync(string sectionId)
    {
        var db = await GetDbAsync();
        var row = await db.Table<SectionRow>().Where(s => s.Id == sectionId && !s.IsDeleted).FirstOrDefaultAsync();
        return row?.ToDomain();
    }

    public async Task UpsertSectionAsync(Section section)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(SectionRow.FromDomain(section));
    }

    public async Task<IReadOnlyList<Payment>> GetPaymentsByRoomAsync(string roomId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<PaymentRow>().Where(p => p.RoomId == roomId && !p.IsDeleted).ToListAsync();
        return rows.Select(p => p.ToDomain()).OrderByDescending(p => p.CreatedAt).ToList();
    }

    public async Task<IReadOnlyList<Payment>> GetPaymentsBySectionAsync(string sectionId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<PaymentRow>().Where(p => p.SectionId == sectionId && !p.IsDeleted).ToListAsync();
        return rows.Select(p => p.ToDomain()).OrderByDescending(p => p.CreatedAt).ToList();
    }

    public async Task<Payment?> GetPaymentByIdAsync(string paymentId)
    {
        var db = await GetDbAsync();
        var row = await db.Table<PaymentRow>().Where(p => p.Id == paymentId && !p.IsDeleted).FirstOrDefaultAsync();
        return row?.ToDomain();
    }

    public async Task<Payment?> GetPaymentByReceiptNoAsync(string receiptNo)
    {
        var db = await GetDbAsync();
        var clean = receiptNo.Trim();
        var row = await db.Table<PaymentRow>().Where(p => p.ReceiptNo == clean && !p.IsDeleted).FirstOrDefaultAsync();
        return row?.ToDomain();
    }

    public async Task UpsertPaymentAsync(Payment payment)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(PaymentRow.FromDomain(payment));
    }

    public async Task<IReadOnlyList<Expense>> GetExpensesByRoomAsync(string roomId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<ExpenseRow>().Where(e => e.RoomId == roomId && !e.IsDeleted).ToListAsync();
        return rows.Select(e => e.ToDomain()).OrderByDescending(e => e.CreatedAt).ToList();
    }

    public async Task<IReadOnlyList<Expense>> GetExpensesBySectionAsync(string sectionId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<ExpenseRow>().Where(e => e.SectionId == sectionId && !e.IsDeleted).ToListAsync();
        return rows.Select(e => e.ToDomain()).OrderByDescending(e => e.CreatedAt).ToList();
    }

    public async Task<Expense?> GetExpenseByIdAsync(string expenseId)
    {
        var db = await GetDbAsync();
        var row = await db.Table<ExpenseRow>().Where(e => e.Id == expenseId && !e.IsDeleted).FirstOrDefaultAsync();
        return row?.ToDomain();
    }

    public async Task UpsertExpenseAsync(Expense expense)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(ExpenseRow.FromDomain(expense));
    }

    public async Task<IReadOnlyList<RosterStudent>> GetRosterBySectionAsync(string sectionId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<RosterStudentRow>().Where(r => r.SectionId == sectionId && !r.IsDeleted).ToListAsync();
        return rows.Select(r => r.ToDomain()).OrderBy(r => r.LastName).ThenBy(r => r.FirstName).ToList();
    }

    public async Task<IReadOnlyList<RosterStudent>> GetRosterByRoomAsync(string roomId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<RosterStudentRow>().Where(r => r.RoomId == roomId && !r.IsDeleted).ToListAsync();
        return rows.Select(r => r.ToDomain()).OrderBy(r => r.LastName).ThenBy(r => r.FirstName).ToList();
    }

    public async Task UpsertRosterStudentAsync(RosterStudent student)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(RosterStudentRow.FromDomain(student));
    }

    public async Task<IReadOnlyList<AuditLog>> GetAuditLogsAsync(string roomId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<AuditLogRow>().Where(a => a.RoomId == roomId && !a.IsDeleted).ToListAsync();
        return rows.Select(a => a.ToDomain()).OrderByDescending(a => a.CreatedAt).ToList();
    }

    public async Task AppendAuditLogAsync(AuditLog log)
    {
        var db = await GetDbAsync();
        var existing = await db.Table<AuditLogRow>().Where(a => a.Id == log.Id).FirstOrDefaultAsync();
        if (existing is null)
        {
            await db.InsertAsync(AuditLogRow.FromDomain(log));
        }
    }

    public async Task<IReadOnlyList<CashTurnover>> GetTurnoversByRoomAsync(string roomId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<CashTurnoverRow>().Where(t => t.RoomId == roomId && !t.IsDeleted).ToListAsync();
        return rows.Select(t => t.ToDomain()).OrderByDescending(t => t.CreatedAt).ToList();
    }

    public async Task<CashTurnover?> GetTurnoverByIdAsync(string turnoverId)
    {
        var db = await GetDbAsync();
        var row = await db.Table<CashTurnoverRow>().Where(t => t.Id == turnoverId && !t.IsDeleted).FirstOrDefaultAsync();
        return row?.ToDomain();
    }

    public async Task<CashTurnover?> GetTurnoverBySlipNoAsync(string slipNo)
    {
        var db = await GetDbAsync();
        var clean = slipNo.Trim();
        var row = await db.Table<CashTurnoverRow>().Where(t => t.SlipNo == clean && !t.IsDeleted).FirstOrDefaultAsync();
        return row?.ToDomain();
    }

    public async Task UpsertTurnoverAsync(CashTurnover turnover)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(CashTurnoverRow.FromDomain(turnover));
    }

    public async Task EnqueueOutboxAsync(SyncOutboxItem item)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(SyncOutboxRow.FromDomain(item));
    }

    public async Task<IReadOnlyList<SyncOutboxItem>> GetPendingOutboxAsync(int maxItems = 50)
    {
        var db = await GetDbAsync();
        var now = DateTime.UtcNow.Ticks;
        var rows = await db.Table<SyncOutboxRow>()
            .Where(o => o.NextAttemptAt <= now)
            .OrderBy(o => o.CreatedAt)
            .Take(maxItems)
            .ToListAsync();
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task UpdateOutboxItemAsync(SyncOutboxItem item)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(SyncOutboxRow.FromDomain(item));
    }

    public async Task RemoveOutboxItemsAsync(IEnumerable<string> ids)
    {
        var db = await GetDbAsync();
        foreach (var id in ids)
        {
            await db.ExecuteAsync("DELETE FROM \"SyncOutbox\" WHERE \"Id\" = ?", id);
        }
    }

    public async Task<IReadOnlyList<Entitlement>> GetEntitlementsAsync()
    {
        var db = await GetDbAsync();
        var rows = await db.Table<EntitlementRow>().ToListAsync();
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task ReplaceEntitlementsAsync(IEnumerable<Entitlement> entitlements)
    {
        var db = await GetDbAsync();
        await db.DeleteAllAsync<EntitlementRow>();
        foreach (var ent in entitlements)
        {
            await db.InsertOrReplaceAsync(EntitlementRow.FromDomain(ent));
        }
    }

    public async Task UpsertEntitlementAsync(Entitlement entitlement)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(EntitlementRow.FromDomain(entitlement));
    }

    public async Task<IReadOnlyList<Org>> GetOrgsAsync()
    {
        var db = await GetDbAsync();
        var rows = await db.Table<OrgRow>().Where(o => !o.IsDeleted).ToListAsync();
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task<Org?> GetOrgAsync(string orgId)
    {
        var db = await GetDbAsync();
        var row = await db.FindAsync<OrgRow>(orgId);
        return row is null || row.IsDeleted ? null : row.ToDomain();
    }

    public async Task UpsertOrgAsync(Org org)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(OrgRow.FromDomain(org));
    }

    public async Task<IReadOnlyList<OrgMember>> GetOrgMembersAsync(string orgId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<OrgMemberRow>().Where(m => m.OrgId == orgId && !m.IsDeleted).ToListAsync();
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task UpsertOrgMemberAsync(OrgMember member)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(OrgMemberRow.FromDomain(member));
    }

    public async Task<IdentityFormatPolicy?> GetIdentityPolicyAsync(string? orgId, string? roomId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<IdentityFormatPolicyRow>().Where(p => !p.IsDeleted).ToListAsync();
        var roomPolicy = !string.IsNullOrWhiteSpace(roomId) ? rows.FirstOrDefault(r => r.RoomId == roomId) : null;
        if (roomPolicy is not null) return roomPolicy.ToDomain();
        var orgPolicy = !string.IsNullOrWhiteSpace(orgId) ? rows.FirstOrDefault(r => r.OrgId == orgId && string.IsNullOrEmpty(r.RoomId)) : null;
        return orgPolicy?.ToDomain();
    }

    public async Task UpsertIdentityPolicyAsync(IdentityFormatPolicy policy)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(IdentityFormatPolicyRow.FromDomain(policy));
    }

    public async Task<IReadOnlyList<Category>> GetCategoriesAsync(string? orgId, string? roomId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<CategoryRow>().Where(c => !c.IsDeleted && c.IsActive).OrderBy(c => c.SortOrder).ToListAsync();
        if (!string.IsNullOrWhiteSpace(roomId))
        {
            var roomCats = rows.Where(c => c.RoomId == roomId).Select(c => c.ToDomain()).ToList();
            if (roomCats.Count > 0) return roomCats;
        }
        if (!string.IsNullOrWhiteSpace(orgId))
        {
            return rows.Where(c => c.OrgId == orgId).Select(c => c.ToDomain()).ToList();
        }
        return rows.Select(c => c.ToDomain()).ToList();
    }

    public async Task UpsertCategoryAsync(Category category)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(CategoryRow.FromDomain(category));
    }

    public async Task<IReadOnlyList<CatalogItem>> GetCatalogItemsAsync(string categoryId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<CatalogItemRow>().Where(i => i.CategoryId == categoryId && !i.IsDeleted && i.IsActive).OrderBy(i => i.SortOrder).ToListAsync();
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task<IReadOnlyList<CatalogItem>> GetAllCatalogItemsAsync()
    {
        var db = await GetDbAsync();
        var rows = await db.Table<CatalogItemRow>().Where(i => !i.IsDeleted && i.IsActive).OrderBy(i => i.SortOrder).ToListAsync();
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task UpsertCatalogItemAsync(CatalogItem item)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(CatalogItemRow.FromDomain(item));
    }

    public async Task<IReadOnlyList<PaymentItem>> GetPaymentItemsAsync(string paymentId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<PaymentItemRow>().Where(i => i.PaymentId == paymentId && !i.IsDeleted).ToListAsync();
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task<IReadOnlyList<PaymentItem>> GetPaymentItemsByRoomAsync(string roomId)
    {
        var db = await GetDbAsync();
        var pays = await db.Table<PaymentRow>().Where(p => p.RoomId == roomId && !p.IsDeleted).ToListAsync();
        var payIds = pays.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var all = await db.Table<PaymentItemRow>().Where(i => !i.IsDeleted).ToListAsync();
        return all.Where(i => payIds.Contains(i.PaymentId)).Select(i => i.ToDomain()).ToList();
    }

    public async Task UpsertPaymentItemsAsync(string paymentId, IEnumerable<PaymentItem> items)
    {
        var db = await GetDbAsync();
        await db.RunInTransactionAsync(conn =>
        {
            conn.Execute("DELETE FROM \"PaymentItems\" WHERE \"PaymentId\" = ?", paymentId);
            foreach (var item in items)
            {
                item.PaymentId = paymentId;
                conn.InsertOrReplace(PaymentItemRow.FromDomain(item));
            }
        });
    }

    public async Task<IReadOnlyList<PaymentBatch>> GetPaymentBatchesByRoomAsync(string roomId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<PaymentBatchRow>().Where(b => b.RoomId == roomId && !b.IsDeleted).OrderByDescending(b => b.CreatedAt).ToListAsync();
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task<PaymentBatch?> GetPaymentBatchAsync(string batchId)
    {
        var db = await GetDbAsync();
        var row = await db.FindAsync<PaymentBatchRow>(batchId);
        return row is null || row.IsDeleted ? null : row.ToDomain();
    }

    public async Task UpsertPaymentBatchAsync(PaymentBatch batch)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(PaymentBatchRow.FromDomain(batch));
    }

    public async Task<IReadOnlyList<Disbursement>> GetDisbursementsByRoomAsync(string roomId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<DisbursementRow>().Where(d => d.RoomId == roomId && !d.IsDeleted).OrderByDescending(d => d.CreatedAt).ToListAsync();
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task<IReadOnlyList<Disbursement>> GetDisbursementsBySectionAsync(string sectionId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<DisbursementRow>().Where(d => d.SectionId == sectionId && !d.IsDeleted).OrderByDescending(d => d.CreatedAt).ToListAsync();
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task<Disbursement?> GetDisbursementByIdAsync(string disbursementId)
    {
        var db = await GetDbAsync();
        var row = await db.FindAsync<DisbursementRow>(disbursementId);
        return row is null || row.IsDeleted ? null : row.ToDomain();
    }

    public async Task UpsertDisbursementAsync(Disbursement disbursement)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(DisbursementRow.FromDomain(disbursement));
    }

    public async Task<IReadOnlyList<ChangeLogEntry>> GetChangeLogsAsync(string? roomId = null, string? orgId = null)
    {
        var db = await GetDbAsync();
        var query = db.Table<ChangeLogRow>();
        if (!string.IsNullOrWhiteSpace(roomId))
        {
            query = query.Where(c => c.RoomId == roomId);
        }
        else if (!string.IsNullOrWhiteSpace(orgId))
        {
            query = query.Where(c => c.OrgId == orgId);
        }
        var rows = await query.OrderByDescending(c => c.CreatedAt).ToListAsync();
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task<string?> GetLatestChangeLogHashAsync()
    {
        var db = await GetDbAsync();
        var last = await db.Table<ChangeLogRow>().OrderByDescending(c => c.CreatedAt).FirstOrDefaultAsync();
        return last?.RowHash;
    }

    public async Task AppendChangeLogAsync(ChangeLogEntry entry)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(ChangeLogRow.FromDomain(entry));
    }

    public async Task<IReadOnlyList<ReconciliationPeriod>> GetReconciliationsByRoomAsync(string roomId)
    {
        var db = await GetDbAsync();
        var rows = await db.Table<ReconciliationPeriodRow>().Where(r => r.RoomId == roomId && !r.IsDeleted).OrderByDescending(r => r.PeriodEndTicks).ToListAsync();
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task UpsertReconciliationAsync(ReconciliationPeriod period)
    {
        var db = await GetDbAsync();
        await db.InsertOrReplaceAsync(ReconciliationPeriodRow.FromDomain(period));
    }

    public void Dispose()
    {
        _conn?.CloseAsync().GetAwaiter().GetResult();
        _initLock.Dispose();
    }
}
