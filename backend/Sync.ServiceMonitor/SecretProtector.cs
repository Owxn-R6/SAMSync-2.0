using System.Runtime.InteropServices;
using System.Text;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Sync.ServiceMonitor;

public interface ISecretProtector
{
    string Protect(string plaintext);
    string Unprotect(string stored);
}

public sealed class WindowsDpapiSecretProtector : ISecretProtector
{
    public const string Prefix = "dpapi:";
    private const int CryptProtectUiForbidden = 0x1;
    private const int CryptProtectLocalMachine = 0x4;

    public string Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext)) return string.Empty;
        if (plaintext.StartsWith(Prefix, StringComparison.Ordinal)) return plaintext;
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows DPAPI protection is only available on Windows.");
        }

        var raw = Encoding.UTF8.GetBytes(plaintext);
        var protectedBytes = ProtectLocalMachine(raw);
        return Prefix + Convert.ToBase64String(protectedBytes);
    }

    public string Unprotect(string stored)
    {
        if (string.IsNullOrEmpty(stored)) return string.Empty;
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows DPAPI decryption is only available on Windows.");
        }

        var payload = Convert.FromBase64String(stored[Prefix.Length..]);
        var raw = UnprotectLocalMachine(payload);
        return Encoding.UTF8.GetString(raw);
    }

    private static byte[] ProtectLocalMachine(byte[] input)
    {
        var inBlob = AllocBlob(input);
        var outBlob = new DATA_BLOB();
        try
        {
            if (!CryptProtectData(ref inBlob, "SyncServiceMonitor", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectLocalMachine | CryptProtectUiForbidden, out outBlob))
            {
                throw new InvalidOperationException($"DPAPI CryptProtectData failed (error {Marshal.GetLastWin32Error()}).");
            }
            return CopyAndFreeBlob(ref outBlob);
        }
        finally
        {
            FreeInputBlob(ref inBlob);
        }
    }

    private static byte[] UnprotectLocalMachine(byte[] input)
    {
        var inBlob = AllocBlob(input);
        var outBlob = new DATA_BLOB();
        try
        {
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectLocalMachine | CryptProtectUiForbidden, out outBlob))
            {
                throw new InvalidOperationException($"DPAPI CryptUnprotectData failed (error {Marshal.GetLastWin32Error()}).");
            }
            return CopyAndFreeBlob(ref outBlob);
        }
        finally
        {
            FreeInputBlob(ref inBlob);
        }
    }

    private static DATA_BLOB AllocBlob(byte[] bytes)
    {
        var ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return new DATA_BLOB { cbData = bytes.Length, pbData = ptr };
    }

    private static void FreeInputBlob(ref DATA_BLOB blob)
    {
        if (blob.pbData != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(blob.pbData);
            blob.pbData = IntPtr.Zero;
        }
    }

    private static byte[] CopyAndFreeBlob(ref DATA_BLOB blob)
    {
        try
        {
            var output = new byte[blob.cbData];
            Marshal.Copy(blob.pbData, output, 0, blob.cbData);
            return output;
        }
        finally
        {
            if (blob.pbData != IntPtr.Zero)
            {
                LocalFree(blob.pbData);
                blob.pbData = IntPtr.Zero;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
