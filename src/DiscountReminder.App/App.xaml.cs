using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Windows;
using DiscountReminder.App.Services;
using DiscountReminder.App.ViewModels;
using DiscountReminder.App.Views;
using DiscountReminder.Core.Integrations;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Services;
using DiscountReminder.Core.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Toolkit.Uwp.Notifications;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Application = System.Windows.Application;
using Forms = System.Windows.Forms;

namespace DiscountReminder.App;

public partial class App : Application
{
    private const string MutexName = "Local\\DiscountReminder_SingleInstance_Mutex";
    private const string ActivationEventName = "Local\\DiscountReminder_Activate_Event";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activationEvent;
    private CancellationTokenSource? _activationCts;
    private ServiceProvider? _services;
    private Forms.NotifyIcon? _trayIcon;
    private System.Drawing.Icon? _currentTrayIconHandle;
    private FlyoutWindow? _flyoutWindow;
    private Forms.ToolStripMenuItem? _startupMenuItem;
    private AccentPalette _activeAccentPalette = AccentPalette.EmeraldTeal;
    private int _lastUnreadCount;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            AppLogger.Error("DispatcherUnhandledException", args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            AppLogger.Error("AppDomain.UnhandledException", args.ExceptionObject as Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLogger.Error("TaskScheduler.UnobservedTaskException", args.Exception);
            args.SetObserved();
        };

        AppLogger.Info("DiscountReminder starting up.");

        _singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out var isNewInstance);
        if (!isNewInstance)
        {
            SignalExistingInstance();
            Shutdown();
            return;
        }

        StartActivationListener();
        RegisterToastActivationHandler();

        var appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DiscountReminder");
        Directory.CreateDirectory(appDataDir);
        var dbPath = Path.Combine(appDataDir, "prices.db");
        var connectionString = $"Data Source={dbPath}";
        DatabaseInitializer.Initialize(connectionString);

        var serviceCollection = new ServiceCollection();
        ConfigureServices(serviceCollection, connectionString);
        _services = serviceCollection.BuildServiceProvider();

        var repo = _services.GetRequiredService<DiscountRepository>();
        var settings = await repo.GetSettingsAsync();
        ApplyTheme(settings.Theme);
        ApplyAccentPalette(settings.AccentPalette, updateShortcuts: false);

        var vm = _services.GetRequiredService<MainFlyoutViewModel>();
        vm.UnreadCountChanged += UpdateTrayBadge;
        vm.ThemeChanged += ApplyTheme;
        vm.AccentPaletteChanged += p => ApplyAccentPalette(p, updateShortcuts: true);
        await vm.LoadAsync();

        _flyoutWindow = _services.GetRequiredService<FlyoutWindow>();
        SetupTrayIcon();
        ApplyAccentPalette(vm.SelectedAccentPalette, updateShortcuts: true);
        UpdateTrayBadge(vm.UnreadCount);

        var scheduler = _services.GetRequiredService<DailyCheckScheduler>();
        scheduler.Start();
        var bridge = _services.GetRequiredService<LocalExtensionBridge>();
        bridge.Start();
        _ = vm.CheckForUpdatesSilentAsync();

        var startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        if (!startMinimized)
        {
            _flyoutWindow.ShowFlyout();
        }
    }

    private static void ConfigureServices(IServiceCollection services, string connectionString)
    {
        services.AddSingleton(_ => new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10)
        })
        {
            Timeout = TimeSpan.FromSeconds(20)
        });

        services.AddSingleton<DiscountRepository>(_ => new DiscountRepository(connectionString));
        services.AddSingleton<AmazonDeShopProvider>();
        services.AddSingleton<IShopProvider>(sp => sp.GetRequiredService<AmazonDeShopProvider>());
        services.AddSingleton<UniversalShopProvider>();
        services.AddSingleton<IShopProvider>(sp => sp.GetRequiredService<UniversalShopProvider>());
        services.AddSingleton<ShopRegistry>();
        services.AddSingleton<ProductSearchService>();
        services.AddSingleton<BilligerComparisonService>();
        services.AddSingleton<IPriceComparisonService, MultiSourceComparisonService>();
        services.AddSingleton<IBrowserFallbackFetcher, WebViewBrowserFallbackFetcher>();
        services.AddSingleton<IToastNotifier, WindowsToastNotifier>();
        services.AddSingleton<PriceCheckService>();
        services.AddSingleton<DailyCheckScheduler>();
        services.AddSingleton<StartupRegistrationService>();
        services.AddSingleton<GitHubUpdateService>();
        services.AddSingleton<LocalExtensionBridge>();
        services.AddSingleton(_ =>
        {
            var cfgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiscountReminder");
            return AffiliateLinkService.LoadFromFileOrDefault(Path.Combine(cfgDir, "affiliates.json"));
        });
        services.AddSingleton(sp =>
        {
            var cfgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiscountReminder");
            return ProductFeedService.LoadFromFileOrDefault(sp.GetRequiredService<HttpClient>(), Path.Combine(cfgDir, "integrations.json"));
        });
        services.AddSingleton<MainFlyoutViewModel>();
        services.AddSingleton<FlyoutWindow>();
    }

    private void SetupTrayIcon()
    {
        var startupService = _services!.GetRequiredService<StartupRegistrationService>();
        var checkService = _services!.GetRequiredService<PriceCheckService>();

        var contextMenu = new Forms.ContextMenuStrip();

        var openItem = new Forms.ToolStripMenuItem("Open WishPal");
        openItem.Click += (_, _) => Dispatcher.Invoke(() => _flyoutWindow?.ShowFlyout());

        var checkNowItem = new Forms.ToolStripMenuItem("Check Prices Now");
        checkNowItem.Click += async (_, _) =>
        {
            try
            {
                await checkService.CheckDueItemsAsync(forceAll: true);
            }
            catch
            {
                // Keep tray responsive on transient network failures
            }
        };

        _startupMenuItem = new Forms.ToolStripMenuItem("Start with Windows")
        {
            CheckOnClick = true,
            Checked = startupService.IsEnabled()
        };
        _startupMenuItem.CheckedChanged += (_, _) =>
        {
            startupService.SetEnabled(_startupMenuItem.Checked);
        };

        var exitItem = new Forms.ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => Dispatcher.Invoke(Shutdown);

        contextMenu.Items.Add(openItem);
        contextMenu.Items.Add(checkNowItem);
        contextMenu.Items.Add(new Forms.ToolStripSeparator());
        contextMenu.Items.Add(_startupMenuItem);
        contextMenu.Items.Add(new Forms.ToolStripSeparator());
        contextMenu.Items.Add(exitItem);

        _currentTrayIconHandle = TrayIconBadgeRenderer.CreateTrayIcon(0, AccentPaletteCatalog.Get(_activeAccentPalette).IcoPackUri);
        _trayIcon = new Forms.NotifyIcon
        {
            Text = "WishPal",
            Icon = _currentTrayIconHandle,
            ContextMenuStrip = contextMenu,
            Visible = true
        };

        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                Dispatcher.Invoke(() => _flyoutWindow?.ToggleFlyout());
            }
        };
    }

    public void UpdateTrayBadge(int unreadCount)
    {
        Dispatcher.Invoke(() =>
        {
            _lastUnreadCount = unreadCount;
            if (_trayIcon is null)
            {
                return;
            }

            var nextIcon = TrayIconBadgeRenderer.CreateTrayIcon(unreadCount, AccentPaletteCatalog.Get(_activeAccentPalette).IcoPackUri);
            var oldIcon = _currentTrayIconHandle;
            _currentTrayIconHandle = nextIcon;
            _trayIcon.Icon = nextIcon;
            oldIcon?.Dispose();

            var text = unreadCount > 0
                ? $"WishPal ({unreadCount} unread deal{(unreadCount == 1 ? "" : "s")})"
                : "WishPal";
            _trayIcon.Text = text.Length <= 63 ? text : text[..63];
        });
    }

    public void ApplyAccentPalette(AccentPalette palette) => ApplyAccentPalette(palette, updateShortcuts: true);

    private void ApplyAccentPalette(AccentPalette palette, bool updateShortcuts)
    {
        Dispatcher.Invoke(() =>
        {
            _activeAccentPalette = palette;
            var info = AccentPaletteCatalog.Get(palette);

            var primary = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(info.PrimaryHex);
            var secondary = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(info.SecondaryHex);
            var soft = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(info.SoftHex);
            var buttonFg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(info.ButtonForegroundHex);

            var primaryBrush = new SolidColorBrush(primary);
            primaryBrush.Freeze();
            var secondaryBrush = new SolidColorBrush(secondary);
            secondaryBrush.Freeze();
            var softBrush = new SolidColorBrush(soft);
            softBrush.Freeze();
            var buttonFgBrush = new SolidColorBrush(buttonFg);
            buttonFgBrush.Freeze();
            var glowBrush = new LinearGradientBrush(
                System.Windows.Media.Color.FromArgb(40, primary.R, primary.G, primary.B),
                System.Windows.Media.Color.FromArgb(0, primary.R, primary.G, primary.B),
                new System.Windows.Point(0, 0),
                new System.Windows.Point(1, 1));
            glowBrush.Freeze();

            Resources["AppAccentBrush"] = primaryBrush;
            Resources["AppAccentSecondaryBrush"] = secondaryBrush;
            Resources["AppAccentSoftBrush"] = softBrush;
            Resources["AppAccentButtonForegroundBrush"] = buttonFgBrush;
            Resources["AppAccentHeaderGlowBrush"] = glowBrush;

            if (_flyoutWindow is not null)
            {
                TrayIconBadgeRenderer.ApplyWindowTaskbarIcon(_flyoutWindow, info.IconPackUri);
            }

            if (updateShortcuts)
            {
                try
                {
                    using var icoStream = GetResourceStream(new Uri(info.IcoPackUri, UriKind.Absolute))?.Stream;
                    if (icoStream is not null)
                    {
                        using var ms = new MemoryStream();
                        icoStream.CopyTo(ms);
                        var bytes = ms.ToArray();
                        _ = Task.Run(() =>
                        {
                            try
                            {
                                ShortcutIconUpdater.UpdateForPalette(info, bytes);
                            }
                            catch
                            {
                                // Keep existing shortcut icons if background update fails
                            }
                        });
                    }
                }
                catch
                {
                    // Keep existing shortcut icons if theme resource cannot be read
                }
            }

            UpdateTrayBadge(_lastUnreadCount);
        });
    }

    public void ApplyTheme(AppThemePreference preference)
    {
        Dispatcher.Invoke(() =>
        {
            if (preference == AppThemePreference.System)
            {
                ApplicationThemeManager.ApplySystemTheme();
            }
            else
            {
                var theme = preference == AppThemePreference.Light
                    ? ApplicationTheme.Light
                    : ApplicationTheme.Dark;

                ApplicationThemeManager.Apply(theme, WindowBackdropType.Mica, updateAccent: true);
            }

            _services?.GetService<MainFlyoutViewModel>()?.NotifyThemeApplied();
        });
    }

    private void RegisterToastActivationHandler()
    {
        ToastNotificationManagerCompat.OnActivated += toastArgs =>
        {
            var args = ToastArguments.Parse(toastArgs.Argument);
            if (args.TryGetValue("url", out var url)
                && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            else
            {
                Dispatcher.Invoke(() => _flyoutWindow?.ShowFlyout());
            }
        };
    }

    private void StartActivationListener()
    {
        _activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName);
        _activationCts = new CancellationTokenSource();
        var ct = _activationCts.Token;

        Task.Run(() =>
        {
            var handles = new WaitHandle[] { _activationEvent, ct.WaitHandle };
            while (!ct.IsCancellationRequested)
            {
                var signaled = WaitHandle.WaitAny(handles);
                if (signaled == 0)
                {
                    Dispatcher.Invoke(() => _flyoutWindow?.ShowFlyout());
                }
            }
        }, ct);
    }

    private static void SignalExistingInstance()
    {
        try
        {
            using var existing = EventWaitHandle.OpenExisting(ActivationEventName);
            existing.Set();
        }
        catch
        {
            // Ignore if existing instance is still initializing
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _activationCts?.Cancel();
        _activationCts?.Dispose();
        _activationCts = null;
        _activationEvent?.Dispose();
        _activationEvent = null;

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _currentTrayIconHandle?.Dispose();
        _currentTrayIconHandle = null;

        _services?.Dispose();
        _singleInstanceMutex?.Dispose();

        base.OnExit(e);
    }
}
