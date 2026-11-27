using MiniExcelLibs;
using PaymentTracker.Core.Models;

namespace PaymentTracker.Core.Services;

public static class ExcelExportService
{
    public static string BuildExportFileName(string sectionName, DateTime? localNow = null)
    {
        var now = localNow ?? DateTime.Now;
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(sectionName.Trim().Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray());
        if (string.IsNullOrWhiteSpace(clean))
        {
            clean = "Section";
        }
        return $"{clean}_Payments_{now:yyyyMMdd_HHmm}.xlsx";
    }

    /// <summary>
    /// Writes a multi-sheet .xlsx workbook (Payments, Expenses, Cash Turnovers, Audit Log)
    /// storing reference numbers and student numbers strictly as text.
    /// </summary>
    public static byte[] ExportSectionWorkbook(
        Section section,
        SectionFinancialSummary summary,
        IReadOnlyList<Payment> payments,
        IReadOnlyList<Expense> expenses,
        IReadOnlyList<CashTurnover> turnovers,
        IReadOnlyList<AuditLog> auditLogs)
    {
        var paymentRows = payments.Select(p => new Dictionary<string, object?>
        {
            ["Receipt No"] = p.ReceiptNo,
            ["Student Name"] = p.FullName,
            ["Student Number"] = p.StudentNumber ?? string.Empty,
            ["Purpose"] = p.Purpose,
            ["Amount (PHP)"] = p.Amount,
            ["Remaining Balance"] = p.RemainingBalance,
            ["Payment Mode"] = p.PaymentMode,
            ["Reference No"] = PaymentValidationHelper.FormatReferenceDisplay(
                p.PaymentMode,
                p.ReferenceNumber,
                !string.IsNullOrWhiteSpace(p.LocalProofPath) || !string.IsNullOrWhiteSpace(p.RemoteProofUrl)),
            ["Status"] = p.Status.ToString().ToUpperInvariant(),
            ["Recorded By"] = p.ActorAttribution,
            ["Date"] = CurrencyFormatter.FormatDateTime(p.CreatedAt),
            ["Void Reason"] = p.VoidReason ?? string.Empty
        }).ToList();

        paymentRows.Add(new Dictionary<string, object?>
        {
            ["Receipt No"] = "SUMMARY",
            ["Student Name"] = $"Direct Gross: {CurrencyFormatter.FormatPhp(summary.DirectGrossCollected)}",
            ["Student Number"] = string.Empty,
            ["Purpose"] = $"Merged Subfolders ({summary.MergedSubfolderCount}): {CurrencyFormatter.FormatPhp(summary.MergedSubfolderGross)}",
            ["Amount (PHP)"] = summary.TotalGrossCollected,
            ["Remaining Balance"] = summary.NetBalance,
            ["Payment Mode"] = "NET BALANCE",
            ["Reference No"] = $"Expenses: {CurrencyFormatter.FormatPhp(summary.TotalExpenses)}",
            ["Status"] = "TOTAL",
            ["Recorded By"] = section.Name,
            ["Date"] = CurrencyFormatter.FormatDateTime(DateTime.UtcNow.Ticks),
            ["Void Reason"] = string.Empty
        });

        var expenseRows = expenses.Select(e => new Dictionary<string, object?>
        {
            ["Title"] = e.Title,
            ["Category"] = e.Category.ToString(),
            ["Amount (PHP)"] = e.Amount,
            ["Paid From Cash"] = e.PaidFromCash ? "Yes" : "No",
            ["Status"] = e.Status.ToString().ToUpperInvariant(),
            ["Recorded By"] = e.ActorAttribution,
            ["Notes"] = e.Notes,
            ["Date"] = CurrencyFormatter.FormatDateTime(e.CreatedAt),
            ["Void Reason"] = e.VoidReason ?? string.Empty
        }).ToList();

        expenseRows.Add(new Dictionary<string, object?>
        {
            ["Title"] = "TOTAL ACTIVE EXPENSES",
            ["Category"] = string.Empty,
            ["Amount (PHP)"] = summary.TotalExpenses,
            ["Paid From Cash"] = string.Empty,
            ["Status"] = "SUMMARY",
            ["Recorded By"] = section.Name,
            ["Notes"] = string.Empty,
            ["Date"] = CurrencyFormatter.FormatDateTime(DateTime.UtcNow.Ticks),
            ["Void Reason"] = string.Empty
        });

        var turnoverRows = turnovers.Select(t => new Dictionary<string, object?>
        {
            ["Slip No"] = t.SlipNo,
            ["Collector"] = t.CollectorName,
            ["Owner"] = t.OwnerName,
            ["Expected (PHP)"] = t.ExpectedAmount,
            ["Counted (PHP)"] = t.CountedAmount,
            ["Variance (PHP)"] = t.Variance,
            ["Status"] = t.Status.ToString().ToUpperInvariant(),
            ["Note"] = t.Note,
            ["Date"] = CurrencyFormatter.FormatDateTime(t.CreatedAt)
        }).ToList();

        if (turnoverRows.Count == 0)
        {
            turnoverRows.Add(new Dictionary<string, object?>
            {
                ["Slip No"] = "None",
                ["Collector"] = string.Empty,
                ["Owner"] = string.Empty,
                ["Expected (PHP)"] = 0m,
                ["Counted (PHP)"] = 0m,
                ["Variance (PHP)"] = 0m,
                ["Status"] = "NONE",
                ["Note"] = "No cash turnovers recorded",
                ["Date"] = string.Empty
            });
        }

        var auditRows = auditLogs.Select(a => new Dictionary<string, object?>
        {
            ["Timestamp"] = CurrencyFormatter.FormatDateTime(a.CreatedAt),
            ["Action"] = a.ActionType,
            ["Section"] = a.SectionName ?? string.Empty,
            ["Receipt No"] = a.ReceiptNo ?? string.Empty,
            ["Actor"] = a.ActorAttribution,
            ["Details"] = a.Details,
            ["Device"] = a.DeviceInfo
        }).ToList();

        if (auditRows.Count == 0)
        {
            auditRows.Add(new Dictionary<string, object?>
            {
                ["Timestamp"] = CurrencyFormatter.FormatDateTime(DateTime.UtcNow.Ticks),
                ["Action"] = "NONE",
                ["Section"] = section.Name,
                ["Receipt No"] = string.Empty,
                ["Actor"] = string.Empty,
                ["Details"] = "No audit logs",
                ["Device"] = string.Empty
            });
        }

        var sheets = new Dictionary<string, object>
        {
            ["Payments"] = paymentRows,
            ["Expenses"] = expenseRows,
            ["Cash Turnovers"] = turnoverRows,
            ["Audit Log"] = auditRows
        };

        using var ms = new MemoryStream();
        ms.SaveAs(sheets);
        return ms.ToArray();
    }
}
