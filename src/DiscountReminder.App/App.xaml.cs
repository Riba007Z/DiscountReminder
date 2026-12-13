using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using DiscountReminder.App.Services;
using DiscountReminder.App.ViewModels;
using DiscountReminder.App.Views;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Services;
using DiscountReminder.Core.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Toolkit.Uwp.Notifications;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Tray.Controls;
using MenuItem = Wpf.Ui.Controls.MenuItem;

namespace DiscountReminder.App;

public partial class App : Application
{
    private const string MutexName = "Global\\DiscountReminder_SingleInstance_Mutex";
    private const string ActivationEventName = "Global\\DiscountReminder_Activate_Event";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activationEvent;
    private CancellationTokenSource? _activationCts;
    private ServiceProvider? _services;
    private NotifyIcon? _trayIcon;
    private FlyoutWindow? _flyoutWindow;
    private MenuItem? _startupMenuItem;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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

        var vm = _services.GetRequiredService<MainFlyoutViewModel>();
        vm.UnreadCountChanged += UpdateTrayBadge;
        vm.ThemeChanged += ApplyTheme;
        await vm.LoadAsync();

        _flyoutWindow = _services.GetRequiredService<FlyoutWindow>();
        SetupTrayIcon();
        UpdateTrayBadge(vm.UnreadCount);

        var scheduler = _services.GetRequiredService<DailyCheckScheduler>();
        scheduler.Start();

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
        services.AddSingleton<IShopProvider, AmazonDeShopProvider>();
        services.AddSingleton<ShopRegistry>();
        services.AddSingleton<IToastNotifier, WindowsToastNotifier>();
        services.AddSingleton<PriceCheckService>();
        services.AddSingleton<DailyCheckScheduler>();
        services.AddSingleton<StartupRegistrationService>();
        services.AddSingleton<MainFlyoutViewModel>();
        services.AddSingleton<FlyoutWindow>();
    }

    private void SetupTrayIcon()
    {
        var startupService = _services!.GetRequiredService<StartupRegistrationService>();
        var checkService = _services!.GetRequiredService<PriceCheckService>();

        var contextMenu = new ContextMenu();

        var openItem = new MenuItem { Header = "Open DiscountReminder" };
        openItem.Click += (_, _) => _flyoutWindow?.ShowFlyout();

        var checkNowItem = new MenuItem { Header = "Check Prices Now" };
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

        _startupMenuItem = new MenuItem
        {
            Header = "Start with Windows",
            IsCheckable = true,
            IsChecked = startupService.IsEnabled()
        };
        _startupMenuItem.Click += (_, _) =>
        {
            startupService.SetEnabled(_startupMenuItem.IsChecked);
        };

        var exitItem = new MenuItem { Header = "Exit" };
        exitItem.Click += (_, _) => Shutdown();

        contextMenu.Items.Add(openItem);
        contextMenu.Items.Add(checkNowItem);
        contextMenu.Items.Add(new Separator());
        contextMenu.Items.Add(_startupMenuItem);
        contextMenu.Items.Add(new Separator());
        contextMenu.Items.Add(exitItem);

        _trayIcon = new NotifyIcon
        {
            TooltipText = "DiscountReminder",
            Icon = TrayIconBadgeRenderer.CreateTrayImage(0),
            Menu = contextMenu,
            FocusOnLeftClick = false
        };

#pragma warning disable CS8622
        _trayIcon.LeftClick += (NotifyIcon _, RoutedEventArgs _) => _flyoutWindow?.ToggleFlyout();
#pragma warning restore CS8622
        _trayIcon.Register();
    }

    public void UpdateTrayBadge(int unreadCount)
    {
        Dispatcher.Invoke(() =>
        {
            if (_trayIcon is null)
            {
                return;
            }

            _trayIcon.Icon = TrayIconBadgeRenderer.CreateTrayImage(unreadCount);
            _trayIcon.TooltipText = unreadCount > 0
                ? $"DiscountReminder ({unreadCount} unread deal{(unreadCount == 1 ? "" : "s")})"
                : "DiscountReminder";
        });
    }

    public void ApplyTheme(AppThemePreference preference)
    {
        Dispatcher.Invoke(() =>
        {
            if (preference == AppThemePreference.System)
            {
                ApplicationThemeManager.ApplySystemTheme();
                return;
            }

            var theme = preference == AppThemePreference.Light
                ? ApplicationTheme.Light
                : ApplicationTheme.Dark;

            ApplicationThemeManager.Apply(theme, WindowBackdropType.Mica, updateAccent: true);
        });
    }

    private void RegisterToastActivationHandler()
    {
        ToastNotificationManagerCompat.OnActivated += toastArgs =>
        {
            var args = ToastArguments.Parse(toastArgs.Argument);
            if (args.TryGetValue("url", out var url) && Uri.TryCreate(url, UriKind.Absolute, out _))
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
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
        _activationEvent?.Dispose();

        _trayIcon?.Unregister();
        _services?.GetService<DailyCheckScheduler>()?.Dispose();
        _services?.Dispose();
        _singleInstanceMutex?.Dispose();

        base.OnExit(e);
    }
}
