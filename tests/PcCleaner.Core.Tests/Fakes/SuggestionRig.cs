using PcCleaner.Core.Actions;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Tests.Fakes;

/// <summary>Recycle bin double: per-call capacity, fails for paths containing <see cref="FailFor"/>, optional gate.</summary>
public sealed class ScriptedBin : IRecycleBin
{
    public long? Capacity { get; set; } = long.MaxValue;
    public string? FailFor { get; set; }
    /// <summary>Runs before a scripted failure, e.g. to make the bin grow as after a partly recycled folder.</summary>
    public Action? OnFail { get; set; }
    /// <summary>When set, <see cref="TrySend"/> signals <see cref="Entered"/> and blocks until the gate is set.</summary>
    public ManualResetEventSlim? Gate { get; set; }
    public ManualResetEventSlim Entered { get; } = new();
    public List<string> Sent { get; } = new();

    public long? GetMaxCapacityBytes(string path) => Capacity;

    public bool TrySend(string path, out string? error)
    {
        Entered.Set();
        Gate?.Wait(TimeSpan.FromSeconds(30));
        if (FailFor is not null && path.Contains(FailFor, StringComparison.OrdinalIgnoreCase))
        {
            OnFail?.Invoke();
            error = "access denied";
            return false;
        }
        lock (Sent) Sent.Add(path);
        error = null;
        return true;
    }
}

public sealed class FakeRecycleBinInfo : IRecycleBinInfo
{
    public long Bytes { get; set; } = 7_000;
    public long Count { get; set; } = 3;
    public int EmptyCalls { get; private set; }
    /// <summary>When set, <see cref="Empty"/> signals <see cref="EmptyEntered"/> and blocks until the gate is set.</summary>
    public ManualResetEventSlim? EmptyGate { get; set; }
    public ManualResetEventSlim EmptyEntered { get; } = new();

    /// <summary>When true the bin cannot be queried: <see cref="TryQuery"/> fails and <see cref="Query"/> yields (0, 0).</summary>
    public bool QueryFails { get; set; }

    public (long Bytes, long Count) Query(string driveRoot) => QueryFails ? (0, 0) : (Bytes, Count);

    public bool TryQuery(string driveRoot, out long bytes, out long count)
    {
        (bytes, count) = Query(driveRoot);
        return !QueryFails;
    }

    public bool Empty(string driveRoot, out string? error)
    {
        EmptyEntered.Set();
        EmptyGate?.Wait(TimeSpan.FromSeconds(30));
        EmptyCalls++;
        Bytes = 0; Count = 0;
        error = null;
        return true;
    }
}

public sealed class ThrowingInstalledPrograms : IInstalledPrograms
{
    public IReadOnlyList<InstalledProgram> List() => throw new InvalidOperationException("registry boom");
}

/// <summary>Scanner that returns a fixed result, optionally after a gate.</summary>
public sealed class TreeScanner(ScanResult result, Task? gate = null) : IDiskScanner
{
    public string Name => "tree";

    public async Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        if (gate is not null) await gate;
        return result;
    }
}

/// <summary>
/// A machine laid out inside a <see cref="TempTree"/>: <c>profile</c> (UserProfile, AppData, known folders), <c>pd</c>
/// (ProgramData), <c>temp</c> (Temp cache root), <c>data</c> (a plain folder for stale files). The in-memory scan tree
/// (<see cref="T"/>) mirrors whatever the test declares; real folders are created only where a test needs them.
/// Nothing outside the sandbox is ever touched.
/// </summary>
public sealed class SuggestionRig : IDisposable
{
    public const long MB = 1_048_576;
    public TempTree Tree { get; } = new();
    public DateTime Now { get; } = DateTime.UtcNow;
    public DateTime Old => Now.AddDays(-400);
    public string Profile => Path.Combine(Tree.Root, "profile");
    public string Roaming => Path.Combine(Profile, "AppData", "Roaming");
    public string ProgramData => Path.Combine(Tree.Root, "pd");
    public string Docs => Path.Combine(Profile, "Documents");
    public string Data => Path.Combine(Tree.Root, "data");
    public string TempDir => Path.Combine(Tree.Root, "temp");
    public FakeEnvironmentInfo Env { get; }
    /// <summary>Rules of a default (C:\Users\u) machine unless a test swaps in others (e.g. <see cref="SandboxProtection"/>).</summary>
    public ProtectionService Protection { get; set; }
    public ScriptedBin Bin { get; } = new();
    public FakeRecycleBinInfo BinInfo { get; } = new();
    public TreeBuilder T { get; } = new();
    /// <summary>Whether the process counts as elevated (engine and cache locations; set before <see cref="Engine"/>).</summary>
    public bool Elevated { get; set; }
    public string WinTemp => Path.Combine(Env.WindowsDir, "Temp");
    /// <summary>Raw PendingFileRenameOperations strings seen by the cache detector; nothing pending by default.</summary>
    public Func<IReadOnlyList<string>> PendingRenames { get; set; } = () => [];
    public int StaleMonths { get; set; } = 6;
    public IInstalledPrograms Programs { get; set; } = new FakeInstalledPrograms(new InstalledProgram("Qwxyz Placeholder", null, null));

    public SuggestionRig()
    {
        Env = new FakeEnvironmentInfo
        {
            // The sandbox stands in for the system drive: the real C:\Users (which holds the sandbox itself, under
            // %TEMP%) must not count as a folder of other users' profiles.
            SystemDrive = Tree.Root,
            UserProfile = Profile,
            RoamingAppData = Roaming,
            LocalAppData = Path.Combine(Profile, "AppData", "Local"),
            ProgramData = ProgramData,
            WindowsDir = Path.Combine(Tree.Root, "win"),
            ProgramFiles = Path.Combine(Tree.Root, "pf"),
            ProgramFilesX86 = Path.Combine(Tree.Root, "pfx"),
            PublicDir = Path.Combine(Tree.Root, "public"),
            KnownFolders = Enum.GetValues<KnownFolder>().ToDictionary(k => k, k => Path.Combine(Profile, k.ToString())),
        };
        Directory.CreateDirectory(TempDir);
        var store = new SettingsStore(Path.Combine(Tree.Root, "settings.json"));
        // Rules of a default (C:\Users\u) machine: they say nothing about the sandbox except what a test adds.
        Protection = new ProtectionService(new FakeEnvironmentInfo(), store);
    }

    /// <summary>A real folder with one old file, declared in the scan tree as an old 50 MB folder.</summary>
    public string Leftover(string parent, string name, long treeSize = 50 * MB)
    {
        var dir = Path.Combine(parent, name);
        Tree.File(Path.GetRelativePath(Tree.Root, Path.Combine(dir, "data.bin")), 10, Old, Old);
        Directory.SetLastWriteTimeUtc(dir, Old);
        T.Dir(dir, treeSize, Old);
        return dir;
    }

    /// <summary>A real small old file, declared in the scan tree as a big stale file.</summary>
    public string StaleFile(string parent, string name, long treeSize = 150 * MB)
    {
        var path = Path.Combine(parent, name);
        Tree.File(Path.GetRelativePath(Tree.Root, path), 10, Old, Old);
        T.File(path, treeSize, Old);
        return path;
    }

    /// <summary>A real old file in the Temp cache root (8+ days old: deletable).</summary>
    public string TempFile(string name, long size) =>
        Tree.File(Path.GetRelativePath(Tree.Root, Path.Combine(TempDir, name)), size, Old, Old);

    /// <summary>A real old file in the sandbox Windows Temp folder (8+ days old).</summary>
    public string WinTempFile(string name, long size) =>
        Tree.File(Path.GetRelativePath(Tree.Root, Path.Combine(WinTemp, name)), size, Old, Old);

    /// <summary>Protection rules built from the sandbox machine itself: its Windows directory is protected like C:\Windows.</summary>
    public ProtectionService SandboxProtection() =>
        new(Env, new SettingsStore(Path.Combine(Tree.Root, "settings-sandbox-" + Guid.NewGuid().ToString("N") + ".json")));

    public ScanResult Scan() => T.Scan();

    /// <param name="leftoverEnv">Environment of the leftover detector (it also decides the broad marker roots, R14).</param>
    /// <param name="sandboxFloor">False: live ancestor checks run up to the real drive root, as in production.</param>
    public SuggestionEngine Engine(IEnvironmentInfo? leftoverEnv = null, bool sandboxFloor = true)
    {
        var locations = new CacheLocations(Env, _ => null, TempDir, isElevated: Elevated);
        var personal = new PersonalDataClassifier(Env);
        var cacheRoots = locations.Roots().Select(r => r.Path).ToList();
        var leftovers = new LeftoverDetector(leftoverEnv ?? Env, Protection, Programs, cacheRoots);
        var stale = new StaleFileDetector(Env, Protection, personal, cacheRoots);
        var caches = new CacheDetector(locations, Protection, () => PendingRenames());
        var cleaner = new CacheCleaner(locations, Protection);
        var actions = new DiskActions(Protection, personal, Bin);
        return new SuggestionEngine(leftovers, stale, caches, locations, cleaner, actions, Bin, BinInfo,
            () => StaleMonths, () => Elevated, () => Now)
        {
            // The real profile of the test machine may itself be a project (e.g. a dotfiles .git in the home
            // folder); live ancestor checks stay inside the sandbox so the tests do not depend on the machine.
            LiveMarkerFloor = sandboxFloor ? Tree.Root : null,
        };
    }

    public void Dispose() => Tree.Dispose();
}
