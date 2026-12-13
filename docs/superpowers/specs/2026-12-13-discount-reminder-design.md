# DiscountReminder — Design Specification

## Refined Project Prompt
Build **DiscountReminder**, a lightweight, modern Windows 11 system-tray utility in **C# / .NET 10 (WPF + WPF-UI)** that sits in the taskbar overflow (`^` notification area) and opens a compact Fluent-styled flyout window right above the taskbar. Users select a webshop (starting with `amazon.de`, architected for easy future shops), paste a product URL, and view the product's title, image, current price, active discount (if any), and an interactive locally-recorded price-history graph. Saved wishlist items live in a quick-access sidebar inside the flyout, prices are recorded daily in a local SQLite database, and native Windows toast notifications alert the user whenever a tracked item goes on sale—with a highlighted alert when it hits a new recorded historical low.

---

## 1. Intent & Why
The user wants a frictionless, always-available personal price tracker on Windows without paying for third-party tracking APIs or keeping browser tabs open. Clicking the system tray icon should immediately reveal their wishlist, current deals, and price trends in a clean, modern interface. The user also wants to learn along the way—understanding the important architectural parts and modern libraries used.

---

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
- **System-tray flyout experience:** Lives in the Windows taskbar notification area (`^`); left-clicking opens a compact, modern flyout positioned cleanly above the bottom-right taskbar (and closes/hides when clicking outside or pressing `Esc`, without exiting the app). Right-click tray menu offers `Open`, `Check Prices Now`, `Start with Windows` toggle, and `Exit`.
- **Extensible shop selector:** Shop picker dropdown/pills when adding an item, starting with `amazon.de`, backed by a clean `IShopProvider` abstraction so adding more shops later requires no UI or storage rewrite.
- **Product card & details:** Displays product title, thumbnail image, current price (formatted in EUR), original/list price and discount percentage badge when discounted, lowest recorded price badge, last-checked timestamp, and quick actions (Open in browser, Refresh price, Remove).
- **Wishlist sidebar:** Persistent left sidebar inside the flyout listing all tracked items (thumbnail, short name, current price, discount/low indicator) for instant switching.
- **Own daily price-history graph:** Records price snapshots locally in SQLite every day (and on add/manual refresh) and renders a smooth, modern interactive line chart using `LiveCharts2`.
- **Sale & historical-low notifications:** Sends native Windows toast notifications AND records alerts in an in-app **Notifications dropdown** (bell icon in the flyout header) with an **unread notification count badge** shown on both the system tray icon and the header bell whenever a tracked item drops in price—with special emphasis when it hits a new recorded historical low.
- **Minimal Settings popover:** Lets the user adjust the check interval (default: **once per day / 24h**), theme (System / Dark / Light), "Start with Windows", and "Notify only on historical low".
- **Modern look:** Windows 11 Fluent Design (dark/light theme following system theme, rounded cards, crisp typography, smooth chart styling).

### Non-Goals
- No third-party paid price-history APIs (e.g., Keepa) or scraping external price-history sites.
- No cloud sync, user accounts, or multi-device synchronization.
- No automatic purchasing, cart manipulation, or CAPTCHA-solving/bypassing.
- No cross-platform (macOS/Linux) support in v1.

### Anti-Goals
- **Not a heavy background hog:** Must not sit at 200+ MB RAM like an Electron app when idle in the tray.
- **No spammy notifications:** Must never repeatedly fire the same sale notification for the same price on every check cycle.
- **No silent breakage:** If `amazon.de` temporarily blocks a fetch or a product goes out of stock, the app must preserve existing data, show a clear non-intrusive status indicator on that item, and keep working for all other items.

---

## 3. Constraints
- **Platform:** Windows 10/11 desktop (`net10.0-windows10.0.19041.0`), using the already-installed `.NET 10` SDK (`10.0.301`).
- **Amazon.de fetching reality:** Amazon pages occasionally serve bot checks/CAPTCHAs or change markup. The scraper must use respectful request intervals (with small jitter between items), realistic browser headers, clean HTML parsing via `AngleSharp`, and graceful failure handling (never attempt to bypass CAPTCHAs—simply mark the check as temporarily unavailable and retry on the next cycle).
- **Local-only history:** Price history starts from the day an item is added. "Historical low" means the lowest price recorded by this app for that item (only triggering a "New Historical Low!" alert once at least one prior price point exists and the new price is strictly lower than the previous all-time recorded minimum).
- **Single instance:** Only one instance of the app should run at a time; launching it again should bring up the existing flyout.

---

## 4. Approaches Considered & Chosen Stack

| Approach | Summary | Trade-offs | Status |
|---|---|---|---|
| **1. C# / .NET 10 + WPF (`WPF-UI`)** | Native Windows tray app, `WPF-UI` + `WPF-UI.Tray`, `LiveCharts2`, `SQLite`, `AngleSharp`, `Microsoft.Toolkit.Uwp.Notifications`. | Windows-only; XAML is slightly verbose. Low RAM (~50–70 MB), native tray & toasts, compile-time safety. | **Chosen** |
| **2. TypeScript + Electron (React + Tailwind)** | Web UI in Chromium with Electron `Tray` and `Notification`. | Fast custom styling, but heavy idle RAM (~150–300 MB) and large bundle (~150 MB+). | Rejected |
| **3. Python 3.14 + PySide6 (Qt 6)** | Qt desktop UI + `httpx`/`BeautifulSoup` + `sqlite3`. | Great scraping ecosystem, but harder native Windows 11 styling, toasts, and standalone tray packaging. | Rejected |

### Key Libraries (Chosen Stack)
- **`WPF-UI` & `WPF-UI.Tray`** — Modern Windows 11 Fluent Design controls, theme sync, and native system tray icon.
- **`CommunityToolkit.Mvvm`** — Modern source-generated MVVM (`[ObservableProperty]`, `[RelayCommand]`) for clean, boilerplate-free separation of UI and logic.
- **`LiveChartsCore.SkiaSharpView.WPF` (v2.2.0)** — Smooth, modern, Skia-rendered interactive price history charts.
- **`Microsoft.Data.Sqlite`** — Lightweight, zero-server local SQLite database stored in `%LocalAppData%\DiscountReminder\prices.db`.
- **`AngleSharp`** — Standards-compliant HTML5 parser with CSS selectors for extracting product metadata from `amazon.de`.
- **`Microsoft.Toolkit.Uwp.Notifications` (v7.1.3)** — Native Windows Action Center toast notifications with click-to-open support.

---

## 5. UX & Layout

### Tray Flyout Window (~760 × 520 px, anchored above bottom-right taskbar)
```text
+-------------------------------------------------------------------+
|  DiscountReminder        [Refresh] [+ Add]  [🔔 2]  [⚙ Settings]  |
+----------------------+--------------------------------------------+
| WISHLIST (Sidebar)   |  [Add Item Bar - collapsible / toggleable] |
|                      |  [Shop: Amazon.de v] [Paste URL... ] [Add] |
| +------------------+ +--------------------------------------------+
| | [img] Sony WH... | |  +--------+  Sony WH-1000XM5 Headphones    |
| | €279.00  -20% ★  | |  |  IMG   |  Amazon.de · Checked 10m ago   |
| +------------------+ |  |        |  €279.00  (was €349.00, -20%)  |
| | [img] Keychron.. | |  +--------+  [★ Historical Low]            |
| | €119.99          | |              [Open on Amazon] [Refresh][🗑] |
| +------------------+ |                                            |
| | [img] Logitech.. | |  Price History (Daily)                     |
| | €89.50   -10%    | |  €350 ┤───╮                                |
| +------------------+ |  €310 ┤   ╰────╮                           |
|                      |  €270 ┤        ╰───●  €279.00              |
|                      |       └────────────────────────            |
|                      |        Dec 1    Dec 7   Dec 13             |
+----------------------+--------------------------------------------+
```

### Notification Badge & Dropdown
- **Tray icon badge:** When there are unread alerts, the system tray icon dynamically renders a small numbered badge (e.g., `1`, `2`, `9+`) so you can spot new deals right above the taskbar without even opening the flyout.
- **Notifications dropdown (`[🔔 N]`):** Clicking the bell icon in the flyout header opens a sleek dropdown listing unread and recent deal alerts (title, old price → new price, `★ Historical Low` pill when applicable, timestamp). Clicking an alert selects that item in the flyout and marks it read; a "Mark all read" button clears the badge count.

### Settings Popover (`[⚙ Settings]`)
- **Check interval:** Once per day / 24h *(default)*, 12h, or 6h.
- **Theme:** Follow Windows *(default)*, Dark, or Light.
- **Start with Windows:** Toggle (syncs with the tray right-click menu).
- **Historical low alerts only:** Toggle (off by default — notifies on all price drops + historical lows).

### Interaction Details
- **First launch / empty state:** Shows a welcoming prompt with the Shop selector (`Amazon.de`) and URL input front-and-center so the user can add their first item immediately.
- **Adding an item:** User selects `Amazon.de`, pastes any valid `amazon.de` product URL (e.g. `https://www.amazon.de/dp/B0...` or full title URL), and clicks **Add**. The app normalizes the URL to its canonical ASIN URL (`https://www.amazon.de/dp/{ASIN}`), fetches title, image, current price, and list/discount price, saves it, records day 1's price point, and selects it in the sidebar.
- **Dismiss behavior:** Clicking outside the flyout hides it back to the system tray (unless a modal/error dialog or pin toggle is active). Left-clicking the tray icon toggles the flyout open/closed.
- **Status feedback:** Non-blocking inline loading spinner when adding/refreshing, and clear error banners if a URL is invalid or Amazon temporarily blocks a fetch.

---

## 6. Data & Storage Design

Database path: `%LocalAppData%\DiscountReminder\prices.db` (WAL mode enabled).

### Tables
1. **`tracked_items`**
   - `id` (INTEGER PK AUTOINCREMENT)
   - `shop_id` (TEXT NOT NULL — e.g. `"amazon.de"`)
   - `external_id` (TEXT NOT NULL — e.g. Amazon ASIN `B09XS7JWHH`; unique per `(shop_id, external_id)` so duplicates are prevented)
   - `url` (TEXT NOT NULL — canonical product URL)
   - `title` (TEXT NOT NULL)
   - `image_url` (TEXT NULL)
   - `currency` (TEXT NOT NULL DEFAULT `'EUR'`)
   - `current_price` (REAL NULL — latest fetched price, stored as decimal-safe value or integer cents; **builder call:** store prices in integer minor units `current_price_cents` to avoid floating-point rounding bugs)
   - `original_price_cents` (INTEGER NULL — strike-through/RRP price if discounted)
   - `discount_percent` (INTEGER NULL)
   - `lowest_price_cents` (INTEGER NULL — lowest price ever recorded by the app for this item)
   - `last_notified_price_cents` (INTEGER NULL — prevents duplicate alerts for the same price)
   - `last_checked_utc` (TEXT NULL — ISO-8601)
   - `last_error` (TEXT NULL — e.g. `"Temporarily blocked by Amazon"` or `"Currently unavailable"`)
   - `created_utc` (TEXT NOT NULL)

2. **`price_history`**
   - `id` (INTEGER PK AUTOINCREMENT)
   - `item_id` (INTEGER NOT NULL FK -> `tracked_items(id)` ON DELETE CASCADE)
   - `recorded_date` (TEXT NOT NULL — `YYYY-MM-DD` in local date; unique per `(item_id, recorded_date)`)
   - `price_cents` (INTEGER NOT NULL)
   - `original_price_cents` (INTEGER NULL)
   - `recorded_utc` (TEXT NOT NULL)

3. **`notifications`**
   - `id` (INTEGER PK AUTOINCREMENT)
   - `item_id` (INTEGER NOT NULL FK -> `tracked_items(id)` ON DELETE CASCADE)
   - `kind` (TEXT NOT NULL — `"price_drop"` or `"historical_low"`)
   - `old_price_cents` (INTEGER NOT NULL)
   - `new_price_cents` (INTEGER NOT NULL)
   - `discount_percent` (INTEGER NULL)
   - `is_read` (INTEGER NOT NULL DEFAULT `0`)
   - `created_utc` (TEXT NOT NULL)

4. **`app_settings`**
   - `key` (TEXT PK)
   - `value` (TEXT NOT NULL)
   - Stores `check_interval_hours` (default `"24"`), `theme` (default `"System"`), `historical_low_only` (default `"false"`).

### Daily Price Recording Rule
- One canonical point per `(item_id, local_date)` powers the daily graph cleanly.
- If an item is checked multiple times on the same day, we update today's row if the price changed (keeping the **lowest** price seen today, or latest price—updating to the latest fetched price while still checking historical low against `lowest_price_cents` ensures the chart matches the current price shown on the card).

---

## 7. Background Checking & Notification Rules

### Check Schedule
- **Default: once per day (every 24 hours)**, configurable via Settings (`24h` / `12h` / `6h`).
- Runs automatically on startup (after a short 10-second delay) for any items not yet checked within the configured interval (so if your PC was off yesterday, it catches up automatically).
- Runs a background timer while the app sits in the tray to trigger the next daily check on schedule.
- Processes items sequentially with a small random delay (3–6 seconds) between requests to be polite to `amazon.de`.
- Manual **Refresh** (single item) and **Refresh All** buttons available anytime.

### Notification Rules
When a check succeeds with a valid `new_price_cents`:
1. **New Historical Low** (highest priority): If `lowest_price_cents` already existed (item was previously checked) AND `new_price_cents < lowest_price_cents`:
   - Update `lowest_price_cents = new_price_cents`.
   - Insert an unread row into `notifications` (`kind = "historical_low"`), immediately updating the unread badge count on the tray icon and flyout bell.
   - Fire a Windows toast: **"Historical Low! {Title}"** showing old low -> new price (and discount % if present), with an **"Open Deal"** action button.
   - Set `last_notified_price_cents = new_price_cents`.
2. **Price Drop / Sale**: Else if `historical_low_only` is `false` AND `previous_price_cents` existed AND `new_price_cents < previous_price_cents` AND `new_price_cents != last_notified_price_cents`:
   - Insert an unread row into `notifications` (`kind = "price_drop"`), immediately updating the unread badge count on the tray icon and flyout bell.
   - Fire a Windows toast: **"Price Drop! {Title}"** showing previous price -> new price (and discount % if present), with an **"Open Deal"** action button.
   - Set `last_notified_price_cents = new_price_cents`.
3. **Price rose back up**: If `new_price_cents > last_notified_price_cents`, clear `last_notified_price_cents = NULL` so a future drop back to that sale price will notify again.

---

## 8. Extensible Shop Provider Architecture

```csharp
public interface IShopProvider
{
    string ShopId { get; }          // e.g. "amazon.de"
    string DisplayName { get; }     // e.g. "Amazon.de"
    bool CanHandleUrl(Uri uri);
    string? TryExtractExternalId(Uri uri);
    string BuildCanonicalUrl(string externalId);
    Task<ProductFetchResult> FetchProductAsync(string url, CancellationToken ct);
}
```

### `AmazonDeShopProvider` Details
- Accepts `amazon.de`, `www.amazon.de`, and `amzn.eu` / `amzn.to` (following redirects if needed) and extracts the 10-character ASIN (`/dp/{ASIN}`, `/gp/product/{ASIN}`).
- Sends `GET` with modern desktop `User-Agent`, `Accept-Language: de-DE,de;q=0.9,en;q=0.8`, and `Accept-Encoding: gzip, deflate, br`.
- Detects bot-check/CAPTCHA pages cleanly (e.g., `/errors/validateCaptcha` or captcha form markers) and returns a structured `ProductFetchError.RateLimitedOrBlocked` without attempting any bypass.
- Parses with `AngleSharp`:
  - **Title:** `#productTitle`
  - **Image:** `#landingImage` (`data-old-hires` or `src`) / `#imgBlkFront`
  - **Current price:** `#corePriceDisplay_desktop_feature_div .a-price .a-offscreen`, fallback `#corePrice_feature_div .a-price .a-offscreen`, `#priceblock_ourprice`, `#priceblock_dealprice`
  - **Original/list price:** `.basisPrice .a-price .a-offscreen` or `.a-text-price .a-offscreen`
  - **Discount %:** computed from `(original - current) / original` (or parsed from `.savingsPercentage`)
  - Parses German decimal formatting (`1.299,99 €` -> `129999` cents) cleanly via `CultureInfo("de-DE")`.
- Unit tests cover HTML parsing against saved sample HTML fixtures (normal item, discounted item, out-of-stock item, CAPTCHA/blocked page, URL/ASIN extraction).

---

## 9. What's Left to the Builder
- Exact XAML spacing, animation timings, and color tokens (following `WPF-UI` Fluent theme resources).
- Internal DI container wiring (`Microsoft.Extensions.DependencyInjection`), logging setup (local rolling log file in `%LocalAppData%\DiscountReminder\logs`), and single-instance mutex/IPC mechanism.
- Optional "Start with Windows" implementation via `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
- Exact SQLite migration/schema initialization code and unit test structure.
