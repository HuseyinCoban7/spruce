using System.Runtime.InteropServices;

namespace PcCleaner.Core.Suggestions;

public interface IRecycleBinInfo
{
    /// <summary>Current Recycle Bin size and item count for the drive; any failure yields (0, 0).</summary>
    (long Bytes, long Count) Query(string driveRoot);

    /// <summary>Like <see cref="Query"/>, but says whether the query worked (a failed query is not an empty bin).</summary>
    bool TryQuery(string driveRoot, out long bytes, out long count);

    /// <summary>Empties the drive's Recycle Bin without confirmation, progress UI or sound.</summary>
    bool Empty(string driveRoot, out string? error);
}

public static class RecycleCapacity
{
    /// <summary>True only when the size is non-negative and the capacity is known, positive and at least <paramref name="sizeBytes"/>.</summary>
    public static bool Fits(long sizeBytes, long? capacityBytes) =>
        sizeBytes >= 0 && capacityBytes is > 0 && sizeBytes <= capacityBytes.Value;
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

    private readonly Func<string, (bool Ok, long Bytes, long Count)> _tryQuery;
    private readonly Func<string, int> _empty;

    public ShellRecycleBinInfo() : this(NativeTryQuery, NativeEmpty) { }

    // Seam for unit tests; never used with the real bin in tests.
    internal ShellRecycleBinInfo(Func<string, (bool Ok, long Bytes, long Count)> tryQuery, Func<string, int> empty)
    {
        _tryQuery = tryQuery;
        _empty = empty;
    }

    private static (bool Ok, long Bytes, long Count) NativeTryQuery(string root)
    {
        try
        {
            var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
            if (SHQueryRecycleBinW(root, ref info) != 0) return (false, 0, 0);
            return (true, Math.Max(0, info.i64Size), Math.Max(0, info.i64NumItems));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return (false, 0, 0);
        }
    }

    private static int NativeEmpty(string root) =>
        SHEmptyRecycleBinW(IntPtr.Zero, root, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);

    public (long Bytes, long Count) Query(string driveRoot)
    {
        TryQuery(driveRoot, out var bytes, out var count);
        return (bytes, count);
    }

    public bool TryQuery(string driveRoot, out long bytes, out long count)
    {
        var (ok, b, c) = _tryQuery(driveRoot);
        (bytes, count) = ok ? (b, c) : (0, 0);
        return ok;
    }

    public bool Empty(string driveRoot, out string? error)
    {
        try
        {
            // Emptying an already-empty bin can return a failure HRESULT on some builds,
            // but a failed query must not be mistaken for "empty".
            var (ok, _, count) = _tryQuery(driveRoot);
            if (ok && count == 0) { error = null; return true; }
            var hr = _empty(driveRoot);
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
