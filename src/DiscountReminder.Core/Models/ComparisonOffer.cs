namespace DiscountReminder.Core.Models;

public sealed record ComparisonOffer(
    int Rank,
    string SellerName,
    int PriceCents,
    string Currency,
    int? SavingsPercentVsTracked,
    int? SavingsCentsVsTracked,
    string OfferPageUrl)
{
    public bool IsCheaperThanTracked => SavingsCentsVsTracked.HasValue && SavingsCentsVsTracked.Value > 0;
    public string FormattedPrice => CurrencyFormatter.FormatCents(PriceCents, Currency);
}

public sealed record QuickSearchLink(string Label, string Url);

public sealed record ComparisonSearchResult(
    bool IsSuccess,
    string? MatchedProductName,
    int TotalOffersFound,
    IReadOnlyList<ComparisonOffer> TopOffers,
    string ComparisonPageUrl,
    string? ErrorMessage,
    IReadOnlyList<QuickSearchLink>? QuickSearchLinks = null);
