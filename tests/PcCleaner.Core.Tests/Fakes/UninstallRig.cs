using Microsoft.Win32;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Tests.Fakes;

/// <summary>
/// An <see cref="UninstallService"/> on a machine laid out inside a <see cref="TempTree"/>. The "uninstaller" is a fake
/// job: when released it removes the app's uninstall entry (and nothing else), so verification sees it gone. No real
/// program, registry key, service or task is ever touched; the Recycle Bin double deletes inside the sandbox only.
/// </summary>
public sealed class UninstallRig : IDisposable
{
    public const string UninstallExe = @"C:\x\unins000.exe";

    public TempTree Tree { get; } = new();
    public FakeEnvironmentInfo Env { get; }
    public FakeInventory Inventory { get; } = new();
    public FakeStorePackages Store { get; } = new();
    public FakeLauncher Launcher { get; }
    public SandboxBin Bin { get; }
    public FakeRecycleBinInfo BinInfo { get; } = new() { Bytes = 0, Count = 0 };
    public ProtectionService Protection { get; }
    public bool Elevated { get; set; }
    public bool OtherAccount { get; set; }
    public int ScannerCalls { get; private set; }
    public int ReloadCalls { get; private set; }
    public long? Budget { get; set; } = 123_456;
    public bool ReloadThrows { get; set; }
    public bool ScannerThrows { get; set; }
    /// <summary>What the service gets as the programs still installed (default: none, inventory complete).</summary>
    public Func<RemainingPrograms> Remaining { get; set; } = () => new RemainingPrograms([], true);
    /// <summary>The session store's clock; a throwing clock makes every session read fail.</summary>
    public Func<DateTime> SessionClock { get; set; } = () => DateTime.UtcNow;
    /// <summary>Which uninstaller exes the runner accepts as present; by default only <see cref="UninstallExe"/>.</summary>
    public Func<string, bool> UninstallerExists { get; set; } = p => p == UninstallExe;
    public string SessionsDir => P("sessions");
    public List<(string Name, object Data)> Events { get; } = [];

    public UninstallRig()
    {
        Env = new FakeEnvironmentInfo
        {
            SystemDrive = Tree.Root + @"\",
            UserProfile = P(@"Users\u"),
            LocalAppData = P(@"Users\u\AppData\Local"),
            RoamingAppData = P(@"Users\u\AppData\Roaming"),
            WindowsDir = P("Windows"),
            ProgramData = P("ProgramData"),
            ProgramFiles = P("Program Files"),
            ProgramFilesX86 = P("Program Files (x86)"),
            PublicDir = P(@"Users\Public"),
            KnownFolders = new Dictionary<KnownFolder, string>
            {
                [KnownFolder.Documents] = P(@"Users\u\Documents"),
                [KnownFolder.Desktop] = P(@"Users\u\Desktop"),
            },
        };
        foreach (var d in new[] { Env.LocalAppData, Env.RoamingAppData, Env.ProgramFiles, Env.ProgramData, Env.WindowsDir })
            Directory.CreateDirectory(d);
        Protection = new ProtectionService(Env, new SettingsStore(P("settings.json")));
        Bin = new SandboxBin(Tree.Root);
        Launcher = new FakeLauncher(Inventory);
    }

    public void Dispose() => Tree.Dispose();

    public string P(string rel) => Path.Combine(Tree.Root, rel);

    /// <summary>A real folder with one 10-byte file.</summary>
    public string Folder(string path)
    {
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "data.bin"), "0123456789");
        return path;
    }

    /// <summary>A classic per-user entry installed in %LOCALAPPDATA%\&lt;name&gt; (created on disk).</summary>
    public UninstallEntry AddApp(string name = "Discord", InstallScope scope = InstallScope.User, string? uninstall = "\"" + UninstallExe + "\"",
        string? location = null, string? keyName = null)
    {
        var folder = location ?? Folder(Path.Combine(Env.LocalAppData, name));
        var entry = new UninstallEntry(name, name + " Inc.", "1.0", folder, new DateTime(2025, 3, 12), 5_000_000, uninstall, false, null,
            null, false, scope,
            new UninstallKeyRef(scope == InstallScope.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64,
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + (keyName ?? name)));
        Inventory.Add(entry);
        return entry;
    }

    public AppCatalog Catalog(Func<ScanResult?>? lastScan = null)
    {
        var markers = new LiveMarkers(Tree.Root, new BroadMarkerRoots(Env));
        var folders = new InstallFolderResolver(new BroadLocations(Env, markers), File.Exists, new PersonalDataClassifier(Env));
        return new AppCatalog(Inventory, Store, folders, () => new LastUsedResolver(new NoUsage(), null), Protection, () => Env,
            lastScan ?? (() => null), () => Elevated, () => OtherAccount);
    }

    public UninstallService Service(AppCatalog? catalog = null)
    {
        var registry = new EmptyRegistry();
        var services = new NoServices();
        var tasks = new NoTasks();
        var shortcuts = new NoShortcuts();
        var personal = new PersonalDataClassifier(Env);
        var snapshots = new SnapshotBuilder(shortcuts, new NoStartup(), services, tasks, Env, () => DateTime.UtcNow);
        var runner = new UninstallerRunner(Launcher, Inventory, Store, Env.WindowsDir, UninstallerExists, (_, _) => Task.CompletedTask);
        LeftoverScanner ScannerFor(bool elevated)
        {
            ScannerCalls++;
            if (ScannerThrows) throw new InvalidOperationException("scanner boom");
            var markers = new LiveMarkers(Tree.Root, new BroadMarkerRoots(Env));
            return new LeftoverScanner(Env, Protection, new BroadLocations(Env, markers), markers, personal, registry, services, tasks,
                shortcuts, () => [], p => File.Exists(p) || Directory.Exists(p));
        }
        var actions = new DiskActions(Protection, personal, Bin);
        var cleaner = new LeftoverCleaner(actions, registry, new NoExporter(), services, tasks,
            new LiveMarkers(Tree.Root, new BroadMarkerRoots(Env)), Inventory, Store, Bin, BinInfo, P("Backups"), @"C:\", () => DateTime.Now);
        var service = new UninstallService(catalog ?? Catalog(), snapshots, runner, ScannerFor, () => Remaining(), cleaner,
            new UninstallSessionStore(SessionsDir, () => SessionClock()),
            () => { ReloadCalls++; if (ReloadThrows) throw new InvalidOperationException("reload boom"); }, () => Elevated,
            () => OtherAccount, () => Budget);
        service.EventRaised += (name, data) => { lock (Events) Events.Add((name, data)); };
        return service;
    }

    public List<string> EventNames()
    {
        lock (Events) return Events.Select(e => e.Name).ToList();
    }

    /// <summary>Waits for the first event named <paramref name="name"/> and returns its data.</summary>
    public async Task<object> WaitEvent(string name)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            lock (Events)
            {
                var hit = Events.FirstOrDefault(e => e.Name == name);
                if (hit.Name is not null) return hit.Data;
            }
            await Task.Delay(10);
        }
        throw new TimeoutException(name);
    }

    // ---------------- doubles ----------------

    public sealed class FakeInventory : IUninstallInventory
    {
        private readonly List<UninstallEntry> _entries = [];

        public void Add(UninstallEntry e)
        {
            lock (_entries) _entries.Add(e);
        }

        public void Remove(UninstallKeyRef key)
        {
            lock (_entries) _entries.RemoveAll(e => e.Key == key);
        }

        public IReadOnlyList<UninstallEntry> Read()
        {
            lock (_entries) return _entries.ToList();
        }

        public bool Exists(UninstallKeyRef key)
        {
            lock (_entries) return _entries.Any(e => e.Key == key);
        }
    }

    public sealed class FakeStorePackages : IStorePackages
    {
        public IReadOnlyList<StorePackageInfo> List() => [];
        public bool IsInstalled(string fullName) => true;
        public bool IsFamilyInstalled(string familyName) => true;
        public Task<(bool Ok, string? Error)> RemoveAsync(string fullName, CancellationToken ct) => Task.FromResult((false, (string?)"no store"));
    }

    /// <summary>
    /// Each started job waits for <see cref="Release"/> (or ends right away when <see cref="AutoComplete"/>); when it ends,
    /// <see cref="RemovesEntry"/> decides whether the uninstall entry is gone.
    /// </summary>
    public sealed class FakeLauncher(FakeInventory inventory) : IProcessLauncher
    {
        // One gate for the rig's life: a Release() that comes before the (background) Start still lets the job end.
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool AutoComplete { get; set; } = true;
        public bool RemovesEntry { get; set; } = true;
        public bool Throws { get; set; }
        public int Starts { get; private set; }

        public void Release() => _gate.TrySetResult();

        public IJobHandle Start(string exePath, string arguments)
        {
            Starts++;
            if (Throws) throw new InvalidOperationException("launcher boom");
            var gate = AutoComplete ? Task.CompletedTask : _gate.Task;
            return new Job(gate, () =>
            {
                if (RemovesEntry) foreach (var e in inventory.Read()) inventory.Remove(e.Key);
            });
        }

        private sealed class Job(Task gate, Action onEnd) : IJobHandle
        {
            public async Task<int?> WaitForEmptyAsync(CancellationToken ct)
            {
                await gate.WaitAsync(ct);
                onEnd();
                return 0;
            }

            public void Dispose() { }
        }
    }

    /// <summary>"Recycles" by deleting, and only inside the sandbox.</summary>
    public sealed class SandboxBin(string root) : IRecycleBin
    {
        public List<string> Sent { get; } = [];
        /// <summary>When set, <see cref="TrySend"/> signals <see cref="Entered"/> and blocks until the gate is set.</summary>
        public ManualResetEventSlim? Gate { get; set; }
        public ManualResetEventSlim Entered { get; } = new();
        public long? GetMaxCapacityBytes(string path) => long.MaxValue;

        public bool TrySend(string path, out string? error)
        {
            Entered.Set();
            Gate?.Wait(TimeSpan.FromSeconds(30));
            if (!PathUtil.IsSameOrUnder(path, root)) throw new InvalidOperationException("outside the sandbox: " + path);
            lock (Sent) Sent.Add(path);
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            else if (File.Exists(path)) File.Delete(path);
            error = null;
            return true;
        }
    }

    private sealed class NoUsage : IUsageSource
    {
        public IReadOnlyDictionary<string, DateTime> LastRunByPath() => new Dictionary<string, DateTime>();
        public IReadOnlyDictionary<string, DateTime> LastByAumid() => new Dictionary<string, DateTime>();
    }

    private sealed class EmptyRegistry : IRegistryAccess
    {
        public IReadOnlyList<string> SubKeyNames(RegistryHive hive, RegistryView view, string keyPath) => [];
        public bool KeyExists(RegistryHive hive, RegistryView view, string keyPath) => false;
        public (int SubKeys, int Values) Counts(RegistryHive hive, RegistryView view, string keyPath) => (0, 0);
        public (object? Value, RegistryValueKind Kind)? ReadValue(RegistryHive hive, RegistryView view, string keyPath, string name) => null;
        public void DeleteKeyTree(RegistryHive hive, RegistryView view, string keyPath) => throw new InvalidOperationException("no registry writes");
        public void DeleteValue(RegistryHive hive, RegistryView view, string keyPath, string name) => throw new InvalidOperationException("no registry writes");
    }

    private sealed class NoServices : IServiceStore
    {
        public IReadOnlyList<ServiceRef> ListWin32() => [];
        public bool Exists(string name) => false;
        public bool IsStopped(string name) => true;
        public void Delete(string name) => throw new InvalidOperationException("no service deletes");
    }

    private sealed class NoTasks : ITaskStore
    {
        public IReadOnlyList<TaskRef> List() => [];
        public bool Exists(string taskPath) => false;
        public string ExportXml(string taskPath) => throw new InvalidOperationException("no task exports");
        public void Delete(string taskPath) => throw new InvalidOperationException("no task deletes");
    }

    private sealed class NoShortcuts : IShortcutReader
    {
        public string? TargetOf(string lnkPath) => null;
        public string? AppIdOf(string lnkPath) => null;
    }

    private sealed class NoStartup : IStartupEntries
    {
        public IReadOnlyList<StartupValueRef> List() => [];
    }

    private sealed class NoExporter : IRegExporter
    {
        public bool ExportKey(RegistryHive hive, RegistryView view, string keyPath, string file) => false;
    }
}
