using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using DiscountReminder.Core.Integrations;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Services;
using DiscountReminder.Core.Storage;
using Microsoft.Extensions.FileProviders;
using WishPal.Api;

var noBrowserFlag = args.Any(a => string.Equals(a, "--no-browser", StringComparison.OrdinalIgnoreCase));
var filteredArgs = args.Where(a => !string.Equals(a, "--no-browser", StringComparison.OrdinalIgnoreCase)).ToArray();
var builder = WebApplication.CreateBuilder(filteredArgs);

var dataDir = Environment.GetEnvironmentVariable("WISHPAL_DATA_DIR");
if (string.IsNullOrWhiteSpace(dataDir))
{
    dataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DiscountReminder");
}
Directory.CreateDirectory(dataDir);

var dbPath = Environment.GetEnvironmentVariable("WISHPAL_DB_PATH");
if (string.IsNullOrWhiteSpace(dbPath))
{
    dbPath = Path.Combine(dataDir, "prices.db");
}

var singleUserMode = string.Equals(
    Environment.GetEnvironmentVariable("WISHPAL_SINGLE_USER"),
    "1",
    StringComparison.OrdinalIgnoreCase);

DatabaseInitializer.Initialize($"Data Source={dbPath}");

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyHeader()
              .AllowAnyMethod()
              .SetIsOriginAllowed(origin =>
              {
                  if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
                  return uri.Host is "localhost" or "127.0.0.1"
                      || uri.Host.StartsWith("192.168.", StringComparison.Ordinal)
                      || uri.Host.StartsWith("10.", StringComparison.Ordinal);
              });
    });
});

builder.Services.AddSingleton(_ => new HttpClient(new SocketsHttpHandler
{
    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
    PooledConnectionLifetime = TimeSpan.FromMinutes(10)
})
{
    Timeout = TimeSpan.FromSeconds(20)
});

builder.Services.AddSingleton<AmazonDeShopProvider>();
builder.Services.AddSingleton<IShopProvider>(sp => sp.GetRequiredService<AmazonDeShopProvider>());
builder.Services.AddSingleton<UniversalShopProvider>();
builder.Services.AddSingleton<IShopProvider>(sp => sp.GetRequiredService<UniversalShopProvider>());
builder.Services.AddSingleton<ShopRegistry>();
builder.Services.AddSingleton<ProductSearchService>();
builder.Services.AddSingleton<BilligerComparisonService>();
builder.Services.AddSingleton<IToastNotifier, WebToastNotifier>();
builder.Services.AddSingleton(sp => new UserWorkspaceStore(
    dataDir,
    dbPath,
    singleUserMode,
    sp.GetRequiredService<ShopRegistry>(),
    sp.GetRequiredService<AmazonDeShopProvider>(),
    sp.GetRequiredService<UniversalShopProvider>(),
    sp.GetRequiredService<ProductSearchService>(),
    sp.GetRequiredService<BilligerComparisonService>(),
    sp.GetRequiredService<HttpClient>(),
    sp.GetRequiredService<IToastNotifier>()));
builder.Services.AddHostedService<MultiWorkspaceSchedulerService>();
builder.Services.AddSingleton(_ =>
    AffiliateLinkService.LoadFromFileOrDefault(Path.Combine(dataDir, "affiliates.json")));

var app = builder.Build();
app.UseCors();

// Resolve optional built PWA bundle (web/dist)
var webDistCandidates = new[]
{
    Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "..", "web", "dist")),
    Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "wwwroot")),
    Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "wwwroot"))
};
var webDistPath = webDistCandidates.FirstOrDefault(Directory.Exists);
if (webDistPath is not null)
{
    var provider = new PhysicalFileProvider(webDistPath);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = provider });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = provider });
}

var api = app.MapGroup("/api");

api.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    app = "WishPal.Api",
    version = "0.8.0-preview-4",
    isolationMode = singleUserMode ? "single-user" : "per-client"
}));

api.MapGet("/dashboard", async (HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    var ws = store.GetForRequest(ctx);
    var snapshot = await ws.Repository.GetDashboardSnapshotAsync(ct);
    var memberships = snapshot.Memberships.ToDictionary(
        kv => kv.Key.ToString(),
        kv => kv.Value.OrderBy(id => id).ToArray());

    return Results.Ok(new
    {
        items = snapshot.Items,
        groups = snapshot.Groups,
        memberships,
        settings = snapshot.Settings,
        notifications = snapshot.Notifications,
        unreadCount = snapshot.UnreadCount
    });
});

api.MapGet("/items/{id:long}/history", async (long id, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    var repo = store.GetForRequest(ctx).Repository;
    var item = await repo.GetItemByIdAsync(id, ct);
    if (item is null)
    {
        return Results.NotFound(new { error = "Item not found." });
    }

    var points = await repo.GetPriceHistoryAsync(id, ct);
    var sources = await repo.GetItemSourcesAsync(id, ct);
    var sourcePayloads = new List<object>(sources.Count);
    foreach (var src in sources)
    {
        var srcHistory = await repo.GetSourcePriceHistoryAsync(src.Id, ct);
        sourcePayloads.Add(new
        {
            source = src,
            points = srcHistory
        });
    }

    return Results.Ok(new { item, points, sources = sourcePayloads });
});

api.MapPost("/items", async (AddItemRequest req, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Url))
    {
        return Results.BadRequest(new { error = "Product URL is required." });
    }

    var result = await store.GetForRequest(ctx).Checker.AddItemAsync(req.Url.Trim(), req.Category ?? ProductCategory.All, ct);
    if (!result.IsSuccess)
    {
        return Results.BadRequest(new { error = result.ErrorMessage ?? "Could not track item." });
    }

    return Results.Ok(new { item = result.Item, isDuplicate = result.IsDuplicate });
});

api.MapPost("/items/{id:long}/check", async (long id, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    var ws = store.GetForRequest(ctx);
    var item = await ws.Repository.GetItemByIdAsync(id, ct);
    if (item is null)
    {
        return Results.NotFound(new { error = "Item not found." });
    }

    var ok = await ws.Checker.CheckItemAsync(id, ct);
    var updated = await ws.Repository.GetItemByIdAsync(id, ct);
    return Results.Ok(new { success = ok, item = updated });
});

api.MapPost("/items/check-all", async (HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    await store.GetForRequest(ctx).Checker.CheckDueItemsAsync(forceAll: true, ct: ct);
    return Results.Ok(new { success = true });
});

api.MapPatch("/items/{id:long}", async (long id, UpdateItemRequest req, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    var repo = store.GetForRequest(ctx).Repository;
    var item = await repo.GetItemByIdAsync(id, ct);
    if (item is null)
    {
        return Results.NotFound(new { error = "Item not found." });
    }

    if (req.IsFavorite.HasValue)
        await repo.SetItemFavoriteAsync(id, req.IsFavorite.Value, ct);
    if (req.ClearTargetPrice == true)
        await repo.SetItemTargetPriceAsync(id, null, ct);
    else if (req.TargetPriceCents.HasValue)
        await repo.SetItemTargetPriceAsync(id, req.TargetPriceCents.Value > 0 ? req.TargetPriceCents.Value : null, ct);
    if (req.Priority.HasValue)
        await repo.SetItemPriorityAsync(id, Math.Clamp(req.Priority.Value, 0, 5), ct);
    if (req.Notes is not null)
        await repo.SetItemNotesAsync(id, req.Notes, ct);
    if (!string.IsNullOrWhiteSpace(req.Title))
        await repo.SetItemTitleAsync(id, req.Title.Trim(), ct);
    if (req.IsMuted.HasValue)
        await repo.SetItemMutedAsync(id, req.IsMuted.Value, ct);

    var updated = await repo.GetItemByIdAsync(id, ct);
    return Results.Ok(new { item = updated });
});

api.MapDelete("/items/{id:long}", async (long id, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    await store.GetForRequest(ctx).Repository.DeleteItemAsync(id, ct);
    return Results.Ok(new { deleted = true });
});

api.MapPost("/items/{id:long}/compare", async (long id, HttpContext ctx, UserWorkspaceStore store, AffiliateLinkService affiliates, CancellationToken ct) =>
{
    var ws = store.GetForRequest(ctx);
    var item = await ws.Repository.GetItemByIdAsync(id, ct);
    if (item is null)
    {
        return Results.NotFound(new { error = "Item not found." });
    }

    var result = await ws.Comparison.FindTopOffersAsync(item, ct);
    var decoratedOffers = result.TopOffers.Select(o => o with { OfferPageUrl = affiliates.DecorateOutboundUrl(o.OfferPageUrl) }).ToList();
    return Results.Ok(result with { TopOffers = decoratedOffers });
});

api.MapPost("/items/{id:long}/sources", async (long id, AddSourceRequest req, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Url))
    {
        return Results.BadRequest(new { error = "Source URL is required." });
    }

    var source = await store.GetForRequest(ctx).Checker.AddItemGraphSourceAsync(
        id,
        req.SourceName,
        req.Url.Trim(),
        req.KnownPriceCents,
        req.KnownCurrency,
        ct);

    if (source is null)
    {
        return Results.BadRequest(new { error = "Could not add store source." });
    }

    return Results.Ok(new { source });
});

api.MapDelete("/sources/{sourceId:long}", async (long sourceId, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    await store.GetForRequest(ctx).Repository.DeleteItemSourceAsync(sourceId, ct);
    return Results.Ok(new { deleted = true });
});

api.MapGet("/search", async (
    string q,
    ProductCategory? category,
    int? maxResults,
    bool? verifiedOnly,
    ProductSearchService searchService,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(q))
    {
        return Results.Ok(new
        {
            retail = Array.Empty<ProductSearchCandidate>(),
            used = Array.Empty<ProductSearchCandidate>(),
            usedLinks = Array.Empty<QuickSearchLink>()
        });
    }

    var cat = category ?? ProductCategory.All;
    var limit = Math.Clamp(maxResults ?? 8, 1, 30);
    var verified = verifiedOnly ?? false;

    var retailTask = searchService.SearchByNameAsync(q.Trim(), cat, limit, verified, ct);
    var usedTask = searchService.SearchUsedByNameAsync(q.Trim(), limit, ct);
    await Task.WhenAll(retailTask, usedTask);

    return Results.Ok(new
    {
        retail = await retailTask,
        used = await usedTask,
        usedLinks = ProductSearchService.BuildUsedMarketplaceLinks(q.Trim())
    });
});

api.MapPost("/groups", async (CreateGroupRequest req, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Name))
    {
        return Results.BadRequest(new { error = "Group name is required." });
    }

    var repo = store.GetForRequest(ctx).Repository;
    var group = await repo.CreateGroupAsync(req.Name.Trim(), ct);
    if (!string.IsNullOrWhiteSpace(req.ColorHex))
    {
        await repo.SetGroupColorAsync(group.Id, req.ColorHex.Trim(), ct);
        group = group with { ColorHex = req.ColorHex.Trim() };
    }

    return Results.Ok(new { group });
});

api.MapPatch("/groups/{id:long}", async (long id, UpdateGroupRequest req, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    var repo = store.GetForRequest(ctx).Repository;
    if (!string.IsNullOrWhiteSpace(req.Name))
        await repo.RenameGroupAsync(id, req.Name.Trim(), ct);
    if (req.ExcludeFromTotal.HasValue)
        await repo.SetGroupExcludeFromTotalAsync(id, req.ExcludeFromTotal.Value, ct);
    if (!string.IsNullOrWhiteSpace(req.ColorHex))
        await repo.SetGroupColorAsync(id, req.ColorHex.Trim(), ct);

    var groups = await repo.GetAllGroupsAsync(ct);
    var updated = groups.FirstOrDefault(g => g.Id == id);
    return updated is null ? Results.NotFound() : Results.Ok(new { group = updated });
});

api.MapDelete("/groups/{id:long}", async (long id, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    await store.GetForRequest(ctx).Repository.DeleteGroupAsync(id, ct);
    return Results.Ok(new { deleted = true });
});

api.MapPut("/groups/{groupId:long}/items/{itemId:long}", async (long groupId, long itemId, MembershipRequest req, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    await store.GetForRequest(ctx).Repository.SetItemGroupMembershipAsync(itemId, groupId, req.IsMember, ct);
    return Results.Ok(new { updated = true });
});

api.MapPost("/notifications/read-all", async (HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    await store.GetForRequest(ctx).Repository.MarkAllNotificationsReadAsync(ct);
    return Results.Ok(new { updated = true });
});

api.MapPost("/notifications/{id:long}/read", async (long id, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    await store.GetForRequest(ctx).Repository.MarkNotificationReadAsync(id, ct);
    return Results.Ok(new { updated = true });
});

api.MapPut("/settings", async (AppSettings settings, HttpContext ctx, UserWorkspaceStore store, CancellationToken ct) =>
{
    var repo = store.GetForRequest(ctx).Repository;
    await repo.SaveSettingsAsync(settings, ct);
    var saved = await repo.GetSettingsAsync(ct);
    return Results.Ok(new { settings = saved });
});

if (webDistPath is not null)
{
    var indexFile = Path.Combine(webDistPath, "index.html");
    if (File.Exists(indexFile))
    {
        app.MapFallback(async ctx =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                ctx.Response.StatusCode = 404;
                return;
            }
            ctx.Response.ContentType = "text/html; charset=utf-8";
            await ctx.Response.SendFileAsync(indexFile);
        });
    }
}

var portEnv = Environment.GetEnvironmentVariable("PORT");
if (app.Urls.Count == 0 && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")) && !args.Any(a => a.StartsWith("--urls", StringComparison.OrdinalIgnoreCase)))
{
    var port = !string.IsNullOrWhiteSpace(portEnv) ? portEnv : "5088";
    app.Urls.Add($"http://0.0.0.0:{port}");
}

var inContainer = string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase);
var disableBrowserEnv = string.Equals(Environment.GetEnvironmentVariable("WISHPAL_NO_BROWSER"), "1", StringComparison.OrdinalIgnoreCase);
if (!inContainer && !disableBrowserEnv && !noBrowserFlag && string.IsNullOrWhiteSpace(portEnv))
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        try
        {
            const string url = "http://localhost:5088";
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start("open", url);
            }
            else if (OperatingSystem.IsLinux())
            {
                Process.Start("xdg-open", url);
            }
        }
        catch
        {
            // Keep server running even if default browser cannot be launched
        }
    });
}

app.Run();

sealed record AddItemRequest(string Url, ProductCategory? Category);
sealed record UpdateItemRequest(
    bool? IsFavorite,
    int? TargetPriceCents,
    bool? ClearTargetPrice,
    int? Priority,
    string? Notes,
    string? Title,
    bool? IsMuted);
sealed record AddSourceRequest(string? SourceName, string Url, int? KnownPriceCents, string? KnownCurrency);
sealed record CreateGroupRequest(string Name, string? ColorHex);
sealed record UpdateGroupRequest(string? Name, bool? ExcludeFromTotal, string? ColorHex);
sealed record MembershipRequest(bool IsMember);

sealed class WebToastNotifier : IToastNotifier
{
    public void ShowPriceAlert(
        TrackedItem item,
        NotificationKind kind,
        int oldPriceCents,
        int newPriceCents,
        int? discountPercent)
    {
        // Alerts are persisted to SQLite by PriceCheckService and surfaced in the Web App Alerts tab.
    }
}

sealed class MultiWorkspaceSchedulerService : BackgroundService
{
    private readonly UserWorkspaceStore _store;

    public MultiWorkspaceSchedulerService(UserWorkspaceStore store)
    {
        _store = store;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                foreach (var ws in _store.GetAllActive())
                {
                    if (stoppingToken.IsCancellationRequested) break;
                    try
                    {
                        await ws.Checker.CheckDueItemsAsync(forceAll: false, ct: stoppingToken);
                    }
                    catch
                    {
                        // Keep checking remaining workspaces
                    }
                }
            }
            catch
            {
                // Keep background service alive
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(30), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
