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

    private sealed record DragItemPayload(long ItemId, long? SourceGroupId);

    private readonly MainFlyoutViewModel _viewModel;
    private readonly DispatcherTimer _resizeSaveTimer;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private System.Windows.Point _dragStartPoint;
    private DragItemPayload? _pendingDragPayload;
    private bool _isDraggingAlertLine;
    private bool _suppressResizeSave;

    public FlyoutWindow(MainFlyoutViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();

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
        Deactivated += OnDeactivated;
        PreviewKeyDown += OnPreviewKeyDown;
        SizeChanged += OnWindowSizeChanged;
        StateChanged += (_, _) => _viewModel.IsWindowMaximized = WindowState == WindowState.Maximized;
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
            ApplyWindowSize(_viewModel.SelectedWidgetWidth, _viewModel.SelectedWidgetHeight, repositionWidget: true);
        }
        else if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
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
        var workArea = SystemParameters.WorkArea;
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
        var workArea = SystemParameters.WorkArea;
        _suppressResizeSave = true;
        try
        {
            if (expanded)
            {
                Topmost = false;
                ShowInTaskbar = true;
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
            return;
        }

        _lastDeactivatedUtc = DateTime.UtcNow;
        _viewModel.CloseOpenPopups();
        Hide();
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (!_viewModel.CloseOpenPopups())
            {
                Hide();
            }

            e.Handled = true;
            return;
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

    private void SidebarGroup_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragPayloadFormat)
            ? System.Windows.DragDropEffects.Move
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private async void SidebarGroup_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DragPayloadFormat)
            || e.Data.GetData(DragPayloadFormat) is not DragItemPayload payload
            || sender is not FrameworkElement fe
            || fe.DataContext is not SidebarGroupViewModel targetGroup)
        {
            return;
        }

        e.Handled = true;
        await _viewModel.DropItemOnGroupAsync(payload.ItemId, targetGroup.GroupId);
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
        if (!e.Data.GetDataPresent(DragPayloadFormat)
            || e.Data.GetData(DragPayloadFormat) is not DragItemPayload payload)
        {
            return;
        }

        e.Handled = true;
        await _viewModel.DropItemOnFavoritesAsync(payload.ItemId);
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
        if (!e.Data.GetDataPresent(DragPayloadFormat)
            || e.Data.GetData(DragPayloadFormat) is not DragItemPayload payload
            || !payload.SourceGroupId.HasValue)
        {
            return;
        }

        e.Handled = true;
        await _viewModel.RemoveItemFromGroupAsync(payload.ItemId, payload.SourceGroupId.Value);
    }

    private void PriceChart_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var shiftHeld = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        if (!_viewModel.IsPlacingAlertOnGraph && !shiftHeld)
        {
            return;
        }

        if (TryGetChartPriceAtMouse(e, out var priceEur))
        {
            _isDraggingAlertLine = true;
            PriceChart.CaptureMouse();
            _viewModel.PreviewTargetLineOnChart(priceEur);
            e.Handled = true;
        }
    }

    private void PriceChart_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDraggingAlertLine && !_viewModel.IsPlacingAlertOnGraph)
        {
            return;
        }

        if (TryGetChartPriceAtMouse(e, out var priceEur))
        {
            _viewModel.PreviewTargetLineOnChart(priceEur);
        }
    }

    private async void PriceChart_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingAlertLine)
        {
            return;
        }

        _isDraggingAlertLine = false;
        PriceChart.ReleaseMouseCapture();

        if (TryGetChartPriceAtMouse(e, out var priceEur))
        {
            e.Handled = true;
            await _viewModel.CommitTargetPriceFromChartAsync(priceEur);
        }
    }

    private bool TryGetChartPriceAtMouse(System.Windows.Input.MouseEventArgs e, out double priceEur)
    {
        priceEur = 0;
        try
        {
            var pos = e.GetPosition(PriceChart);
            var scaled = PriceChart.ScalePixelsToData(new LvcPointD(pos.X, pos.Y));
            if (double.IsNaN(scaled.Y) || double.IsInfinity(scaled.Y) || scaled.Y <= 0)
            {
                return false;
            }

            priceEur = scaled.Y;
            return true;
        }
        catch
        {
            return false;
        }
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
