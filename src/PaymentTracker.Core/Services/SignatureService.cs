using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PaymentTracker.Core.Models;

namespace PaymentTracker.Core.Services;

public static class SignatureService
{
    public static string GenerateReceiptNo(string? prefix, long utcTicks)
    {
        var cleanPrefix = string.IsNullOrWhiteSpace(prefix)
            ? Room.DefaultReceiptPrefix
            : new string(prefix.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (cleanPrefix.Length < 2) cleanPrefix = Room.DefaultReceiptPrefix;
        if (cleanPrefix.Length > 6) cleanPrefix = cleanPrefix[..6];

        var datePart = new DateTime(utcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        Span<byte> random = stackalloc byte[3];
        RandomNumberGenerator.Fill(random);
        var hexPart = Convert.ToHexString(random);
        return $"{cleanPrefix}-{datePart}-{hexPart}";
    }

    public static string GenerateTurnoverSlipNo(long utcTicks) =>
        GenerateReceiptNo("TRN", utcTicks);

    public static string GenerateBatchReceiptNo(string? prefix, long utcTicks)
    {
        var cleanPrefix = string.IsNullOrWhiteSpace(prefix)
            ? Room.DefaultReceiptPrefix
            : new string(prefix.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (cleanPrefix.Length < 2) cleanPrefix = Room.DefaultReceiptPrefix;
        if (cleanPrefix.Length > 6) cleanPrefix = cleanPrefix[..6];

        var datePart = new DateTime(utcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        Span<byte> random = stackalloc byte[3];
        RandomNumberGenerator.Fill(random);
        var hexPart = Convert.ToHexString(random);
        return $"{cleanPrefix}-B-{datePart}-{hexPart}";
    }

    public static string ComputeItemsHash(IEnumerable<PaymentItem> items)
    {
        var canonical = string.Join(';', items
            .OrderBy(i => i.CategoryId, StringComparer.Ordinal)
            .ThenBy(i => i.ItemName, StringComparer.Ordinal)
            .Select(i => $"{i.CategoryId}|{i.ItemName.Trim()}|{i.Quantity}|{i.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture)}|{i.LineTotal.ToString("0.00", CultureInfo.InvariantCulture)}"));
        if (string.IsNullOrEmpty(canonical))
        {
            return string.Empty;
        }
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hash)[..16];
    }

    /// <summary>
    /// Computes HMAC-SHA256 Base64Url signature for a Payment receipt:
    /// v1: receiptNo|sectionId|firstName|lastName|amount|paymentMode|referenceNumber|createdAt
    /// v2 (multi-item): appends |itemsHash when ItemsHash is populated.
    /// </summary>
    public static string ComputePaymentSignature(string roomSigningSecret, Payment payment)
    {
        var canonical = string.Join('|',
            payment.ReceiptNo,
            payment.SectionId,
            payment.FirstName.Trim(),
            payment.LastName.Trim(),
            payment.Amount.ToString("0.00", CultureInfo.InvariantCulture),
            payment.PaymentMode.Trim(),
            payment.ReferenceNumber?.Trim() ?? string.Empty,
            payment.CreatedAt.ToString(CultureInfo.InvariantCulture));

        if (!string.IsNullOrWhiteSpace(payment.ItemsHash))
        {
            canonical = $"{canonical}|{payment.ItemsHash}";
        }

        return ComputeHmacBase64Url(roomSigningSecret, canonical);
    }

    public static string ComputeLegacyV1PaymentSignature(string roomSigningSecret, Payment payment)
    {
        var canonical = string.Join('|',
            payment.ReceiptNo,
            payment.SectionId,
            payment.FirstName.Trim(),
            payment.LastName.Trim(),
            payment.Amount.ToString("0.00", CultureInfo.InvariantCulture),
            payment.PaymentMode.Trim(),
            payment.ReferenceNumber?.Trim() ?? string.Empty,
            payment.CreatedAt.ToString(CultureInfo.InvariantCulture));

        return ComputeHmacBase64Url(roomSigningSecret, canonical);
    }

    /// <summary>
    /// Legacy Android app signature format for cross-app QR receipt compatibility:
    /// receiptId|sectionId|firstName|lastName|amount|createdAt -> uppercase hex HMAC-SHA256.
    /// </summary>
    public static string ComputeAndroidLegacySignatureHex(
        string roomSigningSecret,
        string receiptId,
        string sectionId,
        string firstName,
        string lastName,
        decimal amount,
        long createdAt)
    {
        var canonical = string.Join('|',
            receiptId,
            sectionId,
            firstName.Trim(),
            lastName.Trim(),
            amount.ToString("0.00", CultureInfo.InvariantCulture),
            createdAt.ToString(CultureInfo.InvariantCulture));

        var mac = ComputeHmacBytes(roomSigningSecret, canonical);
        return Convert.ToHexString(mac);
    }

    public static bool VerifyPaymentSignature(
        Payment payment,
        string scannedSignature,
        IEnumerable<string> candidateSecrets)
    {
        if (string.IsNullOrWhiteSpace(scannedSignature) || string.IsNullOrWhiteSpace(payment.Signature))
        {
            return false;
        }

        if (!ConstantTimeEquals(payment.Signature, scannedSignature))
        {
            return false;
        }

        foreach (var secret in candidateSecrets.Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            var expectedMaui = ComputePaymentSignature(secret, payment);
            if (ConstantTimeEquals(expectedMaui, scannedSignature))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(payment.ItemsHash))
            {
                var expectedV1 = ComputeLegacyV1PaymentSignature(secret, payment);
                if (ConstantTimeEquals(expectedV1, scannedSignature))
                {
                    return true;
                }
            }

            var expectedLegacy = ComputeAndroidLegacySignatureHex(
                secret,
                payment.ReceiptNo,
                payment.SectionId,
                payment.FirstName,
                payment.LastName,
                payment.Amount,
                payment.CreatedAt);
            if (ConstantTimeEquals(expectedLegacy, scannedSignature))
            {
                return true;
            }

            // Also check Unix epoch milliseconds if CreatedAt was imported from Android
            var unixMs = new DateTimeOffset(new DateTime(payment.CreatedAt, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
            var expectedLegacyMs = ComputeAndroidLegacySignatureHex(
                secret,
                payment.ReceiptNo,
                payment.SectionId,
                payment.FirstName,
                payment.LastName,
                payment.Amount,
                unixMs);
            if (ConstantTimeEquals(expectedLegacyMs, scannedSignature))
            {
                return true;
            }
        }

        return false;
    }

    public static string ComputeTurnoverSignature(string roomSigningSecret, CashTurnover turnover)
    {
        var canonical = string.Join('|',
            turnover.SlipNo,
            turnover.RoomId,
            turnover.CollectorId,
            turnover.CountedAmount.ToString("0.00", CultureInfo.InvariantCulture),
            turnover.Variance.ToString("0.00", CultureInfo.InvariantCulture),
            turnover.CreatedAt.ToString(CultureInfo.InvariantCulture));

        return ComputeHmacBase64Url(roomSigningSecret, canonical);
    }

    public static bool VerifyTurnoverSignature(
        CashTurnover turnover,
        string scannedSignature,
        IEnumerable<string> candidateSecrets)
    {
        if (string.IsNullOrWhiteSpace(scannedSignature) || string.IsNullOrWhiteSpace(turnover.Signature))
        {
            return false;
        }
        if (!ConstantTimeEquals(turnover.Signature, scannedSignature))
        {
            return false;
        }

        foreach (var secret in candidateSecrets.Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            var expected = ComputeTurnoverSignature(secret, turnover);
            if (ConstantTimeEquals(expected, scannedSignature))
            {
                return true;
            }
        }
        return false;
    }

    public static string ComputeHmacBase64Url(string secret, string data)
    {
        var bytes = ComputeHmacBytes(secret, data);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static byte[] ComputeHmacBytes(string secret, string data)
    {
        var keyBytes = Encoding.UTF8.GetBytes(secret);
        var dataBytes = Encoding.UTF8.GetBytes(data);
        using var hmac = new HMACSHA256(keyBytes);
        return hmac.ComputeHash(dataBytes);
    }

    public static bool ConstantTimeEquals(string? a, string? b)
    {
        if (a is null || b is null)
        {
            return false;
        }
        var bytesA = Encoding.UTF8.GetBytes(a);
        var bytesB = Encoding.UTF8.GetBytes(b);
        return bytesA.Length == bytesB.Length && CryptographicOperations.FixedTimeEquals(bytesA, bytesB);
    }
}
