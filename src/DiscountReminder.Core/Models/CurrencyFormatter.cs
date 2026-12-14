using System.Globalization;

namespace DiscountReminder.Core.Models;

public static class CurrencyFormatter
{
    private static readonly CultureInfo DeCulture = CultureInfo.GetCultureInfo("de-DE");
    private static readonly CultureInfo UsCulture = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo UkCulture = CultureInfo.GetCultureInfo("en-GB");

    public static string FormatCents(int? cents, string? currency = "EUR")
    {
        if (!cents.HasValue)
        {
            return "—";
        }

        var amount = cents.Value / 100.0m;
        return (currency?.Trim().ToUpperInvariant()) switch
        {
            "USD" => amount.ToString("C2", UsCulture),
            "GBP" => amount.ToString("C2", UkCulture),
            "CAD" => $"CA${amount:N2}",
            "AUD" => $"A${amount:N2}",
            "PLN" => $"{amount:N2} zł",
            "SEK" => $"{amount:N2} kr",
            "JPY" => $"¥{Math.Round(amount, 0):N0}",
            _ => amount.ToString("C2", DeCulture)
        };
    }

    public static int ToApproxEurCents(int cents, string? currency)
    {
        var factor = (currency?.Trim().ToUpperInvariant()) switch
        {
            "USD" => 0.92,
            "GBP" => 1.17,
            "CAD" => 0.68,
            "AUD" => 0.61,
            "PLN" => 0.23,
            "SEK" => 0.088,
            "JPY" => 0.0062,
            _ => 1.0
        };

        return (int)Math.Round(cents * factor, 0, MidpointRounding.AwayFromZero);
    }
}
