using System.Diagnostics;
using Microsoft.Win32;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Apps;

public sealed record LeftoverSkip(string Id, string Name, string Reason);

public sealed record KeptItem(string Name, long? SizeBytes);

public sealed record LeftoverCleanResult(long RecycledBytes, int Cleaned, int BackedUp, IReadOnlyList<LeftoverSkip> Skipped,
    IReadOnlyList<KeptItem> Kept, string? BackupFolder);

/// <summary>
/// Deletes the leftovers the user selected after an uninstall (spec §6.8). Files and folders go only to the Recycle Bin
/// through <see cref="DiskActions"/> (protection, personal data, capacity and the batch budget, R19); registry keys,
/// Run values, scheduled tasks and services are deleted only after their backup was written. Order: shortcuts / Run
/// values / tasks / services, then registry keys, then files. The snapshot and the items come from a user-writable
/// session file and the process may be elevated, so every item is re-validated live and anything that does not look
/// exactly like a leftover of this program is skipped, never "repaired". Never throws for one item: it is skipped as
/// <c>failed</c> and the rest continue.
/// </summary>
public sealed class LeftoverCleaner
{
    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services";

    private static readonly string[] RunKeys =
        [@"Software\Microsoft\Windows\CurrentVersion\Run", @"Software\Microsoft\Windows\CurrentVersion\RunOnce"];

    /// <summary>Never deleted as a key, nor anything below them: Windows' own data, file associations, policies, the 32-bit mirror.</summary>
    private static readonly HashSet<string> NeverKeys = new(StringComparer.OrdinalIgnoreCase) { "Microsoft", "Classes", "Policies", "WOW6432Node" };

    private readonly DiskActions _actions;
    private readonly IRegistryAccess _registry;
    private readonly IRegExporter _exporter;
    private readonly IServiceStore _services;
    private readonly ITaskStore _tasks;
    private readonly LiveMarkers _markers;
    private readonly IUninstallInventory _inventory;
    private readonly IStorePackages _store;
    private readonly IRecycleBin _bin;
    private readonly IRecycleBinInfo _binInfo;
    private readonly string? _backupsRoot;
    private readonly string _driveRoot;
    private readonly Func<DateTime> _clock;
    private readonly Func<string, string, DateTime, BackupFolder> _createBackup;

    /// <param name="elevated">The elevated copy: run folders are made with <see cref="BackupFolder.CreateElevated"/> (R22).</param>
    /// <param name="backupsRoot">Where each run's backup folder is made; null = no backups possible, so registry entries, tasks and services are skipped as <c>backup_failed</c>.</param>
    public LeftoverCleaner(DiskActions actions, IRegistryAccess registry, IRegExporter exporter, IServiceStore services,
        ITaskStore tasks, LiveMarkers markers, IUninstallInventory inventory, IStorePackages store,
        IRecycleBin bin, IRecycleBinInfo binInfo, string? backupsRoot, string driveRoot, Func<DateTime> clock, bool elevated = false)
    {
        _actions = actions;
        _registry = registry;
        _exporter = exporter;
        _services = services;
        _tasks = tasks;
        _markers = markers;
        _inventory = inventory;
        _store = store;
        _bin = bin;
        _binInfo = binInfo;
        _backupsRoot = backupsRoot;
        _driveRoot = driveRoot;
        _clock = clock;
        // R22: the elevated copy's run folder is exclusive, pinned, sealed and admin-owned (the user may only read it);
        // the normal copy keeps the plain folder.
        _createBackup = elevated
            ? (root, name, now) => BackupFolder.CreateElevated(root, name, now, BackupFolder.ElevatedSecurity(CurrentUser()))
            : BackupFolder.Create;
    }

    private static System.Security.Principal.SecurityIdentifier CurrentUser()
    {
        using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
        return id.User!;
    }

    public LeftoverCleanResult Clean(UninstallSnapshot snap, IReadOnlyList<LeftoverItem> selected,
        IReadOnlyList<LeftoverItem> notSelected, bool personalConfirmed, bool elevated,
        IProgress<(int Done, int Total, string Name)>? progress, CancellationToken ct)
    {
        var kept = (notSelected ?? []).Where(i => i is not null).Select(i => new KeptItem(i.Name, i.SizeBytes)).ToList();
        var work = (selected ?? []).Where(i => i is not null).OrderBy(i => Rank(i.Group)).ToList();

        // The program came back (or its state cannot be read): nothing it might still use is touched.
        if (StillInstalled(snap))
            return new LeftoverCleanResult(0, 0, 0, work.Select(i => new LeftoverSkip(i.Id, i.Name, "still_installed")).ToList(), kept, null);

        var pass = new Pass(this, snap, personalConfirmed, elevated);
        if (work.Any(i => i.Target is FileTarget))
        {
            pass.Budget = RecycleBudget.Query(_bin, _binInfo, _driveRoot).Budget;
            if (pass.Budget is null) Debug.WriteLine("Recycle Bin budget unknown: only the per-item capacity check applies");
        }

        var skipped = new List<LeftoverSkip>();
        var cleaned = 0;
        for (var i = 0; i < work.Count; i++)
        {
            if (ct.IsCancellationRequested) break;
            var item = work[i];
            progress?.Report((i, work.Count, item.Name));
            string? reason;
            try { reason = pass.Clean(item); }
            catch (Exception e)
            {
                Debug.WriteLine($"Leftover clean {item.Id} ({item.Name}) failed: {e}");
                reason = "failed";
            }
            if (reason is null) cleaned++;
            else skipped.Add(new LeftoverSkip(item.Id, item.Name, reason));
        }

        return new LeftoverCleanResult(pass.RecycledBytes, cleaned, pass.BackedUp, skipped, kept, pass.FinishBackups());
    }

    /// <summary>Other (shortcuts, Run values, tasks, services) first, then registry keys, then files.</summary>
    private static int Rank(LeftoverGroup g) => g switch { LeftoverGroup.Other => 0, LeftoverGroup.Registry => 1, _ => 2 };

    /// <summary>True unless the uninstall entry (Classic) or every package of the family (Store) is confirmed gone. Errors count as installed.</summary>
    public bool IsStillInstalled(UninstallSnapshot snap) => StillInstalled(snap);

    private bool StillInstalled(UninstallSnapshot? snap)
    {
        try
        {
            if (snap is null) return true;
            // Any installed package of the family (another version or architecture) still uses the family's data folder.
            if (snap.Kind == AppKind.Store)
                return string.IsNullOrWhiteSpace(snap.PackageFamilyName) || _store.IsFamilyInstalled(snap.PackageFamilyName);
            return snap.Key is null || _inventory.Exists(snap.Key);
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Still-installed check failed: {e.Message}");
            return true;
        }
    }

    private static bool PathExists(string p) => File.Exists(p) || Directory.Exists(p);

    /// <summary>State of one <see cref="Clean"/> call.</summary>
    private sealed class Pass(LeftoverCleaner c, UninstallSnapshot snap, bool personalConfirmed, bool elevated)
    {
        // A fresh marker cache: a folder may have become a project since the scan (or an earlier clean).
        private LiveMarkers? _markers;
        private BackupFolder? _folder;
        private HashSet<string>? _liveTasks;
        private Dictionary<string, ServiceRef>? _liveServices;

        public long? Budget { get; set; }
        public long RecycledBytes { get; private set; }
        public int BackedUp { get; private set; }

        /// <summary>Null when the item was deleted; otherwise the skip reason.</summary>
        public string? Clean(LeftoverItem item)
        {
            if (!item.Selectable) return item.RequiresAdmin ? "admin" : "protected";
            if (item.Label == LeftoverLabel.Protected) return "protected";
            if (NeedsAdmin(item) && !elevated) return "admin";
            return item.Target switch
            {
                FileTarget f => CleanFile(item, f.Path),
                RegKeyTarget k => CleanKey(k),
                RegValueTarget v => CleanValue(v.Value),
                TaskTarget t => CleanTask(t.Task),
                ServiceTarget s => CleanService(s.Service),
                _ => "failed",
            };
        }

        /// <summary>
        /// Releases the backup folder (held for the whole pass, R18). Its path when something was backed up; an unused (empty)
        /// folder is removed.
        /// </summary>
        public string? FinishBackups()
        {
            if (_folder is null) return null;
            _folder.Dispose();
            if (BackedUp > 0) return _folder.Path;
            try { Directory.Delete(_folder.Path, recursive: false); } catch (Exception) { /* not empty or gone: leave it */ }
            return null;
        }

        private static bool NeedsAdmin(LeftoverItem item) => item.RequiresAdmin || item.Target switch
        {
            TaskTarget or ServiceTarget => true,
            RegKeyTarget k => k.Hive == RegistryHive.LocalMachine,
            RegValueTarget v => v.Value?.Hive == RegistryHive.LocalMachine,
            _ => false,
        };

        // ---------------- files ----------------

        private string? CleanFile(LeftoverItem item, string? raw)
        {
            // Drive-letter paths only (no UNC / device paths, no alternate data streams), never a drive root.
            if (!IsDriveRooted(raw) || raw!.IndexOf(':', 2) >= 0) return "protected";
            string path;
            try { path = PathUtil.Normalize(raw); }
            catch (Exception) { return "protected"; }
            if (PathUtil.IsDriveRoot(path)) return "protected";

            FileAttributes attrs;
            try { attrs = File.GetAttributes(path); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return "not_found"; }
            if (attrs.HasFlag(FileAttributes.ReparsePoint) || ReparsePoints.AnyAbove(path)) return "link";

            var isDir = attrs.HasFlag(FileAttributes.Directory);
            var markers = _markers ??= c._markers.Fresh();
            var project = isDir
                ? markers.InSelf(path) || markers.AnyInAncestors(path, isFile: false) || markers.AnyInSubtree(path)
                : ProjectMarkers.IsMarker(Path.GetFileName(path), false) || markers.AnyInAncestors(path, isFile: true);
            if (project) return "project";
            if (item.IsPersonalFolder && !personalConfirmed) return "personal";

            var size = Math.Max(0, item.SizeBytes ?? 0);
            var result = c._actions.SendToRecycleBin(path, size, personalConfirmed, Budget, item.Waiver);
            var paid = Math.Max(result.MeasuredBytes, size);
            if (result.Outcome == DeleteOutcome.Recycled)
            {
                RecycledBytes += paid;
                if (Budget is { } left) Budget = Math.Max(0, left - paid);
            }
            else if (result.Outcome == DeleteOutcome.Failed && Budget is { } before)
                Budget = RecycleBudget.AfterFailure(c._bin, c._binInfo, c._driveRoot, before, paid);
            return SkipReasons.From(result.Outcome);
        }

        // ---------------- registry ----------------

        private string? CleanKey(RegKeyTarget k)
        {
            // A merged uninstall key (spec §2.2) is checked again now: still the snapshot's sibling and still without an uninstaller.
            if (!IsDeletableKey(k) && SiblingKeys.Leftover(snap.Siblings, k.Hive, k.View, k.KeyPath, c._registry) is null) return "protected";
            if (!c._registry.KeyExists(k.Hive, k.View, k.KeyPath)) return "not_found";
            if (!TryBackup("key", Short(k.Hive) + "\\" + k.KeyPath + (k.View == RegistryView.Registry32 ? " (32-bit)" : ""),
                    f => f.ExportKey(c._exporter, k)))
                return "backup_failed";
            c._registry.DeleteKeyTree(k.Hive, k.View, k.KeyPath);
            return null;
        }

        /// <summary>HKLM / HKCU only, strictly below SOFTWARE (or SOFTWARE\WOW6432Node) and never in its Microsoft, Classes or Policies subtrees.</summary>
        private static bool IsDeletableKey(RegKeyTarget k)
        {
            if (k.Hive is not (RegistryHive.LocalMachine or RegistryHive.CurrentUser)) return false;
            if (k.View is not (RegistryView.Registry64 or RegistryView.Registry32)) return false;
            var parts = (k.KeyPath ?? "").Split('\\');
            if (parts.Any(p => string.IsNullOrWhiteSpace(p))) return false;
            if (!parts[0].Equals("SOFTWARE", StringComparison.OrdinalIgnoreCase)) return false;
            var first = parts.Length > 1 && parts[1].Equals("WOW6432Node", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
            return parts.Length > first && !NeverKeys.Contains(parts[first]);
        }

        private string? CleanValue(StartupValueRef? v)
        {
            if (v is null || v.Hive is not (RegistryHive.CurrentUser or RegistryHive.LocalMachine)
                || v.View is not (RegistryView.Registry64 or RegistryView.Registry32)
                || !RunKeys.Any(r => r.Equals(v.KeyPath, StringComparison.OrdinalIgnoreCase)) || string.IsNullOrEmpty(v.ValueName))
                return "protected";

            if (c._registry.ReadValue(v.Hive, v.View, v.KeyPath, v.ValueName) is not { } live) return "not_found";
            // Still the snapshot's command, and nothing it starts exists now.
            if (live.Value is not string current || current != v.Command
                || live.Kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString)
                || UninstallCommandParser.ExePathOf(Environment.ExpandEnvironmentVariables(current), PathExists) is not null)
                return "changed";

            if (!TryBackup("value", Short(v.Hive) + "\\" + v.KeyPath + "\\" + v.ValueName, f => f.WriteValue(v, live.Kind, current)))
                return "backup_failed";
            c._registry.DeleteValue(v.Hive, v.View, v.KeyPath, v.ValueName);
            return null;
        }

        // ---------------- tasks and services ----------------

        private string? CleanTask(TaskRef? t)
        {
            var path = t?.Path;
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith('\\') || path.Contains("..")
                || path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) || path.Equals(@"\Microsoft", StringComparison.OrdinalIgnoreCase))
                return "protected";
            if (!c._tasks.Exists(path)) return "not_found";
            // A task with an action whose program exists now is not a leftover.
            if (LiveTasks() is not { } live || live.Contains(path)) return "changed";

            if (!TryBackup("task", path, f =>
                {
                    var xml = c._tasks.ExportXml(path);
                    return string.IsNullOrWhiteSpace(xml) ? null : f.WriteTaskXml(path, xml);
                }))
                return "backup_failed";
            c._tasks.Delete(path);
            return null;
        }

        private string? CleanService(ServiceRef? s)
        {
            var name = s?.Name;
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['\\', '/']) >= 0) return "protected";
            if (!c._services.Exists(name)) return "not_found";
            // Still the same (missing) program in its ImagePath; an unlisted service (or a driver) cannot be judged.
            if (LiveServices() is not { } live || !live.TryGetValue(name, out var now) || now.ImagePath is null
                || string.IsNullOrEmpty(s!.ExePath) || !now.ImagePath.Contains(s.ExePath, StringComparison.OrdinalIgnoreCase)
                || UninstallCommandParser.ExePathOf(now.ImagePath, PathExists) is not null)
                return "changed";
            // Never stopped by us: a running service stays.
            if (!c._services.IsStopped(name)) return "running";

            var key = new RegKeyTarget(RegistryHive.LocalMachine, RegistryView.Registry64, ServicesKey + "\\" + name);
            if (!TryBackup("service", @"HKLM\" + key.KeyPath, f => f.ExportKey(c._exporter, key, "service"))) return "backup_failed";
            c._services.Delete(name);
            return null;
        }

        private HashSet<string>? LiveTasks()
        {
            try { return _liveTasks ??= new HashSet<string>(c._tasks.List().Select(t => t.Path), StringComparer.OrdinalIgnoreCase); }
            catch (Exception) { return null; }
        }

        private Dictionary<string, ServiceRef>? LiveServices()
        {
            try
            {
                return _liveServices ??= c._services.ListWin32().Where(r => r?.Name is not null)
                    .DistinctBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception) { return null; }
        }

        // ---------------- backups ----------------

        /// <summary>
        /// Writes one backup (the folder is created on the first one) and records it in the manifest. False when any part
        /// failed: the caller must then not delete.
        /// </summary>
        private bool TryBackup(string kind, string source, Func<BackupFolder, string?> write)
        {
            try
            {
                if (_folder is null)
                {
                    // No backups folder (the elevated copy does not trust it, spec §2.5 F3): nothing is backed up, so nothing is deleted.
                    if (c._backupsRoot is null) return false;
                    var now = c._clock();
                    _folder = c._createBackup(c._backupsRoot, snap.DisplayName, now.Kind == DateTimeKind.Utc ? now.ToLocalTime() : now);
                }
                if (write(_folder) is not { } file) return false;
                _folder.Add(new BackupManifestEntry(kind, source, Path.GetFileName(file)));
                BackedUp++;
                return true;
            }
            catch (Exception e)
            {
                Debug.WriteLine($"Backup of {source} failed: {e.Message}");
                return false;
            }
        }

        private static string Short(RegistryHive hive) => hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";

        /// <summary><c>X:\…</c> (or <c>X:/…</c>) and fully qualified; nothing starting with two separators.</summary>
        private static bool IsDriveRooted(string? p) =>
            !string.IsNullOrWhiteSpace(p) && p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] is ('\\' or '/')
            && Path.IsPathFullyQualified(p);
    }
}
