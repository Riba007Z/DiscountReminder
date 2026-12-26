using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DiscountReminder.Core.Storage;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace DiscountReminder.App.Services;

/// <summary>
/// Manages a single lazy, shared WebView2 instance for the collapsible Store Page Preview.
/// Stages:
///   1. Disabled in Customize View -> never initializes (0 RAM, 0 CPU, 0 network).
///   2. Collapsed / hidden / blurred -> hides Win32 surface, suspends renderer CPU, starts 2-min idle timer.
///   3. Idle timeout reached -> navigates to about:blank and disposes control (0 MB RAM).
///   4. Menu/dialog overlay open -> hides Win32 surface so WPF popups render cleanly above it.
/// </summary>
public sealed class StorePagePreviewController : IDisposable
{
    private static readonly TimeSpan LoadDebounceInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan IdleUnloadInterval = TimeSpan.FromMinutes(2);

    private static Task<CoreWebView2Environment>? _sharedEnvTask;
    private static readonly object EnvLock = new();

    private readonly Border _hostBorder;
    private readonly Action<bool, string> _onStatusChanged;
    private readonly DispatcherTimer _loadDebounceTimer;
    private readonly DispatcherTimer _idleUnloadTimer;

    private WebView2? _webView;
    private string? _loadedUrl;
    private string? _pendingUrl;
    private int _generation;
    private bool _isDisposed;

    private bool _featureEnabled;
    private bool _isExpanded;
    private bool _windowVisible;
    private bool _windowActive;
    private bool _overlayOpen;
    private string? _desiredUrl;

    public StorePagePreviewController(Border hostBorder, Action<bool, string> onStatusChanged)
    {
        _hostBorder = hostBorder;
        _onStatusChanged = onStatusChanged;

        _loadDebounceTimer = new DispatcherTimer { Interval = LoadDebounceInterval };
        _loadDebounceTimer.Tick += OnLoadDebounceTick;

        _idleUnloadTimer = new DispatcherTimer { Interval = IdleUnloadInterval };
        _idleUnloadTimer.Tick += OnIdleUnloadTick;
    }

    public void SyncState(
        bool featureEnabled,
        bool isExpanded,
        bool windowVisible,
        bool windowActive,
        bool overlayOpen,
        string? itemUrl)
    {
        if (_isDisposed)
        {
            return;
        }

        _featureEnabled = featureEnabled;
        _isExpanded = isExpanded;
        _windowVisible = windowVisible;
        _windowActive = windowActive;
        _overlayOpen = overlayOpen;
        _desiredUrl = itemUrl;

        // 1. Feature completely disabled in Customize View -> unload everything immediately.
        if (!featureEnabled)
        {
            HardUnload();
            _onStatusChanged(false, string.Empty);
            return;
        }

        // 2. Collapsed or window hidden/minimized -> hide, suspend CPU, start 2-min idle unload.
        if (!isExpanded || !windowVisible)
        {
            _loadDebounceTimer.Stop();
            _pendingUrl = null;
            if (_webView is not null)
            {
                _webView.Visibility = Visibility.Collapsed;
                _ = TrySuspendWebViewAsync(_webView);
                if (!_idleUnloadTimer.IsEnabled)
                {
                    _idleUnloadTimer.Start();
                }
            }

            _onStatusChanged(false, string.Empty);
            return;
        }

        // 3. WPF airspace protection while any popup/overlay/dialog is open.
        if (overlayOpen)
        {
            _loadDebounceTimer.Stop();
            if (_webView is not null)
            {
                _webView.Visibility = Visibility.Collapsed;
                if (!windowActive && !_idleUnloadTimer.IsEnabled)
                {
                    _idleUnloadTimer.Start();
                }
            }

            _onStatusChanged(false, "Preview hidden while menu is open");
            return;
        }

        // 4. Expanded & visible & no overlay.
        if (!windowActive)
        {
            // Keep currently loaded page visible for side-by-side comparison while counting down idle unload.
            if (_webView is not null)
            {
                if (!_idleUnloadTimer.IsEnabled)
                {
                    _idleUnloadTimer.Start();
                }

                if (string.Equals(_loadedUrl, itemUrl, StringComparison.OrdinalIgnoreCase))
                {
                    _webView.Visibility = Visibility.Visible;
                }
            }

            return;
        }

        _idleUnloadTimer.Stop();

        if (!IsValidHttpUrl(itemUrl))
        {
            _loadDebounceTimer.Stop();
            _pendingUrl = null;
            if (_webView is not null)
            {
                _webView.Visibility = Visibility.Collapsed;
            }

            _onStatusChanged(false, "No store page URL for this item.");
            return;
        }

        // Instant resume if same item URL is already loaded.
        if (_webView is not null && string.Equals(_loadedUrl, itemUrl, StringComparison.OrdinalIgnoreCase))
        {
            _webView.Visibility = Visibility.Visible;
            _onStatusChanged(false, string.Empty);
            return;
        }

        _pendingUrl = itemUrl;
        _onStatusChanged(true, "Loading store page...");
        _loadDebounceTimer.Stop();
        _loadDebounceTimer.Start();
    }

    public void Reload()
    {
        if (_isDisposed || !_featureEnabled || !_isExpanded || !_windowVisible || _overlayOpen)
        {
            return;
        }

        if (!IsValidHttpUrl(_desiredUrl))
        {
            _onStatusChanged(false, "No store page URL for this item.");
            return;
        }

        _idleUnloadTimer.Stop();
        _loadDebounceTimer.Stop();
        _loadedUrl = null;
        _pendingUrl = _desiredUrl;
        _onStatusChanged(true, "Loading store page...");
        _ = LoadUrlAsync(_desiredUrl!, _generation);
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        HardUnload();
    }

    private void OnLoadDebounceTick(object? sender, EventArgs e)
    {
        _loadDebounceTimer.Stop();
        if (_isDisposed || !_featureEnabled || !_isExpanded || !_windowVisible || _overlayOpen)
        {
            return;
        }

        var url = _pendingUrl;
        if (!IsValidHttpUrl(url))
        {
            return;
        }

        _ = LoadUrlAsync(url!, _generation);
    }

    private void OnIdleUnloadTick(object? sender, EventArgs e)
    {
        _idleUnloadTimer.Stop();
        if (_isDisposed)
        {
            return;
        }

        // Do not unload if the user is actively looking at the expanded preview in the foreground.
        if (_featureEnabled && _isExpanded && _windowVisible && _windowActive && !_overlayOpen)
        {
            return;
        }

        HardUnload();
        if (_featureEnabled && _isExpanded && _windowVisible && !_overlayOpen)
        {
            _onStatusChanged(false, "Paused to save memory — click WishPal or Reload to resume");
        }
        else
        {
            _onStatusChanged(false, string.Empty);
        }
    }

    private async Task LoadUrlAsync(string url, int expectedGeneration)
    {
        try
        {
            if (_webView is null)
            {
                var wv = new WebView2
                {
                    Visibility = (_overlayOpen || !_isExpanded || !_windowVisible)
                        ? Visibility.Collapsed
                        : Visibility.Visible
                };
                _hostBorder.Child = wv;

                var env = await GetSharedEnvironmentAsync();
                if (_isDisposed || expectedGeneration != _generation)
                {
                    if (ReferenceEquals(_hostBorder.Child, wv))
                    {
                        _hostBorder.Child = null;
                    }

                    TryDisposeWebView(wv);
                    return;
                }

                await wv.EnsureCoreWebView2Async(env);
                if (_isDisposed || expectedGeneration != _generation)
                {
                    if (ReferenceEquals(_hostBorder.Child, wv))
                    {
                        _hostBorder.Child = null;
                    }

                    TryDisposeWebView(wv);
                    return;
                }

                ConfigureCoreWebView2(wv, expectedGeneration);
                _webView = wv;
            }

            if (_isDisposed || expectedGeneration != _generation || _webView.CoreWebView2 is null)
            {
                return;
            }

            _webView.Visibility = (_overlayOpen || !_isExpanded || !_windowVisible)
                ? Visibility.Collapsed
                : Visibility.Visible;

            _loadedUrl = url;
            _webView.CoreWebView2.Navigate(url);
        }
        catch (Exception ex)
        {
            AppLogger.Error("StorePagePreviewController.LoadUrlAsync failed", ex);
            if (!_isDisposed && expectedGeneration == _generation)
            {
                _onStatusChanged(false, "Could not start embedded browser preview. Use Open in Browser instead.");
            }
        }
    }

    private void ConfigureCoreWebView2(WebView2 wv, int expectedGeneration)
    {
        var core = wv.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = true;
        core.IsMuted = true;

        core.NewWindowRequested += (_, args) =>
        {
            args.Handled = true;
            if (IsValidHttpUrl(args.Uri))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(args.Uri) { UseShellExecute = true });
                }
                catch
                {
                    // Ignore shell launch failures.
                }
            }
        };

        core.NavigationStarting += (_, _) =>
        {
            if (!_isDisposed && expectedGeneration == _generation)
            {
                _onStatusChanged(true, "Loading store page...");
            }
        };

        core.NavigationCompleted += (_, args) =>
        {
            if (_isDisposed || expectedGeneration != _generation)
            {
                return;
            }

            if (args.IsSuccess || args.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
            {
                _onStatusChanged(false, string.Empty);
            }
            else
            {
                _onStatusChanged(false, $"Could not load page ({args.WebErrorStatus}). Use Open in Browser instead.");
            }
        };
    }

    private void HardUnload()
    {
        _generation++;
        _loadDebounceTimer.Stop();
        _idleUnloadTimer.Stop();
        _loadedUrl = null;
        _pendingUrl = null;

        if (_webView is not null)
        {
            var wv = _webView;
            _webView = null;
            if (ReferenceEquals(_hostBorder.Child, wv))
            {
                _hostBorder.Child = null;
            }

            TryDisposeWebView(wv);
        }
    }

    private static async Task TrySuspendWebViewAsync(WebView2 wv)
    {
        try
        {
            if (wv.CoreWebView2 is { IsSuspended: false } core)
            {
                await core.TrySuspendAsync();
            }
        }
        catch
        {
            // Ignore suspend failures (e.g., if disposed or already navigating).
        }
    }

    private static void TryDisposeWebView(WebView2 wv)
    {
        try
        {
            wv.CoreWebView2?.Navigate("about:blank");
        }
        catch
        {
            // Ignore navigation cleanup errors.
        }

        try
        {
            wv.Dispose();
        }
        catch
        {
            // Ignore disposal errors during teardown.
        }
    }

    private static Task<CoreWebView2Environment> GetSharedEnvironmentAsync()
    {
        lock (EnvLock)
        {
            if (_sharedEnvTask is null || _sharedEnvTask.IsFaulted || _sharedEnvTask.IsCanceled)
            {
                var userDataFolder = AppDataPaths.WebView2ProfileDirectory;
                Directory.CreateDirectory(userDataFolder);
                _sharedEnvTask = CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);
            }

            return _sharedEnvTask;
        }
    }

    private static bool IsValidHttpUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
