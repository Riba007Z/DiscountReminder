using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DiscountReminder.App.Services;

public static class TrayIconBadgeRenderer
{
    public static ImageSource CreateTrayImage(int unreadCount)
    {
        const int size = 32;
        var visual = new DrawingVisual();

        using (var dc = visual.RenderOpen())
        {
            // Modern rounded emerald/teal badge background
            var bgBrush = new LinearGradientBrush(
                Color.FromRgb(16, 185, 129),
                Color.FromRgb(5, 150, 105),
                45);
            dc.DrawRoundedRectangle(bgBrush, null, new Rect(2, 2, 28, 28), 7, 7);

            // Stylized "%" discount glyph in crisp white
            var percentText = new FormattedText(
                "%",
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                18,
                Brushes.White,
                1.0);

            dc.DrawText(
                percentText,
                new Point((size - percentText.Width) / 2.0, (size - percentText.Height) / 2.0 - 0.5));

            if (unreadCount > 0)
            {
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
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
