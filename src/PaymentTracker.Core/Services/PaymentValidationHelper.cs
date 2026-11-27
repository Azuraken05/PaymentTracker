using System.Text.RegularExpressions;

namespace PaymentTracker.Core.Services;

public static partial class PaymentValidationHelper
{
    public const string ProviderCash = "Cash";
    public const string ProviderGCash = "GCash";
    public const string ProviderMaya = "Maya";
    public const string ProviderGoTyme = "GoTyme";
    public const string ProviderBankTransfer = "Bank Transfer";
    public const string ProviderOtherOnline = "Other Online";

    public const string StudentNumberPrefix = "02000";

    public const string ErrorOnlineProofOrRefRequired =
        "For online payments, enter a Reference/Transaction ID or attach a Proof Image.";

    public const string ErrorOnlineProofPhotoMandatory =
        "This room requires a Proof Image for all online payments.";

    public const string ErrorInvalidStudentNumber =
        "Student Number must be blank or 02000 followed by 6 digits.";

    [GeneratedRegex(@"^\d{6}$")]
    private static partial Regex SixDigitsRegex();

    [GeneratedRegex(@"^02000\d{6}$")]
    private static partial Regex FullStudentNumberRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9\-_]+$")]
    private static partial Regex AlphanumericRefRegex();

    public static bool IsCash(string? paymentMode) =>
        string.IsNullOrWhiteSpace(paymentMode) ||
        string.Equals(paymentMode.Trim(), ProviderCash, StringComparison.OrdinalIgnoreCase);

    public static bool IsOnline(string? paymentMode) => !IsCash(paymentMode);

    /// <summary>
    /// Validates and normalizes an optional student number.
    /// Accepts blank/null, a 6-digit suffix (normalized to 02000XXXXXX), or full 02000XXXXXX.
    /// </summary>
    public static (bool IsValid, string? NormalizedStudentNumber, string? Error) ValidateAndNormalizeStudentNumber(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return (true, null, null);
        }

        var trimmed = rawInput.Trim();
        if (FullStudentNumberRegex().IsMatch(trimmed))
        {
            return (true, trimmed, null);
        }
        if (SixDigitsRegex().IsMatch(trimmed))
        {
            return (true, StudentNumberPrefix + trimmed, null);
        }

        return (false, null, ErrorInvalidStudentNumber);
    }

    public static (bool IsValid, string? Error) ValidateOnlineProof(
        string? paymentMode,
        string? referenceId,
        bool hasProofImage,
        bool requireProofPhotoForOnline = false)
    {
        if (IsCash(paymentMode))
        {
            return (true, null);
        }

        var cleanRef = referenceId?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(cleanRef) && !AlphanumericRefRegex().IsMatch(cleanRef))
        {
            return (false, "Reference/Transaction ID must contain letters or numbers only.");
        }

        if (requireProofPhotoForOnline && !hasProofImage)
        {
            return (false, ErrorOnlineProofPhotoMandatory);
        }

        if (!string.IsNullOrEmpty(cleanRef) || hasProofImage)
        {
            return (true, null);
        }

        return (false, ErrorOnlineProofOrRefRequired);
    }

    public static string FormatReferenceDisplay(string? paymentMode, string? referenceId, bool hasProofImage)
    {
        if (!string.IsNullOrWhiteSpace(referenceId))
        {
            return referenceId.Trim();
        }
        if (IsOnline(paymentMode) && hasProofImage)
        {
            return "Verified via Proof Photo (No Ref #)";
        }
        return "N/A";
    }
}
