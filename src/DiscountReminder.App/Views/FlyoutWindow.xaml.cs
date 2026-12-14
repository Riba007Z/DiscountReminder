using System.ComponentModel;
using System.Windows.Input;
using DiscountReminder.App.Services;
using DiscountReminder.App.ViewModels;
using Wpf.Ui.Controls;

namespace DiscountReminder.App.Views;

public partial class FlyoutWindow : FluentWindow
{
    private readonly MainFlyoutViewModel _viewModel;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;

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
        }
    }
}
