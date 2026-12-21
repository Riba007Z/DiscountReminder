using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using DiscountReminder.Core.Integrations;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Services;
using DiscountReminder.Core.Storage;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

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

var connectionString = $"Data Source={dbPath}";
DatabaseInitializer.Initialize(connectionString);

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

builder.Services.AddSingleton(_ => new DiscountRepository(connectionString));
builder.Services.AddSingleton<AmazonDeShopProvider>();
builder.Services.AddSingleton<IShopProvider>(sp => sp.GetRequiredService<AmazonDeShopProvider>());
builder.Services.AddSingleton<UniversalShopProvider>();
builder.Services.AddSingleton<IShopProvider>(sp => sp.GetRequiredService<UniversalShopProvider>());
builder.Services.AddSingleton<ShopRegistry>();
builder.Services.AddSingleton<ProductSearchService>();
builder.Services.AddSingleton<BilligerComparisonService>();
builder.Services.AddSingleton<IPriceComparisonService, MultiSourceComparisonService>();
builder.Services.AddSingleton<IToastNotifier, WebToastNotifier>();
builder.Services.AddSingleton<PriceCheckService>();
builder.Services.AddSingleton<DailyCheckScheduler>();
builder.Services.AddHostedService<SchedulerHostedService>();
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

api.MapGet("/health", () => Results.Ok(new { status = "ok", app = "WishPal.Api", version = "0.8.0-preview-2" }));

api.MapGet("/dashboard", async (DiscountRepository repo, CancellationToken ct) =>
{
    var snapshot = await repo.GetDashboardSnapshotAsync(ct);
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

api.MapGet("/items/{id:long}/history", async (long id, DiscountRepository repo, CancellationToken ct) =>
{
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

api.MapPost("/items", async (AddItemRequest req, PriceCheckService checker, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Url))
    {
        return Results.BadRequest(new { error = "Product URL is required." });
    }

    var result = await checker.AddItemAsync(req.Url.Trim(), req.Category ?? ProductCategory.All, ct);
    if (!result.IsSuccess)
    {
        return Results.BadRequest(new { error = result.ErrorMessage ?? "Could not track item." });
    }

    return Results.Ok(new { item = result.Item, isDuplicate = result.IsDuplicate });
});

api.MapPost("/items/{id:long}/check", async (long id, PriceCheckService checker, DiscountRepository repo, CancellationToken ct) =>
{
    var item = await repo.GetItemByIdAsync(id, ct);
    if (item is null)
    {
        return Results.NotFound(new { error = "Item not found." });
    }

    var ok = await checker.CheckItemAsync(id, ct);
    var updated = await repo.GetItemByIdAsync(id, ct);
    return Results.Ok(new { success = ok, item = updated });
});

api.MapPost("/items/check-all", async (PriceCheckService checker, CancellationToken ct) =>
{
    await checker.CheckDueItemsAsync(forceAll: true, ct: ct);
    return Results.Ok(new { success = true });
});

api.MapPatch("/items/{id:long}", async (long id, UpdateItemRequest req, DiscountRepository repo, CancellationToken ct) =>
{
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

api.MapDelete("/items/{id:long}", async (long id, DiscountRepository repo, CancellationToken ct) =>
{
    await repo.DeleteItemAsync(id, ct);
    return Results.Ok(new { deleted = true });
});

api.MapPost("/items/{id:long}/compare", async (long id, DiscountRepository repo, IPriceComparisonService comparison, AffiliateLinkService affiliates, CancellationToken ct) =>
{
    var item = await repo.GetItemByIdAsync(id, ct);
    if (item is null)
    {
        return Results.NotFound(new { error = "Item not found." });
    }

    var result = await comparison.FindTopOffersAsync(item, ct);
    var decoratedOffers = result.TopOffers.Select(o => o with { OfferPageUrl = affiliates.DecorateOutboundUrl(o.OfferPageUrl) }).ToList();
    return Results.Ok(result with { TopOffers = decoratedOffers });
});

api.MapPost("/items/{id:long}/sources", async (long id, AddSourceRequest req, PriceCheckService checker, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Url))
    {
        return Results.BadRequest(new { error = "Source URL is required." });
    }

    var source = await checker.AddItemGraphSourceAsync(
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

api.MapDelete("/sources/{sourceId:long}", async (long sourceId, DiscountRepository repo, CancellationToken ct) =>
{
    await repo.DeleteItemSourceAsync(sourceId, ct);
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

api.MapPost("/groups", async (CreateGroupRequest req, DiscountRepository repo, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Name))
    {
        return Results.BadRequest(new { error = "Group name is required." });
    }

    var group = await repo.CreateGroupAsync(req.Name.Trim(), ct);
    if (!string.IsNullOrWhiteSpace(req.ColorHex))
    {
        await repo.SetGroupColorAsync(group.Id, req.ColorHex.Trim(), ct);
        group = group with { ColorHex = req.ColorHex.Trim() };
    }

    return Results.Ok(new { group });
});

api.MapPatch("/groups/{id:long}", async (long id, UpdateGroupRequest req, DiscountRepository repo, CancellationToken ct) =>
{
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

api.MapDelete("/groups/{id:long}", async (long id, DiscountRepository repo, CancellationToken ct) =>
{
    await repo.DeleteGroupAsync(id, ct);
    return Results.Ok(new { deleted = true });
});

api.MapPut("/groups/{groupId:long}/items/{itemId:long}", async (long groupId, long itemId, MembershipRequest req, DiscountRepository repo, CancellationToken ct) =>
{
    await repo.SetItemGroupMembershipAsync(itemId, groupId, req.IsMember, ct);
    return Results.Ok(new { updated = true });
});

api.MapPost("/notifications/read-all", async (DiscountRepository repo, CancellationToken ct) =>
{
    await repo.MarkAllNotificationsReadAsync(ct);
    return Results.Ok(new { updated = true });
});

api.MapPost("/notifications/{id:long}/read", async (long id, DiscountRepository repo, CancellationToken ct) =>
{
    await repo.MarkNotificationReadAsync(id, ct);
    return Results.Ok(new { updated = true });
});

api.MapPut("/settings", async (AppSettings settings, DiscountRepository repo, DailyCheckScheduler scheduler, CancellationToken ct) =>
{
    await repo.SaveSettingsAsync(settings, ct);
    scheduler.Reschedule();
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
        // Alerts are persisted to SQLite by PriceCheckService and surfaced via the Web App Alerts tab.
    }
}

sealed class SchedulerHostedService : IHostedService
{
    private readonly DailyCheckScheduler _scheduler;

    public SchedulerHostedService(DailyCheckScheduler scheduler)
    {
        _scheduler = scheduler;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _scheduler.Start(TimeSpan.FromSeconds(20));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _scheduler.Dispose();
        return Task.CompletedTask;
    }
}
