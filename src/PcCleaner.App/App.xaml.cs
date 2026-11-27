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

        var apps = Composition.CreateUninstallService(env, protection, personal, actions, recycleBin, recycleBinInfo, appHost, map, dataDir,
            () => cacheLocations.Value.Roots().Select(r => r.Path).ToList());

        var router = new BridgeRouter(map, actions, protection, personal,
            appHost, () => ScannerSelector.Select(appHost.IsElevated, @"C:\"), settings: settingsStore,
            suggestions: CreateSuggestions, apps: apps);

        // Elevated and non-elevated instances never share a WebView2 profile: the old instance's
        // browser processes may still hold the non-elevated folder right after an elevated relaunch.
        var host = new WebViewHost(router, WebViewDataFolder.Get(dataDir, appHost.IsElevated));
        new MainWindow(host).Show();
    }
}
