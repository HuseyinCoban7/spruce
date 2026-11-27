using System.Diagnostics;
using System.IO;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Bridge;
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
    public static AppCatalog CreateCatalog(WindowsEnvironmentInfo env, ProtectionService protection,
        RegistryUninstallInventory inventory, WinRtStorePackages store, ShellLinkReader shortcuts,
        Func<ScanResult?> lastScan, Func<bool> isElevated, Func<bool> isOtherAccount) =>
        new(inventory, store,
            new InstallFolderResolver(new BroadLocations(env, FreshMarkers(env)), File.Exists),
            // The Prefetch folder is readable only by administrators.
            () => new LastUsedResolver(new UserAssistReader(shortcuts),
                isElevated() ? new PrefetchReader(Path.Combine(env.WindowsDir, "Prefetch")) : null),
            protection, () => new WindowsEnvironmentInfo(), lastScan, isElevated, isOtherAccount, AppContext.BaseDirectory);

    /// <summary>The "Uygulamalar" screen: catalog, uninstaller runs and leftover scan / clean (Plan 3).</summary>
    public static UninstallService CreateUninstallService(WindowsEnvironmentInfo env, ProtectionService protection,
        PersonalDataClassifier personal, DiskActions actions, ShellRecycleBin recycleBin, ShellRecycleBinInfo recycleBinInfo,
        AppHost appHost, DiskMapService map, string dataDir, Func<IEnumerable<string>> cacheRoots)
    {
        var inventory = new RegistryUninstallInventory();
        var store = new WinRtStorePackages();
        var registry = new WindowsRegistryAccess();
        var services = new WindowsServiceStore();
        var tasks = new WindowsTaskStore();
        var shortcuts = new ShellLinkReader();

        var catalog = CreateCatalog(env, protection, inventory, store, shortcuts,
            () => map.Last, () => appHost.IsElevated, () => appHost.IsOtherAccount);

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
            inventory, store, recycleBin, recycleBinInfo, Path.Combine(dataDir, "Yedekler"), DriveRoot, () => DateTime.Now);

        return new UninstallService(catalog, snapshots, runner, ScannerFor, Remaining, cleaner,
            new UninstallSessionStore(Path.Combine(dataDir, "Kaldirma"), () => DateTime.UtcNow),
            () => protection.ReloadAutoRules(new WindowsEnvironmentInfo()), () => appHost.IsElevated, () => appHost.IsOtherAccount,
            () => RecycleBudget.Query(recycleBin, recycleBinInfo, DriveRoot).Budget);
    }
}
