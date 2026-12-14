using System.Globalization;
using DiscountReminder.Core.Models;

namespace DiscountReminder.Core.Services;

public static class RegionalComparisonCatalog
{
    public static IReadOnlyList<string> AvailableRegions { get; } =
    [
        "Auto", "SI", "DE", "AT", "HR", "IT", "FR", "GB", "US"
    ];

    public static string ResolveEffectiveRegion(string? configuredRegion)
    {
        if (!string.IsNullOrWhiteSpace(configuredRegion)
            && !string.Equals(configuredRegion, "Auto", StringComparison.OrdinalIgnoreCase))
        {
            return configuredRegion.Trim().ToUpperInvariant();
        }

        try
        {
            return RegionInfo.CurrentRegion.TwoLetterISORegionName.ToUpperInvariant();
        }
        catch
        {
            return "EU";
        }
    }

    public static IReadOnlyList<QuickSearchLink> GetQuickSearchLinks(string regionCode, string query)
    {
        var q = Uri.EscapeDataString(query);
        return regionCode.ToUpperInvariant() switch
        {
            "SI" =>
            [
                new("Ceneje.si", $"https://www.ceneje.si/Iskanje/Izdelki?q={q}"),
                new("BigBang.si", $"https://www.bigbang.si/izdelki/?search_q={q}"),
                new("Mimovrste", $"https://www.mimovrste.com/iskanje?s={q}"),
                new("eBay", $"https://www.ebay.de/sch/i.html?_nkw={q}&LH_BIN=1&_sop=15"),
                new("Google Shopping", $"https://www.google.si/search?tbm=shop&q={q}")
            ],
            "DE" or "AT" =>
            [
                new("Idealo.de", $"https://www.idealo.de/preisvergleich/MainSearchProductCategory.html?q={q}"),
                new("Geizhals", $"https://geizhals.eu/?fs={q}"),
                new("billiger.de", $"https://www.billiger.de/search?searchstring={q}"),
                new("eBay.de", $"https://www.ebay.de/sch/i.html?_nkw={q}&LH_BIN=1&_sop=15"),
                new("Google Shopping", $"https://www.google.de/search?tbm=shop&q={q}")
            ],
            "HR" =>
            [
                new("Nabava.net", $"https://www.nabava.net/search.php?q={q}"),
                new("Jeftinije.hr", $"https://www.jeftinije.hr/Trazenje/Proizvodi?q={q}"),
                new("eBay", $"https://www.ebay.de/sch/i.html?_nkw={q}&LH_BIN=1&_sop=15"),
                new("Google Shopping", $"https://www.google.hr/search?tbm=shop&q={q}")
            ],
            "IT" =>
            [
                new("Trovaprezzi", $"https://www.trovaprezzi.it/prezzo_{q}.aspx"),
                new("Idealo.it", $"https://www.idealo.it/risultati.html?q={q}"),
                new("eBay.it", $"https://www.ebay.it/sch/i.html?_nkw={q}&LH_BIN=1&_sop=15"),
                new("Google Shopping", $"https://www.google.it/search?tbm=shop&q={q}")
            ],
            "FR" =>
            [
                new("Idealo.fr", $"https://www.idealo.fr/prechcat.html?q={q}"),
                new("LeDénicheur", $"https://ledenicheur.fr/search?search={q}"),
                new("eBay.fr", $"https://www.ebay.fr/sch/i.html?_nkw={q}&LH_BIN=1&_sop=15"),
                new("Google Shopping", $"https://www.google.fr/search?tbm=shop&q={q}")
            ],
            "GB" or "UK" =>
            [
                new("PriceSpy UK", $"https://pricespy.co.uk/search?search={q}"),
                new("Idealo UK", $"https://www.idealo.co.uk/mscat.html?q={q}"),
                new("eBay UK", $"https://www.ebay.co.uk/sch/i.html?_nkw={q}&LH_BIN=1&_sop=15"),
                new("Google Shopping", $"https://www.google.co.uk/search?tbm=shop&q={q}")
            ],
            "US" =>
            [
                new("Google Shopping", $"https://www.google.com/search?tbm=shop&q={q}"),
                new("eBay", $"https://www.ebay.com/sch/i.html?_nkw={q}&LH_BIN=1&_sop=15"),
                new("Best Buy", $"https://www.bestbuy.com/site/searchpage.jsp?st={q}"),
                new("Walmart", $"https://www.walmart.com/search?q={q}")
            ],
            _ =>
            [
                new("Google Shopping", $"https://www.google.com/search?tbm=shop&q={q}"),
                new("eBay", $"https://www.ebay.com/sch/i.html?_nkw={q}&LH_BIN=1&_sop=15"),
                new("Geizhals EU", $"https://geizhals.eu/?fs={q}"),
                new("billiger.de", $"https://www.billiger.de/search?searchstring={q}")
            ]
        };
    }
}
