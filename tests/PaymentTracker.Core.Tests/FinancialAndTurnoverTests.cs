using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using Xunit;

namespace PaymentTracker.Core.Tests;

public sealed class FinancialAndTurnoverTests
{
    [Fact]
    public void SectionFinancialCalculator_ComputesDirectMergedAndNet()
    {
        var parent = new Section { Id = "p1", RoomId = "r1", Name = "BSIT 3A" };
        var childMerged = new Section { Id = "c1", RoomId = "r1", ParentSectionId = "p1", Name = "Uniforms", MergeGrossToParent = true };
        var childSeparate = new Section { Id = "c2", RoomId = "r1", ParentSectionId = "p1", Name = "Trip", MergeGrossToParent = false };

        var payments = new List<Payment>
        {
            new() { SectionId = "p1", Amount = 500m, Status = PaymentStatus.Paid },
            new() { SectionId = "p1", Amount = 250m, Status = PaymentStatus.Partial },
            new() { SectionId = "p1", Amount = 999m, Status = PaymentStatus.Voided }, // ignored
            new() { SectionId = "c1", Amount = 300m, Status = PaymentStatus.Paid },
            new() { SectionId = "c2", Amount = 400m, Status = PaymentStatus.Paid } // not merged
        };

        var expenses = new List<Expense>
        {
            new() { SectionId = "p1", Amount = 120m, Status = ExpenseStatus.Active },
            new() { SectionId = "p1", Amount = 500m, Status = ExpenseStatus.Voided } // ignored
        };

        var summary = SectionFinancialCalculator.CalculateSummary(parent, [parent, childMerged, childSeparate], payments, expenses);

        Assert.Equal(750m, summary.DirectGrossCollected);
        Assert.Equal(300m, summary.MergedSubfolderGross);
        Assert.Equal(1050m, summary.TotalGrossCollected);
        Assert.Equal(120m, summary.TotalExpenses);
        Assert.Equal(930m, summary.NetBalance);
        Assert.Equal(1, summary.MergedSubfolderCount);
    }

    [Fact]
    public void CashTurnoverService_CalculatesDenominationSumAndCashOnHand()
    {
        var counts = CashTurnoverService.CreateEmptyCounts();
        counts.First(c => c.Key == "B1000").Quantity = 2; // 2000
        counts.First(c => c.Key == "B500").Quantity = 1;  // 500
        counts.First(c => c.Key == "C10").Quantity = 5;   // 50
        Assert.Equal(2550m, CashTurnoverService.SumDenominations(counts));

        var payments = new List<Payment>
        {
            new() { RoomId = "r1", ActorUserId = "u1", PaymentMode = "Cash", Amount = 3000m, Status = PaymentStatus.Paid },
            new() { RoomId = "r1", ActorUserId = "u1", PaymentMode = "GCash", Amount = 1500m, Status = PaymentStatus.Paid },
            new() { RoomId = "r1", ActorUserId = "u1", PaymentMode = "Cash", Amount = 400m, Status = PaymentStatus.Voided }
        };
        var expenses = new List<Expense>
        {
            new() { RoomId = "r1", ActorUserId = "u1", PaidFromCash = true, Amount = 400m, Status = ExpenseStatus.Active },
            new() { RoomId = "r1", ActorUserId = "u1", PaidFromCash = false, Amount = 200m, Status = ExpenseStatus.Active }
        };
        var turnovers = new List<CashTurnover>
        {
            new() { RoomId = "r1", CollectorId = "u1", CountedAmount = 500m, Status = TurnoverStatus.Confirmed }
        };

        var cashOnHand = CashTurnoverService.CalculateCollectorCashOnHand("r1", "u1", payments, expenses, turnovers);
        Assert.Equal(2100m, cashOnHand); // 3000 - 400 - 500
    }
}
