using System.ComponentModel;
using System.Windows.Input;
using DiscountReminder.App.Services;
using DiscountReminder.App.ViewModels;
using Wpf.Ui.Controls;

namespace DiscountReminder.App.Views;

public partial class FlyoutWindow : FluentWindow
{
    private readonly MainFlyoutViewModel _viewModel;

    public FlyoutWindow(MainFlyoutViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();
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
        }
        else
        {
            ShowFlyout();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        _viewModel.CloseOpenPopups();
        Hide();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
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
