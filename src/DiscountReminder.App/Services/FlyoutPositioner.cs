using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace DiscountReminder.App.Services;

public static class FlyoutPositioner
{
    private const uint MonitorDefaultToPrimary = 2;
    private const int MdtEffectiveDpi = 0;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const double MarginDips = 12.0;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int CbSize;
        public NativeRect RcMonitor;
        public NativeRect RcWork;
        public uint DwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MonitorInfo lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    public static Rect GetActiveWorkAreaDips()
    {
        if (TryGetActiveMonitorWorkArea(out var rcWork, out var scaleX, out var scaleY))
        {
            return new Rect(
                rcWork.Left / scaleX,
                rcWork.Top / scaleY,
                Math.Max(0, rcWork.Right - rcWork.Left) / scaleX,
                Math.Max(0, rcWork.Bottom - rcWork.Top) / scaleY);
        }

        return SystemParameters.WorkArea;
    }

    public static void PositionAboveTaskbar(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;

        var dipW = !double.IsNaN(window.Width) && window.Width > 0 ? window.Width : window.ActualWidth;
        var dipH = !double.IsNaN(window.Height) && window.Height > 0 ? window.Height : window.ActualHeight;
        if (dipW <= 0) dipW = 820;
        if (dipH <= 0) dipH = 560;

        if (!TryGetActiveMonitorWorkArea(out var rcWork, out var scaleX, out var scaleY))
        {
            var workArea = SystemParameters.WorkArea;
            window.Left = Math.Max(workArea.Left + MarginDips, workArea.Right - dipW - MarginDips);
            window.Top = Math.Max(workArea.Top + MarginDips, workArea.Bottom - dipH - MarginDips);
            return;
        }

        var marginX = (int)Math.Round(MarginDips * scaleX);
        var marginY = (int)Math.Round(MarginDips * scaleY);
        var workW = rcWork.Right - rcWork.Left;
        var workH = rcWork.Bottom - rcWork.Top;

        var widthPx = Math.Min((int)Math.Round(dipW * scaleX), Math.Max(320, workW - marginX * 2));
        var heightPx = Math.Min((int)Math.Round(dipH * scaleY), Math.Max(240, workH - marginY * 2));

        var xPx = Math.Max(rcWork.Left + marginX, rcWork.Right - widthPx - marginX);
        var yPx = Math.Max(rcWork.Top + marginY, rcWork.Bottom - heightPx - marginY);

        window.Left = xPx / scaleX;
        window.Top = yPx / scaleY;

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
        {
            SetWindowPos(hwnd, IntPtr.Zero, xPx, yPx, widthPx, heightPx, SwpNoZOrder | SwpNoActivate);
        }
    }

    private static bool TryGetActiveMonitorWorkArea(out NativeRect rcWork, out double scaleX, out double scaleY)
    {
        rcWork = default;
        scaleX = 1.0;
        scaleY = 1.0;

        try
        {
            var cursor = Forms.Cursor.Position;
            var pt = new NativePoint { X = cursor.X, Y = cursor.Y };
            var hMonitor = MonitorFromPoint(pt, MonitorDefaultToPrimary);
            if (hMonitor == IntPtr.Zero)
            {
                return false;
            }

            var info = new MonitorInfo { CbSize = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfoW(hMonitor, ref info))
            {
                return false;
            }

            rcWork = info.RcWork;

            uint dpiX = 96;
            uint dpiY = 96;
            try
            {
                if (GetDpiForMonitor(hMonitor, MdtEffectiveDpi, out var dX, out var dY) == 0 && dX > 0 && dY > 0)
                {
                    dpiX = dX;
                    dpiY = dY;
                }
            }
            catch
            {
                // Fall back to 96 DPI if shcore.dll is unavailable
            }

            scaleX = dpiX / 96.0;
            scaleY = dpiY / 96.0;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
