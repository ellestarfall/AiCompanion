using System;
using System.Runtime.InteropServices;
using System.Text;

namespace AiCompanion;

/// <summary>Scrambles the key with Windows' own protection, so the settings file is only readable from this Windows account.</summary>
internal static unsafe class Secret
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public byte* Data; }

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern int CryptProtectData(Blob* input, char* description, Blob* entropy, void* reserved, void* prompt, uint flags, Blob* output);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern int CryptUnprotectData(Blob* input, char** description, Blob* entropy, void* reserved, void* prompt, uint flags, Blob* output);

    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint memory);

    public static string Lock(string text) => text.Length == 0 ? string.Empty : Convert.ToBase64String(Run(Encoding.UTF8.GetBytes(text), true) ?? []);

    public static string Unlock(string locked)
    {
        try { return locked.Length == 0 ? string.Empty : Encoding.UTF8.GetString(Run(Convert.FromBase64String(locked), false) ?? []); }
        catch (FormatException) { return string.Empty; }
    }

    private static byte[]? Run(byte[] bytes, bool protect)
    {
        fixed (byte* data = bytes)
        {
            Blob input = new() { Size = bytes.Length, Data = data }, output = default;
            const uint noPrompt = 1;
            var ok = protect ? CryptProtectData(&input, null, null, null, null, noPrompt, &output) : CryptUnprotectData(&input, null, null, null, null, noPrompt, &output);
            if (ok == 0) return null;
            var result = new ReadOnlySpan<byte>(output.Data, output.Size).ToArray();
            LocalFree((nint)output.Data);
            return result;
        }
    }
}
