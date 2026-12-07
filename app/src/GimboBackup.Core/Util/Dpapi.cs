using System.Runtime.InteropServices;
using System.Text;

namespace GimboBackup.Core.Util;

/// <summary>
/// Kennwörter mit dem Windows-Datenschutz (DPAPI) verschlüsseln: Nur derselbe Windows-Benutzer auf diesem PC kann sie wieder
/// lesen. So kann eine Aufgabe verschlüsselt sichern, ohne das Kennwort im Klartext zu speichern.
/// </summary>
public static partial class Dpapi
{
    private static readonly byte[] Entropy = "Gimbo Backup · Aufgabenkennwort"u8.ToArray();

    public static string Protect(string secret)
    {
        var data = Encoding.UTF8.GetBytes(secret);
        try { return Convert.ToBase64String(Crypt(data, protect: true)); }
        finally { Array.Clear(data); }
    }

    /// <summary>Entschlüsseln; null, wenn es nicht geht (anderer Benutzer, anderer PC, beschädigt).</summary>
    public static string? Unprotect(string? protectedBase64)
    {
        if (string.IsNullOrEmpty(protectedBase64)) return null;
        try
        {
            var plain = Crypt(Convert.FromBase64String(protectedBase64), protect: false);
            try { return Encoding.UTF8.GetString(plain); }
            finally { Array.Clear(plain); }
        }
        catch
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Size;
        public IntPtr Data;
    }

    private static unsafe byte[] Crypt(byte[] input, bool protect)
    {
        fixed (byte* pIn = input)
        fixed (byte* pEnt = Entropy)
        {
            var inBlob = new Blob { Size = input.Length, Data = (IntPtr)pIn };
            var entBlob = new Blob { Size = Entropy.Length, Data = (IntPtr)pEnt };
            const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;
            bool ok = protect
                ? CryptProtectData(ref inBlob, null, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out var outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob);
            if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[outBlob.Size];
                Marshal.Copy(outBlob.Data, result, 0, outBlob.Size);
                return result;
            }
            finally
            {
                LocalFree(outBlob.Data);
            }
        }
    }

    [LibraryImport("crypt32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(ref Blob dataIn, string? description, ref Blob entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob dataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(ref Blob dataIn, IntPtr description, ref Blob entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob dataOut);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LocalFree(IntPtr mem);
}
