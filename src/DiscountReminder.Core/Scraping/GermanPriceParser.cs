using System.Globalization;

namespace DiscountReminder.Core.Scraping;

public static class GermanPriceParser
{
    private static readonly CultureInfo GermanCulture = CultureInfo.GetCultureInfo("de-DE");

    public static int? TryParseToCents(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = raw
            .Replace("\u00A0", " ")
            .Replace("EUR", "", StringComparison.OrdinalIgnoreCase)
            .Replace("€", "")
            .Trim();

        if (cleaned.Length == 0 || cleaned.StartsWith('-'))
        {
            return null;
        }

        if (!decimal.TryParse(cleaned, NumberStyles.Number, GermanCulture, out var value) || value <= 0m)
        {
            return null;
        }

        return (int)Math.Round(value * 100m, 0, MidpointRounding.AwayFromZero);
    }
}
