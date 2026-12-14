namespace DiscountReminder.Core.Models;

public sealed record ProductSearchCandidate(
    string Title,
    string Url,
    string SourceName,
    string? ImageUrl,
    int? PriceCents,
    string Currency,
    double MatchScore)
{
    public string FormattedPrice => CurrencyFormatter.FormatCents(PriceCents, Currency);
}
