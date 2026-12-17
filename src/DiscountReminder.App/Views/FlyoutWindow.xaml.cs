using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private System.Windows.Point _dragStartPoint;
    private DragItemPayload? _pendingDragPayload;
    private bool _isDraggingAlertLine;

    public FlyoutWindow(MainFlyoutViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();
        _viewModel.RequestShowFlyout += () => Dispatcher.Invoke(ShowFlyout);
        Deactivated += OnDeactivated;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public void ShowFlyout()
    {
        FlyoutPositioner.PositionAboveTaskbar(this);
        Show();
        Activate();
        _ = _viewModel.LoadAsync();
    }

    public void ToggleFlyout()
    {
        if (IsVisible)
        {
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

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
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
