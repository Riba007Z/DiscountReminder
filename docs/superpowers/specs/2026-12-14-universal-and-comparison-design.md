# Universal Tracking & Cross-Shop Comparison — Short Design

- **Goal:** Remove the manual shop dropdown so users can paste any webshop URL, and add a free **"See other options"** button showing the top 5 cheapest/highest-discount offers from other shops.
- **Universal tracking:** `ShopRegistry` routes `amazon.de` / `amzn.eu` / `amzn.to` to `AmazonDeShopProvider` and all other `http`/`https` URLs to `UniversalShopProvider` (extracting title, image, price, original price via `JSON-LD`, OpenGraph meta tags, and Microdata). `TrackedItem.ShopId` stores the site's normalized domain (e.g., `mediamarkt.de`).
- **Cross-shop comparison:** `BilligerComparisonService` queries `billiger.de` (free, no API key), parses `schema.org` `AggregateOffer` JSON-LD from the top matching `/pricelist/...` page, filters to in-stock offers, deduplicates per seller, and returns the top 5 cheapest offers with savings % relative to the tracked price plus a browser fallback URL.
