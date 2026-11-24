using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PcCleaner.Core.Actions;

public sealed class ShellRecycleBin : IRecycleBin
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    // Layout matches the Windows SDK header under x64 natural alignment (x86 would need Pack = 1).
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCTW
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCTW op);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string mountPoint, [Out] char[] volumeName, uint bufferLength);

    internal const ushort DeleteFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT | FOF_WANTNUKEWARNING;

    /// <summary>SHFileOperation needs a double-null-terminated list.</summary>
    internal static string DoubleNull(string path) => path + "\0\0";

    /// <summary>"\\?\Volume{GUID}\" -> "{GUID}"; null when the shape is unexpected.</summary>
    internal static string? ExtractVolumeGuid(string volumeName)
    {
        var open = volumeName.IndexOf('{');
        var close = volumeName.IndexOf('}');
        return open >= 0 && close > open ? volumeName[open..(close + 1)] : null;
    }

    public bool TrySend(string path, out string? error)
    {
        try
        {
            var op = new SHFILEOPSTRUCTW { wFunc = FO_DELETE, pFrom = DoubleNull(path), fFlags = DeleteFlags };
            var code = SHFileOperationW(ref op);
            if (code != 0) { error = $"SHFileOperation 0x{code:X}"; return false; }
            if (op.fAnyOperationsAborted) { error = "SHFileOperation aborted"; return false; }
            error = null;
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            error = e.Message;
            return false;
        }
    }

    public long? GetMaxCapacityBytes(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root)) return null;
            var buf = new char[64];
            if (!GetVolumeNameForVolumeMountPointW(root, buf, (uint)buf.Length)) return null;
            var guid = ExtractVolumeGuid(new string(buf).TrimEnd('\0'));
            if (guid is null) return null;

            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + guid);
            if (key is null) return null;
            if (key.GetValue("NukeOnDelete") is int nuke && nuke == 1) return 0;
            if (key.GetValue("MaxCapacity") is int mb && mb >= 0) return (long)mb * 1024 * 1024;
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            return null;
        }
    }
}
