using System.Diagnostics;
using System.IO;
using System.Windows;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            System.Diagnostics.Debug.WriteLine($"Unhandled: {args.Exception}");
            MessageBox.Show($"Beklenmeyen bir hata oluştu: {args.Exception.Message}", "PC Cleaner",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        try
        {
            Compose(e.Args);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Startup failed: {ex}");
            MessageBox.Show($"Uygulama başlatılamadı: {ex.Message}", "PC Cleaner",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    private void Compose(string[] args)
    {

        // After an elevated relaunch, let the old instance release its WebView2 profile first.
        if (StartupArgs.TryGetWaitPid(args, out var pid))
        {
            try { Process.GetProcessById(pid).WaitForExit(10_000); }
            catch (ArgumentException) { /* already gone */ }
        }

        var dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCCleaner");
        Directory.CreateDirectory(dataDir);

        var env = new WindowsEnvironmentInfo();
        var settingsStore = new SettingsStore(Path.Combine(dataDir, "settings.json"));
        var protection = new ProtectionService(env, settingsStore);
        if (settingsStore.LoadedFromCorruptFile)
            MessageBox.Show("Ayar dosyası bozuktu; koruma listen sıfırlandı. Eski dosya settings.json.bad olarak saklandı.",
                "PC Cleaner", MessageBoxButton.OK, MessageBoxImage.Warning);
        var personal = new PersonalDataClassifier(env);
        var recycleBin = new ShellRecycleBin();
        var recycleBinInfo = new ShellRecycleBinInfo();
        var actions = new DiskActions(protection, personal, recycleBin);
        var appHost = new AppHost(StartupArgs.TryGetUserSid(args, out var userSid) ? userSid : null);
        var map = new DiskMapService();

        // Created on first use, off the UI thread (resolving the npm / pip cache roots runs those tools); shared by the
        // suggestion engine and the leftover scanner (developer cache roots are never leftovers, R1).
        var cacheLocations = new Lazy<CacheLocations>(() => new CacheLocations(env, CacheLocations.RunTool, isElevated: appHost.IsElevated),
            LazyThreadSafetyMode.PublicationOnly);

        // Built on first use, off the UI thread.
        SuggestionEngine CreateSuggestions()
        {
            var cacheRoots = cacheLocations.Value.Roots().Select(r => r.Path).ToList();
            var leftovers = new LeftoverDetector(env, protection,
                // The registry is required (empty / unreadable → no leftovers, R17); the others only widen it.
                new CompositeInstalledPrograms(new RegistryInstalledPrograms(), new StartMenuPrograms(),
                    new StorePackagePrograms(Path.Combine(env.LocalAppData, "Packages"))),
                excludedRoots: cacheRoots);
            return new SuggestionEngine(leftovers, new StaleFileDetector(env, protection, personal, excludedRoots: cacheRoots),
                new CacheDetector(cacheLocations.Value, protection, PendingFileRenames.ReadRegistry), cacheLocations.Value,
                new CacheCleaner(cacheLocations.Value, protection),
                actions, recycleBin, recycleBinInfo,
                staleMonths: () => settingsStore.Load().StaleThresholdMonths,
                isElevated: () => appHost.IsElevated,
                clock: () => DateTime.UtcNow);
        }

        var apps = CreateUninstallService(env, protection, personal, actions, recycleBin, recycleBinInfo, appHost, map, dataDir,
            () => cacheLocations.Value.Roots().Select(r => r.Path).ToList());

        var router = new BridgeRouter(map, actions, protection, personal,
            appHost, () => ScannerSelector.Select(appHost.IsElevated, @"C:\"), settings: settingsStore,
            suggestions: CreateSuggestions, apps: apps);

        // Elevated and non-elevated instances never share a WebView2 profile: the old instance's
        // browser processes may still hold the non-elevated folder right after an elevated relaunch.
        var host = new WebViewHost(router, WebViewDataFolder.Get(dataDir, appHost.IsElevated));
        new MainWindow(host).Show();
    }

    /// <summary>The "Uygulamalar" screen: catalog, uninstaller runs and leftover scan / clean (Plan 3).</summary>
    private static UninstallService CreateUninstallService(WindowsEnvironmentInfo env, ProtectionService protection,
        PersonalDataClassifier personal, DiskActions actions, ShellRecycleBin recycleBin, ShellRecycleBinInfo recycleBinInfo,
        AppHost appHost, DiskMapService map, string dataDir, Func<IEnumerable<string>> cacheRoots)
    {
        const string driveRoot = @"C:\";
        var inventory = new RegistryUninstallInventory();
        var store = new WinRtStorePackages();
        var registry = new WindowsRegistryAccess();
        var services = new WindowsServiceStore();
        var tasks = new WindowsTaskStore();
        var shortcuts = new ShellLinkReader();
        LiveMarkers FreshMarkers() => new(null, new BroadMarkerRoots(env));

        var catalog = new AppCatalog(inventory, store,
            new InstallFolderResolver(new BroadLocations(env, FreshMarkers()), File.Exists),
            // The Prefetch folder is readable only by administrators.
            () => new LastUsedResolver(new UserAssistReader(shortcuts),
                appHost.IsElevated ? new PrefetchReader(Path.Combine(env.WindowsDir, "Prefetch")) : null),
            protection, () => new WindowsEnvironmentInfo(), () => map.Last, () => appHost.IsElevated, () => appHost.IsOtherAccount);

        var snapshots = new SnapshotBuilder(shortcuts, new RegistryStartupEntries(registry), services, tasks, env, () => DateTime.UtcNow);
        var runner = new UninstallerRunner(new JobProcessLauncher(), inventory, store, env.WindowsDir, File.Exists,
            (delay, ct) => Task.Delay(delay, ct));

        // Every scan gets fresh project-marker caches: a folder may have become (or stopped being) a project since the last one.
        LeftoverScanner ScannerFor(bool elevated)
        {
            var markers = FreshMarkers();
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

        var cleaner = new LeftoverCleaner(actions, registry, new RegExeExporter(env.WindowsDir), services, tasks, FreshMarkers(),
            inventory, store, recycleBin, recycleBinInfo, Path.Combine(dataDir, "Yedekler"), driveRoot, () => DateTime.Now);

        return new UninstallService(catalog, snapshots, runner, ScannerFor, Remaining, cleaner,
            new UninstallSessionStore(Path.Combine(dataDir, "Kaldirma"), () => DateTime.UtcNow),
            () => protection.ReloadAutoRules(new WindowsEnvironmentInfo()), () => appHost.IsElevated, () => appHost.IsOtherAccount,
            () => RecycleBudget.Query(recycleBin, recycleBinInfo, driveRoot).Budget);
    }
}
