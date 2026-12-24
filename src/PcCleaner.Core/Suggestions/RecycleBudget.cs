using System.Diagnostics;
using PcCleaner.Core.Actions;

namespace PcCleaner.Core.Suggestions;

/// <summary>The Recycle Bin room a batch may use (R19), shared by suggestion and leftover cleaning.</summary>
public static class RecycleBudget
{
    /// <summary>
    /// Current bin contents (0, 0 when the query fails) and the room left: capacity − contents, never negative; null
    /// when the query fails or the capacity is unknown / disabled.
    /// </summary>
    public static (long Bytes, long Count, long? Budget) Query(IRecycleBin bin, IRecycleBinInfo info, string driveRoot)
    {
        var (ok, bytes, count) = Safe(() =>
        {
            var queried = info.TryQuery(driveRoot, out var b, out var c);
            return (queried, b, c);
        }, (false, 0L, 0L), "recycle bin query");
        var capacity = Safe<long?>(() => bin.GetMaxCapacityBytes(driveRoot), null, "bin capacity");
        long? budget = ok && capacity is > 0 ? Math.Max(0, capacity.Value - bytes) : null;
        return (ok ? bytes : 0, ok ? count : 0, budget);
    }

    /// <summary>
    /// The room left after an item could not be recycled. The shell may have moved part of a folder before it failed, so
    /// the bin is read again; when that fails, the whole item counts as moved. Never more than <paramref name="left"/>.
    /// </summary>
    public static long AfterFailure(IRecycleBin bin, IRecycleBinInfo info, string driveRoot, long left, long itemBytes) =>
        Math.Min(left, Query(bin, info, driveRoot).Budget ?? Math.Max(0, left - itemBytes));

    private static T Safe<T>(Func<T> f, T fallback, string what)
    {
        try { return f(); }
        catch (Exception e)
        {
            Debug.WriteLine($"Suggestion engine: {what} failed: {e.Message}");
            return fallback;
        }
    }
}

/// <summary>The skip reason a recycle attempt reports to the user (Plan 2 texts).</summary>
public static class SkipReasons
{
    /// <summary>Null for <see cref="DeleteOutcome.Recycled"/> (nothing skipped); otherwise the reason code.</summary>
    public static string? From(DeleteOutcome o) => o switch
    {
        DeleteOutcome.Recycled => null,
        DeleteOutcome.RefusedProtected => "protected",
        DeleteOutcome.TooLargeForRecycleBin => "too_large",
        DeleteOutcome.BinFull => "bin_full",
        DeleteOutcome.NotFound => "not_found",
        DeleteOutcome.NeedsPersonalConfirmation => "personal",
        DeleteOutcome.Changed => "changed",
        _ => "failed",
    };
}
