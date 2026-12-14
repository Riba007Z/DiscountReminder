using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using Xunit;

namespace DiscountReminder.Core.Tests.Scraping;

public sealed class AmazonDeShopProviderTests
{
    private readonly AmazonDeShopProvider _provider = new(new HttpClient());

    [Theory]
    [InlineData("https://www.amazon.de/dp/B09XS7JWHH", "B09XS7JWHH")]
    [InlineData("https://www.amazon.de/Sony-WH-1000XM5-Kopfh%C3%B6rer/dp/B09XS7JWHH/ref=sr_1_1?qid=123", "B09XS7JWHH")]
    [InlineData("https://amazon.de/gp/product/B08N5WRWNW?th=1", "B08N5WRWNW")]
    [InlineData("https://m.amazon.de/gp/aw/d/B09XS7JWHH?psc=1", "B09XS7JWHH")]
    public void TryExtractExternalId_HandlesDpGpAndRefUrls(string url, string expectedAsin)
    {
        var asin = _provider.TryExtractExternalId(new Uri(url));
        Assert.Equal(expectedAsin, asin);
        Assert.Equal($"https://www.amazon.de/dp/{expectedAsin}", _provider.BuildCanonicalUrl(expectedAsin));
    }

    [Fact]
    public async Task ResolveFinalUriAsync_ShortAmznEuLink_ResolvesRedirectTarget()
    {
        var handler = new RedirectHandler("https://www.amazon.de/dp/B09XS7JWHH");
        var provider = new AmazonDeShopProvider(new HttpClient(handler));

        var resolved = await provider.ResolveFinalUriAsync(new Uri("https://amzn.eu/d/abc1234"));

        Assert.Equal("B09XS7JWHH", provider.TryExtractExternalId(resolved));
    }

    private sealed class RedirectHandler(string finalUrl) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                RequestMessage = new HttpRequestMessage(HttpMethod.Get, finalUrl)
            };
            return Task.FromResult(response);
        }
    }

    [Theory]
    [InlineData("https://www.amazon.de/dp/B09XS7JWHH", true)]
    [InlineData("https://amazon.de/gp/product/B09XS7JWHH", true)]
    [InlineData("https://www.amazon.com/dp/B09XS7JWHH", true)]
    [InlineData("https://www.amazon.co.uk/dp/B09XS7JWHH", true)]
    [InlineData("https://www.amazon.fr/dp/B09XS7JWHH", true)]
    [InlineData("https://www.amazon.it/dp/B09XS7JWHH", true)]
    [InlineData("https://www.amazon.es/dp/B09XS7JWHH", true)]
    [InlineData("https://www.amazon.nl/dp/B09XS7JWHH", true)]
    [InlineData("https://www.ebay.de/itm/123456", false)]
    public void CanHandleUrl_AcceptsGlobalAmazonAndRejectsOtherDomains(string url, bool expected)
    {
        Assert.Equal(expected, _provider.CanHandleUrl(new Uri(url)));
    }

    [Fact]
    public void ParseHtml_AmazonComUsdPrice_ExtractsUsdAndExactCents()
    {
        const string html = """
            <html><body>
              <span id="productTitle">Logitech MX Keys Mini</span>
              <img id="landingImage" src="https://m.media-amazon.com/images/I/mx.jpg" />
              <div id="corePriceDisplay_desktop_feature_div">
                <span class="a-price priceToPay"><span class="a-offscreen">$79.99</span></span>
                <span class="basisPrice"><span class="a-price a-text-price"><span class="a-offscreen">$99.99</span></span></span>
              </div>
            </body></html>
            """;

        var result = _provider.ParseHtml(html, "USD");

        Assert.True(result.IsSuccess);
        Assert.Equal(7999, result.CurrentPriceCents);
        Assert.Equal(9999, result.OriginalPriceCents);
        Assert.Equal(20, result.DiscountPercent);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public void ParseHtml_ExtractsTitleImageAndRegularPrice()
    {
        const string html = """
            <html><body>
              <span id="productTitle">  Keychron Q1 Mechanical Keyboard  </span>
              <img id="landingImage" data-old-hires="https://m.media-amazon.com/images/I/kb.jpg" src="https://m.media-amazon.com/images/I/small.jpg" />
              <div id="corePriceDisplay_desktop_feature_div">
                <span class="a-price"><span class="a-offscreen">199,99 €</span></span>
              </div>
            </body></html>
            """;

        var result = _provider.ParseHtml(html);

        Assert.True(result.IsSuccess);
        Assert.Equal("Keychron Q1 Mechanical Keyboard", result.Title);
        Assert.Equal("https://m.media-amazon.com/images/I/kb.jpg", result.ImageUrl);
        Assert.Equal(19999, result.CurrentPriceCents);
        Assert.Null(result.OriginalPriceCents);
        Assert.Null(result.DiscountPercent);
    }

    [Fact]
    public void ParseHtml_ExtractsDiscountedPriceOriginalPriceAndPercent()
    {
        const string html = """
            <html><body>
              <span id="productTitle">Sony WH-1000XM5</span>
              <img id="landingImage" src="https://m.media-amazon.com/images/I/sony.jpg" />
              <div id="corePriceDisplay_desktop_feature_div">
                <span class="savingsPercentage">-20%</span>
                <span class="a-price priceToPay"><span class="a-offscreen">279,00 €</span></span>
                <span class="basisPrice"><span class="a-price a-text-price"><span class="a-offscreen">349,00 €</span></span></span>
              </div>
            </body></html>
            """;

        var result = _provider.ParseHtml(html);

        Assert.True(result.IsSuccess);
        Assert.Equal(27900, result.CurrentPriceCents);
        Assert.Equal(34900, result.OriginalPriceCents);
        Assert.Equal(20, result.DiscountPercent);
    }

    [Fact]
    public void ParseHtml_EmptyPriceToPayOffscreen_FallsBackToWholeFractionAndApexValue()
    {
        const string html = """
            <html><body>
              <span id="productTitle">Logitech MX Keys Mini Wireless Keyboard</span>
              <img id="landingImage" src="https://m.media-amazon.com/images/I/mxkeys.jpg" />
              <div id="corePriceDisplay_desktop_feature_div">
                <span class="a-price priceToPay">
                  <span class="a-offscreen"> </span>
                  <span aria-hidden="true">
                    <span class="a-price-whole">78<span class="a-price-decimal">,</span></span>
                    <span class="a-price-fraction">30</span>
                    <span class="a-price-symbol">€</span>
                  </span>
                </span>
              </div>
            </body></html>
            """;

        var result = _provider.ParseHtml(html);

        Assert.True(result.IsSuccess);
        Assert.Equal("Logitech MX Keys Mini Wireless Keyboard", result.Title);
        Assert.Equal(7830, result.CurrentPriceCents);
    }

    [Fact]
    public void ParseHtml_DetectsCaptchaPage_ReturnsRateLimitedOrBlocked()
    {
        const string html = """
            <html><body>
              <form action="/errors/validateCaptcha">
                <input id="captchacharacters" name="field-keywords" />
              </form>
            </body></html>
            """;

        var result = _provider.ParseHtml(html);

        Assert.False(result.IsSuccess);
        Assert.Equal(FetchErrorKind.RateLimitedOrBlocked, result.ErrorKind);
    }

    [Fact]
    public void ParseHtml_OutOfStockPage_ReturnsUnavailable()
    {
        const string html = """
            <html><body>
              <span id="productTitle">Rare GPU</span>
              <div id="availability"><span>Derzeit nicht verfügbar.</span></div>
            </body></html>
            """;

        var result = _provider.ParseHtml(html);

        Assert.False(result.IsSuccess);
        Assert.Equal(FetchErrorKind.Unavailable, result.ErrorKind);
    }
}
