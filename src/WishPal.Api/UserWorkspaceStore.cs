using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Services;
using DiscountReminder.Core.Storage;

namespace WishPal.Api;

public sealed record UserWorkspace(
    string Key,
    DiscountRepository Repository,
    PriceCheckService Checker,
    IPriceComparisonService Comparison);

public sealed partial class UserWorkspaceStore
{
    public const string ClientHeaderName = "X-WishPal-Client";

    private readonly string _dataDir;
    private readonly string _defaultDbPath;
    private readonly bool _singleUserMode;
    private readonly ShopRegistry _shops;
    private readonly AmazonDeShopProvider _amazonProvider;
    private readonly UniversalShopProvider _universalProvider;
    private readonly ProductSearchService _searchService;
    private readonly BilligerComparisonService _billiger;
    private readonly HttpClient _httpClient;
    private readonly IToastNotifier _toastNotifier;
    private readonly ConcurrentDictionary<string, UserWorkspace> _cache = new(StringComparer.OrdinalIgnoreCase);

    public UserWorkspaceStore(
        string dataDir,
        string defaultDbPath,
        bool singleUserMode,
        ShopRegistry shops,
        AmazonDeShopProvider amazonProvider,
        UniversalShopProvider universalProvider,
        ProductSearchService searchService,
        BilligerComparisonService billiger,
        HttpClient httpClient,
        IToastNotifier toastNotifier)
    {
        _dataDir = dataDir;
        _defaultDbPath = defaultDbPath;
        _singleUserMode = singleUserMode;
        _shops = shops;
        _amazonProvider = amazonProvider;
        _universalProvider = universalProvider;
        _searchService = searchService;
        _billiger = billiger;
        _httpClient = httpClient;
        _toastNotifier = toastNotifier;
    }

    public UserWorkspace GetForRequest(HttpContext context)
    {
        if (_singleUserMode)
        {
            return GetOrCreate("default", _defaultDbPath);
        }

        var rawClientId = context.Request.Headers[ClientHeaderName].FirstOrDefault()?.Trim();
        if (!string.IsNullOrWhiteSpace(rawClientId) && ValidClientIdRegex().IsMatch(rawClientId))
        {
            var usersDir = Path.Combine(_dataDir, "users");
            Directory.CreateDirectory(usersDir);
            var userDbPath = Path.Combine(usersDir, $"{rawClientId}.db");
            return GetOrCreate($"user:{rawClientId}", userDbPath);
        }

        return GetOrCreate("default", _defaultDbPath);
    }

    public UserWorkspace GetDefault() => GetOrCreate("default", _defaultDbPath);

    public IEnumerable<UserWorkspace> GetAllActive() => _cache.Values;

    private UserWorkspace GetOrCreate(string cacheKey, string dbPath)
    {
        return _cache.GetOrAdd(cacheKey, _ =>
        {
            var dir = Path.GetDirectoryName(dbPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var connectionString = $"Data Source={dbPath}";
            DatabaseInitializer.Initialize(connectionString);

            var repo = new DiscountRepository(connectionString);
            var checker = new PriceCheckService(repo, _shops, _toastNotifier);
            var comparison = new MultiSourceComparisonService(
                _billiger,
                _amazonProvider,
                _universalProvider,
                _searchService,
                repo,
                _httpClient);

            return new UserWorkspace(cacheKey, repo, checker, comparison);
        });
    }

    [GeneratedRegex("^[a-zA-Z0-9_-]{8,64}$")]
    private static partial Regex ValidClientIdRegex();
}
