using System.ComponentModel;
using System.Diagnostics;
using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Actions;

/// <summary>The only delete path: sends to the Recycle Bin, never deletes permanently, never touches protected items.</summary>
public sealed class DiskActions
{
    private readonly ProtectionService _protection;
    private readonly PersonalDataClassifier _personal;
    private readonly IRecycleBin _bin;
    private readonly Func<string, bool> _exists;
    private readonly Func<string, long> _measure;
    private readonly Func<string, PinnedPath> _pin;

    /// <param name="elevated">
    /// The elevated copy: the item's parent is also sealed for the bin call (R18; an item whose parent cannot be sealed is
    /// skipped as changed). The normal copy acts for the same user, so there is no privilege to gain and no seal.
    /// </param>
    public DiskActions(ProtectionService protection, PersonalDataClassifier personal, IRecycleBin bin, bool elevated = false)
        : this(protection, personal, bin, p => File.Exists(p) || Directory.Exists(p), MeasureOnDisk, p => WindowsFinalPath.Pin(p, sealParent: elevated)) { }

    /// <param name="pin">
    /// Opens the item for the last check before the bin call (spec §6.5); null = <see cref="WindowsFinalPath.Pin"/>. Tests on
    /// made-up paths pass one that reports the path itself.
    /// </param>
    internal DiskActions(ProtectionService protection, PersonalDataClassifier personal, IRecycleBin bin, Func<string, bool> exists, Func<string, long> measure,
        Func<string, PinnedPath>? pin = null)
    {
        _measure = measure;
        _pin = pin ?? (p => WindowsFinalPath.Pin(p));
        _protection = protection;
        _personal = personal;
        _bin = bin;
        _exists = exists;
    }

    /// <param name="budgetBytes">
    /// Room still free in the Recycle Bin for this batch (R19), or null when unknown. An item larger than it is refused
    /// as <see cref="DeleteOutcome.BinFull"/>: the shell would otherwise purge the oldest bin items (the user's earlier
    /// deletions) to make room. The per-item capacity check applies either way.
    /// </param>
    public DeleteResult SendToRecycleBin(string path, long sizeBytes, bool personalConfirmed, long? budgetBytes = null) =>
        SendToRecycleBin(path, sizeBytes, personalConfirmed, budgetBytes, ProtectionWaiver.None);

    /// <summary>
    /// As above, with one narrow <paramref name="waiver"/> applied to both protection checks (the path itself and protected
    /// items inside a folder). <see cref="ProtectionWaiver.None"/> behaves exactly like the four-argument overload.
    /// </summary>
    public DeleteResult SendToRecycleBin(string path, long sizeBytes, bool personalConfirmed, long? budgetBytes, ProtectionWaiver waiver)
    {
        // UNC and device paths (\\server\share, \\localhost\c$, \\?\, \\.\, also with '/') can name a protected local folder
        // under a spelling the protection rules do not recognise: only drive-letter paths are accepted.
        if ((path.Length >= 2 && path[0] is ('\\' or '/') && path[1] is ('\\' or '/'))
            || !Path.IsPathFullyQualified(path))
            return new(DeleteOutcome.Failed, "unsupported path");

        if (!_exists(path)) return new(DeleteOutcome.NotFound, null);

        ProtectionInfo? Hit(string p) => waiver == ProtectionWaiver.None
            ? _protection.Check(p) ?? _protection.FindProtectedWithin(p)
            : _protection.CheckWaiving(p, waiver) ?? _protection.FindProtectedWithinWaiving(p, waiver);
        bool IsPersonal(string p) => _personal.IsPersonal(p) || _personal.ContainsPersonal(p);

        var hit = Hit(path);
        if (hit is not null) return new(DeleteOutcome.RefusedProtected, $"{hit.Reason}: {hit.MatchedRule}");

        if (!personalConfirmed && IsPersonal(path))
            return new(DeleteOutcome.NeedsPersonalConfirmation, null);

        // Larger than the bin (or capacity unknown) would be deleted permanently by the shell: refuse.
        // Never trust the caller's size: re-measure and take the larger value (fail closed on errors).
        long effective;
        try { effective = Math.Max(Math.Max(sizeBytes, 0), _measure(path)); }
        catch (Exception) { return new(DeleteOutcome.TooLargeForRecycleBin, "could not measure size"); }

        var capacity = _bin.GetMaxCapacityBytes(path);
        // Capacity 0 = bin disabled: the shell would delete even an empty item permanently.
        if (capacity is <= 0)
            return new(DeleteOutcome.TooLargeForRecycleBin, "recycling disabled");
        if (capacity is null || effective > capacity.Value)
            return new(DeleteOutcome.TooLargeForRecycleBin, capacity is null ? "capacity unknown" : null, effective);
        if (budgetBytes is { } budget && effective > budget)
            return new(DeleteOutcome.BinFull, "recycle bin budget exhausted", effective);

        // F2: the checks above judged a path string. Right before the shell call the item is opened without following links
        // and judged again where it really is; the folders above it stay pinned (cannot be swapped for a link) until the
        // call returns.
        using var pin = _pin(path);
        ProtectionInfo? realHit = null;
        var guard = RecycleGuard.Decide(pin.ExpectedPath, pin.FinalPath, pin.AnyReparseAbove, p => (realHit = Hit(p)) is not null,
            IsPersonal, personalConfirmed);
        if (!guard.Proceed)
            return guard.Reason switch
            {
                RecycleGuard.Protected => new(DeleteOutcome.RefusedProtected, realHit is null ? null : $"{realHit.Reason}: {realHit.MatchedRule}", effective),
                RecycleGuard.Personal => new(DeleteOutcome.NeedsPersonalConfirmation, null, effective),
                _ => new(DeleteOutcome.Changed, null, effective),
            };

        return _bin.TrySend(path, out var error)
            ? new(DeleteOutcome.Recycled, null, effective)
            : new(DeleteOutcome.Failed, error, effective);
    }

    internal static long MeasureOnDisk(string path)
    {
        if (File.Exists(path)) return new FileInfo(path).Length;
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        long total = 0;
        foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", opts)) total += f.Length;
        return total;
    }

    /// <summary>Opens the parent folder with <paramref name="path"/> selected. False when the path is not a plain drive-letter path.</summary>
    public bool OpenInExplorer(string path) => Launch(ExplorerArgs.Select(path));

    /// <summary>Opens the contents of <paramref name="folder"/>. False when it is not an existing drive-letter folder.</summary>
    public bool OpenFolder(string folder) => Directory.Exists(folder) && Launch(ExplorerArgs.Folder(folder));

    private static bool Launch(string? arguments)
    {
        if (arguments is null) return false;
        try
        {
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            // Arguments (not ArgumentList): the command line is built by ExplorerArgs so Explorer sees /select, and the quoted path separately.
            using var _ = Process.Start(new ProcessStartInfo(explorer) { UseShellExecute = false, Arguments = arguments });
            return true;
        }
        catch (Win32Exception) { return false; }
    }
}
