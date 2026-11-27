using System.Text.RegularExpressions;
using PaymentTracker.Core.Models;

namespace PaymentTracker.Core.Services;

public sealed record DuplicateCheckResult(
    bool HasDuplicate,
    bool IsPartialPayment,
    Payment? ExistingPayment)
{
    public static DuplicateCheckResult None { get; } = new(false, false, null);

    public static DuplicateCheckResult Found(Payment existing) =>
        new(true, existing.IsPartial, existing);
}

public static partial class DuplicatePaymentGuard
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    public static string NormalizeText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }
        return MultiSpaceRegex().Replace(input.Trim().ToLowerInvariant(), " ");
    }

    public static string BuildStudentIdentityKey(
        string sectionId,
        string firstName,
        string lastName,
        string? studentNumber,
        string purpose,
        decimal targetFeeAmount)
    {
        var normFirst = NormalizeText(firstName);
        var normLast = NormalizeText(lastName);
        var normStudentNo = NormalizeText(studentNumber);

        var key = $"{sectionId}|NAME|{normFirst} {normLast}";
        if (!string.IsNullOrEmpty(normStudentNo))
        {
            key += $"|SN|{normStudentNo}";
        }
        if (targetFeeAmount <= 0.005m)
        {
            var normPurpose = NormalizeText(purpose);
            if (!string.IsNullOrEmpty(normPurpose))
            {
                key += $"|PURPOSE|{normPurpose}";
            }
        }
        return key;
    }

    /// <summary>
    /// Checks active (non-voided, non-deleted) payments in the same section for duplicate student entries.
    /// Excludes excludePaymentId and excludeReceiptNo so receipt edits do not self-collide.
    /// </summary>
    public static DuplicateCheckResult CheckDuplicate(
        IEnumerable<Payment> sectionPayments,
        string sectionId,
        string? studentNumber,
        string firstName,
        string lastName,
        string purpose,
        decimal targetFeeAmount,
        string? excludePaymentId = null,
        string? excludeReceiptNo = null)
    {
        var normStudentNo = NormalizeText(studentNumber);
        var normFirst = NormalizeText(firstName);
        var normLast = NormalizeText(lastName);
        var normPurpose = NormalizeText(purpose);

        foreach (var candidate in sectionPayments)
        {
            if (candidate.IsDeleted || candidate.IsVoided)
            {
                continue;
            }
            if (!string.Equals(candidate.SectionId, sectionId, StringComparison.Ordinal))
            {
                continue;
            }
            if (!string.IsNullOrWhiteSpace(excludePaymentId) &&
                string.Equals(candidate.Id, excludePaymentId, StringComparison.Ordinal))
            {
                continue;
            }
            if (!string.IsNullOrWhiteSpace(excludeReceiptNo) &&
                string.Equals(candidate.ReceiptNo, excludeReceiptNo, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var candStudentNo = NormalizeText(candidate.StudentNumber);
            var candFirst = NormalizeText(candidate.FirstName);
            var candLast = NormalizeText(candidate.LastName);
            var candPurpose = NormalizeText(candidate.Purpose);

            var sameStudentNumber = !string.IsNullOrEmpty(normStudentNo) &&
                                    !string.IsNullOrEmpty(candStudentNo) &&
                                    string.Equals(normStudentNo, candStudentNo, StringComparison.Ordinal);

            var sameFullName = !string.IsNullOrEmpty(normFirst) &&
                               !string.IsNullOrEmpty(normLast) &&
                               string.Equals(normFirst, candFirst, StringComparison.Ordinal) &&
                               string.Equals(normLast, candLast, StringComparison.Ordinal);

            if (!sameStudentNumber && !sameFullName)
            {
                continue;
            }

            if (targetFeeAmount <= 0.005m &&
                !string.IsNullOrEmpty(normPurpose) &&
                !string.IsNullOrEmpty(candPurpose) &&
                !string.Equals(normPurpose, candPurpose, StringComparison.Ordinal))
            {
                continue;
            }

            return DuplicateCheckResult.Found(candidate);
        }

        return DuplicateCheckResult.None;
    }
}
