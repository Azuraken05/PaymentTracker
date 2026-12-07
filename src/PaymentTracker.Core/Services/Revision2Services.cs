using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;

namespace PaymentTracker.Core.Services;

public sealed record ChangeFieldDiff(string FieldName, string BeforeValue, string AfterValue);

public sealed record ChangeChainVerificationResult(bool IsValid, int CheckedCount, int? BrokenIndex, string Message);

public static class ChangeLogService
{
    private static readonly JsonSerializerOptions CompactJson = new() { WriteIndented = false };
    private static readonly string[] MoneyFields =
    [
        "Amount", "AmountDue", "RemainingBalance", "TargetFeeAmount",
        "ExpectedAmount", "CountedAmount", "Variance", "OwnerCountedAmount",
        "OpeningBalance", "ExpectedIn", "ExpensesOut", "DisbursementsOut",
        "CarryForwardBalance", "UnitPrice", "LineTotal", "TotalAmount"
    ];

    public static ChangeLogEntry BuildEntry(
        string? roomId,
        string? orgId,
        string entityType,
        string entityId,
        ChangeOperation operation,
        object? beforeObj,
        object? afterObj,
        string summary,
        string actorUserId,
        string actorName,
        RoomRole actorRole,
        string deviceInfo,
        string? prevHash,
        long? createdAtTicks = null)
    {
        var beforeJson = beforeObj is null ? string.Empty : JsonSerializer.Serialize(beforeObj, CompactJson);
        var afterJson = afterObj is null ? string.Empty : JsonSerializer.Serialize(afterObj, CompactJson);
        var diffs = ComputeDiffs(beforeJson, afterJson);
        var changedFields = string.Join(',', diffs.Select(d => d.FieldName));
        var prev = string.IsNullOrWhiteSpace(prevHash) ? "GENESIS" : prevHash;
        var now = createdAtTicks ?? DateTime.UtcNow.Ticks;

        var entry = new ChangeLogEntry
        {
            RoomId = roomId,
            OrgId = orgId,
            EntityType = entityType,
            EntityId = entityId,
            Operation = operation,
            BeforeJson = beforeJson,
            AfterJson = afterJson,
            ChangedFields = changedFields,
            Summary = summary,
            ActorUserId = actorUserId,
            ActorName = actorName,
            ActorRole = actorRole,
            DeviceInfo = deviceInfo,
            PrevHash = prev,
            CreatedAt = now
        };
        entry.RowHash = ComputeRowHash(entry);
        return entry;
    }

    public static string ComputeRowHash(ChangeLogEntry entry)
    {
        var canonical = string.Join('|',
            entry.Id,
            entry.RoomId ?? string.Empty,
            entry.OrgId ?? string.Empty,
            entry.EntityType,
            entry.EntityId,
            ((int)entry.Operation).ToString(CultureInfo.InvariantCulture),
            entry.BeforeJson,
            entry.AfterJson,
            entry.ChangedFields,
            entry.ActorUserId,
            entry.CreatedAt.ToString(CultureInfo.InvariantCulture),
            entry.PrevHash);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(bytes);
    }

    public static ChangeChainVerificationResult VerifyChain(IReadOnlyList<ChangeLogEntry> chronologicalEntries)
    {
        if (chronologicalEntries.Count == 0)
        {
            return new ChangeChainVerificationResult(true, 0, null, "No changelog entries yet.");
        }

        var ordered = chronologicalEntries.OrderBy(e => e.CreatedAt).ToList();
        var expectedPrev = "GENESIS";
        for (var i = 0; i < ordered.Count; i++)
        {
            var e = ordered[i];
            if (!string.Equals(e.PrevHash, expectedPrev, StringComparison.Ordinal))
            {
                return new ChangeChainVerificationResult(false, i + 1, i, $"Chain link broken at entry #{i + 1} ({e.EntityType} {e.Operation}).");
            }
            var recomputed = ComputeRowHash(e);
            if (!string.Equals(e.RowHash, recomputed, StringComparison.Ordinal))
            {
                return new ChangeChainVerificationResult(false, i + 1, i, $"Row hash mismatch at entry #{i + 1} ({e.EntityType} {e.EntityId}).");
            }
            expectedPrev = e.RowHash;
        }

        return new ChangeChainVerificationResult(true, ordered.Count, null, $"Verified {ordered.Count} hash-chained CRUD records intact.");
    }

    public static IReadOnlyList<ChangeFieldDiff> ComputeDiffs(string? beforeJson, string? afterJson)
    {
        var beforeDict = ParseFlat(beforeJson);
        var afterDict = ParseFlat(afterJson);
        var allKeys = beforeDict.Keys.Union(afterDict.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal);

        var diffs = new List<ChangeFieldDiff>();
        foreach (var k in allKeys)
        {
            beforeDict.TryGetValue(k, out var bVal);
            afterDict.TryGetValue(k, out var aVal);
            bVal ??= string.Empty;
            aVal ??= string.Empty;
            if (!string.Equals(bVal, aVal, StringComparison.Ordinal))
            {
                diffs.Add(new ChangeFieldDiff(k, FormatFieldValue(k, bVal), FormatFieldValue(k, aVal)));
            }
        }
        return diffs;
    }

    private static string FormatFieldValue(string fieldName, string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "—";
        if (MoneyFields.Contains(fieldName, StringComparer.OrdinalIgnoreCase) &&
            decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var money))
        {
            return CurrencyFormatter.FormatPhp(money);
        }
        return raw;
    }

    private static Dictionary<string, string> ParseFlat(string? json)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json)) return map;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return map;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) continue;
                map[prop.Name] = prop.Value.ToString();
            }
        }
        catch
        {
            // Ignore malformed JSON
        }
        return map;
    }

    public static string ExportCsv(IReadOnlyList<ChangeLogEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("TimestampUtc,Operation,EntityType,EntityId,ActorName,Role,ChangedFields,Summary,RowHash");
        foreach (var e in entries.OrderByDescending(x => x.CreatedAt))
        {
            var dt = new DateTime(e.CreatedAt, DateTimeKind.Utc).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            sb.AppendLine(string.Join(',',
                CsvCell(dt),
                CsvCell(e.Operation.ToString()),
                CsvCell(e.EntityType),
                CsvCell(e.EntityId),
                CsvCell(e.ActorName),
                CsvCell(e.ActorRole.ToString()),
                CsvCell(e.ChangedFields),
                CsvCell(e.Summary),
                CsvCell(e.RowHash)));
        }
        return sb.ToString();
    }

    private static string CsvCell(string? v) => $"\"{(v ?? string.Empty).Replace("\"", "\"\"")}\"";
}

public static class RolePermissionMatrix
{
    public static bool CanManageOrg(OrgRole? orgRole) => orgRole == OrgRole.CoAdmin;

    public static bool CanManageRoom(RoomRole roomRole, OrgRole? orgRole = null) =>
        orgRole == OrgRole.CoAdmin || roomRole == RoomRole.Owner;

    public static bool CanRecordMoney(RoomRole roomRole) =>
        roomRole is RoomRole.Owner or RoomRole.Collector;

    public static bool CanReleaseCash(RoomRole roomRole) =>
        roomRole is RoomRole.Owner or RoomRole.Collector;

    public static bool CanApproveRelease(RoomRole roomRole, OrgRole? orgRole = null) =>
        orgRole == OrgRole.CoAdmin || roomRole == RoomRole.Owner;

    public static bool CanVoid(RoomRole roomRole) =>
        roomRole is RoomRole.Owner or RoomRole.Collector;

    public static bool CanViewChangeLog(RoomRole roomRole, OrgRole? orgRole = null) =>
        orgRole == OrgRole.CoAdmin || roomRole is RoomRole.Owner or RoomRole.Collector or RoomRole.Auditor;

    public static bool CanExport(RoomRole roomRole, OrgRole? orgRole = null) =>
        orgRole == OrgRole.CoAdmin || roomRole is RoomRole.Owner or RoomRole.Collector or RoomRole.Auditor;
}

public sealed record StudentDuesRow(
    string StudentId,
    string FullName,
    string? StudentNumber,
    decimal ExpectedFee,
    decimal TotalPaid,
    decimal BalanceDue,
    DuesStatus Status);

public static class DuesCalculator
{
    public static IReadOnlyList<StudentDuesRow> ComputeFolderDues(
        Section folder,
        IReadOnlyList<RosterStudent> roster,
        IReadOnlyList<Payment> payments)
    {
        var activePays = payments.Where(p => !p.IsDeleted && !p.IsVoided && string.Equals(p.SectionId, folder.Id, StringComparison.Ordinal)).ToList();
        var rows = new List<StudentDuesRow>(roster.Count);

        foreach (var student in roster.Where(r => !r.IsDeleted).OrderBy(r => r.LastName).ThenBy(r => r.FirstName))
        {
            var matched = activePays.Where(p =>
                (!string.IsNullOrWhiteSpace(student.StudentNumber) && string.Equals(p.StudentNumber, student.StudentNumber, StringComparison.OrdinalIgnoreCase)) ||
                (string.Equals(DuplicatePaymentGuard.NormalizeText(p.FirstName), DuplicatePaymentGuard.NormalizeText(student.FirstName), StringComparison.Ordinal) &&
                 string.Equals(DuplicatePaymentGuard.NormalizeText(p.LastName), DuplicatePaymentGuard.NormalizeText(student.LastName), StringComparison.Ordinal)));

            var paid = matched.Sum(p => p.Amount);
            var expected = folder.TargetFeeAmount;
            var balance = Math.Max(0m, expected - paid);
            var status = expected <= 0m
                ? (paid > 0m ? DuesStatus.Paid : DuesStatus.Unpaid)
                : (paid >= expected ? DuesStatus.Paid : (paid > 0m ? DuesStatus.Partial : DuesStatus.Unpaid));

            rows.Add(new StudentDuesRow(student.Id, student.FullName, student.StudentNumber, expected, paid, balance, status));
        }
        return rows;
    }

    public static string FormatUnpaidTextReport(string folderName, IReadOnlyList<StudentDuesRow> rows)
    {
        var unpaid = rows.Where(r => r.Status != DuesStatus.Paid).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"Unpaid / Partial Dues — {folderName} ({unpaid.Count} students)");
        foreach (var r in unpaid)
        {
            sb.AppendLine($"- {r.FullName} {(string.IsNullOrWhiteSpace(r.StudentNumber) ? "" : $"({r.StudentNumber}) ")}— Paid {CurrencyFormatter.FormatPhp(r.TotalPaid)} | Due {CurrencyFormatter.FormatPhp(r.BalanceDue)}");
        }
        return sb.ToString().TrimEnd();
    }
}

public sealed record DailyCashPoint(string DayLabel, decimal CashIn, decimal CashOut);

public sealed record CategoryCollectionSlice(string CategoryName, decimal TotalAmount);

public sealed record FinancialAnalyticsSnapshot(
    decimal TotalIn,
    decimal TotalExpenses,
    decimal TotalDisbursements,
    decimal NetBalance,
    IReadOnlyList<DailyCashPoint> DailySeries,
    IReadOnlyList<CategoryCollectionSlice> ByCategory);

public static class FinancialAnalyticsService
{
    public static FinancialAnalyticsSnapshot ComputeRoomAnalytics(
        IReadOnlyList<Payment> payments,
        IReadOnlyList<Expense> expenses,
        IReadOnlyList<Disbursement> disbursements,
        IReadOnlyList<PaymentItem> paymentItems,
        int days = 7)
    {
        var activePays = payments.Where(p => !p.IsDeleted && !p.IsVoided).ToList();
        var activeExps = expenses.Where(e => !e.IsDeleted && !e.IsVoided).ToList();
        var activeDisbs = disbursements.Where(d => d.IsActiveRelease).ToList();

        var totalIn = activePays.Sum(p => p.Amount);
        var totalExp = activeExps.Sum(e => e.Amount);
        var totalDisb = activeDisbs.Sum(d => d.Amount);

        var today = DateTime.UtcNow.ToLocalTime().Date;
        var daily = new List<DailyCashPoint>(days);
        for (var i = days - 1; i >= 0; i--)
        {
            var d = today.AddDays(-i);
            var dayIn = activePays.Where(p => new DateTime(p.CreatedAt, DateTimeKind.Utc).ToLocalTime().Date == d).Sum(p => p.Amount);
            var dayExp = activeExps.Where(e => new DateTime(e.CreatedAt, DateTimeKind.Utc).ToLocalTime().Date == d).Sum(e => e.Amount);
            var dayDisb = activeDisbs.Where(x => new DateTime(x.CreatedAt, DateTimeKind.Utc).ToLocalTime().Date == d).Sum(x => x.Amount);
            daily.Add(new DailyCashPoint(d.ToString("MMM dd", CultureInfo.InvariantCulture), dayIn, dayExp + dayDisb));
        }

        var activePayIds = activePays.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var byCat = paymentItems
            .Where(i => !i.IsDeleted && activePayIds.Contains(i.PaymentId))
            .GroupBy(i => string.IsNullOrWhiteSpace(i.CategoryName) ? "General" : i.CategoryName)
            .Select(g => new CategoryCollectionSlice(g.Key, g.Sum(x => x.LineTotal)))
            .OrderByDescending(s => s.TotalAmount)
            .ToList();

        return new FinancialAnalyticsSnapshot(totalIn, totalExp, totalDisb, totalIn - totalExp - totalDisb, daily, byCat);
    }
}

public sealed record ReminderAlert(string Title, string Detail, string Severity);

public static class ReminderService
{
    public static IReadOnlyList<ReminderAlert> BuildRoomReminders(
        IReadOnlyList<Section> sections,
        IReadOnlyList<Disbursement> disbursements,
        int syncPendingErrorCount,
        long? nowUtcTicks = null)
    {
        var now = nowUtcTicks ?? DateTime.UtcNow.Ticks;
        var alerts = new List<ReminderAlert>();

        var pendingDisb = disbursements.Count(d => !d.IsDeleted && d.Status == DisbursementStatus.PendingApproval);
        if (pendingDisb > 0)
        {
            alerts.Add(new ReminderAlert("Cash Releases Pending Approval", $"{pendingDisb} disbursement request(s) awaiting Owner confirmation.", "Warning"));
        }

        if (syncPendingErrorCount > 0)
        {
            alerts.Add(new ReminderAlert("Sync Attention Needed", $"{syncPendingErrorCount} local record(s) have not synced yet.", "Warning"));
        }

        var threeDays = TimeSpan.FromDays(3).Ticks;
        foreach (var s in sections.Where(sec => !sec.IsDeleted && sec.DueDate.HasValue))
        {
            var due = s.DueDate!.Value;
            if (due < now)
            {
                alerts.Add(new ReminderAlert($"Past Due: {s.Name}", "Collection target date has passed. Check unpaid roster balances.", "Error"));
            }
            else if (due - now <= threeDays)
            {
                alerts.Add(new ReminderAlert($"Due Soon: {s.Name}", $"Due {new DateTime(due, DateTimeKind.Utc).ToLocalTime():MMM dd}. Send unpaid nudges.", "Info"));
            }
        }

        return alerts;
    }
}

public static class ReconciliationService
{
    public static ReconciliationPeriod BuildPeriodClose(
        string roomId,
        string label,
        long periodStartTicks,
        decimal openingBalance,
        IReadOnlyList<Payment> payments,
        IReadOnlyList<Expense> expenses,
        IReadOnlyList<Disbursement> disbursements,
        decimal countedCash,
        string closedByUserId,
        string closedByName,
        string notes = "")
    {
        var now = DateTime.UtcNow.Ticks;
        var expectedIn = payments.Where(p => !p.IsDeleted && !p.IsVoided && p.CreatedAt >= periodStartTicks).Sum(p => p.Amount);
        var expOut = expenses.Where(e => !e.IsDeleted && !e.IsVoided && e.CreatedAt >= periodStartTicks).Sum(e => e.Amount);
        var disbOut = disbursements.Where(d => d.IsActiveRelease && d.CreatedAt >= periodStartTicks).Sum(d => d.Amount);
        var expectedNet = openingBalance + expectedIn - expOut - disbOut;
        var variance = countedCash - expectedNet;

        return new ReconciliationPeriod
        {
            RoomId = roomId,
            Label = string.IsNullOrWhiteSpace(label) ? $"Close {DateTime.UtcNow.ToLocalTime():yyyy-MM-dd}" : label.Trim(),
            PeriodStartTicks = periodStartTicks,
            PeriodEndTicks = now,
            OpeningBalance = openingBalance,
            ExpectedIn = expectedIn,
            ExpensesOut = expOut,
            DisbursementsOut = disbOut,
            CountedCash = countedCash,
            Variance = variance,
            CarryForwardBalance = countedCash,
            ClosedByUserId = closedByUserId,
            ClosedByName = closedByName,
            Notes = notes?.Trim() ?? string.Empty,
            CreatedAt = now,
            UpdatedAt = now
        };
    }
}

public sealed record RosterImportResult(IReadOnlyList<RosterStudent> ValidStudents, IReadOnlyList<string> RowErrors);

public static class RosterImportService
{
    public static RosterImportResult ParseCsv(string csvText, string roomId, string sectionId, IdentityFormatPolicy? policy)
    {
        var valid = new List<RosterStudent>();
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(csvText)) return new RosterImportResult(valid, errors);

        var lines = csvText.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        var lineNo = 0;
        foreach (var rawLine in lines)
        {
            lineNo++;
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (lineNo == 1 && line.Contains("FirstName", StringComparison.OrdinalIgnoreCase)) continue;

            var parts = line.Split(',').Select(p => p.Trim().Trim('"')).ToArray();
            if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
            {
                errors.Add($"Line {lineNo}: FirstName and LastName are required.");
                continue;
            }

            var rawId = parts.Length >= 3 ? parts[2] : null;
            var (ok, normalizedId, err) = PaymentValidationHelper.ValidateAndNormalizeIdentity(rawId, policy);
            if (!ok)
            {
                errors.Add($"Line {lineNo} ({parts[0]} {parts[1]}): {err}");
                continue;
            }

            valid.Add(new RosterStudent
            {
                RoomId = roomId,
                SectionId = sectionId,
                FirstName = parts[0],
                LastName = parts[1],
                StudentNumber = normalizedId
            });
        }

        return new RosterImportResult(valid, errors);
    }
}

public static class ResponsiveLayoutHelper
{
    public static ResponsiveBreakpoint ClassifyWidth(double width)
    {
        if (width < 600d) return ResponsiveBreakpoint.Compact;
        if (width < 840d) return ResponsiveBreakpoint.Medium;
        if (width < 1240d) return ResponsiveBreakpoint.Expanded;
        return ResponsiveBreakpoint.Large;
    }

    public static bool UsesRailNavigation(double width) => ClassifyWidth(width) >= ResponsiveBreakpoint.Expanded;
}
