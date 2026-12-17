using DiscountReminder.Core.Models;

namespace DiscountReminder.Core.Services;

public enum DealVerdictKind
{
    TrackingStarted,
    BestPriceEver,
    GreatDeal,
    FairPrice,
    AboveAverage
}

public sealed record PriceStatsSummary(
    int? AllTimeLowCents,
    int? Average30DayCents,
    int? AllTimeHighCents,
    int? PercentVsAverage,
    DealVerdictKind Verdict,
    string VerdictLabel,
    string VerdictColorHex,
    string Currency)
{
    public string FormattedLow => CurrencyFormatter.FormatCents(AllTimeLowCents, Currency);
    public string FormattedAverage => CurrencyFormatter.FormatCents(Average30DayCents, Currency);
    public string FormattedHigh => CurrencyFormatter.FormatCents(AllTimeHighCents, Currency);
}

public static class PriceStatsCalculator
{
    public static PriceStatsSummary Compute(
        TrackedItem item,
        IReadOnlyList<PricePoint> history,
        DateOnly? today = null)
    {
        var currency = string.IsNullOrWhiteSpace(item.Currency) ? "EUR" : item.Currency;
        var current = item.CurrentPriceCents;

        if (history.Count == 0)
        {
            return new PriceStatsSummary(
                item.LowestPriceCents ?? current,
                current,
                current,
                null,
                DealVerdictKind.TrackingStarted,
                "Tracking started",
                "#9CA3AF",
                currency);
        }

        var low = history.Min(p => p.PriceCents);
        if (item.LowestPriceCents.HasValue && item.LowestPriceCents.Value < low)
        {
            low = item.LowestPriceCents.Value;
        }

        var high = history.Max(p => p.PriceCents);
        if (current.HasValue && current.Value > high)
        {
            high = current.Value;
        }

        var refDate = today ?? history[^1].RecordedDate;
        var cutoff = refDate.AddDays(-30);
        var last30 = history.Where(p => p.RecordedDate >= cutoff).ToList();
        var avgSource = last30.Count > 0 ? last30 : history;
        var avg = (int)Math.Round(avgSource.Average(p => p.PriceCents), MidpointRounding.AwayFromZero);

        if (history.Count < 2 || !current.HasValue || avg <= 0)
        {
            return new PriceStatsSummary(
                low,
                avg,
                high,
                null,
                DealVerdictKind.TrackingStarted,
                "Tracking started",
                "#9CA3AF",
                currency);
        }

        var pctVsAvg = (int)Math.Round((current.Value - avg) * 100.0 / avg, MidpointRounding.AwayFromZero);

        if (current.Value <= low && high > low)
        {
            return new PriceStatsSummary(
                low,
                avg,
                high,
                pctVsAvg,
                DealVerdictKind.BestPriceEver,
                pctVsAvg < 0 ? $"★ All-Time Low ({pctVsAvg}% vs avg)" : "★ All-Time Low",
                "#F59E0B",
                currency);
        }

        if (pctVsAvg <= -8)
        {
            return new PriceStatsSummary(
                low,
                avg,
                high,
                pctVsAvg,
                DealVerdictKind.GreatDeal,
                $"Great Deal ({pctVsAvg}% vs avg)",
                "#10B981",
                currency);
        }

        if (pctVsAvg >= 6)
        {
            return new PriceStatsSummary(
                low,
                avg,
                high,
                pctVsAvg,
                DealVerdictKind.AboveAverage,
                $"Above Avg (+{pctVsAvg}%)",
                "#F97316",
                currency);
        }

        return new PriceStatsSummary(
            low,
            avg,
            high,
            pctVsAvg,
            DealVerdictKind.FairPrice,
            "Fair Price",
            "#60A5FA",
            currency);
    }
}
