using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DiscountReminder.App.Services;

public static class TrayIconBadgeRenderer
{
    private static readonly Uri BaseIconUri = new("pack://application:,,,/Assets/app.ico", UriKind.Absolute);

    public static ImageSource CreateTrayImage(int unreadCount)
    {
        var baseIcon = BitmapFrame.Create(BaseIconUri);
        if (unreadCount <= 0)
        {
            return baseIcon;
        }

        const int size = 32;
        var visual = new DrawingVisual();

        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(baseIcon, new Rect(0, 0, size, size));

            var label = unreadCount > 9 ? "9+" : unreadCount.ToString(CultureInfo.InvariantCulture);
            var badgeBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            var borderPen = new Pen(Brushes.White, 1.5);

            var badgeWidth = label.Length > 1 ? 18 : 15;
            var badgeHeight = 15;
            var badgeRect = new Rect(size - badgeWidth, 0, badgeWidth, badgeHeight);
            dc.DrawRoundedRectangle(badgeBrush, borderPen, badgeRect, 7.5, 7.5);

            var countText = new FormattedText(
                label,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                label.Length > 1 ? 9 : 10,
                Brushes.White,
                1.0);

            dc.DrawText(
                countText,
                new Point(
                    badgeRect.X + (badgeRect.Width - countText.Width) / 2.0,
                    badgeRect.Y + (badgeRect.Height - countText.Height) / 2.0 - 0.5));
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
