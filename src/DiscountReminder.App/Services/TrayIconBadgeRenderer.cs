using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DiscountReminder.App.Services;

public static class TrayIconBadgeRenderer
{
    private static readonly Uri BaseIconUri = new("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
    private const int WmSetIcon = 0x0080;
    private const int IconSmall = 0;
    private const int IconBig = 1;

    private static IntPtr _activeBigHIcon;
    private static IntPtr _activeSmallHIcon;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public static void ApplyWindowTaskbarIcon(System.Windows.Window window, string pngPackUri)
    {
        try
        {
            var uri = new Uri(pngPackUri, UriKind.Absolute);
            var bmpImage = new BitmapImage();
            bmpImage.BeginInit();
            bmpImage.UriSource = uri;
            bmpImage.CacheOption = BitmapCacheOption.OnLoad;
            bmpImage.EndInit();
            bmpImage.Freeze();
            window.Icon = bmpImage;

            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                try
                {
                    var hwnd = new WindowInteropHelper(window).Handle;
                    if (hwnd == IntPtr.Zero)
                    {
                        return;
                    }

                    using var stream = System.Windows.Application.GetResourceStream(uri)?.Stream;
                    if (stream is null)
                    {
                        return;
                    }

                    using var src = new Bitmap(stream);
                    var nextBig = CreateHIconFromBitmap(src, 32);
                    var nextSmall = CreateHIconFromBitmap(src, 16);

                    SendMessage(hwnd, WmSetIcon, (IntPtr)IconBig, nextBig);
                    SendMessage(hwnd, WmSetIcon, (IntPtr)IconSmall, nextSmall);

                    var oldBig = _activeBigHIcon;
                    var oldSmall = _activeSmallHIcon;
                    _activeBigHIcon = nextBig;
                    _activeSmallHIcon = nextSmall;
                    if (oldBig != IntPtr.Zero) DestroyIcon(oldBig);
                    if (oldSmall != IntPtr.Zero) DestroyIcon(oldSmall);
                }
                catch
                {
                    // Keep existing icon if native handle update fails
                }
            });
        }
        catch
        {
            // Keep existing icon if pack resource fails
        }
    }

    private static IntPtr CreateHIconFromBitmap(Bitmap src, int size)
    {
        using var resized = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(resized))
        {
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(src, 0, 0, size, size);
        }

        return resized.GetHicon();
    }

    public static Icon CreateTrayIcon(int unreadCount, string? iconPackUri = null)
    {
        var uri = !string.IsNullOrWhiteSpace(iconPackUri)
            ? new Uri(iconPackUri, UriKind.Absolute)
            : BaseIconUri;
        using var baseStream = System.Windows.Application.GetResourceStream(uri)?.Stream
            ?? System.Windows.Application.GetResourceStream(BaseIconUri)?.Stream;
        using var baseIcon = baseStream is not null
            ? new Icon(baseStream, new Size(32, 32))
            : SystemIcons.Application;

        if (unreadCount <= 0)
        {
            return (Icon)baseIcon.Clone();
        }

        const int size = 32;
        using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            g.DrawIcon(baseIcon, new Rectangle(0, 0, size, size));

            var label = unreadCount > 9 ? "9+" : unreadCount.ToString(CultureInfo.InvariantCulture);
            var badgeW = label.Length > 1 ? 19 : 16;
            const int badgeH = 16;
            var rect = new RectangleF(size - badgeW, 0, badgeW, badgeH);

            using var path = CreateRoundedRect(rect, 7.5f);
            using var fill = new SolidBrush(Color.FromArgb(239, 68, 68));
            using var pen = new Pen(Color.White, 1.5f);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);

            using var font = new Font("Segoe UI", label.Length > 1 ? 8.5f : 10f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(label, font, Brushes.White, rect, sf);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRect(RectangleF r, float radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
