using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DiscountReminder.App.Services;
using DiscountReminder.App.ViewModels;
using DiscountReminder.Core.Models;
using LiveChartsCore.Drawing;
using Wpf.Ui.Controls;

namespace DiscountReminder.App.Views;

public partial class FlyoutWindow : FluentWindow
{
    private const string DragPayloadFormat = "DiscountReminder.DragItemPayload";
    private const string GroupDragPayloadFormat = "WishPal.SidebarGroup";

    private sealed record DragItemPayload(long ItemId, long? SourceGroupId);
    private sealed record DragGroupPayload(long GroupId);

    private readonly MainFlyoutViewModel _viewModel;
    private readonly DispatcherTimer _resizeSaveTimer;
    private readonly StorePagePreviewController _storePreviewController;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private System.Windows.Point _dragStartPoint;
    private DragItemPayload? _pendingDragPayload;
    private System.Windows.Point _groupDragStartPoint;
    private DragGroupPayload? _pendingGroupDragPayload;
    private bool _isDraggingAlertLine;
    private bool _isPanningChart;
    private System.Windows.Point _panLastMousePos;
    private bool _isResizingChart;
    private double _chartResizeStartY;
    private double _chartResizeStartHeight;
    private bool _isResizingStorePreview;
    private bool _storePreviewResizeIsTop;
    private double _storePreviewResizeStartScreenY;
    private double _storePreviewResizeStartHeight;
    private double _storePreviewResizeStartWinW;
    private double _storePreviewResizeStartWinH;
    private double _storePreviewResizeStartWinTop;
    private double _storePreviewResizeStartScrollOffset;
    private bool _suppressResizeSave;

    public FlyoutWindow(MainFlyoutViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();

        _storePreviewController = new StorePagePreviewController(
            StorePreviewHostBorder,
            StorePreviewFullscreenHostBorder,
            (isLoading, statusText) =>
            {
                _viewModel.IsStorePagePreviewLoading = isLoading;
                _viewModel.StorePagePreviewStatusText = statusText;
            });

        _resizeSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _resizeSaveTimer.Tick += async (_, _) =>
        {
            _resizeSaveTimer.Stop();
            if (!_suppressResizeSave && WindowState == WindowState.Normal && ActualWidth >= 680 && ActualHeight >= 460)
            {
                await _viewModel.SaveMouseResizedDimensionsAsync((int)Math.Round(ActualWidth), (int)Math.Round(ActualHeight));
            }
        };

        _viewModel.RequestShowFlyout += () => Dispatcher.Invoke(ShowFlyout);
        _viewModel.ExpandedModeChanged += expanded => Dispatcher.Invoke(() => ApplyExpandedMode(expanded));
        _viewModel.WindowSizeRequested += (w, h) => Dispatcher.Invoke(() => ApplyWindowSize(w, h, repositionWidget: !_viewModel.IsExpandedAppMode));
        _viewModel.PermanentFullScreenRequested += fullScreen => Dispatcher.Invoke(() => ApplyPermanentFullScreen(fullScreen));
        _viewModel.SidebarWidthLoaded += width => Dispatcher.Invoke(() =>
        {
            SidebarColumn.Width = new GridLength(Math.Clamp(width, 190, 460));
        });
        Deactivated += OnDeactivated;
        Activated += (_, _) => SyncStorePagePreview();
        IsVisibleChanged += (_, _) => SyncStorePagePreview();
        PreviewKeyDown += OnPreviewKeyDown;
        SizeChanged += OnWindowSizeChanged;
        SourceInitialized += (_, _) => ApplyCurrentTaskbarIcon();
        StateChanged += (_, _) =>
        {
            _viewModel.IsWindowMaximized = WindowState == WindowState.Maximized;
            SyncStorePagePreview();
        };
        _viewModel.PropertyChanged += OnViewModelPropertyChangedForPreview;
    }

    private bool _storePreviewWindowSizeChanged;

    private void OnViewModelPropertyChangedForPreview(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainFlyoutViewModel.StorePagePreviewAspectRatio)
            or nameof(MainFlyoutViewModel.StorePagePreviewHeight))
        {
            UpdateStorePreviewViewportWidth();
        }

        if (e.PropertyName is nameof(MainFlyoutViewModel.SelectedItem)
            or nameof(MainFlyoutViewModel.ShowStorePagePreview)
            or nameof(MainFlyoutViewModel.IsStorePagePreviewExpanded)
            or nameof(MainFlyoutViewModel.IsStorePagePreviewFullscreen)
            or nameof(MainFlyoutViewModel.IsAnyOverlayOpen)
            or nameof(MainFlyoutViewModel.StorePagePreviewZoomPercent)
            or nameof(MainFlyoutViewModel.StorePagePreviewIdleMinutes)
            or nameof(MainFlyoutViewModel.StorePagePreviewMuted))
        {
            SyncStorePagePreview();
        }
    }

    private void SyncStorePagePreview()
    {
        UpdateStorePreviewViewportWidth();
        _storePreviewController.SyncState(
            featureEnabled: _viewModel.ShowStorePagePreview,
            isExpanded: _viewModel.IsStorePagePreviewExpanded,
            isFullscreen: _viewModel.IsStorePagePreviewFullscreen,
            windowVisible: IsVisible && WindowState != WindowState.Minimized,
            windowActive: IsActive,
            overlayOpen: _viewModel.IsAnyOverlayOpen,
            itemUrl: _viewModel.SelectedItem?.Url,
            zoomPercent: _viewModel.StorePagePreviewZoomPercent,
            idleMinutes: _viewModel.StorePagePreviewIdleMinutes,
            isMuted: _viewModel.StorePagePreviewMuted);
    }

    private double? GetPreviewAspectRatioValue() => _viewModel.StorePagePreviewAspectRatio switch
    {
        "16:10" => 1.6,
        "16:9" => 16.0 / 9.0,
        "4:3" => 4.0 / 3.0,
        _ => null
    };

    private void UpdateStorePreviewViewportWidth()
    {
        var ratio = GetPreviewAspectRatioValue();
        if (ratio is null)
        {
            StorePreviewHostBorder.HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
            StorePreviewHostBorder.Width = double.NaN;
            return;
        }

        var desiredWidth = Math.Round(_viewModel.StorePagePreviewHeight * ratio.Value);
        var available = StorePreviewViewportSlot.ActualWidth;
        var clamped = available > 0
            ? Math.Clamp(desiredWidth, Math.Min(260, available), available)
            : Math.Max(260, desiredWidth);

        StorePreviewHostBorder.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        StorePreviewHostBorder.Width = clamped;
    }

    private void StorePreviewViewportSlot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateStorePreviewViewportWidth();
    }

    public void DisposePreviewResources()
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChangedForPreview;
        _storePreviewController.Dispose();
    }

    private void ApplyCurrentTaskbarIcon()
    {
        TrayIconBadgeRenderer.ApplyWindowTaskbarIcon(this, AccentPaletteCatalog.Get(_viewModel.SelectedAccentPalette).IconPackUri);
    }

    public void ShowFlyout()
    {
        if (_viewModel.PermanentFullScreen)
        {
            _viewModel.IsExpandedAppMode = true;
            ApplyPermanentFullScreen(true);
        }
        else if (!_viewModel.IsExpandedAppMode)
        {
            WindowState = WindowState.Normal;
            Topmost = true;
            ShowInTaskbar = false;
            ApplyWindowSize(_viewModel.SelectedWidgetWidth, _viewModel.SelectedWidgetHeight, repositionWidget: true);
        }
        else if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
        if (!_viewModel.IsExpandedAppMode && !_viewModel.PermanentFullScreen)
        {
            FlyoutPositioner.PositionAboveTaskbar(this);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (!_viewModel.IsExpandedAppMode && !_viewModel.PermanentFullScreen && IsVisible)
                {
                    FlyoutPositioner.PositionAboveTaskbar(this);
                }
            });
        }
        Activate();
        _ = _viewModel.LoadAsync();
    }

    public void ToggleFlyout()
    {
        if (IsVisible)
        {
            if (_viewModel.IsExpandedAppMode)
            {
                if (WindowState == WindowState.Minimized)
                {
                    WindowState = WindowState.Normal;
                }
                Activate();
                return;
            }

            Hide();
            return;
        }

        // Clicking the tray icon deactivates/hides the flyout right before LeftClick fires
        if ((DateTime.UtcNow - _lastDeactivatedUtc) < TimeSpan.FromMilliseconds(250))
        {
            return;
        }

        ShowFlyout();
    }

    private void ApplyWindowSize(int width, int height, bool repositionWidget)
    {
        var workArea = FlyoutPositioner.GetActiveWorkAreaDips();
        var targetW = Math.Clamp(width, 680, Math.Max(680, (int)workArea.Width - 24));
        var targetH = Math.Clamp(height, 460, Math.Max(460, (int)workArea.Height - 24));

        _suppressResizeSave = true;
        try
        {
            Width = targetW;
            Height = targetH;
            if (repositionWidget && !_viewModel.IsExpandedAppMode)
            {
                FlyoutPositioner.PositionAboveTaskbar(this);
            }
        }
        finally
        {
            _suppressResizeSave = false;
        }
    }

    private void ApplyExpandedMode(bool expanded)
    {
        var workArea = FlyoutPositioner.GetActiveWorkAreaDips();
        _suppressResizeSave = true;
        try
        {
            if (expanded)
            {
                Topmost = false;
                ShowInTaskbar = true;
                ApplyCurrentTaskbarIcon();
                WindowState = WindowState.Normal;

                var appW = Math.Clamp(Math.Max(_viewModel.SelectedWidgetWidth, 1080), 820, (int)workArea.Width - 40);
                var appH = Math.Clamp(Math.Max(_viewModel.SelectedWidgetHeight, 680), 540, (int)workArea.Height - 40);
                Width = appW;
                Height = appH;
                Left = workArea.Left + (workArea.Width - Width) / 2.0;
                Top = workArea.Top + (workArea.Height - Height) / 2.0;
            }
            else
            {
                WindowState = WindowState.Normal;
                Topmost = true;
                ShowInTaskbar = false;
                Width = Math.Clamp(_viewModel.SelectedWidgetWidth, 680, Math.Max(680, (int)workArea.Width - 24));
                Height = Math.Clamp(_viewModel.SelectedWidgetHeight, 460, Math.Max(460, (int)workArea.Height - 24));
                FlyoutPositioner.PositionAboveTaskbar(this);
            }
        }
        finally
        {
            _suppressResizeSave = false;
        }

        Activate();
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_suppressResizeSave || !IsLoaded || !IsVisible || WindowState != WindowState.Normal)
        {
            return;
        }

        _resizeSaveTimer.Stop();
        _resizeSaveTimer.Start();
    }

    private void HeaderBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_viewModel.IsExpandedAppMode) return;

        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void ApplyPermanentFullScreen(bool fullScreen)
    {
        _suppressResizeSave = true;
        try
        {
            if (fullScreen)
            {
                Topmost = false;
                ShowInTaskbar = true;
                ApplyCurrentTaskbarIcon();
                WindowState = WindowState.Maximized;
                _viewModel.IsWindowMaximized = true;
            }
            else if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
                _viewModel.IsWindowMaximized = false;
            }
        }
        finally
        {
            _suppressResizeSave = false;
        }
    }

    private void MaximizeRestoreWindow_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        _viewModel.IsWindowMaximized = WindowState == WindowState.Maximized;
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void CloseToTray_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (_viewModel.IsExpandedAppMode)
        {
            SyncStorePagePreview();
            return;
        }

        _lastDeactivatedUtc = DateTime.UtcNow;
        _viewModel.CloseOpenPopups();
        Hide();
        SyncStorePagePreview();
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_viewModel.IsMultiSelectMode)
            {
                _viewModel.ClearMultiSelectionCommand.Execute(null);
                e.Handled = true;
                return;
            }

            if (!_viewModel.CloseOpenPopups())
            {
                if (_viewModel.IsStorePagePreviewFullscreen)
                {
                    _viewModel.IsStorePagePreviewFullscreen = false;
                }
                else
                {
                    Hide();
                }
            }

            e.Handled = true;
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            if (e.Key == Key.F)
            {
                ListFilterTextBox.Focus();
                ListFilterTextBox.SelectAll();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.N)
            {
                _viewModel.IsAddBarOpen = true;
                Dispatcher.BeginInvoke(() =>
                {
                    AddItemUrlTextBox.Focus();
                    AddItemUrlTextBox.SelectAll();
                }, DispatcherPriority.Input);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.R && _viewModel.SelectedItem is not null && _viewModel.IsNotBusy)
            {
                _viewModel.RefreshSelectedCommand.Execute(null);
                e.Handled = true;
                return;
            }

            if (e.Key is Key.OemPlus or Key.Add)
            {
                _ = _viewModel.StepUiScaleAsync(1);
                e.Handled = true;
                return;
            }

            if (e.Key is Key.OemMinus or Key.Subtract)
            {
                _ = _viewModel.StepUiScaleAsync(-1);
                e.Handled = true;
                return;
            }

            if (e.Key is Key.D0 or Key.NumPad0)
            {
                _ = _viewModel.ResetUiScaleAsync();
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            // Let native TextBox undo handle Ctrl+Z while typing text
            if (Keyboard.FocusedElement is System.Windows.Controls.TextBox)
            {
                return;
            }

            if (_viewModel.CanUndo)
            {
                _viewModel.UndoCommand.Execute(null);
                e.Handled = true;
            }
            return;
        }

        // Keyboard navigation (Up/Down/Delete) when not typing inside a TextBox
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox or System.Windows.Controls.ComboBox)
        {
            return;
        }

        if (e.Key == Key.Down)
        {
            _viewModel.SelectAdjacentItem(1);
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            _viewModel.SelectAdjacentItem(-1);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && _viewModel.SelectedItem is not null)
        {
            _viewModel.RemoveSelectedCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void SidebarItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
        _pendingDragPayload = null;

        if (sender is FrameworkElement fe && fe.DataContext is TrackedItem item)
        {
            if (_viewModel.IsMultiSelectMode || (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                _viewModel.ToggleItemMultiSelect(item);
                e.Handled = true;
                return;
            }

            var sourceGroup = FindAncestorDataContext<SidebarGroupViewModel>(fe);
            _pendingDragPayload = new DragItemPayload(item.Id, sourceGroup?.GroupId);
        }
    }

    private void SidebarItem_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pendingDragPayload is null)
        {
            return;
        }

        var currentPos = e.GetPosition(null);
        if (Math.Abs(currentPos.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(currentPos.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var payload = _pendingDragPayload;
        _pendingDragPayload = null;

        if (sender is DependencyObject dragSource)
        {
            var data = new System.Windows.DataObject(DragPayloadFormat, payload);
            DragDrop.DoDragDrop(dragSource, data, System.Windows.DragDropEffects.Move);
        }
    }

    private void SidebarItem_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DragPayloadFormat)
            && e.Data.GetData(DragPayloadFormat) is DragItemPayload payload
            && sender is FrameworkElement fe
            && fe.DataContext is TrackedItem targetItem
            && payload.ItemId != targetItem.Id)
        {
            e.Effects = System.Windows.DragDropEffects.Move;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }
        e.Handled = true;
    }

    private async void SidebarItem_Drop(object sender, System.Windows.DragEventArgs e)
    {
        try
        {
            if (!e.Data.GetDataPresent(DragPayloadFormat)
                || e.Data.GetData(DragPayloadFormat) is not DragItemPayload payload
                || sender is not FrameworkElement fe
                || fe.DataContext is not TrackedItem targetItem
                || payload.ItemId == targetItem.Id)
            {
                return;
            }

            e.Handled = true;
            var targetGroup = FindAncestorDataContext<SidebarGroupViewModel>(fe);
            await _viewModel.ReorderItemAsync(payload.ItemId, targetItem.Id, payload.SourceGroupId, targetGroup?.GroupId);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SidebarItem_Drop failed", ex);
        }
    }

    private void SidebarGroupHeader_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pendingGroupDragPayload = null;
        if (e.OriginalSource is DependencyObject src && FindAncestor<System.Windows.Controls.TextBox>(src) is not null)
        {
            return;
        }

        if (sender is FrameworkElement fe
            && fe.DataContext is SidebarGroupViewModel group
            && !group.IsEditingName)
        {
            _groupDragStartPoint = e.GetPosition(null);
            _pendingGroupDragPayload = new DragGroupPayload(group.GroupId);
        }
    }

    private void SidebarGroupHeader_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pendingGroupDragPayload is null)
        {
            return;
        }

        var currentPos = e.GetPosition(null);
        if (Math.Abs(currentPos.X - _groupDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(currentPos.Y - _groupDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var payload = _pendingGroupDragPayload;
        _pendingGroupDragPayload = null;

        if (sender is DependencyObject dragSource)
        {
            var data = new System.Windows.DataObject(GroupDragPayloadFormat, payload);
            DragDrop.DoDragDrop(dragSource, data, System.Windows.DragDropEffects.Move);
        }
    }

    private void SidebarGroup_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(GroupDragPayloadFormat)
            && e.Data.GetData(GroupDragPayloadFormat) is DragGroupPayload gPayload
            && sender is FrameworkElement gfe
            && gfe.DataContext is SidebarGroupViewModel targetGroup
            && gPayload.GroupId != targetGroup.GroupId)
        {
            e.Effects = System.Windows.DragDropEffects.Move;
        }
        else if (e.Data.GetDataPresent(DragPayloadFormat))
        {
            e.Effects = System.Windows.DragDropEffects.Move;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }
        e.Handled = true;
    }

    private async void SidebarGroup_Drop(object sender, System.Windows.DragEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not SidebarGroupViewModel targetGroup)
            {
                return;
            }

            if (e.Data.GetDataPresent(GroupDragPayloadFormat)
                && e.Data.GetData(GroupDragPayloadFormat) is DragGroupPayload gPayload)
            {
                e.Handled = true;
                await _viewModel.ReorderGroupAsync(gPayload.GroupId, targetGroup.GroupId);
                return;
            }

            if (!e.Data.GetDataPresent(DragPayloadFormat)
                || e.Data.GetData(DragPayloadFormat) is not DragItemPayload payload)
            {
                return;
            }

            e.Handled = true;
            await _viewModel.DropItemOnGroupAsync(payload.ItemId, targetGroup.GroupId);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SidebarGroup_Drop failed", ex);
        }
    }

    private void SidebarFavorites_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragPayloadFormat)
            ? System.Windows.DragDropEffects.Move
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private async void SidebarFavorites_Drop(object sender, System.Windows.DragEventArgs e)
    {
        try
        {
            if (!e.Data.GetDataPresent(DragPayloadFormat)
                || e.Data.GetData(DragPayloadFormat) is not DragItemPayload payload)
            {
                return;
            }

            e.Handled = true;
            await _viewModel.DropItemOnFavoritesAsync(payload.ItemId);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SidebarFavorites_Drop failed", ex);
        }
    }

    private void SidebarOutsideGroup_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DragPayloadFormat)
            && e.Data.GetData(DragPayloadFormat) is DragItemPayload payload
            && payload.SourceGroupId.HasValue)
        {
            e.Effects = System.Windows.DragDropEffects.Move;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }

        e.Handled = true;
    }

    private async void SidebarOutsideGroup_Drop(object sender, System.Windows.DragEventArgs e)
    {
        try
        {
            if (!e.Data.GetDataPresent(DragPayloadFormat)
                || e.Data.GetData(DragPayloadFormat) is not DragItemPayload payload
                || !payload.SourceGroupId.HasValue)
            {
                return;
            }

            e.Handled = true;
            await _viewModel.RemoveItemFromGroupAsync(payload.ItemId, payload.SourceGroupId.Value);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SidebarOutsideGroup_Drop failed", ex);
        }
    }

    private void PriceChart_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (TryGetChartDataAtMouse(e, out _, out var priceEur) && priceEur > 0)
        {
            _isDraggingAlertLine = true;
            PriceChart.CaptureMouse();
            _viewModel.PreviewTargetLineOnChart(priceEur);
            e.Handled = true;
        }
    }

    private void PriceChart_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ResetChartZoomAndPan();
            e.Handled = true;
            return;
        }

        _isPanningChart = true;
        _panLastMousePos = e.GetPosition(PriceChart);
        PriceChart.CaptureMouse();
        PriceChart.Cursor = System.Windows.Input.Cursors.SizeAll;
        e.Handled = true;
    }

    private void PriceChart_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isPanningChart && e.RightButton == MouseButtonState.Pressed)
        {
            ChartCrosshairLine.Visibility = Visibility.Collapsed;
            var curPos = e.GetPosition(PriceChart);
            PanChartByPixels(_panLastMousePos, curPos);
            _panLastMousePos = curPos;
            e.Handled = true;
            return;
        }

        if (_isDraggingAlertLine && e.LeftButton == MouseButtonState.Pressed)
        {
            ChartCrosshairLine.Visibility = Visibility.Collapsed;
            ChartTargetClearButton.Visibility = Visibility.Collapsed;
            if (TryGetChartDataAtMouse(e, out _, out var priceEur) && priceEur > 0)
            {
                _viewModel.PreviewTargetLineOnChart(priceEur);
            }
            e.Handled = true;
            return;
        }

        var pos = e.GetPosition(PriceChart);
        var maxCrosshairX = Math.Max(42, PriceChart.ActualWidth - 10);
        if (pos.X >= 42 && pos.X <= maxCrosshairX && pos.Y >= 6 && pos.Y <= PriceChart.ActualHeight - 18)
        {
            ChartCrosshairLine.Margin = new Thickness(pos.X, 8, 0, 22);
            ChartCrosshairLine.Visibility = Visibility.Visible;
            if (TryGetChartDataAtMouse(e, out var xTicks, out _))
            {
                _viewModel.UpdateChartScrub(xTicks);
            }
        }
        else
        {
            ChartCrosshairLine.Visibility = Visibility.Collapsed;
            _viewModel.ClearChartScrub();
        }

        UpdateChartTargetClearButton(pos);
    }

    private void UpdateChartTargetClearButton(System.Windows.Point mousePos)
    {
        var targetCents = _viewModel.SelectedItem?.TargetPriceCents;
        if (targetCents is null or <= 0)
        {
            ChartTargetClearButton.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            var targetPx = PriceChart.ScaleDataToPixels(new LvcPointD(0, targetCents.Value / 100.0));
            if (double.IsNaN(targetPx.Y) || double.IsInfinity(targetPx.Y))
            {
                ChartTargetClearButton.Visibility = Visibility.Collapsed;
                return;
            }

            if (Math.Abs(mousePos.Y - targetPx.Y) <= 14 || ChartTargetClearButton.IsMouseOver)
            {
                var top = Math.Clamp(targetPx.Y - 9, 4, Math.Max(4, PriceChart.ActualHeight - 22));
                ChartTargetClearButton.Margin = new Thickness(0, top, 10, 0);
                ChartTargetClearButton.Visibility = Visibility.Visible;
            }
            else
            {
                ChartTargetClearButton.Visibility = Visibility.Collapsed;
            }
        }
        catch
        {
            ChartTargetClearButton.Visibility = Visibility.Collapsed;
        }
    }

    private void PriceChartContainer_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        ChartCrosshairLine.Visibility = Visibility.Collapsed;
        ChartTargetClearButton.Visibility = Visibility.Collapsed;
        _viewModel.ClearChartScrub();
    }

    private void ChartTargetClearButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ChartTargetClearButton.Visibility = Visibility.Collapsed;
        if (_viewModel.ClearTargetPriceCommand.CanExecute(null))
        {
            _viewModel.ClearTargetPriceCommand.Execute(null);
        }
    }

    private async void PriceChart_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        try
        {
            if (!_isDraggingAlertLine)
            {
                return;
            }

            _isDraggingAlertLine = false;
            PriceChart.ReleaseMouseCapture();

            if (TryGetChartDataAtMouse(e, out _, out var priceEur) && priceEur > 0)
            {
                e.Handled = true;
                await _viewModel.CommitTargetPriceFromChartAsync(priceEur);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("PriceChart_PreviewMouseLeftButtonUp failed", ex);
        }
    }

    private void PriceChart_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPanningChart)
        {
            return;
        }

        _isPanningChart = false;
        PriceChart.ReleaseMouseCapture();
        PriceChart.Cursor = System.Windows.Input.Cursors.Cross;
        e.Handled = true;
    }

    private void PriceChart_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_viewModel.YAxes.Length == 0 || !TryGetChartDataAtMouse(e, out var anchorX, out var anchorY))
        {
            return;
        }

        var yAxis = _viewModel.YAxes[0];
        var (yMin, yMax) = GetVisibleAxisRange(yAxis, anchorY, defaultMinSpan: Math.Max(10.0, Math.Abs(anchorY) * 0.4));
        var zoomFactor = e.Delta > 0 ? 0.82 : 1.25;

        var newYMin = anchorY - (anchorY - yMin) * zoomFactor;
        var newYMax = anchorY + (yMax - anchorY) * zoomFactor;
        if (newYMin < 0)
        {
            newYMax += -newYMin * 0.5;
            newYMin = 0;
        }
        if (newYMax - newYMin < 1.0)
        {
            newYMax = newYMin + 1.0;
        }

        yAxis.MinLimit = newYMin;
        yAxis.MaxLimit = newYMax;

        if (_viewModel.XAxes.Length > 0)
        {
            var xAxis = _viewModel.XAxes[0];
            var minDaySpan = TimeSpan.FromDays(2).Ticks;
            var (xMin, xMax) = GetVisibleAxisRange(xAxis, anchorX, defaultMinSpan: TimeSpan.FromDays(14).Ticks);
            var newXMin = anchorX - (anchorX - xMin) * zoomFactor;
            var newXMax = anchorX + (xMax - anchorX) * zoomFactor;
            if (newXMax - newXMin >= minDaySpan)
            {
                xAxis.MinLimit = newXMin;
                xAxis.MaxLimit = newXMax;
            }
        }

        _viewModel.IsChartZoomed = true;
        e.Handled = true;
    }

    private void ResetChartView_Click(object sender, RoutedEventArgs e)
    {
        ResetChartZoomAndPan();
    }

    private void OwnerPreviewTokenBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is Wpf.Ui.Controls.PasswordBox pb)
        {
            _viewModel.OwnerPreviewTokenInput = pb.Password;
        }
    }

    private void ResetChartZoomAndPan()
    {
        if (_viewModel.YAxes.Length > 0)
        {
            _viewModel.YAxes[0].MinLimit = null;
            _viewModel.YAxes[0].MaxLimit = null;
        }

        if (_viewModel.XAxes.Length > 0)
        {
            _viewModel.XAxes[0].MinLimit = null;
            _viewModel.XAxes[0].MaxLimit = null;
        }

        _viewModel.IsChartZoomed = false;
    }

    private void PanChartByPixels(System.Windows.Point fromPx, System.Windows.Point toPx)
    {
        try
        {
            var p1 = PriceChart.ScalePixelsToData(new LvcPointD(fromPx.X, fromPx.Y));
            var p2 = PriceChart.ScalePixelsToData(new LvcPointD(toPx.X, toPx.Y));
            if (double.IsNaN(p1.Y) || double.IsNaN(p2.Y)) return;

            var deltaY = p1.Y - p2.Y;
            var deltaX = p1.X - p2.X;
            _viewModel.IsChartZoomed = true;

            if (_viewModel.YAxes.Length > 0)
            {
                var yAxis = _viewModel.YAxes[0];
                var (yMin, yMax) = GetVisibleAxisRange(yAxis, p2.Y, defaultMinSpan: Math.Max(10.0, Math.Abs(p2.Y) * 0.4));
                var nextMin = yMin + deltaY;
                var nextMax = yMax + deltaY;
                if (nextMin < 0)
                {
                    nextMax -= nextMin;
                    nextMin = 0;
                }
                yAxis.MinLimit = nextMin;
                yAxis.MaxLimit = nextMax;
            }

            if (_viewModel.XAxes.Length > 0 && !double.IsNaN(deltaX))
            {
                var xAxis = _viewModel.XAxes[0];
                var (xMin, xMax) = GetVisibleAxisRange(xAxis, p2.X, defaultMinSpan: TimeSpan.FromDays(14).Ticks);
                xAxis.MinLimit = xMin + deltaX;
                xAxis.MaxLimit = xMax + deltaX;
            }
        }
        catch
        {
            // Ignore transient scale errors
        }
    }

    private static (double Min, double Max) GetVisibleAxisRange(LiveChartsCore.SkiaSharpView.Axis axis, double fallbackCenter, double defaultMinSpan)
    {
        var min = axis.MinLimit ?? axis.VisibleDataBounds.Min;
        var max = axis.MaxLimit ?? axis.VisibleDataBounds.Max;

        if (double.IsNaN(min) || double.IsInfinity(min) || double.IsNaN(max) || double.IsInfinity(max) || max <= min)
        {
            min = fallbackCenter - defaultMinSpan / 2.0;
            max = fallbackCenter + defaultMinSpan / 2.0;
        }
        else if (max - min < defaultMinSpan * 0.05)
        {
            var center = (min + max) / 2.0;
            min = center - defaultMinSpan / 2.0;
            max = center + defaultMinSpan / 2.0;
        }

        return (min, max);
    }

    private bool TryGetChartDataAtMouse(System.Windows.Input.MouseEventArgs e, out double dataX, out double dataY)
    {
        dataX = 0;
        dataY = 0;
        try
        {
            var pos = e.GetPosition(PriceChart);
            var scaled = PriceChart.ScalePixelsToData(new LvcPointD(pos.X, pos.Y));
            if (double.IsNaN(scaled.X) || double.IsInfinity(scaled.X)
                || double.IsNaN(scaled.Y) || double.IsInfinity(scaled.Y))
            {
                return false;
            }

            dataX = scaled.X;
            dataY = scaled.Y;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void ChartResizeGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            _viewModel.ChartHeight = 210;
            _ = _viewModel.SaveLayoutSizesAsync(210, (int)Math.Round(SidebarColumn.ActualWidth > 0 ? SidebarColumn.ActualWidth : _viewModel.SidebarWidth));
            e.Handled = true;
            return;
        }

        _isResizingChart = true;
        _chartResizeStartY = e.GetPosition(RootLayoutGrid).Y;
        _chartResizeStartHeight = _viewModel.ChartHeight;
        (sender as UIElement)?.CaptureMouse();
        e.Handled = true;
    }

    private void ChartResizeGrip_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isResizingChart || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var currentY = e.GetPosition(RootLayoutGrid).Y;
        var deltaY = currentY - _chartResizeStartY;
        _viewModel.ChartHeight = Math.Clamp(_chartResizeStartHeight + deltaY, 140, 680);
        e.Handled = true;
    }

    private void ChartResizeGrip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isResizingChart)
        {
            return;
        }

        _isResizingChart = false;
        (sender as UIElement)?.ReleaseMouseCapture();
        var sidebarW = SidebarColumn.ActualWidth > 0 ? SidebarColumn.ActualWidth : _viewModel.SidebarWidth;
        _ = _viewModel.SaveLayoutSizesAsync((int)Math.Round(_viewModel.ChartHeight), (int)Math.Round(sidebarW));
        e.Handled = true;
    }

    private void StorePreviewReload_Click(object sender, RoutedEventArgs e)
    {
        _storePreviewController.Reload();
    }

    private void StorePreviewBack_Click(object sender, RoutedEventArgs e)
    {
        _storePreviewController.GoBack();
    }

    private void StorePreviewForward_Click(object sender, RoutedEventArgs e)
    {
        _storePreviewController.GoForward();
    }

    private void StorePreviewResizeGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            _viewModel.StorePagePreviewHeight = 420;
            UpdateStorePreviewViewportWidth();
            _ = _viewModel.SaveStorePagePreviewStateAsync();
            e.Handled = true;
            return;
        }

        _isResizingStorePreview = true;
        _storePreviewWindowSizeChanged = false;
        _storePreviewResizeIsTop = string.Equals((sender as FrameworkElement)?.Tag?.ToString(), "Top", StringComparison.OrdinalIgnoreCase);
        _storePreviewResizeStartScreenY = PointToScreen(e.GetPosition(this)).Y;
        _storePreviewResizeStartHeight = _viewModel.StorePagePreviewHeight;
        _storePreviewResizeStartWinW = ActualWidth;
        _storePreviewResizeStartWinH = ActualHeight;
        _storePreviewResizeStartWinTop = Top;
        _storePreviewResizeStartScrollOffset = DetailScrollViewer.VerticalOffset;
        (sender as UIElement)?.CaptureMouse();
        e.Handled = true;
    }

    private void StorePreviewResizeGrip_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isResizingStorePreview || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var dpiY = VisualTreeHelper.GetDpi(this).DpiScaleY;
        var currentScreenY = PointToScreen(e.GetPosition(this)).Y;
        var deltaY = (currentScreenY - _storePreviewResizeStartScreenY) / (dpiY > 0 ? dpiY : 1.0);
        var heightDelta = _storePreviewResizeIsTop ? -deltaY : deltaY;

        var workArea = FlyoutPositioner.GetActiveWorkAreaDips();
        var maxPreviewH = Math.Clamp((int)Math.Round(workArea.Height - 160), 420, 1100);
        var newPreviewH = Math.Clamp(_storePreviewResizeStartHeight + heightDelta, 220, maxPreviewH);
        _viewModel.StorePagePreviewHeight = newPreviewH;
        var actualGrowth = newPreviewH - _storePreviewResizeStartHeight;

        if (WindowState == WindowState.Normal)
        {
            var maxWinH = Math.Max(460, Math.Min(1200, workArea.Height - 24));
            var desiredWinH = actualGrowth > 0
                ? Math.Clamp(_storePreviewResizeStartWinH + actualGrowth, 460, maxWinH)
                : _storePreviewResizeStartWinH;

            var desiredWinW = _storePreviewResizeStartWinW;
            var ratio = GetPreviewAspectRatioValue();
            if (ratio.HasValue)
            {
                var desiredPreviewW = Math.Round(newPreviewH * ratio.Value);
                var sidebarW = SidebarColumn.ActualWidth > 0 ? SidebarColumn.ActualWidth : _viewModel.SidebarWidth;
                var neededWinW = Math.Round(sidebarW + desiredPreviewW + 56);
                var maxWinW = Math.Max(680, Math.Min(1800, workArea.Width - 24));
                if (neededWinW > _storePreviewResizeStartWinW)
                {
                    desiredWinW = Math.Min(neededWinW, maxWinW);
                }
            }

            if (Math.Abs(desiredWinH - ActualHeight) > 1 || Math.Abs(desiredWinW - ActualWidth) > 1)
            {
                _suppressResizeSave = true;
                try
                {
                    Height = desiredWinH;
                    Width = desiredWinW;
                    _storePreviewWindowSizeChanged = true;

                    if (!_viewModel.IsExpandedAppMode)
                    {
                        FlyoutPositioner.PositionAboveTaskbar(this);
                    }
                    else
                    {
                        var bottom = _storePreviewResizeStartWinTop + _storePreviewResizeStartWinH;
                        var maxTop = Math.Max(workArea.Top + 8, workArea.Bottom - 8 - desiredWinH);
                        Top = Math.Clamp(bottom - desiredWinH, workArea.Top + 8, maxTop);
                        if (Left + desiredWinW > workArea.Right - 8)
                        {
                            Left = Math.Max(workArea.Left + 8, workArea.Right - 8 - desiredWinW);
                        }
                    }
                }
                finally
                {
                    _suppressResizeSave = false;
                }
            }

            if (_storePreviewResizeIsTop && actualGrowth > 0)
            {
                var winGrowth = Math.Max(0, Height - _storePreviewResizeStartWinH);
                var scrollExtra = Math.Max(0, actualGrowth - winGrowth);
                if (scrollExtra > 0)
                {
                    DetailScrollViewer.ScrollToVerticalOffset(_storePreviewResizeStartScrollOffset + scrollExtra);
                }
            }
        }
        else if (WindowState == WindowState.Maximized && _storePreviewResizeIsTop && actualGrowth > 0)
        {
            DetailScrollViewer.ScrollToVerticalOffset(_storePreviewResizeStartScrollOffset + actualGrowth);
        }

        UpdateStorePreviewViewportWidth();
        e.Handled = true;
    }

    private void StorePreviewResizeGrip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isResizingStorePreview)
        {
            return;
        }

        _isResizingStorePreview = false;
        (sender as UIElement)?.ReleaseMouseCapture();
        _ = _viewModel.SaveStorePagePreviewStateAsync();
        if (_storePreviewWindowSizeChanged && WindowState == WindowState.Normal && ActualWidth >= 680 && ActualHeight >= 460)
        {
            _storePreviewWindowSizeChanged = false;
            _ = _viewModel.SaveMouseResizedDimensionsAsync((int)Math.Round(ActualWidth), (int)Math.Round(ActualHeight));
        }

        e.Handled = true;
    }

    private void SidebarSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        var width = Math.Clamp(SidebarColumn.ActualWidth, 190, 460);
        _viewModel.SidebarWidth = width;
        _ = _viewModel.SaveLayoutSizesAsync((int)Math.Round(_viewModel.ChartHeight), (int)Math.Round(width));
    }

    private void SidebarSplitter_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        SidebarColumn.Width = new GridLength(240);
        _viewModel.SidebarWidth = 240;
        _ = _viewModel.SaveLayoutSizesAsync((int)Math.Round(_viewModel.ChartHeight), 240);
        e.Handled = true;
    }

    private void SettingsScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer sv)
        {
            return;
        }

        var node = e.OriginalSource as DependencyObject;
        while (node is not null && node != sv)
        {
            if (node is System.Windows.Controls.ComboBox combo && !combo.IsDropDownOpen)
            {
                e.Handled = true;
                sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta * 0.45);
                return;
            }

            if (node is System.Windows.Controls.Slider)
            {
                e.Handled = true;
                sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta * 0.45);
                return;
            }

            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        var node = current;
        while (node is not null)
        {
            if (node is T match)
            {
                return match;
            }

            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }

        return null;
    }

    private static T? FindAncestorDataContext<T>(DependencyObject? current) where T : class
    {
        var node = current;
        while (node is not null)
        {
            if (node is FrameworkElement fe && fe.DataContext is T match)
            {
                return match;
            }

            node = VisualTreeHelper.GetParent(node);
        }

        return null;
    }
}
