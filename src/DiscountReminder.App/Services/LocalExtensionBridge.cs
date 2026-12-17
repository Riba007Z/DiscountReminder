using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using DiscountReminder.App.ViewModels;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Services;
using DiscountReminder.Core.Storage;

namespace DiscountReminder.App.Services;

public sealed class LocalExtensionBridge : IDisposable
{
    public const int Port = 47891;
    private const string Prefix = "http://127.0.0.1:47891/";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly DiscountRepository _repo;
    private readonly PriceCheckService _priceCheckService;
    private readonly MainFlyoutViewModel _viewModel;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;

    private sealed class TrackRequestPayload
    {
        public string? Url { get; set; }
        public string? Title { get; set; }
        public int? PriceCents { get; set; }
        public int? OriginalPriceCents { get; set; }
        public string? Currency { get; set; }
        public string? ImageUrl { get; set; }
        public string? Category { get; set; }
        public long? GroupId { get; set; }
        public int? Priority { get; set; }
        public int? TargetPriceCents { get; set; }
    }

    public LocalExtensionBridge(
        DiscountRepository repo,
        PriceCheckService priceCheckService,
        MainFlyoutViewModel viewModel)
    {
        _repo = repo;
        _priceCheckService = priceCheckService;
        _viewModel = viewModel;
    }

    public void Start()
    {
        if (_listener is not null) return;

        try
        {
            var listener = new HttpListener();
            listener.Prefixes.Add(Prefix);
            listener.Start();
            _listener = listener;
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => ListenLoopAsync(listener, _cts.Token));
        }
        catch
        {
            // Non-fatal if port is already bound by another instance or blocked
        }
    }

    private async Task ListenLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().WaitAsync(ct);
            }
            catch
            {
                break;
            }

            _ = Task.Run(() => HandleRequestAsync(ctx, ct), ct);
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        var req = ctx.Request;
        var resp = ctx.Response;
        resp.Headers["Access-Control-Allow-Origin"] = "*";
        resp.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
        resp.Headers["Access-Control-Allow-Headers"] = "Content-Type";

        try
        {
            if (string.Equals(req.HttpMethod, "OPTIONS", StringComparison.OrdinalIgnoreCase))
            {
                resp.StatusCode = 204;
                resp.Close();
                return;
            }

            var path = req.Url?.AbsolutePath?.TrimEnd('/') ?? string.Empty;
            if (string.Equals(req.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase)
                && string.Equals(path, "/health", StringComparison.OrdinalIgnoreCase))
            {
                await WriteJsonAsync(resp, 200, new { ok = true, app = "DiscountReminder" });
                return;
            }

            if (string.Equals(req.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase)
                && string.Equals(path, "/groups", StringComparison.OrdinalIgnoreCase))
            {
                var groups = await _repo.GetAllGroupsAsync(ct);
                await WriteJsonAsync(resp, 200, new
                {
                    ok = true,
                    groups = groups.Select(g => new { id = g.Id, name = g.Name }).ToArray()
                });
                return;
            }

            if (string.Equals(req.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase)
                && string.Equals(path, "/track", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new StreamReader(req.InputStream, req.ContentEncoding ?? Encoding.UTF8);
                var body = await reader.ReadToEndAsync(ct);
                var payload = JsonSerializer.Deserialize<TrackRequestPayload>(body, JsonOptions);

                if (payload is null || string.IsNullOrWhiteSpace(payload.Url))
                {
                    await WriteJsonAsync(resp, 400, new { ok = false, error = "Missing product URL." });
                    return;
                }

                var category = Enum.TryParse<ProductCategory>(payload.Category, true, out var cat)
                    ? cat
                    : ProductCategory.All;

                AddItemResult result;
                if (payload.PriceCents is > 0 && !string.IsNullOrWhiteSpace(payload.Title))
                {
                    int? discountPct = null;
                    if (payload.OriginalPriceCents.HasValue && payload.OriginalPriceCents.Value > payload.PriceCents.Value)
                    {
                        discountPct = (int)Math.Round(
                            (payload.OriginalPriceCents.Value - payload.PriceCents.Value) * 100.0 / payload.OriginalPriceCents.Value,
                            MidpointRounding.AwayFromZero);
                    }

                    var captured = ProductFetchResult.Success(
                        title: payload.Title.Trim(),
                        imageUrl: string.IsNullOrWhiteSpace(payload.ImageUrl) ? null : payload.ImageUrl.Trim(),
                        currentPriceCents: payload.PriceCents.Value,
                        originalPriceCents: payload.OriginalPriceCents,
                        discountPercent: discountPct,
                        currency: string.IsNullOrWhiteSpace(payload.Currency) ? "EUR" : payload.Currency.Trim().ToUpperInvariant());

                    result = await _priceCheckService.SaveCapturedItemAsync(payload.Url, captured, category, ct);
                }
                else
                {
                    result = await _priceCheckService.AddItemAsync(payload.Url, category, ct);
                }

                if (result.Item is not null)
                {
                    var itemId = result.Item.Id;
                    if (payload.GroupId.HasValue && payload.GroupId.Value > 0)
                    {
                        await _repo.SetItemGroupMembershipAsync(itemId, payload.GroupId.Value, true, ct);
                    }

                    if (payload.Priority is >= 1 and <= 5)
                    {
                        await _repo.SetItemPriorityAsync(itemId, payload.Priority.Value, ct);
                    }

                    if (payload.TargetPriceCents is > 0)
                    {
                        await _repo.SetItemTargetPriceAsync(itemId, payload.TargetPriceCents.Value, ct);
                    }

                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () =>
                    {
                        await _viewModel.SelectAndFocusItemByIdAsync(itemId);
                    });

                    await WriteJsonAsync(resp, 200, new
                    {
                        ok = true,
                        duplicate = result.IsDuplicate,
                        title = result.Item.Title,
                        price = result.Item.FormattedCurrentPrice
                    });
                    return;
                }

                await WriteJsonAsync(resp, 422, new { ok = false, error = result.ErrorMessage ?? "Could not track item." });
                return;
            }

            await WriteJsonAsync(resp, 404, new { ok = false, error = "Not found." });
        }
        catch (Exception ex)
        {
            try
            {
                await WriteJsonAsync(resp, 500, new { ok = false, error = ex.Message });
            }
            catch
            {
                // Ignore response write errors on closed sockets
            }
        }
    }

    private static async Task WriteJsonAsync(HttpListenerResponse resp, int statusCode, object obj)
    {
        resp.StatusCode = statusCode;
        resp.ContentType = "application/json; charset=utf-8";
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(obj));
        resp.ContentLength64 = bytes.Length;
        await resp.OutputStream.WriteAsync(bytes);
        resp.Close();
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try
        {
            _listener?.Stop();
            _listener?.Close();
        }
        catch
        {
            // Ignore shutdown errors
        }
        _cts?.Dispose();
        _listener = null;
    }
}
