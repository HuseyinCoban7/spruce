using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public class UninstallServiceTests : IDisposable
{
    private readonly UninstallRig _rig = new();
    public void Dispose() => _rig.Dispose();

    private static string IdOf(AppList list, string name) => list.Apps.Single(a => a.Name == name).Id;

    /// <summary>Starts the uninstall of <paramref name="name"/> and waits for uninstall.done.</summary>
    private async Task<(string SessionId, UninstallDoneEvent Done)> Uninstall(UninstallService s, string name = "Discord")
    {
        var id = s.Start(IdOf(s.List(), name), acknowledgedProtected: false);
        var done = (UninstallDoneEvent)await _rig.WaitEvent("uninstall.done");
        Assert.Equal(id, done.SessionId);
        return (id, done);
    }

    [Fact]
    public void Start_Protected_NotAcknowledged_Throws()
    {
        _rig.AddApp("Node.js 20"); // a developer tool: protected
        var s = _rig.Service();
        var id = IdOf(s.List(), "Node.js 20");

        Assert.Throws<NotAcknowledgedException>(() => s.Start(id, acknowledgedProtected: false));
        Assert.Equal(0, _rig.Launcher.Starts);
        Assert.Empty(s.Pending());
        Assert.False(Directory.Exists(_rig.SessionsDir) && Directory.EnumerateFiles(_rig.SessionsDir).Any());
    }

    [Fact]
    public async Task Start_Protected_Acknowledged_Runs()
    {
        _rig.AddApp("Node.js 20");
        var s = _rig.Service();

        s.Start(IdOf(s.List(), "Node.js 20"), acknowledgedProtected: true);

        Assert.Equal(UninstallOutcome.Removed, ((UninstallDoneEvent)await _rig.WaitEvent("uninstall.done")).Outcome);
    }

    [Fact]
    public void Start_SelfEntry_Refused()
    {
        _rig.AddApp("PC Cleaner", keyName: SelfIdentity.InnoUninstallKeyName);
        var s = _rig.Service();

        Assert.Equal(BlockedReason.Self, Assert.Throws<AppBlockedException>(() => s.Start(IdOf(s.List(), "PC Cleaner"), true)).Reason);
        Assert.Equal(0, _rig.Launcher.Starts);
    }

    [Fact]
    public void Start_Blocked_Throws()
    {
        _rig.AddApp("Discord", uninstall: null);
        _rig.AddApp("Zoom", scope: InstallScope.Machine); // not elevated
        var s = _rig.Service();
        var list = s.List();

        Assert.Equal(BlockedReason.NoUninstaller, Assert.Throws<AppBlockedException>(() => s.Start(IdOf(list, "Discord"), true)).Reason);
        Assert.Equal(BlockedReason.NeedsAdmin, Assert.Throws<AppBlockedException>(() => s.Start(IdOf(list, "Zoom"), true)).Reason);
        Assert.Equal(0, _rig.Launcher.Starts);
    }

    [Fact]
    public void Start_StaleId_Throws()
    {
        _rig.AddApp();
        var s = _rig.Service();
        var old = IdOf(s.List(), "Discord");
        s.List();

        Assert.Throws<StaleAppException>(() => s.Start(old, false));
    }

    [Fact]
    public async Task Start_Removed_ReloadsProtectionAndScans()
    {
        var folder = Path.Combine(_rig.Env.LocalAppData, "Discord");
        _rig.AddApp();
        var s = _rig.Service();

        var (id, done) = await Uninstall(s);

        Assert.Equal(UninstallOutcome.Removed, done.Outcome);
        Assert.False(done.RebootPending);
        Assert.Equal(["uninstall.step", "uninstall.step", "uninstall.step", "uninstall.done"], _rig.EventNames());
        List<UninstallStep> steps;
        lock (_rig.Events) steps = _rig.Events.Where(e => e.Name == "uninstall.step").Select(e => ((UninstallStepEvent)e.Data).Step).ToList();
        Assert.Equal([UninstallStep.Uninstaller, UninstallStep.Verifying, UninstallStep.Scanning], steps);
        Assert.Equal(1, _rig.ReloadCalls);
        Assert.Equal(1, _rig.ScannerCalls);
        Assert.False(s.IsWaiting);

        // The scan made during the run is cached: asking for the leftovers does not scan again.
        var (items, budget) = s.Leftovers(id);
        Assert.Equal(1, _rig.ScannerCalls);
        Assert.Equal(123_456, budget);
        var install = Assert.Single(items, i => i.Target is FileTarget f && f.Path.Equals(folder, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(LeftoverLabel.Certain, install.Label);
        Assert.Contains(s.Pending(), p => p.Id == id && p.Step == SessionStep.Removed);
    }

    [Fact]
    public async Task Start_StillInstalled_NoScan()
    {
        _rig.AddApp();
        _rig.Launcher.RemovesEntry = false;
        var s = _rig.Service();

        var (id, done) = await Uninstall(s);

        Assert.Equal(UninstallOutcome.StillInstalled, done.Outcome);
        Assert.Equal(0, _rig.ScannerCalls);
        Assert.Equal(0, _rig.ReloadCalls);
        Assert.Empty(s.Pending());
        Assert.Equal(SessionStep.StillInstalled, Assert.Throws<SessionNotReadyException>(() => s.Leftovers(id)).Step);
        Assert.Throws<SessionNotReadyException>(() => s.Clean(id, ["x"], false, null));
        Assert.Equal(0, _rig.ScannerCalls);
    }

    [Fact]
    public async Task Leftovers_StillInstalledSession_Refused()
    {
        _rig.AddApp();
        _rig.Launcher.RemovesEntry = false;
        var s = _rig.Service();
        var (id, _) = await Uninstall(s);

        Assert.Throws<SessionNotReadyException>(() => s.Leftovers(id));
        Assert.Equal(0, _rig.ScannerCalls);
    }

    [Fact]
    public async Task Start_WhileWaiting_Busy()
    {
        _rig.AddApp("Discord");
        _rig.AddApp("Zoom");
        _rig.Launcher.AutoComplete = false;
        var s = _rig.Service();
        var list = s.List();

        var id = s.Start(IdOf(list, "Discord"), false);
        await _rig.WaitEvent("uninstall.step");
        Assert.True(s.IsWaiting);
        Assert.Throws<UninstallBusyException>(() => s.Start(IdOf(list, "Zoom"), false));
        Assert.Throws<SessionNotReadyException>(() => s.Leftovers(id));

        s.StopWaiting(id);
        var done = (UninstallDoneEvent)await _rig.WaitEvent("uninstall.done");
        Assert.Equal(UninstallOutcome.StoppedWaiting, done.Outcome);
        Assert.False(s.IsWaiting);
        Assert.Equal(1, _rig.Launcher.Starts);
        Assert.Equal(SessionStep.StoppedWaiting, new UninstallSessionStore(_rig.SessionsDir, () => DateTime.UtcNow).Load(id)!.Step);
    }

    [Fact]
    public async Task Pending_StoppedWaiting_OfferedOnceTheProgramIsGone()
    {
        var entry = _rig.AddApp();
        _rig.Launcher.AutoComplete = false;
        var s = _rig.Service();
        var id = s.Start(IdOf(s.List(), "Discord"), false);
        await _rig.WaitEvent("uninstall.step");
        s.StopWaiting(id);
        await _rig.WaitEvent("uninstall.done");
        Assert.Empty(s.Pending()); // still installed: nothing to review

        _rig.Inventory.Remove(entry.Key); // the uninstaller finished after the user stopped waiting
        var reloads = _rig.ReloadCalls;

        Assert.Equal(id, Assert.Single(s.Pending()).Id);
        Assert.NotEmpty(s.Leftovers(id).Items);
        Assert.Equal(reloads + 1, _rig.ReloadCalls); // the removed program's own folder may have been protected
    }

    [Fact]
    public async Task Start_LauncherFails_DoneFailed()
    {
        _rig.AddApp();
        _rig.Launcher.Throws = true;
        var s = _rig.Service();

        var (id, done) = await Uninstall(s);

        Assert.Equal(UninstallOutcome.Failed, done.Outcome);
        Assert.False(s.IsWaiting);
        Assert.Equal(SessionStep.Failed, new UninstallSessionStore(_rig.SessionsDir, () => DateTime.UtcNow).Load(id)!.Step);
    }

    [Fact]
    public void StopWaiting_UnknownSession_NotFound()
    {
        var s = _rig.Service();
        Assert.Throws<SessionNotFoundException>(() => s.StopWaiting("0123456789abcdef0123456789abcdef"));
        Assert.Throws<SessionNotFoundException>(() => s.Leftovers("../../evil"));
    }

    [Fact]
    public async Task Clean_AdminItemsRemain_SessionStaysPending()
    {
        var local = Path.Combine(_rig.Env.LocalAppData, "Discord");
        var pf = _rig.Folder(Path.Combine(_rig.Env.ProgramFiles, "Discord")); // exact name under Program Files: needs admin
        _rig.AddApp();
        var s = _rig.Service();
        var (id, _) = await Uninstall(s);

        var (items, _) = s.Leftovers(id);
        var admin = Assert.Single(items, i => i.Target is FileTarget f && f.Path.Equals(pf, StringComparison.OrdinalIgnoreCase));
        Assert.True(admin.RequiresAdmin);
        Assert.False(admin.Selectable);
        var own = Assert.Single(items, i => i.Target is FileTarget f && f.Path.Equals(local, StringComparison.OrdinalIgnoreCase));

        var progress = new List<string>();
        var r = s.Clean(id, [own.Id], personalConfirmed: false, new Recorder(progress));

        Assert.Equal(1, r.Cleaned);
        Assert.False(Directory.Exists(local));
        Assert.True(Directory.Exists(pf));
        Assert.Contains("Discord", progress);
        var pending = Assert.Single(s.Pending(), p => p.Id == id);
        Assert.Equal(SessionStep.Cleaned, pending.Step);
        Assert.True(pending.AdminLeftoversRemain);

        // The list was scanned again: the cleaned folder is gone and old ids are refused.
        Assert.Equal(2, _rig.ScannerCalls);
        var (after, _) = s.Leftovers(id);
        Assert.DoesNotContain(after, i => i.Target is FileTarget f && f.Path.Equals(local, StringComparison.OrdinalIgnoreCase));
        Assert.Throws<StaleAppException>(() => s.Clean(id, [own.Id], false, null));
    }

    [Fact]
    public async Task Clean_NoAdminItemsLeft_NotPending()
    {
        var local = Path.Combine(_rig.Env.LocalAppData, "Discord");
        _rig.AddApp();
        var s = _rig.Service();
        var (id, _) = await Uninstall(s);
        var (items, _) = s.Leftovers(id);
        var own = Assert.Single(items, i => i.Target is FileTarget f && f.Path.Equals(local, StringComparison.OrdinalIgnoreCase));

        s.Clean(id, [own.Id], false, null);

        Assert.DoesNotContain(s.Pending(), p => p.Id == id);
        Assert.Equal(SessionStep.Cleaned, new UninstallSessionStore(_rig.SessionsDir, () => DateTime.UtcNow).Load(id)!.Step);
    }

    [Fact]
    public async Task Clean_UnknownId_Stale_NothingDeleted()
    {
        var local = Path.Combine(_rig.Env.LocalAppData, "Discord");
        _rig.AddApp();
        var s = _rig.Service();
        var (id, _) = await Uninstall(s);
        var (items, _) = s.Leftovers(id);

        Assert.Throws<StaleAppException>(() => s.Clean(id, [items[0].Id, "s99-L1"], false, null));
        Assert.True(Directory.Exists(local));
        Assert.Empty(_rig.Bin.Sent);
    }

    [Fact]
    public async Task Pending_SurvivesRestart()
    {
        var local = Path.Combine(_rig.Env.LocalAppData, "Discord");
        _rig.AddApp();
        var (id, _) = await Uninstall(_rig.Service());
        Assert.Equal(1, _rig.ScannerCalls);

        var fresh = _rig.Service();
        var pending = Assert.Single(fresh.Pending());
        Assert.Equal(id, pending.Id);
        Assert.Equal(SessionStep.Removed, pending.Step);
        Assert.Equal("Discord", pending.Snapshot.DisplayName);

        var (items, _) = fresh.Leftovers(id);
        Assert.Equal(2, _rig.ScannerCalls);
        Assert.Contains(items, i => i.Target is FileTarget f && f.Path.Equals(local, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Leftovers_ElevatedLoadedSession_CappedAtSuspicious()
    {
        // F5: a session file read from disk may have been written by anyone. The elevated copy still lists its install folder,
        // but no longer preselects it; the session it built itself stays as it was.
        var folder = _rig.Folder(Path.Combine(_rig.Env.ProgramFiles!, "Zoom"));
        _rig.AddApp("Zoom", InstallScope.Machine, location: folder);
        _rig.Elevated = true;
        var s = _rig.Service();
        var (id, _) = await Uninstall(s, "Zoom");
        var own = Assert.Single(s.Leftovers(id).Items, i => i.Reason == LeftoverReason.InstallFolder);
        Assert.Equal(LeftoverLabel.Certain, own.Label);
        Assert.True(own.DefaultSelected);

        var fresh = _rig.Service();
        var row = Assert.Single(fresh.Leftovers(id).Items, i => i.Reason == LeftoverReason.InstallFolder);
        Assert.Equal(LeftoverLabel.Suspicious, row.Label);
        Assert.True(row.Selectable);
        Assert.False(row.DefaultSelected);

        // The normal copy's labels are unchanged (it cannot select admin rows anyway).
        _rig.Elevated = false;
        Assert.Equal(LeftoverLabel.Certain, Assert.Single(_rig.Service().Leftovers(id).Items, i => i.Reason == LeftoverReason.InstallFolder).Label);
    }

    [Fact]
    public async Task Leftovers_OwnSession_RescannedFromTheSnapshotBuiltHere()
    {
        // The elevated copy trusts only the snapshot it built: a session file changed on disk meanwhile is not what it rescans.
        var folder = _rig.Folder(Path.Combine(_rig.Env.ProgramFiles!, "Zoom"));
        var other = _rig.Folder(Path.Combine(_rig.Env.ProgramFiles!, "Other Tool"));
        _rig.AddApp("Zoom", InstallScope.Machine, location: folder);
        _rig.Elevated = true;
        var s = _rig.Service();
        var (id, _) = await Uninstall(s, "Zoom");
        var file = Path.Combine(_rig.SessionsDir, id + ".json");
        var json = File.ReadAllText(file);
        var encoded = System.Text.Json.JsonSerializer.Serialize(folder);
        Assert.Contains(encoded, json);
        File.WriteAllText(file, json.Replace(encoded, System.Text.Json.JsonSerializer.Serialize(other)));

        var own = Assert.Single(s.Leftovers(id).Items, i => i.Reason == LeftoverReason.InstallFolder);
        s.Clean(id, [own.Id], personalConfirmed: false, progress: null); // rescans after the clean

        Assert.DoesNotContain(s.Leftovers(id).Items, i => i.Target is FileTarget f && f.Path.Equals(other, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Dismiss_DeletesFile()
    {
        _rig.AddApp();
        var s = _rig.Service();
        var (id, _) = await Uninstall(s);
        var file = Path.Combine(_rig.SessionsDir, id + ".json");
        Assert.True(File.Exists(file));

        s.Dismiss(id);

        Assert.False(File.Exists(file));
        Assert.Empty(s.Pending());
        Assert.Throws<SessionNotFoundException>(() => s.Leftovers(id));
    }

    [Fact]
    public async Task BackupFolderOf_UnknownSession_NotFound_KnownWithoutBackup_Null()
    {
        _rig.AddApp();
        var s = _rig.Service();
        var (id, _) = await Uninstall(s);

        Assert.Null(s.BackupFolderOf(id));
        Assert.Throws<SessionNotFoundException>(() => s.BackupFolderOf("0123456789abcdef0123456789abcdef"));
    }

    [Fact]
    public async Task Pending_ReinstalledApp_NotPending_LeftoversRefused()
    {
        var entry = _rig.AddApp();
        var (id, _) = await Uninstall(_rig.Service());
        Assert.Equal(1, _rig.ScannerCalls);
        _rig.Inventory.Add(entry); // installed again since

        var fresh = _rig.Service();
        Assert.Empty(fresh.Pending());
        Assert.Equal(SessionStep.StillInstalled, Assert.Throws<SessionNotReadyException>(() => fresh.Leftovers(id)).Step);
        Assert.Equal(1, _rig.ScannerCalls);
        Assert.Equal(SessionStep.StillInstalled, new UninstallSessionStore(_rig.SessionsDir, () => DateTime.UtcNow).Load(id)!.Step);
    }

    [Fact]
    public async Task Leftovers_Cached_AppReinstalled_Refused()
    {
        var entry = _rig.AddApp();
        var s = _rig.Service();
        var (id, _) = await Uninstall(s);
        _rig.Inventory.Add(entry);

        Assert.Equal(SessionStep.StillInstalled, Assert.Throws<SessionNotReadyException>(() => s.Leftovers(id)).Step);
        Assert.Throws<SessionNotReadyException>(() => s.Clean(id, ["s1-L1"], false, null));
        Assert.Empty(_rig.Bin.Sent);
    }

    [Fact]
    public async Task Clean_AppReinstalledDuringClean_NoRescan_SessionStillInstalled()
    {
        var local = Path.Combine(_rig.Env.LocalAppData, "Discord");
        var entry = _rig.AddApp();
        var s = _rig.Service();
        var (id, _) = await Uninstall(s);
        var (items, _) = s.Leftovers(id);
        var own = Assert.Single(items, i => i.Target is FileTarget f && f.Path.Equals(local, StringComparison.OrdinalIgnoreCase));
        _rig.Bin.Gate = new ManualResetEventSlim(false);

        var cleaning = Task.Run(() => s.Clean(id, [own.Id], false, null));
        Assert.True(_rig.Bin.Entered.Wait(TimeSpan.FromSeconds(10)));
        _rig.Inventory.Add(entry); // reinstalled while the clean runs
        _rig.Bin.Gate.Set();
        var r = await cleaning;

        Assert.Equal(1, r.Cleaned);
        Assert.Equal(1, _rig.ScannerCalls); // no rescan of an installed app
        Assert.Empty(s.Pending());
        Assert.Equal(SessionStep.StillInstalled, new UninstallSessionStore(_rig.SessionsDir, () => DateTime.UtcNow).Load(id)!.Step);
        Assert.Throws<SessionNotReadyException>(() => s.Leftovers(id));
    }

    [Fact]
    public async Task Start_ReloadThrows_StillRemoved()
    {
        _rig.AddApp();
        _rig.ReloadThrows = true;
        var s = _rig.Service();

        var (id, done) = await Uninstall(s);

        Assert.Equal(UninstallOutcome.Removed, done.Outcome);
        Assert.Equal(1, _rig.ReloadCalls);
        Assert.False(s.IsWaiting);
        Assert.NotEmpty(s.Leftovers(id).Items);
    }

    [Fact]
    public async Task Start_ScanThrows_StillRemoved_LeftoversScanAgain()
    {
        _rig.AddApp();
        _rig.ScannerThrows = true;
        var s = _rig.Service();

        var (id, done) = await Uninstall(s);

        Assert.Equal(UninstallOutcome.Removed, done.Outcome);
        Assert.Equal(1, _rig.ScannerCalls);
        Assert.False(s.IsWaiting);
        Assert.Contains(s.Pending(), p => p.Id == id);
        _rig.ScannerThrows = false;
        Assert.NotEmpty(s.Leftovers(id).Items);
        Assert.Equal(2, _rig.ScannerCalls);
    }

    [Fact]
    public async Task Dismiss_WhileRunningOrCleaning_Busy()
    {
        _rig.AddApp("Discord");
        _rig.AddApp("Zoom");
        _rig.Launcher.AutoComplete = false;
        var s = _rig.Service();
        var list = s.List();

        var running = s.Start(IdOf(list, "Discord"), false);
        await _rig.WaitEvent("uninstall.step");
        Assert.Throws<UninstallBusyException>(() => s.Dismiss(running));
        _rig.Launcher.Release();
        await _rig.WaitEvent("uninstall.done");
        Assert.True(File.Exists(Path.Combine(_rig.SessionsDir, running + ".json")));

        var (items, _) = s.Leftovers(running);
        _rig.Bin.Gate = new ManualResetEventSlim(false);
        var cleaning = Task.Run(() => s.Clean(running, [items.First(i => i.Target is FileTarget).Id], false, null));
        Assert.True(_rig.Bin.Entered.Wait(TimeSpan.FromSeconds(10)));
        Assert.Throws<UninstallBusyException>(() => s.Dismiss(running));
        _rig.Bin.Gate.Set();
        await cleaning;
        s.Dismiss(running);
        Assert.False(File.Exists(Path.Combine(_rig.SessionsDir, running + ".json")));
    }

    [Fact]
    public async Task Leftovers_RegistryInventoryUnavailable_NameMatchesNotPreselected()
    {
        // R53: the remaining-programs list cannot be read, so an exact-name folder may belong to another program.
        var named = _rig.Folder(Path.Combine(_rig.Env.LocalAppData, "Programs", "Discord"));
        var install = Path.Combine(_rig.Env.LocalAppData, "Discord");
        _rig.AddApp();
        _rig.Remaining = () => throw new InstalledProgramsUnavailableException("An Uninstall registry key could not be read");
        var s = _rig.Service();
        var (id, _) = await Uninstall(s);

        var (items, _) = s.Leftovers(id);

        var row = Assert.Single(items, i => i.Target is FileTarget f && f.Path.Equals(named, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(LeftoverLabel.Suspicious, row.Label);
        Assert.False(row.DefaultSelected);
        Assert.Equal("inventory_unavailable", row.Note);
        var own = Assert.Single(items, i => i.Target is FileTarget f && f.Path.Equals(install, StringComparison.OrdinalIgnoreCase));
        Assert.True(own.DefaultSelected);
    }

    [Fact]
    public async Task Leftovers_GuessedHostFolder_NotPreselected()
    {
        // R12: an MSI-style host states no folder; its plugin's uninstaller is the host's exe. The plugin's guessed folder is the
        // host's: after removing the plugin it may be listed, but never preselected.
        var hostFolder = _rig.Folder(Path.Combine(_rig.Env.ProgramFiles!, "HostApp", "bin"));
        var hostExe = Path.Combine(hostFolder, "host.exe");
        File.WriteAllText(hostExe, "x");
        UninstallEntry Entry(string name, string? icon, string uninstall, string key) =>
            new(name, "Host Inc.", "1.0", null, null, null, uninstall, false, null, icon, false, InstallScope.User,
                new UninstallKeyRef(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + key));
        _rig.Inventory.Add(Entry("Host", Path.Combine(_rig.Env.WindowsDir, @"Installer\{H}\host.ico"), "MsiExec.exe /X{H}", "{H}"));
        _rig.Inventory.Add(Entry("Host Plugin", null, $"\"{hostExe}\" /uninstall-plugin", "HostPlugin"));
        _rig.UninstallerExists = p => p == hostExe;
        var s = _rig.Service();
        var plugin = s.List().Apps.Single(a => a.Name == "Host Plugin");
        Assert.Equal(hostFolder, plugin.InstallFolder);
        Assert.True(plugin.InstallFolderGuessed);

        var (id, _) = await Uninstall(s, "Host Plugin");

        var row = Assert.Single(s.Leftovers(id).Items, i => i.Target is FileTarget f && f.Path.Equals(hostFolder, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(LeftoverReason.InstallFolder, row.Reason);
        Assert.Equal(LeftoverLabel.Suspicious, row.Label);
        Assert.False(row.DefaultSelected);
    }

    [Fact]
    public async Task Leftovers_RemainingListIncomplete_NameMatchesNotPreselected()
    {
        var named = _rig.Folder(Path.Combine(_rig.Env.LocalAppData, "Programs", "Discord"));
        _rig.AddApp();
        _rig.Remaining = () => new RemainingPrograms([], Complete: false);
        var s = _rig.Service();
        var (id, _) = await Uninstall(s);

        var row = Assert.Single(s.Leftovers(id).Items, i => i.Target is FileTarget f && f.Path.Equals(named, StringComparison.OrdinalIgnoreCase));

        Assert.Equal(LeftoverLabel.Suspicious, row.Label);
        Assert.False(row.DefaultSelected);
    }

    /// <summary>A session file an earlier process left at UninstallerRunning (closed or crashed while waiting).</summary>
    private string SaveOrphan(UninstallEntry entry)
    {
        var now = DateTime.UtcNow;
        var snap = new UninstallSnapshot(AppKind.Classic, entry.DisplayName, entry.DisplayName, entry.Publisher, entry.DisplayVersion,
            entry.Scope, entry.InstallLocation, entry.UninstallString, entry.Key, null, null, [], [], [], [], [], now);
        var id = UninstallSessionStore.NewId();
        new UninstallSessionStore(_rig.SessionsDir, () => now).Save(new UninstallSession(id, snap, SessionStep.UninstallerRunning, false,
            false, null, now, now));
        return id;
    }

    [Fact]
    public void Pending_OrphanedRunningSession_ProgramGone_ReviewableAsRemoved()
    {
        var local = Path.Combine(_rig.Env.LocalAppData, "Discord");
        var entry = _rig.AddApp();
        var id = SaveOrphan(entry);
        _rig.Inventory.Remove(entry.Key); // the uninstaller finished after the app closed

        var s = _rig.Service();
        var pending = Assert.Single(s.Pending());

        Assert.Equal(id, pending.Id);
        Assert.Equal(SessionStep.Removed, pending.Step);
        Assert.Equal(SessionStep.Removed, new UninstallSessionStore(_rig.SessionsDir, () => DateTime.UtcNow).Load(id)!.Step);
        var (items, _) = s.Leftovers(id);
        Assert.Contains(items, i => i.Target is FileTarget f && f.Path.Equals(local, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Leftovers_OrphanedRunningSession_ProgramGone_ScannedWithoutPending()
    {
        var entry = _rig.AddApp();
        var id = SaveOrphan(entry);
        _rig.Inventory.Remove(entry.Key);

        var s = _rig.Service();

        Assert.NotEmpty(s.Leftovers(id).Items);
        Assert.Equal(SessionStep.Removed, new UninstallSessionStore(_rig.SessionsDir, () => DateTime.UtcNow).Load(id)!.Step);
    }

    [Fact]
    public void Pending_OrphanedRunningSession_ProgramStillInstalled_NotPending()
    {
        var entry = _rig.AddApp();
        var id = SaveOrphan(entry);

        var s = _rig.Service();

        Assert.Empty(s.Pending());
        Assert.Equal(SessionStep.UninstallerRunning, Assert.Throws<SessionNotReadyException>(() => s.Leftovers(id)).Step);
        Assert.Equal(SessionStep.UninstallerRunning, new UninstallSessionStore(_rig.SessionsDir, () => DateTime.UtcNow).Load(id)!.Step);
        Assert.Equal(0, _rig.ScannerCalls);
    }

    [Fact]
    public async Task LeftoversAndClean_OtherAccount_Blocked_NothingDeleted()
    {
        // Spec §5: elevated under another administrator's account, this process sees that account's profile and registry.
        var local = Path.Combine(_rig.Env.LocalAppData, "Discord");
        _rig.AddApp();
        var s = _rig.Service();
        var (id, _) = await Uninstall(s);
        var (items, _) = s.Leftovers(id);
        var own = Assert.Single(items, i => i.Target is FileTarget f && f.Path.Equals(local, StringComparison.OrdinalIgnoreCase));
        var scans = _rig.ScannerCalls;

        _rig.OtherAccount = true;

        Assert.Equal(BlockedReason.OtherAccount, Assert.Throws<AppBlockedException>(() => s.Leftovers(id)).Reason);
        Assert.Equal(BlockedReason.OtherAccount, Assert.Throws<AppBlockedException>(() => s.Clean(id, [own.Id], false, null)).Reason);
        Assert.True(Directory.Exists(local));
        Assert.Empty(_rig.Bin.Sent);
        Assert.Equal(scans, _rig.ScannerCalls);
    }

    private sealed class Recorder(List<string> names) : IProgress<(int Done, int Total, string Name)>
    {
        public void Report((int Done, int Total, string Name) value)
        {
            lock (names) names.Add(value.Name);
        }
    }
}
