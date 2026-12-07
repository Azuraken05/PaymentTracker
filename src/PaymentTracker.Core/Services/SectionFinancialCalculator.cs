using PaymentTracker.Core.Models;

namespace PaymentTracker.Core.Services;

public sealed record SectionFinancialSummary(
    decimal DirectGrossCollected,
    decimal MergedSubfolderGross,
    decimal TotalGrossCollected,
    decimal TotalExpenses,
    decimal NetBalance,
    int MergedSubfolderCount,
    int ActiveReceiptCount,
    decimal TotalDisbursements = 0m);

public static class SectionFinancialCalculator
{
    public static SectionFinancialSummary CalculateSummary(
        Section targetSection,
        IReadOnlyList<Section> allRoomSections,
        IReadOnlyList<Payment> allRoomPayments,
        IReadOnlyList<Expense> allRoomExpenses,
        IReadOnlyList<Disbursement>? allRoomDisbursements = null)
    {
        var activePayments = allRoomPayments
            .Where(p => !p.IsDeleted && !p.IsVoided)
            .ToList();

        var directPayments = activePayments
            .Where(p => string.Equals(p.SectionId, targetSection.Id, StringComparison.Ordinal))
            .ToList();

        var directGross = directPayments.Sum(p => p.Amount);

        var totalExpenses = allRoomExpenses
            .Where(e => !e.IsDeleted && !e.IsVoided &&
                        string.Equals(e.SectionId, targetSection.Id, StringComparison.Ordinal))
            .Sum(e => e.Amount);

        var totalDisbursements = (allRoomDisbursements ?? [])
            .Where(d => d.IsActiveRelease &&
                        string.Equals(d.SectionId, targetSection.Id, StringComparison.Ordinal))
            .Sum(d => d.Amount);

        var mergedSubfolders = allRoomSections
            .Where(s => !s.IsDeleted &&
                        string.Equals(s.ParentSectionId, targetSection.Id, StringComparison.Ordinal) &&
                        s.MergeGrossToParent)
            .ToList();

        var mergedIds = mergedSubfolders.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var mergedGross = activePayments
            .Where(p => mergedIds.Contains(p.SectionId))
            .Sum(p => p.Amount);

        var totalGross = directGross + mergedGross;
        var netBalance = totalGross - totalExpenses - totalDisbursements;

        return new SectionFinancialSummary(
            directGross,
            mergedGross,
            totalGross,
            totalExpenses,
            netBalance,
            mergedSubfolders.Count,
            directPayments.Count,
            totalDisbursements);
    }
}
