using DiscountReminder.Core.Models;
using DiscountReminder.Core.Services;
using Xunit;

namespace DiscountReminder.Core.Tests.Services;

public sealed class MultiSourceComparisonServiceTests
{
    [Fact]
    public void AggregateTop5Offers_MergesGlobalCurrenciesSortsByEurAndComputesSavings()
    {
        var rawOffers = new (string Seller, int PriceCents, string Currency, string Url)[]
        {
            ("Amazon.it", 6799, "EUR", "https://www.amazon.it/dp/B07W6HLJJT"),
            ("Amazon.com", 7200, "USD", "https://www.amazon.com/dp/B07W6HLJJT"), // ~6624 EUR cents -> #1 cheapest
            ("Amazon.co.uk", 6499, "GBP", "https://www.amazon.co.uk/dp/B07W6HLJJT"), // ~7604 EUR cents
            ("MediaMarkt", 7199, "EUR", "https://www.billiger.de/pricelist/1"),
            ("Alternate.de", 7299, "EUR", "https://www.alternate.de/product/1"),
            ("Cyberport", 7499, "EUR", "https://www.billiger.de/pricelist/1"),
            ("Amazon.it", 7999, "EUR", "https://www.amazon.it/dp/B07W6HLJJT") // duplicate seller, more expensive
        };

        var top5 = MultiSourceComparisonService.AggregateTop5Offers(rawOffers, referenceEurCents: 7830);

        Assert.Equal(5, top5.Count);
        Assert.Equal("Amazon.com", top5[0].SellerName);
        Assert.Equal("$72.00", top5[0].FormattedPrice);
        Assert.True(top5[0].IsCheaperThanTracked);

        Assert.Equal("Amazon.it", top5[1].SellerName);
        Assert.Equal(6799, top5[1].PriceCents);
        Assert.Equal(13, top5[1].SavingsPercentVsTracked);

        Assert.Equal("MediaMarkt", top5[2].SellerName);
        Assert.Equal("Alternate.de", top5[3].SellerName);
        Assert.Equal("Cyberport", top5[4].SellerName);
    }

    [Theory]
    [InlineData("SI", "Ceneje.si")]
    [InlineData("DE", "Idealo.de")]
    [InlineData("HR", "Nabava.net")]
    [InlineData("IT", "Trovaprezzi")]
    [InlineData("FR", "Idealo.fr")]
    [InlineData("GB", "PriceSpy UK")]
    [InlineData("US", "Best Buy")]
    public void RegionalComparisonCatalog_ReturnsLocalComparisonSitesForCountry(string region, string expectedFirstOrPresent)
    {
        var links = RegionalComparisonCatalog.GetQuickSearchLinks(region, "Logitech MX Keys Mini");
        Assert.Contains(links, l => l.Label == expectedFirstOrPresent);
    }
}
