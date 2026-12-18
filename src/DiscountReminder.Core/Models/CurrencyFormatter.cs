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

    private static double _eurToUsd = 1.08;
    private static double _eurToGbp = 0.85;

    public static void UpdateLiveRates(double eurToUsd, double eurToGbp)
    {
        if (eurToUsd is > 0.5 and < 2.5) _eurToUsd = eurToUsd;
        if (eurToGbp is > 0.4 and < 2.0) _eurToGbp = eurToGbp;
    }

    public static int ToApproxEurCents(int cents, string? currency)
    {
        var factor = (currency?.Trim().ToUpperInvariant()) switch
        {
            "USD" => 1.0 / _eurToUsd,
            "GBP" => 1.0 / _eurToGbp,
            "CAD" => 0.68,
            "AUD" => 0.61,
            "PLN" => 0.23,
            "SEK" => 0.088,
            "JPY" => 0.0062,
            _ => 1.0
        };

        return (int)Math.Round(cents * factor, 0, MidpointRounding.AwayFromZero);
    }

    public static int ConvertCents(int cents, string? fromCurrency, string? toCurrency)
    {
        var from = string.IsNullOrWhiteSpace(fromCurrency) ? "EUR" : fromCurrency.Trim().ToUpperInvariant();
        var to = string.IsNullOrWhiteSpace(toCurrency) ? "EUR" : toCurrency.Trim().ToUpperInvariant();
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            return cents;
        }

        var eurCents = ToApproxEurCents(cents, from);
        return to switch
        {
            "USD" => (int)Math.Round(eurCents * _eurToUsd, 0, MidpointRounding.AwayFromZero),
            "GBP" => (int)Math.Round(eurCents * _eurToGbp, 0, MidpointRounding.AwayFromZero),
            _ => eurCents
        };
    }
}
