using Microsoft.Win32.SafeHandles;
using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Suggestions;

/// <summary>
/// The only permanent-delete path of the app. Deletes cache entries strictly below an allow-listed
/// <see cref="CacheLocations"/> root, never the root itself and never anything a <see cref="ProtectionService"/> rule
/// covers. Reparse points are removed as links and never entered. Locked files are skipped. Never throws.
/// The Windows Temp root (R23) is cleaned only in an elevated process and only when it is exactly
/// <see cref="CacheLocations.WindowsTempPath"/>; for it alone the rules are read through
/// <see cref="ProtectionService.CheckInWindowsTemp"/> (the Windows-directory rule is dropped, every other rule holds).
/// </summary>
/// <remarks>
/// Swap-safe (TOCTOU): the root and every folder between it and the item being worked on are held open without
/// <c>FILE_SHARE_DELETE</c> (so none of them can be renamed or replaced by a link meanwhile), every object is opened
/// with <c>FILE_FLAG_OPEN_REPARSE_POINT</c>, its final path is checked to be exactly the requested path and to lie
/// strictly below the root's final path (R25: a pinned folder emptied and turned into a mount point in place cannot
/// redirect a later open by path), and it is deleted through that same handle.
/// </remarks>
public sealed class CacheCleaner
{
    private readonly CacheLocations _locations;
    private readonly ProtectionService _protection;
    private readonly Func<CacheRoot, bool> _isAllowListed;

    public CacheCleaner(CacheLocations locations, ProtectionService protection)
        : this(locations, protection, locations.IsAllowListed) { }

    /// <param name="isAllowListed">Test seam: replaces the allow-list check so the pinned-root guard can be tested alone.</param>
    internal CacheCleaner(CacheLocations locations, ProtectionService protection, Func<CacheRoot, bool> isAllowListed)
    {
        _locations = locations;
        _protection = protection;
        _isAllowListed = isAllowListed;
    }

    /// <summary>Test seam: called with each path right before it is opened (after its parent was listed).</summary>
    internal Action<string>? BeforeVisit { get; init; }

    /// <summary>
    /// Skip reasons: <c>failed</c> (outside the root, root not allow-listed, or an error), <c>protected</c>,
    /// <c>in_use</c> (a locked file; the rest of the entry is still deleted and its bytes counted). A cancelled token
    /// stops before the next entry; entries not reached are not reported. An entry already gone counts as cleaned
    /// (0 bytes).
    /// </summary>
    public CleanResult Clean(CacheRoot root, IReadOnlyList<CacheEntry> entries, CancellationToken ct)
    {
        var freed = 0L;
        var cleaned = 0;
        var skipped = new List<CleanSkip>();
        if (entries is null) return new CleanResult(0, 0, skipped);

        RootContext? ctx = null;
        try
        {
            try { ctx = RootContext.Open(root, _isAllowListed, _locations); }
            catch (Exception) { ctx = null; }

            foreach (var entry in entries)
            {
                if (ct.IsCancellationRequested) break;
                var name = entry?.Path ?? "";
                var state = new EntryState();
                try
                {
                    if (ctx is null) state.Failed = true;
                    else CleanEntry(ctx, name, state);
                }
                catch (Exception)
                {
                    state.Failed = true;
                }

                freed += state.Freed;
                if (state.Protected) skipped.Add(new CleanSkip(name, "protected"));
                else if (state.InUse) skipped.Add(new CleanSkip(name, "in_use"));
                else if (state.Failed) skipped.Add(new CleanSkip(name, "failed"));
                else cleaned++;
            }
        }
        finally
        {
            ctx?.Dispose();
        }

        return new CleanResult(freed, cleaned, skipped);
    }

    private sealed class EntryState
    {
        public long Freed;
        public bool InUse;
        public bool Failed;
        public bool Protected;

        public void Record(int error)
        {
            if (NoFollowFs.IsLockError(error)) InUse = true;
            else Failed = true;
        }
    }

    /// <summary>The allow-listed root, pinned open for the whole run, with its verified final path.</summary>
    private sealed class RootContext : IDisposable
    {
        public required string Path { get; init; }
        public required string FinalPrefix { get; init; }
        public required SafeFileHandle Handle { get; init; }
        /// <summary>The verified Windows Temp root: protection checks use the R23 carve-out.</summary>
        public bool WindowsTemp { get; init; }

        public static RootContext? Open(CacheRoot? root, Func<CacheRoot, bool> isAllowListed, CacheLocations locations)
        {
            if (root?.Path is null || !isAllowListed(root)) return null;
            // Windows Temp (R23): only the exact <WindowsDir>\Temp of the environment, and only in an elevated process,
            // whatever the allow-list said. Any other root keeps the full protection rules.
            var windowsTemp = root.Reason == ReasonCode.WindowsTemp;
            if (windowsTemp && (!locations.IsElevated || !locations.IsWindowsTempRoot(root))) return null;
            var path = PathUtil.Normalize(root.Path);
            var h = NoFollowFs.OpenPinnedDirectory(path, out _);
            if (h.IsInvalid) { h.Dispose(); return null; }
            var attrs = NoFollowFs.Attributes(h);
            var final = NoFollowFs.FinalPath(h);
            // The final path must be exactly the requested root: OPEN_REPARSE_POINT only stops at the last component,
            // so a junction or symlink anywhere above the root would otherwise be followed silently.
            if (attrs is not { } a || (a & FileAttributes.ReparsePoint) != 0 || (a & FileAttributes.Directory) == 0 || final is null
                || !NoFollowFs.IsFinalPath(h, path))
            {
                h.Dispose();
                return null;
            }
            return new RootContext { Path = path, FinalPrefix = final.TrimEnd('\\') + "\\", Handle = h, WindowsTemp = windowsTemp };
        }

        /// <summary>True when the handle's object lies strictly below the root (by final path, so links and 8.3 names cannot fool it).</summary>
        public bool StrictlyUnder(SafeFileHandle h) =>
            NoFollowFs.FinalPath(h) is { } f && f.Length > FinalPrefix.Length && f.StartsWith(FinalPrefix, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// True when a handle opened by <paramref name="path"/> is exactly that object: its final path equals the
        /// requested path (R25) and lies strictly below the root. <c>FILE_FLAG_OPEN_REPARSE_POINT</c> only stops at the
        /// last component, and a pinned folder (no <c>FILE_SHARE_DELETE</c>) can still be turned into a mount point in
        /// place once it is empty, so an open by path may otherwise land in another folder below the same root.
        /// </summary>
        public bool OpenedExactly(SafeFileHandle h, string path) => NoFollowFs.IsFinalPath(h, path) && StrictlyUnder(h);

        public void Dispose() => Handle.Dispose();
    }

    private void CleanEntry(RootContext ctx, string entryPath, EntryState state)
    {
        if (string.IsNullOrWhiteSpace(entryPath) || !Path.IsPathFullyQualified(entryPath)) { state.Failed = true; return; }
        var path = PathUtil.Normalize(entryPath);
        if (path.Equals(ctx.Path, StringComparison.OrdinalIgnoreCase) || !PathUtil.IsSameOrUnder(path, ctx.Path)) { state.Failed = true; return; }
        var rule = ctx.WindowsTemp ? _protection.CheckInWindowsTemp(path) : _protection.Check(path);
        if (rule is not null) { state.Protected = true; return; }

        // Pin every folder between the root and the entry.
        var pins = new List<SafeFileHandle>();
        try
        {
            var current = ctx.Path;
            foreach (var segment in path[(ctx.Path.Length + 1)..].Split('\\')[..^1])
            {
                current = Path.Combine(current, segment);
                var h = NoFollowFs.OpenPinnedDirectory(current, out var err);
                pins.Add(h);
                if (h.IsInvalid)
                {
                    if (!NoFollowFs.IsNotFound(err)) state.Record(err); // not found: the entry is gone
                    return;
                }
                if (NoFollowFs.Attributes(h) is not { } a || (a & FileAttributes.ReparsePoint) != 0 || !ctx.OpenedExactly(h, current))
                {
                    state.Failed = true;
                    return;
                }
            }

            DeleteTree(ctx, path, state, checkProtectedWithin: true);
        }
        finally
        {
            foreach (var h in pins) h.Dispose();
        }
    }

    private enum Visit { Done, Blocked, Descend }

    private sealed class Frame(string path, SafeFileHandle handle, List<string> children)
    {
        public string Path { get; } = path;
        public SafeFileHandle Handle { get; } = handle;
        public List<string> Children { get; } = children;
        public int Next;
        public bool Blocked;
    }

    /// <summary>
    /// Deletes <paramref name="path"/> (file, link or folder tree) depth-first with an explicit stack. Each folder stays
    /// pinned while its children are processed; it is released just before its own (handle-based) removal.
    /// </summary>
    private void DeleteTree(RootContext ctx, string path, EntryState state, bool checkProtectedWithin)
    {
        var stack = new Stack<Frame>();
        try
        {
            var first = VisitNode(ctx, path, state, checkProtectedWithin, out var top);
            if (first != Visit.Descend) return;
            stack.Push(top!);

            while (stack.Count > 0)
            {
                var f = stack.Peek();
                if (f.Next < f.Children.Count)
                {
                    var r = VisitNode(ctx, f.Children[f.Next++], state, checkProtectedWithin: false, out var child);
                    if (r == Visit.Blocked) f.Blocked = true;
                    else if (r == Visit.Descend) stack.Push(child!);
                    continue;
                }

                stack.Pop();
                f.Handle.Dispose();
                var removed = !f.Blocked && DeleteObject(ctx, f.Path, state, countBytes: false);
                if (!removed && stack.Count > 0) stack.Peek().Blocked = true;
            }
        }
        finally
        {
            while (stack.Count > 0) stack.Pop().Handle.Dispose();
        }
    }

    private Visit VisitNode(RootContext ctx, string path, EntryState state, bool checkProtectedWithin, out Frame? frame)
    {
        frame = null;
        BeforeVisit?.Invoke(path);
        FileAttributes attrs;
        using (var probe = NoFollowFs.OpenProbe(path, out var err))
        {
            if (probe.IsInvalid)
            {
                if (NoFollowFs.IsNotFound(err)) return Visit.Done;
                state.Record(err);
                return Visit.Blocked;
            }
            if (NoFollowFs.Attributes(probe) is not { } a || !ctx.OpenedExactly(probe, path)) { state.Failed = true; return Visit.Blocked; }
            attrs = a;
        }

        var isLink = (attrs & FileAttributes.ReparsePoint) != 0;
        if (isLink || (attrs & FileAttributes.Directory) == 0)
            return DeleteObject(ctx, path, state, countBytes: !isLink) ? Visit.Done : Visit.Blocked;

        if (checkProtectedWithin && _protection.FindProtectedWithin(path) is not null)
        {
            state.Protected = true;
            return Visit.Blocked;
        }

        var h = NoFollowFs.OpenPinnedDirectory(path, out var openErr);
        if (h.IsInvalid)
        {
            h.Dispose();
            if (NoFollowFs.IsNotFound(openErr)) return Visit.Done;
            state.Record(openErr);
            return Visit.Blocked;
        }

        var now = NoFollowFs.Attributes(h);
        if (now is not { } n || !ctx.OpenedExactly(h, path)) { h.Dispose(); state.Failed = true; return Visit.Blocked; }
        if ((n & FileAttributes.ReparsePoint) != 0)
        {
            // Became a link since the probe: unlink it, never enter it.
            h.Dispose();
            return DeleteObject(ctx, path, state, countBytes: false) ? Visit.Done : Visit.Blocked;
        }

        List<string> children;
        try { children = Directory.EnumerateFileSystemEntries(path, "*", CacheDetector.ListAll).ToList(); }
        catch (Exception) { h.Dispose(); state.Failed = true; return Visit.Blocked; }

        frame = new Frame(path, h, children);
        return Visit.Descend;
    }

    /// <summary>
    /// Deletes one object (file, link, or empty folder) through a no-follow handle whose final path is verified to be
    /// exactly <paramref name="path"/>, strictly below the root. True when it is gone afterwards.
    /// </summary>
    private static bool DeleteObject(RootContext ctx, string path, EntryState state, bool countBytes)
    {
        using var h = NoFollowFs.OpenForDelete(path, out var err);
        if (h.IsInvalid)
        {
            if (NoFollowFs.IsNotFound(err)) return true;
            state.Record(err);
            return false;
        }
        if (NoFollowFs.Attributes(h) is not { } attrs || !ctx.OpenedExactly(h, path)) { state.Failed = true; return false; }

        long length = 0;
        if (countBytes && (attrs & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0)
            length = NoFollowFs.FreedLength(h) ?? 0;

        var del = NoFollowFs.DeleteByHandle(h);
        if (del != 0) { state.Record(del); return false; }
        state.Freed += length;
        return true;
    }
}
