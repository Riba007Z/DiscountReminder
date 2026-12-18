import Foundation

public enum RegionalComparisonCatalog {
    public static let availableRegions: [String] = [
        "Auto", "SI", "DE", "AT", "HR", "IT", "FR", "GB", "US"
    ]

    public static func resolveEffectiveRegion(_ configuredRegion: String?) -> String {
        if let configuredRegion {
            let trimmed = configuredRegion.trimmingCharacters(in: .whitespacesAndNewlines)
            if !trimmed.isEmpty && trimmed.caseInsensitiveCompare("Auto") != .orderedSame {
                return trimmed.uppercased()
            }
        }
        return Locale.current.region?.identifier.uppercased() ?? "EU"
    }

    public static func getQuickSearchLinks(
        regionCode: String,
        query: String,
        category: ProductCategory = .all
    ) -> [QuickSearchLink] {
        let q = query.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? query
        let region = resolveEffectiveRegion(regionCode)
        var links: [QuickSearchLink] = []

        if category == .sports {
            links.append(QuickSearchLink(label: "Sport Conrad", url: "https://www.sport-conrad.com/en/search/?q=\(q)"))
            links.append(QuickSearchLink(label: "Evo.com", url: "https://www.evo.com/shop?text=\(q)"))
            links.append(QuickSearchLink(label: "Backcountry.com", url: "https://www.backcountry.com/Store/catalog/search.jsp?q=\(q)"))
            links.append(QuickSearchLink(
                label: "Intersport",
                url: region == "SI"
                    ? "https://www.intersport.si/catalogsearch/result/?q=\(q)"
                    : "https://www.intersport.de/search/?q=\(q)"
            ))
            links.append(QuickSearchLink(
                label: "Decathlon",
                url: region == "SI"
                    ? "https://www.decathlon.si/search?Ntt=\(q)"
                    : "https://www.decathlon.de/search?Ntt=\(q)"
            ))
            links.append(QuickSearchLink(label: "Blue Tomato", url: "https://www.blue-tomato.com/en-GB/products/?q=\(q)"))
            if region == "SI" {
                links.append(QuickSearchLink(label: "Ceneje.si", url: "https://www.ceneje.si/Iskanje/Izdelki?q=\(q)"))
            }
            return links
        }

        if category == .audio {
            links.append(QuickSearchLink(label: "Amazon.com", url: "https://www.amazon.com/s?k=\(q)"))
            links.append(QuickSearchLink(label: "ShenzhenAudio", url: "https://shenzhenaudio.com/search?q=\(q)"))
            links.append(QuickSearchLink(label: "Linsoul", url: "https://www.linsoul.com/search?q=\(q)"))
            links.append(QuickSearchLink(label: "Thomann", url: "https://www.thomann.de/intl/search_dir.html?sw=\(q)"))
            if region == "SI" {
                links.append(QuickSearchLink(label: "Ceneje.si", url: "https://www.ceneje.si/Iskanje/Izdelki?q=\(q)"))
                links.append(QuickSearchLink(label: "BigBang.si", url: "https://www.bigbang.si/izdelki/?search_q=\(q)"))
            } else {
                links.append(QuickSearchLink(label: "Google Shopping", url: "https://www.google.com/search?tbm=shop&q=\(q)"))
            }
            return links
        }

        if category == .tech || category == .gaming {
            if region == "SI" {
                links.append(QuickSearchLink(label: "Ceneje.si", url: "https://www.ceneje.si/Iskanje/Izdelki?q=\(q)"))
                links.append(QuickSearchLink(label: "BigBang.si", url: "https://www.bigbang.si/izdelki/?search_q=\(q)"))
                links.append(QuickSearchLink(label: "Mimovrste", url: "https://www.mimovrste.com/iskanje?s=\(q)"))
            }
            links.append(QuickSearchLink(label: "Amazon.com", url: "https://www.amazon.com/s?k=\(q)"))
            links.append(QuickSearchLink(label: "Newegg.com", url: "https://www.newegg.com/p/pl?d=\(q)"))
            links.append(QuickSearchLink(label: "eBay.com", url: "https://www.ebay.com/sch/i.html?_nkw=\(q)&LH_BIN=1&_sop=15"))
            links.append(QuickSearchLink(label: "Google Shopping", url: "https://www.google.com/search?tbm=shop&q=\(q)"))
            return links
        }

        switch region {
        case "SI":
            return [
                QuickSearchLink(label: "Ceneje.si", url: "https://www.ceneje.si/Iskanje/Izdelki?q=\(q)"),
                QuickSearchLink(label: "BigBang.si", url: "https://www.bigbang.si/izdelki/?search_q=\(q)"),
                QuickSearchLink(label: "Mimovrste", url: "https://www.mimovrste.com/iskanje?s=\(q)"),
                QuickSearchLink(label: "eBay", url: "https://www.ebay.de/sch/i.html?_nkw=\(q)&LH_BIN=1&_sop=15"),
                QuickSearchLink(label: "Google Shopping", url: "https://www.google.si/search?tbm=shop&q=\(q)")
            ]
        case "DE", "AT":
            return [
                QuickSearchLink(label: "Idealo.de", url: "https://www.idealo.de/preisvergleich/MainSearchProductCategory.html?q=\(q)"),
                QuickSearchLink(label: "Geizhals", url: "https://geizhals.eu/?fs=\(q)"),
                QuickSearchLink(label: "billiger.de", url: "https://www.billiger.de/search?searchstring=\(q)"),
                QuickSearchLink(label: "eBay.de", url: "https://www.ebay.de/sch/i.html?_nkw=\(q)&LH_BIN=1&_sop=15"),
                QuickSearchLink(label: "Google Shopping", url: "https://www.google.de/search?tbm=shop&q=\(q)")
            ]
        case "HR":
            return [
                QuickSearchLink(label: "Nabava.net", url: "https://www.nabava.net/search.php?q=\(q)"),
                QuickSearchLink(label: "Jeftinije.hr", url: "https://www.jeftinije.hr/Trazenje/Proizvodi?q=\(q)"),
                QuickSearchLink(label: "eBay", url: "https://www.ebay.de/sch/i.html?_nkw=\(q)&LH_BIN=1&_sop=15"),
                QuickSearchLink(label: "Google Shopping", url: "https://www.google.hr/search?tbm=shop&q=\(q)")
            ]
        case "IT":
            return [
                QuickSearchLink(label: "Trovaprezzi", url: "https://www.trovaprezzi.it/prezzo_\(q).aspx"),
                QuickSearchLink(label: "Idealo.it", url: "https://www.idealo.it/risultati.html?q=\(q)"),
                QuickSearchLink(label: "eBay.it", url: "https://www.ebay.it/sch/i.html?_nkw=\(q)&LH_BIN=1&_sop=15"),
                QuickSearchLink(label: "Google Shopping", url: "https://www.google.it/search?tbm=shop&q=\(q)")
            ]
        case "FR":
            return [
                QuickSearchLink(label: "Idealo.fr", url: "https://www.idealo.fr/prechcat.html?q=\(q)"),
                QuickSearchLink(label: "LeDénicheur", url: "https://ledenicheur.fr/search?search=\(q)"),
                QuickSearchLink(label: "eBay.fr", url: "https://www.ebay.fr/sch/i.html?_nkw=\(q)&LH_BIN=1&_sop=15"),
                QuickSearchLink(label: "Google Shopping", url: "https://www.google.fr/search?tbm=shop&q=\(q)")
            ]
        case "GB", "UK":
            return [
                QuickSearchLink(label: "PriceSpy UK", url: "https://pricespy.co.uk/search?search=\(q)"),
                QuickSearchLink(label: "Idealo UK", url: "https://www.idealo.co.uk/mscat.html?q=\(q)"),
                QuickSearchLink(label: "eBay UK", url: "https://www.ebay.co.uk/sch/i.html?_nkw=\(q)&LH_BIN=1&_sop=15"),
                QuickSearchLink(label: "Google Shopping", url: "https://www.google.co.uk/search?tbm=shop&q=\(q)")
            ]
        case "US":
            return [
                QuickSearchLink(label: "Google Shopping", url: "https://www.google.com/search?tbm=shop&q=\(q)"),
                QuickSearchLink(label: "eBay", url: "https://www.ebay.com/sch/i.html?_nkw=\(q)&LH_BIN=1&_sop=15"),
                QuickSearchLink(label: "Best Buy", url: "https://www.bestbuy.com/site/searchpage.jsp?st=\(q)"),
                QuickSearchLink(label: "Walmart", url: "https://www.walmart.com/search?q=\(q)")
            ]
        default:
            return [
                QuickSearchLink(label: "Google Shopping", url: "https://www.google.com/search?tbm=shop&q=\(q)"),
                QuickSearchLink(label: "eBay", url: "https://www.ebay.com/sch/i.html?_nkw=\(q)&LH_BIN=1&_sop=15"),
                QuickSearchLink(label: "Geizhals EU", url: "https://geizhals.eu/?fs=\(q)"),
                QuickSearchLink(label: "billiger.de", url: "https://www.billiger.de/search?searchstring=\(q)")
            ]
        }
    }

    public static func getUsedMarketplaceLinks(regionCode: String, query: String) -> [QuickSearchLink] {
        let q = query.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? query
        let region = resolveEffectiveRegion(regionCode)
        var links: [QuickSearchLink] = []
        if region == "SI" {
            links.append(QuickSearchLink(label: "Bolha.com", url: "https://www.bolha.com/?ctl=search_ads&keywords=\(q)"))
        }
        if region == "DE" || region == "AT" {
            links.append(QuickSearchLink(label: "Kleinanzeigen", url: "https://www.kleinanzeigen.de/s-\(q)/k0"))
        }
        links.append(QuickSearchLink(label: "eBay (Used)", url: "https://www.ebay.com/sch/i.html?_nkw=\(q)&LH_ItemCondition=3000"))
        return links
    }
}
