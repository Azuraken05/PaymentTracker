using System.Text.RegularExpressions;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;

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
    /// Validates and normalizes an identity number using configurable org/room policy.
    /// Falls back to default 02000 + 6 digits when policy is null.
    /// </summary>
    public static (bool IsValid, string? NormalizedIdentity, string? Error) ValidateAndNormalizeIdentity(
        string? rawInput,
        IdentityFormatPolicy? policy)
    {
        policy ??= IdentityFormatPolicy.CreateDefaultSti();
        var label = string.IsNullOrWhiteSpace(policy.Label) ? "ID No." : policy.Label.Trim();

        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return policy.Required
                ? (false, null, $"{label} is required (e.g., {policy.Example}).")
                : (true, null, null);
        }

        var trimmed = rawInput.Trim();
        var prefix = policy.Prefix?.Trim() ?? string.Empty;
        var bodyLen = Math.Max(0, policy.BodyLength);
        var charPattern = policy.CharSet == IdentityCharSet.Digits ? "[0-9]" : "[A-Za-z0-9]";

        if (!string.IsNullOrWhiteSpace(policy.Regex))
        {
            if (Regex.IsMatch(trimmed, policy.Regex))
            {
                return (true, trimmed, null);
            }
            if (!string.IsNullOrEmpty(prefix) && Regex.IsMatch(prefix + trimmed, policy.Regex))
            {
                return (true, prefix + trimmed, null);
            }
            var reqText = policy.Required ? string.Empty : "blank or ";
            return (false, null, $"{label} must be {reqText}matching format {policy.Example}.");
        }

        if (bodyLen <= 0 && string.IsNullOrEmpty(prefix))
        {
            var charsetRegex = new Regex($"^{charPattern}+$");
            return charsetRegex.IsMatch(trimmed)
                ? (true, trimmed, null)
                : (false, null, $"{label} contains invalid characters.");
        }

        var bodyRegex = bodyLen > 0 ? $"{charPattern}{{{bodyLen}}}" : $"{charPattern}+";
        var fullRegex = new Regex($"^{Regex.Escape(prefix)}{bodyRegex}$");
        if (fullRegex.IsMatch(trimmed))
        {
            return (true, trimmed, null);
        }

        if (!string.IsNullOrEmpty(prefix))
        {
            var suffixOnlyRegex = new Regex($"^{bodyRegex}$");
            if (suffixOnlyRegex.IsMatch(trimmed))
            {
                return (true, prefix + trimmed, null);
            }
        }

        if (!string.IsNullOrEmpty(prefix) && bodyLen == 6 && policy.CharSet == IdentityCharSet.Digits && prefix == StudentNumberPrefix && !policy.Required)
        {
            return (false, null, ErrorInvalidStudentNumber);
        }

        var kindLabel = policy.CharSet == IdentityCharSet.Digits ? "digits" : "letters/digits";
        var blankHint = policy.Required ? string.Empty : "blank or ";
        var prefixHint = string.IsNullOrEmpty(prefix) ? string.Empty : $"{prefix} followed by ";
        return (false, null, $"{label} must be {blankHint}{prefixHint}{bodyLen} {kindLabel} (e.g., {policy.Example}).");
    }

    /// <summary>
    /// Validates and normalizes an optional student number using default STI format (02000 + 6 digits).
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
