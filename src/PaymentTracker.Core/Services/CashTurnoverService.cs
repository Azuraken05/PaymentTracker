using System.Text.Json;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;

namespace PaymentTracker.Core.Services;

public sealed record DenominationSpec(string Key, string Label, decimal Value, bool IsCoin);

public sealed class DenominationCount
{
    public string Key { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public decimal Value { get; init; }
    public bool IsCoin { get; init; }
    public int Quantity { get; set; }
    public decimal Subtotal => Value * Quantity;
}

public static class CashTurnoverService
{
    public static readonly IReadOnlyList<DenominationSpec> StandardDenominations =
    [
        new("B1000", "₱1,000 Bill", 1000m, false),
        new("B500", "₱500 Bill", 500m, false),
        new("B200", "₱200 Bill", 200m, false),
        new("B100", "₱100 Bill", 100m, false),
        new("B50", "₱50 Bill", 50m, false),
        new("B20", "₱20 Bill", 20m, false),
        new("C20", "₱20 Coin", 20m, true),
        new("C10", "₱10 Coin", 10m, true),
        new("C5", "₱5 Coin", 5m, true),
        new("C1", "₱1 Coin", 1m, true)
    ];

    public static List<DenominationCount> CreateEmptyCounts() =>
        StandardDenominations
            .Select(d => new DenominationCount
            {
                Key = d.Key,
                Label = d.Label,
                Value = d.Value,
                IsCoin = d.IsCoin,
                Quantity = 0
            })
            .ToList();

    public static decimal SumDenominations(IEnumerable<DenominationCount> counts) =>
        counts.Sum(c => c.Subtotal);

    public static string SerializeDenominations(IEnumerable<DenominationCount> counts)
    {
        var dict = counts.Where(c => c.Quantity > 0).ToDictionary(c => c.Key, c => c.Quantity);
        return JsonSerializer.Serialize(dict);
    }

    public static List<DenominationCount> DeserializeDenominations(string? json)
    {
        var list = CreateEmptyCounts();
        if (string.IsNullOrWhiteSpace(json))
        {
            return list;
        }
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, int>>(json);
            if (dict is null) return list;
            foreach (var item in list)
            {
                if (dict.TryGetValue(item.Key, out var qty))
                {
                    item.Quantity = Math.Max(0, qty);
                }
            }
        }
        catch
        {
            // Ignore malformed JSON and return zeroed counts.
        }
        return list;
    }

    /// <summary>
    /// Cash on hand = cash payments recorded - cash expenses (PaidFromCash) - cash disbursements released - cash already turned over.
    /// </summary>
    public static decimal CalculateCollectorCashOnHand(
        string roomId,
        string userId,
        IEnumerable<Payment> payments,
        IEnumerable<Expense> expenses,
        IEnumerable<CashTurnover> turnovers,
        IEnumerable<Disbursement>? disbursements = null)
    {
        var cashIn = payments
            .Where(p => !p.IsDeleted &&
                        !p.IsVoided &&
                        string.Equals(p.RoomId, roomId, StringComparison.Ordinal) &&
                        string.Equals(p.ActorUserId, userId, StringComparison.Ordinal) &&
                        PaymentValidationHelper.IsCash(p.PaymentMode))
            .Sum(p => p.Amount);

        var cashOutExpenses = expenses
            .Where(e => !e.IsDeleted &&
                        !e.IsVoided &&
                        e.PaidFromCash &&
                        string.Equals(e.RoomId, roomId, StringComparison.Ordinal) &&
                        string.Equals(e.ActorUserId, userId, StringComparison.Ordinal))
            .Sum(e => e.Amount);

        var cashOutDisbursements = (disbursements ?? [])
            .Where(d => d.IsActiveRelease &&
                        string.Equals(d.RoomId, roomId, StringComparison.Ordinal) &&
                        string.Equals(d.ActorUserId, userId, StringComparison.Ordinal) &&
                        PaymentValidationHelper.IsCash(d.PaymentMode))
            .Sum(d => d.Amount);

        var turnedOver = turnovers
            .Where(t => !t.IsDeleted &&
                        string.Equals(t.RoomId, roomId, StringComparison.Ordinal) &&
                        string.Equals(t.CollectorId, userId, StringComparison.Ordinal) &&
                        (t.Status == TurnoverStatus.Submitted || t.Status == TurnoverStatus.Confirmed))
            .Sum(t => t.CountedAmount);

        return cashIn - cashOutExpenses - cashOutDisbursements - turnedOver;
    }

    public static decimal CalculateRoomCashOnHand(
        string roomId,
        IEnumerable<Payment> payments,
        IEnumerable<Expense> expenses,
        IEnumerable<Disbursement>? disbursements = null)
    {
        var cashIn = payments
            .Where(p => !p.IsDeleted &&
                        !p.IsVoided &&
                        string.Equals(p.RoomId, roomId, StringComparison.Ordinal) &&
                        PaymentValidationHelper.IsCash(p.PaymentMode))
            .Sum(p => p.Amount);

        var cashOutExpenses = expenses
            .Where(e => !e.IsDeleted &&
                        !e.IsVoided &&
                        e.PaidFromCash &&
                        string.Equals(e.RoomId, roomId, StringComparison.Ordinal))
            .Sum(e => e.Amount);

        var cashOutDisbursements = (disbursements ?? [])
            .Where(d => d.IsActiveRelease &&
                        string.Equals(d.RoomId, roomId, StringComparison.Ordinal) &&
                        PaymentValidationHelper.IsCash(d.PaymentMode))
            .Sum(d => d.Amount);

        return cashIn - cashOutExpenses - cashOutDisbursements;
    }

    public static IReadOnlyList<Payment> GetUnturnedCashPaymentsForCollector(
        string roomId,
        string collectorId,
        IEnumerable<Payment> payments)
    {
        return payments
            .Where(p => !p.IsDeleted &&
                        !p.IsVoided &&
                        string.Equals(p.RoomId, roomId, StringComparison.Ordinal) &&
                        string.Equals(p.ActorUserId, collectorId, StringComparison.Ordinal) &&
                        PaymentValidationHelper.IsCash(p.PaymentMode) &&
                        string.IsNullOrWhiteSpace(p.TurnoverId))
            .OrderBy(p => p.CreatedAt)
            .ToList();
    }
}
