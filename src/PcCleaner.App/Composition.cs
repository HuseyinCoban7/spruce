using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.App;

/// <summary>Object graphs shared by the window and the headless scan.</summary>
internal static class Composition
{
    private const string DriveRoot = @"C:\";

    private static LiveMarkers FreshMarkers(WindowsEnvironmentInfo env) => new(null, new BroadMarkerRoots(env));

    /// <summary>The installed-program list behind the "Uygulamalar" screen and the snapshot's program usage.</summary>
    /// <param name="packageSizes">Store package sizes measured in the background; null leaves sizes not in the scan tree unknown.</param>
    public static AppCatalog CreateCatalog(WindowsEnvironmentInfo env, ProtectionService protection,
        RegistryUninstallInventory inventory, WinRtStorePackages store, ShellLinkReader shortcuts,
        Func<ScanResult?> lastScan, Func<bool> isElevated, Func<bool> isOtherAccount, PackageSizes? packageSizes = null) =>
        new(inventory, store,
            new InstallFolderResolver(new BroadLocations(env, FreshMarkers(env)), File.Exists, new PersonalDataClassifier(env)),
            // The Prefetch folder is readable only by administrators.
            () => new LastUsedResolver(new UserAssistReader(shortcuts),
                isElevated() ? new PrefetchReader(Path.Combine(env.WindowsDir, "Prefetch")) : null),
            protection, () => new WindowsEnvironmentInfo(), lastScan, isElevated, isOtherAccount, AppContext.BaseDirectory,
            LiveSteamLibrary, packageSizes);

    /// <summary>
    /// Store package sizes, cached in the data folder unless <paramref name="cache"/> is false (R35: the elevated copy found
    /// the cache file to be a link); measured only on fixed local drives, links not followed.
    /// </summary>
    public static PackageSizes CreatePackageSizes(string dataDir, bool cache) =>
        new(cache ? Path.Combine(dataDir, DataDirectory.PackageSizesFile) : null, folder => PackageSizes.MeasureFolder(folder, DriveTypeOf));

    /// <summary>Steam's libraries as they are now; Steam keeps its own folder in HKCU\Software\Valve\Steam\SteamPath.</summary>
    private static SteamLibrary LiveSteamLibrary() => new(SteamRoot, ReadSmallText, DriveTypeOf, Directory.Exists);

    private static string? SteamRoot()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        // Steam writes it with forward slashes ("c:/program files (x86)/steam").
        return key?.GetValue("SteamPath") is string path && !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
            ? Path.GetFullPath(path)
            : null;
    }

    /// <summary>A Steam library or manifest file (a few KB); null when missing, unreadable or implausibly large.</summary>
    private static string? ReadSmallText(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists && file.Length <= 4 * 1024 * 1024 ? File.ReadAllText(path) : null;
        }
        catch (Exception) { return null; }
    }

    private static DriveType? DriveTypeOf(string path)
    {
        try { return Path.GetPathRoot(path) is { Length: > 0 } root ? new DriveInfo(root).DriveType : null; }
        catch (Exception) { return null; }
    }

    /// <summary>The "Uygulamalar" screen: catalog, uninstaller runs and leftover scan / clean (Plan 3).</summary>
    /// <param name="dataTrust">
    /// Which data subfolders may be used (spec §2.5 F3): without <see cref="DataDirectory.Backups"/> nothing is backed up (so
    /// registry entries, tasks and services are not deleted); without <see cref="DataDirectory.Sessions"/> sessions are kept
    /// in memory for this run only.
    /// </param>
    /// <param name="cachePackageSizes">False: Store package sizes are not cached in the data folder (<see cref="CreatePackageSizes"/>).</param>
    public static UninstallService CreateUninstallService(WindowsEnvironmentInfo env, ProtectionService protection,
        PersonalDataClassifier personal, DiskActions actions, ShellRecycleBin recycleBin, ShellRecycleBinInfo recycleBinInfo,
        AppHost appHost, DiskMapService map, string dataDir, DataFolderTrust dataTrust, bool cachePackageSizes,
        Func<IEnumerable<string>> cacheRoots)
    {
        var inventory = new RegistryUninstallInventory();
        var store = new WinRtStorePackages();
        var registry = new WindowsRegistryAccess();
        var services = new WindowsServiceStore();
        var tasks = new WindowsTaskStore();
        var shortcuts = new ShellLinkReader();

        var catalog = CreateCatalog(env, protection, inventory, store, shortcuts,
            () => map.Last, () => appHost.IsElevated, () => appHost.IsOtherAccount, CreatePackageSizes(dataDir, cachePackageSizes));

        var snapshots = new SnapshotBuilder(shortcuts, new RegistryStartupEntries(registry), services, tasks, env, () => DateTime.UtcNow);
        var runner = new UninstallerRunner(new JobProcessLauncher(), inventory, store, env.WindowsDir, File.Exists,
            (delay, ct) => Task.Delay(delay, ct));

        // Every scan gets fresh project-marker caches: a folder may have become (or stopped being) a project since the last one.
        LeftoverScanner ScannerFor(bool elevated)
        {
            var markers = FreshMarkers(env);
            return new LeftoverScanner(env, protection, new BroadLocations(env, markers), markers, personal, registry, services, tasks,
                shortcuts, cacheRoots, p => File.Exists(p) || Directory.Exists(p));
        }

        // Programs still installed: registry entries plus the Store packages really installed (not the Packages folder
        // names, which still hold the removed app's own leftover folder). A source that fails adds nothing and marks the
        // list incomplete: the scanner then caps every name-matched row at Suspicious (R53).
        RemainingPrograms Remaining()
        {
            var result = new List<InstalledProgram>();
            var complete = true;
            try { result.AddRange(new RegistryInstalledPrograms().List()); }
            catch (Exception e)
            {
                Debug.WriteLine($"Installed programs unreadable: {e.Message}");
                complete = false;
            }
            try { result.AddRange(store.List().Select(p => new InstalledProgram(p.DisplayName, p.Publisher, p.InstalledLocation))); }
            catch (Exception e)
            {
                Debug.WriteLine($"Store packages unreadable: {e.Message}");
                complete = false;
            }
            return new RemainingPrograms(result, complete);
        }

        var cleaner = new LeftoverCleaner(actions, registry, new RegExeExporter(env.WindowsDir), services, tasks, FreshMarkers(env),
            inventory, store, recycleBin, recycleBinInfo,
            dataTrust.Trusts(DataDirectory.Backups) ? Path.Combine(dataDir, DataDirectory.Backups) : null, DriveRoot, () => DateTime.Now,
            elevated: appHost.IsElevated);

        return new UninstallService(catalog, snapshots, runner, ScannerFor, Remaining, cleaner,
            new UninstallSessionStore(dataTrust.Trusts(DataDirectory.Sessions) ? Path.Combine(dataDir, DataDirectory.Sessions) : null,
                () => DateTime.UtcNow),
            () => protection.ReloadAutoRules(new WindowsEnvironmentInfo()), () => appHost.IsElevated, () => appHost.IsOtherAccount,
            () => RecycleBudget.Query(recycleBin, recycleBinInfo, DriveRoot).Budget);
    }
}
