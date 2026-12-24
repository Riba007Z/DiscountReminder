using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DiscountReminder.App.Services;

public static class OwnerPreviewCredentialStore
{
    private const int CryptprotectUiForbidden = 0x1;

    private static string CredentialPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DiscountReminder",
        "owner-preview.dat");

    public static bool HasSavedToken() => !string.IsNullOrWhiteSpace(LoadToken());

    public static string? LoadToken()
    {
        var envToken = Environment.GetEnvironmentVariable("WISHPAL_PREVIEW_TOKEN");
        if (!string.IsNullOrWhiteSpace(envToken))
        {
            return envToken.Trim();
        }

        try
        {
            if (!File.Exists(CredentialPath))
            {
                return null;
            }

            var encrypted = File.ReadAllBytes(CredentialPath);
            var decrypted = Unprotect(encrypted);
            var token = Encoding.UTF8.GetString(decrypted).Trim();
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }
        catch
        {
            return null;
        }
    }

    public static void SaveToken(string token)
    {
        var trimmed = token.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            ClearToken();
            return;
        }

        var dir = Path.GetDirectoryName(CredentialPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var raw = Encoding.UTF8.GetBytes(trimmed);
        var encrypted = Protect(raw);
        File.WriteAllBytes(CredentialPath, encrypted);
    }

    public static void ClearToken()
    {
        try
        {
            if (File.Exists(CredentialPath))
            {
                File.Delete(CredentialPath);
            }
        }
        catch
        {
            // ignore cleanup errors
        }
    }

    private static byte[] Protect(byte[] data)
    {
        var inBlob = CreateBlob(data, out var handle);
        try
        {
            if (!CryptProtectData(ref inBlob, "WishPal Owner Preview", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptprotectUiForbidden, out var outBlob))
            {
                throw new InvalidOperationException($"DPAPI CryptProtectData failed ({Marshal.GetLastWin32Error()}).");
            }

            try
            {
                var result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
                return result;
            }
            finally
            {
                LocalFree(outBlob.pbData);
            }
        }
        finally
        {
            handle.Free();
        }
    }

    private static byte[] Unprotect(byte[] encrypted)
    {
        var inBlob = CreateBlob(encrypted, out var handle);
        try
        {
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptprotectUiForbidden, out var outBlob))
            {
                throw new InvalidOperationException($"DPAPI CryptUnprotectData failed ({Marshal.GetLastWin32Error()}).");
            }

            try
            {
                var result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
                return result;
            }
            finally
            {
                LocalFree(outBlob.pbData);
            }
        }
        finally
        {
            handle.Free();
        }
    }

    private static DataBlob CreateBlob(byte[] bytes, out GCHandle handle)
    {
        handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        return new DataBlob
        {
            cbData = bytes.Length,
            pbData = handle.AddrOfPinnedObject()
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
