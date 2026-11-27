using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using Xunit;

namespace PaymentTracker.Core.Tests;

public sealed class DuplicatePaymentGuardTests
{
    private static Payment MakePayment(
        string id,
        string receiptNo,
        string sectionId = "sec-1",
        string first = "Juan",
        string last = "Dela Cruz",
        string? studentNo = "02000123456",
        string purpose = "Field Trip",
        decimal amount = 250m,
        decimal remaining = 0m,
        PaymentStatus status = PaymentStatus.Paid) => new()
        {
            Id = id,
            ReceiptNo = receiptNo,
            SectionId = sectionId,
            FirstName = first,
            LastName = last,
            StudentNumber = studentNo,
            Purpose = purpose,
            Amount = amount,
            AmountDue = amount + remaining,
            RemainingBalance = remaining,
            Status = status
        };

    [Fact]
    public void NormalizesWhitespaceAndCase_AndDetectsDuplicateByName()
    {
        var existing = MakePayment("p1", "RCP-20261127-AAAAAA", studentNo: null);
        var result = DuplicatePaymentGuard.CheckDuplicate(
            [existing],
            "sec-1",
            studentNumber: null,
            firstName: "  juan  ",
            lastName: "DELA   cruz ",
            purpose: "Field Trip",
            targetFeeAmount: 250m);

        Assert.True(result.HasDuplicate);
        Assert.False(result.IsPartialPayment);
        Assert.Equal("RCP-20261127-AAAAAA", result.ExistingPayment?.ReceiptNo);
    }

    [Fact]
    public void DetectsDuplicateByStudentNumber_EvenIfNameDiffers()
    {
        var existing = MakePayment("p1", "RCP-1", first: "Maria", last: "Santos", studentNo: "02000654321");
        var result = DuplicatePaymentGuard.CheckDuplicate(
            [existing],
            "sec-1",
            studentNumber: "02000654321",
            firstName: "Ma.",
            lastName: "Santos",
            purpose: "Event Fee",
            targetFeeAmount: 100m);

        Assert.True(result.HasDuplicate);
    }

    [Fact]
    public void VariableFeeFolder_AllowsDifferentPurpose_BlocksSamePurpose()
    {
        var existing = MakePayment("p1", "RCP-1", purpose: "Uniform Size M");

        var diffPurpose = DuplicatePaymentGuard.CheckDuplicate(
            [existing], "sec-1", "02000123456", "Juan", "Dela Cruz", "ID Lanyard", targetFeeAmount: 0m);
        Assert.False(diffPurpose.HasDuplicate);

        var samePurpose = DuplicatePaymentGuard.CheckDuplicate(
            [existing], "sec-1", "02000123456", "Juan", "Dela Cruz", "  uniform   size m ", targetFeeAmount: 0m);
        Assert.True(samePurpose.HasDuplicate);
    }

    [Fact]
    public void PartialPayment_IsFlaggedAsPartial()
    {
        var existing = MakePayment("p1", "RCP-1", amount: 100m, remaining: 150m, status: PaymentStatus.Partial);
        var result = DuplicatePaymentGuard.CheckDuplicate(
            [existing], "sec-1", "02000123456", "Juan", "Dela Cruz", "Fee", targetFeeAmount: 250m);

        Assert.True(result.HasDuplicate);
        Assert.True(result.IsPartialPayment);
    }

    [Fact]
    public void VoidedPayment_ReleasesDuplicateLock()
    {
        var voided = MakePayment("p1", "RCP-1", status: PaymentStatus.Voided);
        var result = DuplicatePaymentGuard.CheckDuplicate(
            [voided], "sec-1", "02000123456", "Juan", "Dela Cruz", "Fee", targetFeeAmount: 250m);

        Assert.False(result.HasDuplicate);
    }

    [Fact]
    public void EditingReceipt_ExcludesSelfFromDuplicateCheck()
    {
        var existing = MakePayment("p1", "RCP-1");
        var result = DuplicatePaymentGuard.CheckDuplicate(
            [existing],
            "sec-1",
            "02000123456",
            "Juan",
            "Dela Cruz",
            "Field Trip",
            targetFeeAmount: 250m,
            excludePaymentId: "p1",
            excludeReceiptNo: "RCP-1");

        Assert.False(result.HasDuplicate);
    }
}
