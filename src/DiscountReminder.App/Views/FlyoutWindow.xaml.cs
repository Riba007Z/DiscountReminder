using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using DiscountReminder.App.Services;
using Wpf.Ui.Controls;

namespace DiscountReminder.App.Views;

public partial class FlyoutWindow : FluentWindow
{
    public FlyoutWindow()
    {
        InitializeComponent();
        Deactivated += OnDeactivated;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public void ShowFlyout()
    {
        FlyoutPositioner.PositionAboveTaskbar(this);
        Show();
        Activate();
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
        Hide();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
    }
}
