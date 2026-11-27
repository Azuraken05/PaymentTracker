using PaymentTracker.Core.Services;
using Xunit;

namespace PaymentTracker.Core.Tests;

public sealed class PaymentValidationHelperTests
{
    [Fact]
    public void CashPayment_AlwaysValidWithoutRefOrPhoto()
    {
        var (ok, err) = PaymentValidationHelper.ValidateOnlineProof("Cash", null, false, requireProofPhotoForOnline: true);
        Assert.True(ok);
        Assert.Null(err);
    }

    [Theory]
    [InlineData("GCash")]
    [InlineData("Maya")]
    [InlineData("GoTyme")]
    [InlineData("Bank Transfer")]
    [InlineData("Other Online")]
    public void OnlinePayment_ValidWithRefOnly_OrPhotoOnly_FailsWithNeither(string mode)
    {
        Assert.True(PaymentValidationHelper.ValidateOnlineProof(mode, "REF12345", false).IsValid);
        Assert.True(PaymentValidationHelper.ValidateOnlineProof(mode, null, true).IsValid);

        var neither = PaymentValidationHelper.ValidateOnlineProof(mode, "   ", false);
        Assert.False(neither.IsValid);
        Assert.Equal(PaymentValidationHelper.ErrorOnlineProofOrRefRequired, neither.Error);
    }

    [Fact]
    public void OnlinePayment_WhenRoomRequiresProofPhoto_RejectsRefOnly()
    {
        var res = PaymentValidationHelper.ValidateOnlineProof("GCash", "123456789", hasProofImage: false, requireProofPhotoForOnline: true);
        Assert.False(res.IsValid);
        Assert.Equal(PaymentValidationHelper.ErrorOnlineProofPhotoMandatory, res.Error);
    }

    [Fact]
    public void FormatReferenceDisplay_ShowsVerifiedViaProofPhoto_WhenNoRef()
    {
        var text = PaymentValidationHelper.FormatReferenceDisplay("GCash", "", hasProofImage: true);
        Assert.Equal("Verified via Proof Photo (No Ref #)", text);
    }

    [Theory]
    [InlineData(null, true, null)]
    [InlineData("", true, null)]
    [InlineData("123456", true, "02000123456")]
    [InlineData("02000654321", true, "02000654321")]
    [InlineData("12345", false, null)]
    [InlineData("0200012AB56", false, null)]
    public void StudentNumberValidation_MatchesSpec(string? input, bool expectedValid, string? expectedNormalized)
    {
        var (ok, norm, _) = PaymentValidationHelper.ValidateAndNormalizeStudentNumber(input);
        Assert.Equal(expectedValid, ok);
        Assert.Equal(expectedNormalized, norm);
    }
}
