using DiscountReminder.Core.Scraping;
using Xunit;

namespace DiscountReminder.Core.Tests.Scraping;

public sealed class GermanPriceParserTests
{
    [Theory]
    [InlineData("1.299,99 €", 129999)]
    [InlineData("29,99€", 2999)]
    [InlineData("€\u00A09,50", 950)]
    [InlineData("279,00", 27900)]
    [InlineData("EUR 49,95", 4995)]
    public void TryParseToCents_ValidGermanPrices_ReturnsExactCents(string raw, int expectedCents)
    {
        var result = GermanPriceParser.TryParseToCents(raw);
        Assert.Equal(expectedCents, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Currently unavailable")]
    [InlineData("-10,00 €")]
    public void TryParseToCents_InvalidOrMissing_ReturnsNull(string? raw)
    {
        var result = GermanPriceParser.TryParseToCents(raw);
        Assert.Null(result);
    }
}
