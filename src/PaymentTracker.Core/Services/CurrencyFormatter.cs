using System.Globalization;

namespace PaymentTracker.Core.Services;

public static class CurrencyFormatter
{
    public static readonly CultureInfo PhCulture = new("en-PH");

    public static string FormatPhp(decimal amount) =>
        amount.ToString("₱#,##0.00", PhCulture);

    public static string FormatDateTime(long utcTicks)
    {
        if (utcTicks <= 0)
        {
            return "—";
        }
        var local = new DateTime(utcTicks, DateTimeKind.Utc).ToLocalTime();
        return local.ToString("MMM dd, yyyy h:mm tt", CultureInfo.InvariantCulture);
    }

    public static string FormatShortDate(long utcTicks)
    {
        if (utcTicks <= 0)
        {
            return "—";
        }
        var local = new DateTime(utcTicks, DateTimeKind.Utc).ToLocalTime();
        return local.ToString("MMM dd, yyyy", CultureInfo.InvariantCulture);
    }
}
