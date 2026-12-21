using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;

namespace DiscountReminder.App.Services;

public static class ShortcutIconUpdater
{
    private const string UninstallRegistryKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{8F4C2A1E-9B7D-4E3A-A1C5-6D2E8F0B4C91}_is1";

    private const int StgmReadWrite = 2;
    private const uint ShcneUpdateItem = 0x00002000;
    private const uint ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;
    private const uint ShcnfPathW = 0x0005;

    private static readonly object SyncLock = new();

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    public static void UpdateForPalette(AccentPaletteInfo info, byte[] icoBytes)
    {
        if (icoBytes.Length == 0)
        {
            return;
        }

        Task.Run(() =>
        {
            lock (SyncLock)
            {
                try
                {
                    var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    var iconsDir = Path.Combine(localAppData, "DiscountReminder", "Icons");
                    Directory.CreateDirectory(iconsDir);

                    var icoPath = Path.Combine(iconsDir, $"wishpal_{info.AssetKey}.ico");
                    if (!File.Exists(icoPath) || new FileInfo(icoPath).Length != icoBytes.Length)
                    {
                        File.WriteAllBytes(icoPath, icoBytes);
                    }

                    var anyChanged = false;
                    foreach (var lnkPath in GetCandidateShortcutPaths())
                    {
                        if (!File.Exists(lnkPath))
                        {
                            continue;
                        }

                        if (TryUpdateShortcutIcon(lnkPath, icoPath))
                        {
                            anyChanged = true;
                        }
                    }

                    if (TryUpdateUninstallDisplayIcon(icoPath))
                    {
                        anyChanged = true;
                    }

                    if (anyChanged)
                    {
                        SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero);
                    }
                }
                catch
                {
                    // Never crash if a shortcut or registry entry is locked/missing
                }
            }
        });
    }

    private static IEnumerable<string> GetCandidateShortcutPaths()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        yield return Path.Combine(appData, "Microsoft", "Windows", "Start Menu", "Programs", "WishPal", "WishPal.lnk");
        yield return Path.Combine(appData, "Microsoft", "Windows", "Start Menu", "Programs", "WishPal", "Uninstall WishPal.lnk");
        yield return Path.Combine(userProfile, "Desktop", "WishPal.lnk");
        yield return Path.Combine(userProfile, "OneDrive", "Desktop", "WishPal.lnk");
        yield return Path.Combine(appData, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar", "WishPal.lnk");
    }

    private static bool TryUpdateShortcutIcon(string lnkPath, string icoPath)
    {
        IShellLinkW? link = null;
        try
        {
            link = (IShellLinkW)new ShellLink();
            var file = (IPersistFile)link;
            file.Load(lnkPath, StgmReadWrite);

            var currentPath = new StringBuilder(1024);
            link.GetIconLocation(currentPath, currentPath.Capacity, out var currentIndex);
            if (currentIndex == 0 && string.Equals(currentPath.ToString(), icoPath, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            link.SetIconLocation(icoPath, 0);
            file.Save(lnkPath, true);

            var pathPtr = Marshal.StringToHGlobalUni(lnkPath);
            try
            {
                SHChangeNotify(ShcneUpdateItem, ShcnfPathW, pathPtr, IntPtr.Zero);
            }
            finally
            {
                Marshal.FreeHGlobal(pathPtr);
            }

            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (link is not null && Marshal.IsComObject(link))
            {
                Marshal.FinalReleaseComObject(link);
            }
        }
    }

    private static bool TryUpdateUninstallDisplayIcon(string icoPath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallRegistryKeyPath, writable: true);
            if (key is null)
            {
                return false;
            }

            var target = $"{icoPath},0";
            var existing = key.GetValue("DisplayIcon") as string;
            if (string.Equals(existing, target, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            key.SetValue("DisplayIcon", target, RegistryValueKind.String);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
