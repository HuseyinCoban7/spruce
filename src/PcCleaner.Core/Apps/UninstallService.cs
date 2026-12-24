using System.Diagnostics;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Apps;

public sealed class UninstallBusyException() : Exception("An uninstall is already in progress");

public sealed class AppBlockedException(BlockedReason reason) : Exception(reason.ToString())
{
    public BlockedReason Reason { get; } = reason;
}

public sealed class NotAcknowledgedException() : Exception("Protected app needs acknowledgement");

public sealed class SessionNotFoundException() : Exception("Uninstall session not found");

public sealed class SessionNotReadyException(SessionStep step) : Exception($"Session is {step}")
{
    public SessionStep Step { get; } = step;
}

/// <summary>The phase an uninstall is in (<c>uninstall.step</c>).</summary>
public enum UninstallStep { Uninstaller, Verifying, Scanning }

public sealed record UninstallStepEvent(string SessionId, UninstallStep Step);

public sealed record UninstallDoneEvent(string SessionId, UninstallOutcome Outcome, bool RebootPending);

/// <summary>
/// One uninstall from start to cleaned leftovers (spec §6.6–§6.10): snapshot, the program's own uninstaller, verification,
/// leftover scan and the user's clean, each step persisted in the session file. One uninstall or leftover clean at a time.
/// Leftover ids are unique per scan, so an id from an earlier scan of the session is refused (stale), never re-mapped.
/// </summary>
public sealed class UninstallService
{
    private readonly AppCatalog _catalog;
    private readonly SnapshotBuilder _snapshots;
    private readonly UninstallerRunner _runner;
    private readonly Func<bool, LeftoverScanner> _scannerFor;
    private readonly Func<RemainingPrograms> _remainingPrograms;
    private readonly LeftoverCleaner _cleaner;
    private readonly UninstallSessionStore _sessions;
    private readonly Action _reloadProtection;
    private readonly Func<bool> _isElevated;
    private readonly Func<bool> _isOtherAccount;
    private readonly Func<long?> _recycleBudget;

    private readonly object _gate = new();
    private string? _runningId;          // the session whose uninstaller run (through its leftover scan) is in progress
    private CancellationTokenSource? _stop;
    private bool _cleaning;
    private readonly Dictionary<string, Scans> _scans = new();
    private readonly object _scanLock = new(); // one leftover scan at a time: the cache never mixes two scans of a session
    /// <summary>
    /// The snapshots this process built, by session id (spec §2.5 F5): only these are trusted. A session file can be changed
    /// by anyone who can write the user's data folder, so a session started here is always scanned from its snapshot in memory.
    /// </summary>
    private readonly Dictionary<string, UninstallSnapshot> _built = new();
    private int _scanNumber;

    /// <summary>The latest scan of a session (what a clean may select) and every row any scan of it listed (what may be opened).</summary>
    private sealed record Scans(IReadOnlyList<LeftoverItem> Current, IReadOnlyDictionary<string, LeftoverItem> Known);

    /// <param name="scannerFor">A new scanner (fresh project-marker cache) for a process that is / is not elevated.</param>
    /// <param name="remainingPrograms">
    /// Programs still installed, for shared-folder checks, and whether the registry inventory was read completely; may
    /// throw (then none are known and the list counts as incomplete).
    /// </param>
    /// <param name="isOtherAccount">An elevated process running under another account than the user's (spec §5).</param>
    /// <param name="recycleBudget">Recycle Bin room the next clean may use; null when unknown.</param>
    public UninstallService(AppCatalog catalog, SnapshotBuilder snapshots, UninstallerRunner runner,
        Func<bool, LeftoverScanner> scannerFor, Func<RemainingPrograms> remainingPrograms,
        LeftoverCleaner cleaner, UninstallSessionStore sessions, Action reloadProtection, Func<bool> isElevated,
        Func<bool> isOtherAccount, Func<long?> recycleBudget)
    {
        _catalog = catalog;
        _snapshots = snapshots;
        _runner = runner;
        _scannerFor = scannerFor;
        _remainingPrograms = remainingPrograms;
        _cleaner = cleaner;
        _sessions = sessions;
        _reloadProtection = reloadProtection;
        _isElevated = isElevated;
        _isOtherAccount = isOtherAccount;
        _recycleBudget = recycleBudget;
    }

    /// <summary>(event name, data); raised on a background thread.</summary>
    public event Action<string, object>? EventRaised;

    /// <summary>True from an accepted <see cref="Start"/> until its <c>uninstall.done</c>.</summary>
    public bool IsWaiting
    {
        get { lock (_gate) return _runningId is not null; }
    }

    public AppList? CurrentApps => _catalog.Current;

    public AppList List() => _catalog.Refresh();

    /// <summary>
    /// Sessions whose leftovers are still open, oldest first (old and corrupt session files are dropped). A session whose
    /// program is installed again (or whose state cannot be read) is not offered: no leftovers without a verified removal.
    /// A session an earlier process left waiting for its uninstaller counts as removed once the program is verified gone.
    /// </summary>
    public IReadOnlyList<UninstallSession> Pending() =>
        _sessions.LoadAll().Select(Recover).Where(s => s.IsPending && !_cleaner.IsStillInstalled(s.Snapshot))
            .OrderBy(s => s.CreatedUtc).ToList();

    /// <summary>
    /// A session left at <see cref="SessionStep.UninstallerRunning"/> by an earlier process (closed or crashed while it
    /// waited), or one the user stopped waiting for, whose program is verified gone now is
    /// <see cref="SessionStep.Removed"/>; the step is saved best effort.
    /// The session this process is running, or one whose program is still installed or unreadable, stays as it is.
    /// </summary>
    private UninstallSession Recover(UninstallSession s)
    {
        if (s.Step is not (SessionStep.UninstallerRunning or SessionStep.StoppedWaiting)) return s;
        lock (_gate)
            if (_runningId == s.Id) return s;
        if (_cleaner.IsStillInstalled(s.Snapshot)) return s;
        ReloadProtection();
        var removed = s with { Step = SessionStep.Removed, UpdatedUtc = DateTime.UtcNow };
        try { _sessions.Save(removed); }
        catch (Exception e) { Debug.WriteLine($"Session save failed: {e.Message}"); }
        return removed;
    }

    /// <summary>Validates, snapshots and saves the session, then runs the uninstaller in the background.</summary>
    /// <param name="confirm">
    /// The elevated copy's own confirmation (design note 2026-12-04): called with the resolved program before anything
    /// starts; throws to refuse, else answers whether a protected program was acknowledged there too. Null: not asked.
    /// </param>
    public string Start(string appId, bool acknowledgedProtected, Func<AppRecord, bool>? confirm = null)
    {
        var app = _catalog.Resolve(appId);
        if (app.Blocked is { } reason) throw new AppBlockedException(reason);
        if (app.Protection is not null && !acknowledgedProtected) throw new NotAcknowledgedException();
        if (confirm is not null)
        {
            // A busy service would refuse anyway: no question for nothing.
            lock (_gate)
                if (_runningId is not null || _cleaning) throw new UninstallBusyException();
            if (!confirm(app) && app.Protection is not null) throw new NotAcknowledgedException();
        }

        var id = UninstallSessionStore.NewId();
        var stop = new CancellationTokenSource();
        lock (_gate)
        {
            if (_runningId is not null || _cleaning) throw new UninstallBusyException();
            _runningId = id;
            _stop = stop;
        }

        UninstallSession session;
        try
        {
            var now = DateTime.UtcNow;
            session = new UninstallSession(id, _snapshots.Build(app), SessionStep.UninstallerRunning, false, false, null, now, now);
            lock (_gate) _built[id] = session.Snapshot;
            _sessions.Save(session); // written before the uninstaller runs
        }
        catch
        {
            lock (_gate) _built.Remove(id);
            EndRun();
            throw;
        }

        _ = Task.Run(() => RunAsync(session, app.Entry, stop.Token));
        return id;
    }

    private async Task RunAsync(UninstallSession session, UninstallEntry? entry, CancellationToken stop)
    {
        var outcome = UninstallOutcome.Failed;
        var reboot = false;
        try
        {
            Raise("uninstall.step", new UninstallStepEvent(session.Id, UninstallStep.Uninstaller));
            var r = await _runner.RunAsync(session.Snapshot, entry, stop);
            (outcome, reboot) = (r.Outcome, r.RebootPending);
            if (r.Detail is not null) Debug.WriteLine($"Uninstall {session.Snapshot.DisplayName}: {r.Outcome} ({r.Detail})");

            if (outcome == UninstallOutcome.Removed)
            {
                Raise("uninstall.step", new UninstallStepEvent(session.Id, UninstallStep.Verifying));
                ReloadProtection();
                Raise("uninstall.step", new UninstallStepEvent(session.Id, UninstallStep.Scanning));
                // A failed scan costs nothing but time: Leftovers scans again.
                try { lock (_scanLock) ScanAndCache(session.Id, session.Snapshot); }
                catch (Exception e) { Debug.WriteLine($"Leftover scan failed: {e}"); }
            }
            _sessions.Save(session with { Step = StepOf(outcome), RebootPending = reboot, UpdatedUtc = DateTime.UtcNow });
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Uninstall run failed: {e}");
            outcome = UninstallOutcome.Failed;
            try { _sessions.Save(session with { Step = SessionStep.Failed, RebootPending = reboot, UpdatedUtc = DateTime.UtcNow }); }
            catch (Exception) { /* the file stays at UninstallerRunning: reviewable only once the program is verified gone (Recover) */ }
        }
        finally
        {
            EndRun();
        }
        Raise("uninstall.done", new UninstallDoneEvent(session.Id, outcome, reboot));
    }

    /// <summary>The removed program's folder may have been an auto-protected one (dev tool, env variable): rebuild the rules.</summary>
    private void ReloadProtection()
    {
        try { _reloadProtection(); }
        catch (Exception e) { Debug.WriteLine($"Protection reload failed: {e.Message}"); }
    }

    private void EndRun()
    {
        lock (_gate)
        {
            _runningId = null;
            _stop = null;
        }
    }

    private static SessionStep StepOf(UninstallOutcome o) => o switch
    {
        UninstallOutcome.Removed => SessionStep.Removed,
        UninstallOutcome.StillInstalled => SessionStep.StillInstalled,
        UninstallOutcome.StoppedWaiting => SessionStep.StoppedWaiting,
        UninstallOutcome.NeedsAdmin => SessionStep.NeedsAdmin,
        UninstallOutcome.UninstallerMissing => SessionStep.UninstallerMissing,
        _ => SessionStep.Failed,
    };

    /// <summary>Stops waiting for the uninstaller (its processes keep running). A session not being run: nothing to do.</summary>
    public void StopWaiting(string sessionId)
    {
        CancellationTokenSource? stop;
        lock (_gate) stop = _runningId == sessionId ? _stop : null;
        if (stop is not null)
        {
            stop.Cancel();
            return;
        }
        if (_sessions.Load(sessionId) is null) throw new SessionNotFoundException();
    }

    /// <summary>The session's leftovers: the cached scan, or a new scan from its snapshot (e.g. after a restart).</summary>
    public (IReadOnlyList<LeftoverItem> Items, long? BudgetBytes) Leftovers(string sessionId)
    {
        RefuseOtherAccount();
        var session = LoadReady(sessionId);
        IReadOnlyList<LeftoverItem> items;
        lock (_scanLock)
        {
            Scans? cached;
            lock (_gate) cached = _scans.GetValueOrDefault(sessionId);
            items = cached?.Current ?? ScanAndCache(sessionId, session.Snapshot);
        }
        return (items, Safe(_recycleBudget, null));
    }

    /// <summary>
    /// Cleans the selected rows of the session's latest scan, then scans again: the session stays pending while
    /// leftovers that only an administrator may select remain.
    /// </summary>
    /// <param name="confirm">
    /// The elevated copy's own confirmation (design note 2026-12-04): called with the session's program and the selected
    /// rows before anything is cleaned; throws to refuse, else answers whether personal rows were confirmed there too.
    /// Null: not asked.
    /// </param>
    public LeftoverCleanResult Clean(string sessionId, IReadOnlyList<string> ids, bool personalConfirmed,
        IProgress<(int Done, int Total, string Name)>? progress, Func<UninstallSnapshot, IReadOnlyList<LeftoverItem>, bool>? confirm = null)
    {
        RefuseOtherAccount();
        lock (_gate)
        {
            if (_runningId is not null || _cleaning) throw new UninstallBusyException();
            _cleaning = true;
        }
        try
        {
            var session = LoadReady(sessionId);
            IReadOnlyList<LeftoverItem> current;
            lock (_gate) current = _scans.GetValueOrDefault(sessionId)?.Current ?? throw new StaleAppException();
            var wanted = new HashSet<string>(ids, StringComparer.Ordinal);
            var known = current.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
            if (wanted.Count == 0 || !wanted.All(known.Contains)) throw new StaleAppException();

            var elevated = Safe(_isElevated, false);
            var selected = current.Where(i => wanted.Contains(i.Id)).ToList();
            var notSelected = current.Where(i => !wanted.Contains(i.Id)).ToList();
            if (confirm is not null) personalConfirmed &= confirm(session.Snapshot, selected);
            var result = _cleaner.Clean(session.Snapshot, selected, notSelected, personalConfirmed, elevated, progress, CancellationToken.None);

            // Installed again while cleaning: nothing more is listed (the next Leftovers call refuses too).
            if (_cleaner.IsStillInstalled(session.Snapshot))
            {
                MarkStillInstalled(session with { BackupFolder = result.BackupFolder ?? session.BackupFolder });
                return result;
            }

            bool adminRemain;
            try
            {
                IReadOnlyList<LeftoverItem> after;
                lock (_scanLock) after = ScanAndCache(sessionId, session.Snapshot);
                adminRemain = after.Any(i => AdminOnly(i, elevated));
            }
            catch (Exception e)
            {
                // Unknown: keep the session open (the next Leftovers call scans again).
                Debug.WriteLine($"Leftover rescan failed: {e}");
                lock (_gate) _scans.Remove(sessionId);
                adminRemain = true;
            }

            try
            {
                _sessions.Save(session with
                {
                    Step = SessionStep.Cleaned, AdminLeftoversRemain = adminRemain,
                    BackupFolder = result.BackupFolder ?? session.BackupFolder, UpdatedUtc = DateTime.UtcNow,
                });
            }
            catch (Exception e) { Debug.WriteLine($"Session save failed: {e.Message}"); }
            return result;
        }
        finally
        {
            lock (_gate) _cleaning = false;
        }
    }

    /// <summary>
    /// Spec §5: elevated under another administrator's account, this process would scan and clean that account's profile
    /// and registry, not the user's. Unknown counts as another account.
    /// </summary>
    private void RefuseOtherAccount()
    {
        if (Safe(_isOtherAccount, true)) throw new AppBlockedException(BlockedReason.OtherAccount);
    }

    /// <summary>A leftover only an elevated run could select (protected rows never become selectable).</summary>
    private static bool AdminOnly(LeftoverItem i, bool elevated) =>
        i.RequiresAdmin && !elevated && i.Label != LeftoverLabel.Protected;

    /// <summary>Forgets the session: its file and cached scan are deleted. Unknown ids are ignored.</summary>
    public void Dismiss(string sessionId)
    {
        lock (_gate)
        {
            if (_runningId == sessionId || _cleaning) throw new UninstallBusyException();
            _scans.Remove(sessionId);
            _built.Remove(sessionId);
        }
        _sessions.Delete(sessionId);
    }

    public string? BackupFolderOf(string sessionId) =>
        (_sessions.Load(sessionId) ?? throw new SessionNotFoundException()).BackupFolder;

    /// <summary>The install folder of a row of the current app list (null when unknown).</summary>
    public string? InstallFolderOf(string appId) => _catalog.Resolve(appId).InstallFolder;

    /// <summary>The file or folder of a leftover row listed for the session (null for registry / task / service rows).</summary>
    public string? LeftoverPathOf(string sessionId, string itemId)
    {
        Scans? scans;
        lock (_gate) scans = _scans.GetValueOrDefault(sessionId);
        if (scans is null)
        {
            if (_sessions.Load(sessionId) is null) throw new SessionNotFoundException();
            throw new StaleAppException();
        }
        if (!scans.Known.TryGetValue(itemId, out var item)) throw new StaleAppException();
        return item.Target is FileTarget f ? f.Path : null;
    }

    /// <summary>
    /// The session, when its leftovers may be listed or cleaned: removal verified and the program still gone now (the
    /// session file may be days old; a reinstalled program, or one whose state cannot be read, marks it StillInstalled).
    /// </summary>
    private UninstallSession LoadReady(string sessionId)
    {
        var s = _sessions.Load(sessionId) ?? throw new SessionNotFoundException();
        // A session started here is judged by the snapshot built here, never by the file's (F5), from the first check on.
        lock (_gate)
            if (_built.TryGetValue(sessionId, out var own)) s = s with { Snapshot = own };
        s = Recover(s);
        if (s.Step is not (SessionStep.Removed or SessionStep.Cleaned)) throw new SessionNotReadyException(s.Step);
        if (_cleaner.IsStillInstalled(s.Snapshot))
        {
            MarkStillInstalled(s);
            throw new SessionNotReadyException(SessionStep.StillInstalled);
        }
        return s;
    }

    private void MarkStillInstalled(UninstallSession s)
    {
        lock (_gate) _scans.Remove(s.Id);
        try { _sessions.Save(s with { Step = SessionStep.StillInstalled, UpdatedUtc = DateTime.UtcNow }); }
        catch (Exception e) { Debug.WriteLine($"Session save failed: {e.Message}"); }
    }

    /// <summary>
    /// Scans with a fresh scanner and caches the rows under ids no earlier scan used. Caller holds <see cref="_scanLock"/>.
    /// A snapshot this process did not build is scanned as untrusted (F5).
    /// </summary>
    private IReadOnlyList<LeftoverItem> ScanAndCache(string sessionId, UninstallSnapshot snap)
    {
        var elevated = Safe(_isElevated, false);
        bool trusted;
        lock (_gate) trusted = _built.TryGetValue(sessionId, out var own) && ReferenceEquals(own, snap);
        // Unreadable: nothing is known about other programs, so name matches are capped (R53).
        var remaining = Safe(_remainingPrograms, null) ?? new RemainingPrograms([], Complete: false);
        var n = Interlocked.Increment(ref _scanNumber);
        var items = _scannerFor(elevated).Scan(snap, remaining.Programs ?? [], elevated, remaining.Complete, snapshotTrusted: trusted)
            .Select(i => i with { Id = $"s{n}-{i.Id}" }).ToList();
        lock (_gate)
        {
            var known = new Dictionary<string, LeftoverItem>(StringComparer.Ordinal);
            if (_scans.TryGetValue(sessionId, out var old))
                foreach (var (k, v) in old.Known) known[k] = v;
            foreach (var i in items) known[i.Id] = i;
            _scans[sessionId] = new Scans(items, known);
        }
        return items;
    }

    private void Raise(string name, object data)
    {
        try { EventRaised?.Invoke(name, data); }
        catch (Exception e) { Debug.WriteLine($"Uninstall event handler failed: {e.Message}"); }
    }

    private static T? Safe<T>(Func<T> f, T? fallback)
    {
        try { return f(); }
        catch (Exception e)
        {
            Debug.WriteLine($"Uninstall service: {e.Message}");
            return fallback;
        }
    }
}
