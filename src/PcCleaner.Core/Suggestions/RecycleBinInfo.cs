using System.Runtime.InteropServices;

namespace PcCleaner.Core.Suggestions;

public interface IRecycleBinInfo
{
    /// <summary>Current Recycle Bin size and item count for the drive; any failure yields (0, 0).</summary>
    (long Bytes, long Count) Query(string driveRoot);

    /// <summary>Empties the drive's Recycle Bin without confirmation, progress UI or sound.</summary>
    bool Empty(string driveRoot, out string? error);
}

public static class RecycleCapacity
{
    /// <summary>True only when the capacity is known, positive and at least <paramref name="sizeBytes"/>.</summary>
    public static bool Fits(long sizeBytes, long? capacityBytes) =>
        capacityBytes is > 0 && sizeBytes <= capacityBytes.Value;
}

public sealed class ShellRecycleBinInfo : IRecycleBinInfo
{
    private const uint SHERB_NOCONFIRMATION = 0x1;
    private const uint SHERB_NOPROGRESSUI = 0x2;
    private const uint SHERB_NOSOUND = 0x4;

    // Natural x64 alignment: cbSize(4) + pad(4) + i64Size(8) + i64NumItems(8) = 24.
    [StructLayout(LayoutKind.Sequential)]
    internal struct SHQUERYRBINFO
    {
        public uint cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    public (long Bytes, long Count) Query(string driveRoot)
    {
        try
        {
            var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
            if (SHQueryRecycleBinW(driveRoot, ref info) != 0) return (0, 0);
            return (Math.Max(0, info.i64Size), Math.Max(0, info.i64NumItems));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return (0, 0);
        }
    }

    public bool Empty(string driveRoot, out string? error)
    {
        try
        {
            // Emptying an already-empty bin can return a failure HRESULT on some builds.
            if (Query(driveRoot).Count == 0) { error = null; return true; }
            var hr = SHEmptyRecycleBinW(IntPtr.Zero, driveRoot,
                SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
            if (hr != 0) { error = $"SHEmptyRecycleBin 0x{hr:X8}"; return false; }
            error = null;
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            error = e.Message;
            return false;
        }
    }
}
