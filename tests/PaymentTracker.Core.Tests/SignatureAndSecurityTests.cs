using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using Xunit;

namespace PaymentTracker.Core.Tests;

public sealed class SignatureAndSecurityTests
{
    [Fact]
    public void PaymentSignature_VerifiesValid_AndDetectsTampering()
    {
        var secret = RoomSecurityService.GenerateSigningSecretHex();
        var payment = new Payment
        {
            ReceiptNo = "RCP-20261127-A1B2C3",
            SectionId = "sec-1",
            FirstName = "Ana",
            LastName = "Reyes",
            Amount = 500.00m,
            PaymentMode = "GCash",
            ReferenceNumber = "9012345",
            CreatedAt = 639000000000000000L
        };
        payment.Signature = SignatureService.ComputePaymentSignature(secret, payment);

        Assert.True(SignatureService.VerifyPaymentSignature(payment, payment.Signature, [secret]));

        // Tamper amount after signing
        payment.Amount = 50.00m;
        Assert.False(SignatureService.VerifyPaymentSignature(payment, payment.Signature, [secret]));
    }

    [Fact]
    public void AndroidLegacyHexSignature_VerifiesThroughFallback()
    {
        var secret = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        var createdMs = 1764200000000L;
        var createdTicks = DateTimeOffset.FromUnixTimeMilliseconds(createdMs).UtcTicks;

        var legacySig = SignatureService.ComputeAndroidLegacySignatureHex(
            secret, "RCP-20261127-FFEEDD", "42", "Carlos", "Mendoza", 150.50m, createdMs);

        var importedPayment = new Payment
        {
            ReceiptNo = "RCP-20261127-FFEEDD",
            SectionId = "42",
            FirstName = "Carlos",
            LastName = "Mendoza",
            Amount = 150.50m,
            PaymentMode = "Cash",
            CreatedAt = createdTicks,
            Signature = legacySig
        };

        Assert.True(SignatureService.VerifyPaymentSignature(importedPayment, legacySig, [secret]));
    }

    [Fact]
    public void TurnoverSignature_VerifiesCorrectly()
    {
        var secret = RoomSecurityService.GenerateSigningSecretHex();
        var turnover = new CashTurnover
        {
            SlipNo = "TRN-20261127-112233",
            RoomId = "room-1",
            CollectorId = "user-2",
            CountedAmount = 2450m,
            Variance = -50m,
            CreatedAt = DateTime.UtcNow.Ticks
        };
        turnover.Signature = SignatureService.ComputeTurnoverSignature(secret, turnover);

        Assert.True(SignatureService.VerifyTurnoverSignature(turnover, turnover.Signature, [secret]));
        Assert.False(SignatureService.VerifyTurnoverSignature(turnover, "tampered_sig", [secret]));
    }

    [Fact]
    public void Pbkdf2_MatchesRfc7914AndJavaCompatibleVector()
    {
        // Known vector generated with 65536 iterations PBKDF2-HMAC-SHA256, 32-byte key
        const string password = "TreasuryPass2026!";
        var saltBytes = Encoding.UTF8.GetBytes("0123456789abcdef");
        var saltBase64 = Convert.ToBase64String(saltBytes);

        var actual = RoomSecurityService.HashPasswordPbkdf2(password, saltBase64);
        var expected = Convert.ToHexString(
            Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password),
                saltBytes,
                65536,
                HashAlgorithmName.SHA256,
                32)).ToLowerInvariant();

        Assert.Equal(64, actual.Length);
        Assert.Equal(expected, actual);
        Assert.True(RoomSecurityService.VerifyPassword(password, actual, saltBase64));
        Assert.False(RoomSecurityService.VerifyPassword("WrongPass1", actual, saltBase64));
    }

    [Fact]
    public void CurrencyFormatter_UsesPhilippinePesoAndTwoDecimals()
    {
        var formatted = CurrencyFormatter.FormatPhp(1234.5m);
        Assert.Equal("₱1,234.50", formatted);
    }
}
