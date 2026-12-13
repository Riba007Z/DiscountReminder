using System.Windows;

namespace DiscountReminder.App.Services;

public static class FlyoutPositioner
{
    public static void PositionAboveTaskbar(Window window)
    {
        var workArea = SystemParameters.WorkArea;
        const double margin = 12.0;

        var width = window.Width > 0 ? window.Width : window.ActualWidth;
        var height = window.Height > 0 ? window.Height : window.ActualHeight;

        window.Left = Math.Max(workArea.Left + margin, workArea.Right - width - margin);
        window.Top = Math.Max(workArea.Top + margin, workArea.Bottom - height - margin);
    }
}
