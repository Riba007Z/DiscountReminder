# DiscountReminder Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build **DiscountReminder**, a lightweight modern Windows 11 system-tray flyout app in C# / .NET 10 (`WPF-UI`) that tracks `amazon.de` wishlist items, records daily local price history graphs in SQLite, and alerts on price drops and historical lows via Windows toasts plus a numbered tray badge and in-app notifications dropdown.

**Architecture:** Clean two-project solution: `DiscountReminder.Core` (`net10.0`, platform-neutral models, SQLite repository, extensible `IShopProvider` + `AmazonDeShopProvider`, price-check/notification engine, daily scheduler) thoroughly covered by `DiscountReminder.Core.Tests` (`xUnit`), and `DiscountReminder.App` (`net10.0-windows10.0.19041.0`, WPF + `WPF-UI` + `WPF-UI.Tray` + `LiveCharts2` + `CommunityToolkit.Mvvm` + `Microsoft.Toolkit.Uwp.Notifications`).

**Tech Stack:** C# / .NET 10, WPF, `WPF-UI`, `WPF-UI.Tray`, `CommunityToolkit.Mvvm`, `LiveChartsCore.SkiaSharpView.WPF` (2.2.0), `Microsoft.Data.Sqlite`, `AngleSharp`, `Microsoft.Toolkit.Uwp.Notifications` (7.1.3), `Microsoft.Extensions.DependencyInjection`, `xUnit`.

**Spec:** `docs/superpowers/specs/2026-12-13-discount-reminder-design.md`

## Global Constraints
- Target frameworks: `net10.0` for Core & Tests; `net10.0-windows10.0.19041.0` for WPF App (using installed `.NET 10.0.301` SDK).
- Local database path at runtime: `%LocalAppData%\DiscountReminder\prices.db` with SQLite WAL mode enabled.
- All monetary values stored as integer minor units (`*_cents`, EUR) — never `float`/`double` for persisted prices.
- Never bypass or solve CAPTCHAs; detect bot-check pages cleanly and surface a non-intrusive item error while preserving prior data.
- Single running instance enforced via named `Mutex`.
- Default background check interval: once per day (`24` hours), configurable in Settings (`24h` / `12h` / `6h`).

## Review Focus
- Duplicate `amazon.de` URL pasted in a different URL format for an already-tracked ASIN -> returns clean duplicate status without crashing on SQLite unique constraint (pinned in Task 1 & Task 3).
- `amazon.de` returns a CAPTCHA / bot-check page or network error during a scheduled check -> preserves existing price/history, stores `last_error`, fires no alert, and continues checking remaining items (pinned in Task 2 & Task 3).
- Price drops, stays flat across subsequent checks, rises, then drops again -> notifies once on first drop, suppresses while flat, resets suppression on rise, and notifies again on second drop (pinned in Task 3).
- German price strings (`1.299,99 €`, `29,99€`, `€\u00A09,50`) parsed on any Windows system locale -> parses accurately to integer cents using `de-DE` rules (pinned in Task 2).
- App starts up after PC was offline > 24 hours -> startup catch-up checks overdue items and skips items checked within the configured interval (pinned in Task 3).

---

### Task 1: Solution Scaffolding, Core Models & SQLite Repository

**Files:**
- Create: `.gitignore`
- Create: `DiscountReminder.sln`
- Create: `src/DiscountReminder.Core/DiscountReminder.Core.csproj`
- Create: `src/DiscountReminder.Core/Models/TrackedItem.cs`
- Create: `src/DiscountReminder.Core/Models/PricePoint.cs`
- Create: `src/DiscountReminder.Core/Models/DealNotification.cs`
- Create: `src/DiscountReminder.Core/Models/AppSettings.cs`
- Create: `src/DiscountReminder.Core/Models/ProductFetchResult.cs`
- Create: `src/DiscountReminder.Core/Storage/DatabaseInitializer.cs`
- Create: `src/DiscountReminder.Core/Storage/DiscountRepository.cs`
- Test: `tests/DiscountReminder.Core.Tests/DiscountReminder.Core.Tests.csproj`
- Test: `tests/DiscountReminder.Core.Tests/Storage/DiscountRepositoryTests.cs`

**Interfaces:**
- Produces:
  - `record TrackedItem(long Id, string ShopId, string ExternalId, string Url, string Title, string? ImageUrl, string Currency, int? CurrentPriceCents, int? OriginalPriceCents, int? DiscountPercent, int? LowestPriceCents, int? LastNotifiedPriceCents, DateTimeOffset? LastCheckedUtc, string? LastError, DateTimeOffset CreatedUtc)`
  - `record PricePoint(long Id, long ItemId, DateOnly RecordedDate, int PriceCents, int? OriginalPriceCents, DateTimeOffset RecordedUtc)`
  - `enum NotificationKind { PriceDrop, HistoricalLow }`
  - `record DealNotification(long Id, long ItemId, string ItemTitle, string ItemUrl, NotificationKind Kind, int OldPriceCents, int NewPriceCents, int? DiscountPercent, bool IsRead, DateTimeOffset CreatedUtc)`
  - `enum AppThemePreference { System, Dark, Light }`
  - `record AppSettings(int CheckIntervalHours, AppThemePreference Theme, bool HistoricalLowOnly)`
  - `enum FetchErrorKind { None, InvalidUrl, UnsupportedShop, RateLimitedOrBlocked, Unavailable, NetworkOrParseError }`
  - `record ProductFetchResult(bool IsSuccess, string? Title, string? ImageUrl, int? CurrentPriceCents, int? OriginalPriceCents, int? DiscountPercent, string Currency, FetchErrorKind ErrorKind, string? ErrorMessage)`
  - `class DatabaseInitializer { public static void Initialize(string connectionString); }`
  - `class DiscountRepository(string connectionString)` with methods:
    - `Task<TrackedItem?> GetItemByExternalIdAsync(string shopId, string externalId, CancellationToken ct = default)`
    - `Task<TrackedItem?> GetItemByIdAsync(long id, CancellationToken ct = default)`
    - `Task<IReadOnlyList<TrackedItem>> GetAllItemsAsync(CancellationToken ct = default)`
    - `Task<long> InsertItemAsync(TrackedItem item, CancellationToken ct = default)`
    - `Task UpdateItemPriceStateAsync(long itemId, string title, string? imageUrl, int? currentPriceCents, int? originalPriceCents, int? discountPercent, int? lowestPriceCents, int? lastNotifiedPriceCents, DateTimeOffset checkedUtc, string? lastError, CancellationToken ct = default)`
    - `Task RecordCheckErrorAsync(long itemId, DateTimeOffset checkedUtc, string errorMessage, CancellationToken ct = default)`
    - `Task DeleteItemAsync(long itemId, CancellationToken ct = default)`
    - `Task UpsertDailyPriceAsync(long itemId, DateOnly localDate, int priceCents, int? originalPriceCents, DateTimeOffset recordedUtc, CancellationToken ct = default)`
    - `Task<IReadOnlyList<PricePoint>> GetPriceHistoryAsync(long itemId, CancellationToken ct = default)`
    - `Task<long> InsertNotificationAsync(long itemId, NotificationKind kind, int oldPriceCents, int newPriceCents, int? discountPercent, DateTimeOffset createdUtc, CancellationToken ct = default)`
    - `Task<IReadOnlyList<DealNotification>> GetNotificationsAsync(int limit = 50, CancellationToken ct = default)`
    - `Task<int> GetUnreadNotificationCountAsync(CancellationToken ct = default)`
    - `Task MarkNotificationReadAsync(long notificationId, CancellationToken ct = default)`
    - `Task MarkAllNotificationsReadAsync(CancellationToken ct = default)`
    - `Task<AppSettings> GetSettingsAsync(CancellationToken ct = default)`
    - `Task SaveSettingsAsync(AppSettings settings, CancellationToken ct = default)`

- [ ] **Step 1: Initialize git repo, `.gitignore`, solution, Core project, and xUnit Test project**
  - Initialize git (`git init`), add standard `.NET` `.gitignore` (`bin/`, `obj/`, `.vs/`, `*.user`).
  - Create `DiscountReminder.sln`, `src/DiscountReminder.Core/DiscountReminder.Core.csproj` (with `Microsoft.Data.Sqlite`), and `tests/DiscountReminder.Core.Tests/DiscountReminder.Core.Tests.csproj` (xUnit referencing Core).
- [ ] **Step 2: Create Core model records and enums** in `src/DiscountReminder.Core/Models/` matching the exact signatures in Interfaces.
- [ ] **Step 3: Write failing tests in `tests/DiscountReminder.Core.Tests/Storage/DiscountRepositoryTests.cs`**
  - `Initialize_CreatesAllFourTablesAndDefaultSettings`
  - `InsertAndFetchItem_PreventsDuplicateShopExternalId` (verifies `GetItemByExternalIdAsync` and UNIQUE constraint)
  - `UpsertDailyPrice_SameDayUpdatesExistingPoint_DifferentDaysAppend`
  - `DeleteItem_CascadesPriceHistoryAndNotifications`
  - `Notifications_InsertCountMarkReadAndMarkAllRead`
  - `Settings_ReturnsDefaultsAndPersistsUpdates` (`24`, `System`, `false` -> updated values)
- [ ] **Step 4: Run tests to verify they fail**
  - Run: `dotnet test tests/DiscountReminder.Core.Tests`
  - Expected: FAIL (missing `DatabaseInitializer` / `DiscountRepository`)
- [ ] **Step 5: Implement `DatabaseInitializer` and `DiscountRepository`**
  - Enable `PRAGMA foreign_keys = ON;` and `PRAGMA journal_mode = WAL;`.
  - Create `tracked_items`, `price_history`, `notifications`, and `app_settings` tables per Spec Section 6.
  - Implement parameterized `SqliteCommand` queries in `DiscountRepository`.
- [ ] **Step 6: Run tests to verify all pass**
  - Run: `dotnet test tests/DiscountReminder.Core.Tests`
  - Expected: PASS (all repository tests green)
- [ ] **Step 7: Commit**
  - `git add .gitignore docs DiscountReminder.sln src/DiscountReminder.Core tests/DiscountReminder.Core.Tests`
  - `git commit -m "feat: scaffold solution, core models, and SQLite repository"`

---

### Task 2: Extensible Shop Provider & `AmazonDeShopProvider`

**Files:**
- Create: `src/DiscountReminder.Core/Scraping/IShopProvider.cs`
- Create: `src/DiscountReminder.Core/Scraping/ShopRegistry.cs`
- Create: `src/DiscountReminder.Core/Scraping/GermanPriceParser.cs`
- Create: `src/DiscountReminder.Core/Scraping/AmazonDeShopProvider.cs`
- Test: `tests/DiscountReminder.Core.Tests/Scraping/GermanPriceParserTests.cs`
- Test: `tests/DiscountReminder.Core.Tests/Scraping/AmazonDeShopProviderTests.cs`

**Interfaces:**
- Consumes: `ProductFetchResult`, `FetchErrorKind` from Task 1.
- Produces:
  - `interface IShopProvider { string ShopId { get; } string DisplayName { get; } bool CanHandleUrl(Uri uri); string? TryExtractExternalId(Uri uri); string BuildCanonicalUrl(string externalId); Task<ProductFetchResult> FetchProductAsync(string url, CancellationToken ct = default); }`
  - `class ShopRegistry(IEnumerable<IShopProvider> providers)` with `IReadOnlyList<IShopProvider> All`, `IShopProvider? GetById(string shopId)`, `IShopProvider? ResolveForUrl(Uri uri)`
  - `static class GermanPriceParser { public static int? TryParseToCents(string? raw); }`
  - `class AmazonDeShopProvider(HttpClient httpClient) : IShopProvider` with `public ProductFetchResult ParseHtml(string html)` exposed as `internal`/`public` for deterministic fixture testing.

- [ ] **Step 1: Add `AngleSharp` NuGet package to `DiscountReminder.Core`**
- [ ] **Step 2: Write failing tests in `GermanPriceParserTests.cs` and `AmazonDeShopProviderTests.cs`**
  - `GermanPriceParserTests`: `"1.299,99 €"` -> `129999`, `"29,99€"` -> `2999`, `"€\u00A09,50"` -> `950`, `"279,00"` -> `27900`, `""` / `"Currently unavailable"` -> `null`.
  - `AmazonDeShopProviderTests`:
    - `TryExtractExternalId_HandlesDpGpAndRefUrls` (e.g. `/dp/B09XS7JWHH`, `/Sony-WH/dp/B09XS7JWHH/ref=sr_1_1`, `/gp/product/B09XS7JWHH`)
    - `CanHandleUrl_AcceptsAmazonDeAndRejectsOtherDomains`
    - `ParseHtml_ExtractsTitleImageAndRegularPrice`
    - `ParseHtml_ExtractsDiscountedPriceOriginalPriceAndPercent`
    - `ParseHtml_DetectsCaptchaPage_ReturnsRateLimitedOrBlocked`
    - `ParseHtml_OutOfStockPage_ReturnsUnavailable`
- [ ] **Step 3: Run tests to verify they fail**
  - Run: `dotnet test tests/DiscountReminder.Core.Tests`
  - Expected: FAIL
- [ ] **Step 4: Implement `IShopProvider`, `ShopRegistry`, `GermanPriceParser`, and `AmazonDeShopProvider`**
  - `GermanPriceParser`: strip currency symbols/whitespace/NBSP, parse with `CultureInfo.GetCultureInfo("de-DE")` to `decimal`, round half-away-from-zero `* 100` to `int`.
  - `AmazonDeShopProvider`: ASIN regex `/(?:dp|gp/product)/([A-Z0-9]{10})(?:[/?#]|$)`, realistic desktop `User-Agent` & `Accept-Language: de-DE,de;q=0.9,en;q=0.8`, `AngleSharp` selectors per Spec Section 8, CAPTCHA detection (`/errors/validateCaptcha` or `captchacharacters` input).
- [ ] **Step 5: Run tests to verify all pass**
  - Run: `dotnet test tests/DiscountReminder.Core.Tests`
  - Expected: PASS
- [ ] **Step 6: Commit**
  - `git add src/DiscountReminder.Core tests/DiscountReminder.Core.Tests`
  - `git commit -m "feat: add extensible shop provider and Amazon.de parser"`

---

### Task 3: Price Check Service, Notification Rules & Daily Scheduler

**Files:**
- Create: `src/DiscountReminder.Core/Services/IToastNotifier.cs`
- Create: `src/DiscountReminder.Core/Services/PriceCheckService.cs`
- Create: `src/DiscountReminder.Core/Services/DailyCheckScheduler.cs`
- Test: `tests/DiscountReminder.Core.Tests/Services/PriceCheckServiceTests.cs`
- Test: `tests/DiscountReminder.Core.Tests/Services/DailyCheckSchedulerTests.cs`

**Interfaces:**
- Consumes: `DiscountRepository`, `ShopRegistry`, `IShopProvider`, Core models from Tasks 1–2.
- Produces:
  - `interface IToastNotifier { void ShowPriceAlert(TrackedItem item, NotificationKind kind, int oldPriceCents, int newPriceCents, int? discountPercent); }`
  - `record AddItemResult(bool IsSuccess, bool IsDuplicate, TrackedItem? Item, string? ErrorMessage)`
  - `class PriceCheckService(DiscountRepository repo, ShopRegistry shops, IToastNotifier toastNotifier, TimeProvider? timeProvider = null)` with:
    - `event Action? StateChanged;`
    - `Task<AddItemResult> AddItemAsync(string shopId, string rawUrl, CancellationToken ct = default)`
    - `Task<bool> CheckItemAsync(long itemId, CancellationToken ct = default)`
    - `Task CheckDueItemsAsync(bool forceAll, TimeSpan? delayBetweenItems = null, CancellationToken ct = default)`
  - `class DailyCheckScheduler(PriceCheckService checkService, DiscountRepository repo, TimeProvider? timeProvider = null) : IDisposable` with:
    - `void Start(TimeSpan? startupDelay = null)`
    - `Task RunDueCheckNowAsync(CancellationToken ct = default)`
    - `void Reschedule()`

- [ ] **Step 1: Write failing tests in `PriceCheckServiceTests.cs` and `DailyCheckSchedulerTests.cs`**
  - `AddItem_NormalizesUrlStoresItemAndFirstDailyPoint_NoNotificationFired`
  - `AddItem_DuplicateAsinDifferentUrlFormat_ReturnsIsDuplicateWithoutError`
  - `CheckItem_PriceDrop_InsertsNotificationAndFiresToast`
  - `CheckItem_NewHistoricalLow_UpdatesLowestPriceAndFiresHistoricalLowAlert`
  - `CheckItem_SameSalePriceAgain_SuppressesDuplicateAlert_ThenResetsAfterPriceRises`
  - `CheckItem_HistoricalLowOnlySetting_SuppressesRegularDropButAlertsOnNewLow`
  - `CheckItem_ScrapeBlockedOrFails_PreservesPreviousPriceAndRecordsLastError`
  - `CheckDueItems_OnlyChecksItemsOlderThanConfiguredInterval` (verifies startup catch-up when PC was off >24h)
- [ ] **Step 2: Run tests to verify they fail**
  - Run: `dotnet test tests/DiscountReminder.Core.Tests`
  - Expected: FAIL
- [ ] **Step 3: Implement `IToastNotifier`, `PriceCheckService`, and `DailyCheckScheduler`**
  - Implement exact notification & suppression rules from Spec Section 7.
  - `CheckDueItemsAsync` processes items sequentially with `delayBetweenItems ?? TimeSpan.FromSeconds(Random.Shared.Next(3, 7))` (injectable as `TimeSpan.Zero` in unit tests).
  - Raise `StateChanged` after any item add, check, or notification insert so UI & tray badge stay synchronized.
- [ ] **Step 4: Run tests to verify all pass**
  - Run: `dotnet test tests/DiscountReminder.Core.Tests`
  - Expected: PASS
- [ ] **Step 5: Commit**
  - `git add src/DiscountReminder.Core tests/DiscountReminder.Core.Tests`
  - `git commit -m "feat: add price check engine, notification rules, and daily scheduler"`

---

### Task 4: WPF App Shell, System Tray Icon with Unread Badge & Windows Services

**Files:**
- Create: `src/DiscountReminder.App/DiscountReminder.App.csproj`
- Create: `src/DiscountReminder.App/App.xaml`
- Create: `src/DiscountReminder.App/App.xaml.cs`
- Create: `src/DiscountReminder.App/Services/TrayIconBadgeRenderer.cs`
- Create: `src/DiscountReminder.App/Services/WindowsToastNotifier.cs`
- Create: `src/DiscountReminder.App/Services/StartupRegistrationService.cs`
- Create: `src/DiscountReminder.App/Services/FlyoutPositioner.cs`

**Interfaces:**
- Consumes: `DiscountReminder.Core` services, `IToastNotifier`, `DatabaseInitializer`, `DailyCheckScheduler`.
- Produces:
  - `class TrayIconBadgeRenderer { public static System.Windows.Media.ImageSource CreateTrayImage(int unreadCount); }` (renders a crisp tag/bell icon with a red numbered badge pill when `unreadCount > 0`, capping display at `"9+"`)
  - `class WindowsToastNotifier : IToastNotifier` (uses `Microsoft.Toolkit.Uwp.Notifications.ToastContentBuilder` with `"Open Deal"` button launching the product URL via `Process.Start`)
  - `class StartupRegistrationService { public bool IsEnabled(); public void SetEnabled(bool enabled); }` (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`)
  - `static class FlyoutPositioner { public static void PositionAboveTaskbar(Window window); }` (positions window above bottom-right work area with 12px margin, DPI-aware via `VisualTreeHelper.GetDpi`)

- [ ] **Step 1: Scaffold `DiscountReminder.App.csproj` (`net10.0-windows10.0.19041.0`, `UseWPF=true`) and add it to `DiscountReminder.sln`**
  - Add NuGet packages: `WPF-UI`, `WPF-UI.Tray`, `CommunityToolkit.Mvvm`, `LiveChartsCore.SkiaSharpView.WPF` (`2.2.0`), `Microsoft.Toolkit.Uwp.Notifications` (`7.1.3`), `Microsoft.Extensions.DependencyInjection`.
  - Add project reference to `DiscountReminder.Core`.
- [ ] **Step 2: Implement `TrayIconBadgeRenderer`, `WindowsToastNotifier`, `StartupRegistrationService`, and `FlyoutPositioner`**
- [ ] **Step 3: Implement `App.xaml` (WPF-UI Fluent theme resources) and `App.xaml.cs`**
  - Enforce single-instance `Mutex` (`DiscountReminder_SingleInstance_Mutex`) + `EventWaitHandle` listener to reopen the existing flyout if launched a second time.
  - Initialize `%LocalAppData%\DiscountReminder\prices.db`, configure DI (`HttpClient` with automatic decompression, `AmazonDeShopProvider`, `ShopRegistry`, `DiscountRepository`, `WindowsToastNotifier`, `PriceCheckService`, `DailyCheckScheduler`, `MainFlyoutViewModel`, `FlyoutWindow`).
  - Configure `WPF-UI.Tray` `NotifyIcon` with left-click toggle flyout, right-click menu (`Open`, `Check Prices Now`, `Start with Windows`, `Exit`), and dynamic icon update whenever unread count changes.
  - Handle `ToastNotificationManagerCompat.OnActivated` to open the deal URL in the default browser.
- [ ] **Step 4: Build solution to verify compilation**
  - Run: `dotnet build DiscountReminder.sln`
  - Expected: Build succeeded with 0 errors (temporary stub `FlyoutWindow` if needed before Task 6, or build after Task 5/6 — better: include minimal compile-ready `FlyoutWindow` shell in Task 4 so Task 4 compiles cleanly on its own!).
- [ ] **Step 5: Commit**
  - `git add DiscountReminder.sln src/DiscountReminder.App`
  - `git commit -m "feat: add WPF app shell, tray badge renderer, and Windows services"`

---

### Task 5: Main Flyout ViewModel & LiveCharts2 Price History Integration

**Files:**
- Create: `src/DiscountReminder.App/ViewModels/MainFlyoutViewModel.cs`
- Create: `src/DiscountReminder.App/Converters/CentsToEurConverter.cs`
- Create: `src/DiscountReminder.App/Converters/BoolToVisibilityConverter.cs`

**Interfaces:**
- Consumes: `DiscountRepository`, `ShopRegistry`, `PriceCheckService`, `DailyCheckScheduler`, `StartupRegistrationService`, Core models.
- Produces:
  - `partial class MainFlyoutViewModel : ObservableObject` with:
    - `ObservableCollection<TrackedItem> Items`
    - `TrackedItem? SelectedItem`
    - `ObservableCollection<IShopProvider> AvailableShops`
    - `IShopProvider? SelectedShop`
    - `string UrlInput`
    - `bool IsAddBarOpen`, `bool IsBusy`, `string? StatusError`
    - `ObservableCollection<DealNotification> Notifications`, `int UnreadCount`, `bool IsNotificationsOpen`
    - `bool IsSettingsOpen`, `int SelectedIntervalHours`, `AppThemePreference SelectedTheme`, `bool StartWithWindows`, `bool HistoricalLowOnly`
    - `ISeries[] PriceSeries`, `Axis[] XAxes`, `Axis[] YAxes` (LiveCharts2 smooth line series with EUR tooltips and `MMM d` date labels)
    - Commands: `LoadAsyncCommand`, `ToggleAddBarCommand`, `AddItemCommand`, `RefreshSelectedCommand`, `RefreshAllCommand`, `RemoveSelectedCommand`, `OpenSelectedInBrowserCommand`, `ToggleNotificationsCommand`, `SelectNotificationCommand`, `MarkAllNotificationsReadCommand`, `ToggleSettingsCommand`, `SaveSettingsCommand`
    - `event Action<int>? UnreadCountChanged;` (subscribed by `App.xaml.cs` to redraw the tray icon badge)
    - `event Action<AppThemePreference>? ThemeChanged;`

- [ ] **Step 1: Implement `CentsToEurConverter` (`27900` -> `"€279.00"` or German format `"279,00 €"`) and `BoolToVisibilityConverter` (with invert parameter support)**
- [ ] **Step 2: Implement `MainFlyoutViewModel`**
  - Use `CommunityToolkit.Mvvm` `[ObservableProperty]` and `[RelayCommand]`.
  - When `SelectedItem` changes, load its `price_history` from `DiscountRepository` and rebuild `PriceSeries` / `XAxes` / `YAxes` with smooth geometry and clean dark/light-compatible stroke & gradient fill.
  - Subscribe to `PriceCheckService.StateChanged` (marshaled to UI dispatcher) to reload items, selected item chart, and unread notifications automatically after background checks.
  - When `SaveSettingsCommand` executes, persist `AppSettings`, update `StartupRegistrationService`, apply theme via `ThemeChanged`, and call `DailyCheckScheduler.Reschedule()`.
- [ ] **Step 3: Build & test entire solution**
  - Run: `dotnet build DiscountReminder.sln` and `dotnet test DiscountReminder.sln`
  - Expected: 0 build errors, all unit tests PASS.
- [ ] **Step 4: Commit**
  - `git add src/DiscountReminder.App`
  - `git commit -m "feat: add MainFlyoutViewModel with LiveCharts2 price history and settings"`

---

### Task 6: Modern Fluent Flyout UI (`FlyoutWindow.xaml`), Notifications Dropdown & Settings Popover

**Files:**
- Modify: `src/DiscountReminder.App/Views/FlyoutWindow.xaml`
- Modify: `src/DiscountReminder.App/Views/FlyoutWindow.xaml.cs`
- Modify: `src/DiscountReminder.App/App.xaml.cs` (connect `MainFlyoutViewModel` events to tray badge & `ApplicationThemeManager`)

**Interfaces:**
- Consumes: `MainFlyoutViewModel`, converters, `FlyoutPositioner`.
- Produces: Complete interactive Fluent flyout window matching Spec Section 5.

- [ ] **Step 1: Build `FlyoutWindow.xaml`**
  - Borderless, rounded Fluent `FluentWindow` (`760 × 520`, `ShowInTaskbar="False"`, `Topmost="True"`, `ResizeMode="NoResize"`, Mica/Acrylic-compatible background).
  - **Header bar:** App title + icon, `[Refresh All]` icon button, `[+ Add]` toggle button, `[🔔]` bell button with circular red unread badge (`UnreadCount > 0`), `[⚙]` settings button.
  - **Left Wishlist Sidebar (`230px`):** Scrollable list of tracked items showing thumbnail, trimmed title, current EUR price, `-X%` green discount pill, and `★` gold badge if at historical low (plus small warning icon if `LastError != null`).
  - **Right Content Pane:**
    - Collapsible **Add Item Bar**: Shop ComboBox (`Amazon.de`), URL TextBox with placeholder, `Add` button, inline error banner & progress ring.
    - **Empty state** (when `Items.Count == 0`): Clean onboarding card prompting the user to pick a shop and paste their first `amazon.de` URL.
    - **Product Detail Card** (when `SelectedItem != null`): Product image (`96×96` rounded), title, shop & last-checked subtitle, large current price, strike-through original price + `-X%` pill, `★ Historical Low` badge (when `CurrentPriceCents <= LowestPriceCents`), error banner if `LastError` is set, and action buttons (`Open on Amazon`, `Refresh`, `Remove`).
    - **Price History Card:** `lvc:CartesianChart` bound to `PriceSeries`, `XAxes`, `YAxes`, showing clean empty/single-day hint when only 1 day has been recorded so far.
  - **Notifications Dropdown Popup** (anchored below `[🔔]`): Lists recent `DealNotification` items with `★ Historical Low` or `Price Drop` tag, old → new price, click to select item & mark read, and `"Mark all read"` button.
  - **Settings Popover Popup** (anchored below `[⚙]`): Check interval ComboBox (`24h` / `12h` / `6h`), Theme ComboBox (`System` / `Dark` / `Light`), `Start with Windows` ToggleSwitch, `Historical low alerts only` ToggleSwitch, `Save` button.
- [ ] **Step 2: Wire `FlyoutWindow.xaml.cs`**
  - `Deactivated` handler hides the flyout back to the tray (only when no popup/dialog is blocking or after closing popups cleanly).
  - `KeyDown` handler closes open popups first on `Esc`, then hides the flyout.
  - `ShowFlyout()` positions above taskbar via `FlyoutPositioner.PositionAboveTaskbar(this)`, calls `Show()` + `Activate()`.
- [ ] **Step 3: Full build, unit test suite, and live launch verification**
  - Run: `dotnet test DiscountReminder.sln`
  - Run: `dotnet build DiscountReminder.sln -c Release`
  - Expected: All unit tests PASS, Release build succeeds with 0 errors.
- [ ] **Step 4: Commit**
  - `git add src/DiscountReminder.App`
  - `git commit -m "feat: implement modern Fluent flyout UI, notifications dropdown, and settings popover"`
