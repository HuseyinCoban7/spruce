using PcCleaner.Core;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using Microsoft.Win32;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.History;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Notifications;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Scheduling;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.App;

public partial class App : Application
{
    private const string HeadlessMutexName = @"Local\PCCleaner.Headless";

    /// <summary>Held for the whole headless run; a second <c>--scan-headless</c> sees it and exits.</summary>
    private Mutex? _headlessMutex;
    /// <summary>True only when this process created (and so owns) <see cref="_headlessMutex"/>.</summary>
    private bool _ownsHeadlessMutex;

    private const string UiMutexName = @"Local\PCCleaner.UI";

    /// <summary>Owned while this process is the user's window; later launches forward their screen here instead.</summary>
    private Mutex? _uiMutex;
    private InstancePipeServer? _pipeServer;

    /// <summary>
    /// The elevated copy's checked data folders, held open for the whole session (spec §2.5 F3): none of them can be renamed
    /// or deleted, so none can be swapped for a link after the check. Null in the normal copy.
    /// </summary>
    private DataFolderPins? _dataPins;

    /// <summary>The elevated copy's fresh WebView2 profile (R20, R36); removed at exit. Null in the normal copy.</summary>
    private string? _adminProfile;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Spec §2.5 F1: an elevated copy inherits the user's environment, partly from the user-writable HKCU\Environment.
        // Checked and scrubbed first: before the data folder is resolved and before any WebView2 environment exists.
        if (new AppHost(null).IsElevated && !ScrubElevatedEnvironment(e.Args)) return;

        var dataDir = DataDirectory.Resolve(Environment.GetEnvironmentVariable,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

        if (StartupArgs.IsUninstallCleanup(e.Args))
        {
            RunUninstallCleanup(dataDir, e.Args);
            return;
        }

        if (StartupArgs.IsHeadless(e.Args))
        {
            if (dataDir is null)
            {
                // Fail closed: an invalid override must never fall back to the real data folder, not even for the log.
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(HeadlessExit.InvalidDataDir);
                return;
            }
            RunHeadless(dataDir);
            return;
        }

        if (dataDir is null)
        {
            MessageBox.Show(
                $"{DataDirectory.EnvVar} geçersiz: '{Environment.GetEnvironmentVariable(DataDirectory.EnvVar)}'. " +
                @"Tam bir sürücü yolu olmalı (ör. D:\PCCleanerVeri). Uygulama kapatılıyor.",
                Product.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        // Before any window exists, so the taskbar button and toasts group under the registered AUMID.
        try { NativeMethods.SetCurrentProcessExplicitAppUserModelID(NotificationRegistration.Aumid); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"AUMID not set: {ex.Message}"); }

        DispatcherUnhandledException += (_, args) =>
        {
            System.Diagnostics.Debug.WriteLine($"Unhandled: {args.Exception}");
            MessageBox.Show($"Beklenmeyen bir hata oluştu: {args.Exception.Message}", Product.Name,
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        try
        {
            Compose(e.Args, dataDir);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Startup failed: {ex}");
            MessageBox.Show($"Uygulama başlatılamadı: {ex.Message}", Product.Name,
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    /// <summary>
    /// The elevated copy's start (spec §2.5 F1). A variable that loads foreign code into .NET (a profiler, extra dependencies)
    /// ends it with a warning (the headless scan with <see cref="HeadlessExit.UnsafeEnvironment"/>, no dialog). Such code has
    /// already run by then: this refusal is only the last line (R34). The protection is the normal copy's check of the
    /// environment the elevated copy will get, before it offers and before it starts the relaunch
    /// (<see cref="ElevatedEnvironment.CheckElevation"/>, in BridgeRouter and <see cref="AppHost.RestartElevated"/>). Otherwise the
    /// WebView2 variables and the data-folder override are cleared: the elevated copy always uses the default data folder.
    /// The uninstaller's cleanup is scrubbed like the rest; its refusal is <see cref="UninstallCleanup.Execute"/>'s (an exit
    /// code, no dialog: the uninstaller runs it hidden and must never be blocked).
    /// </summary>
    /// <returns>False when the process is shutting down.</returns>
    private bool ScrubElevatedEnvironment(string[] args)
    {
        if (!StartupArgs.IsUninstallCleanup(args) && ElevatedEnvironment.FirstDangerous(Environment.GetEnvironmentVariable) is { } name)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (StartupArgs.IsHeadless(args))
            {
                Shutdown(HeadlessExit.UnsafeEnvironment);
                return false;
            }
            MessageBox.Show($"Güvenlik nedeniyle yönetici modunda açılamadı: ortamda {name} tanımlı.",
                Product.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return false;
        }
        ElevatedEnvironment.Scrub(Environment.SetEnvironmentVariable);
        return true;
    }

    /// <summary>
    /// The uninstaller's cleanup: no window, no dialog, settings untouched. The Program Files uninstaller starts it as
    /// administrator (R30): elevated, it refuses to run when the environment would load foreign code (exit
    /// <see cref="UninstallCleanup.UnsafeEnvironment"/>), and writes its log only into a checked data folder (spec §2.5 F3).
    /// An invalid data-dir override must not block the uninstall, so it falls back to the default folder (only the log goes
    /// there). With <c>--delete-data</c> (the user's yes to the data question) the default data folder is emptied except
    /// Yedekler, through pinned no-follow handles (<see cref="UninstallData"/>); if anything else is left the exit code is
    /// <see cref="UninstallCleanup.DataNotDeleted"/>. Otherwise exits 0.
    /// </summary>
    private void RunUninstallCleanup(string? dataDir, string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var defaultDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCCleaner");
        dataDir ??= defaultDataDir;
        var elevated = new AppHost(null).IsElevated;
        var code = UninstallCleanup.Ok;
        try
        {
            code = UninstallCleanup.Execute(elevated, Environment.GetEnvironmentVariable, () =>
            {
                var result = UninstallCleanup.Ok;
                try
                {
                    var registration = new NotificationRegistration(Registry.CurrentUser.CreateSubKey(@"Software\Classes"),
                        Environment.ProcessPath!, Path.Combine(AppContext.BaseDirectory, "notify.png"));
                    result = new UninstallCleanup(new WindowsTaskScheduler(), registration, UninstallLog(dataDir, elevated)).Run();
                }
                finally
                {
                    // The log folder's pin and sentinel must be gone before the data folder is emptied.
                    ReleaseDataPins();
                }
                // Always the default folder (the old uninstaller ignored PCCLEANER_DATA_DIR too). Not fully deleted: exit
                // UninstallCleanup.DataNotDeleted, which the uninstaller logs.
                return UninstallCleanup.WithDataDeletion(result, StartupArgs.IsUninstallDeleteData(args), () =>
                {
                    using var identity = WindowsIdentity.GetCurrent();
                    return UninstallData.DeleteExceptBackups(defaultDataDir, identity.User!.Value);
                });
            });
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Uninstall cleanup failed: {ex}"); }
        Shutdown(code);
    }

    /// <summary>
    /// The cleanup's log, <c>Kayitlar\kaldirma.log</c>. Elevated, only an existing data folder is used, and only when it and
    /// its log folder pass the same check as the headless scan's (pinned in <see cref="_dataPins"/>) and the log file is no
    /// link; else no log.
    /// </summary>
    private RollingLog? UninstallLog(string dataDir, bool elevated)
    {
        var path = Path.Combine(dataDir, DataDirectory.Logs, "kaldirma.log");
        // R35: nor when the log file itself is a link.
        if (elevated && (!Directory.Exists(dataDir)
            || CheckDataFolder(dataDir, [DataDirectory.Logs]) is not { RootTrusted: true } trust || !trust.Trusts(DataDirectory.Logs)
            || DataDirectory.IsLinkedFile(path)))
            return null;
        return new RollingLog(path);
    }

    /// <summary>
    /// The scheduled scan: no window, no WebView2, no MessageBox, settings only read. Every failure goes to the log and
    /// ends the process with a <see cref="HeadlessExit"/> code.
    /// </summary>
    private async void RunHeadless(string dataDir)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        const string logFile = DataDirectory.Logs + @"\sessiz-tarama.log";
        var links = DataFileLinks.None;
        if (new AppHost(null).IsElevated)
        {
            // Started elevated by hand: the data folder and its log folder must not be links (spec §2.5 F3). Nothing is
            // written otherwise, not even the log.
            if (CheckDataFolder(dataDir, [DataDirectory.Logs]) is var trust && (!trust.RootTrusted || !trust.Trusts(DataDirectory.Logs)))
            {
                Shutdown(HeadlessExit.InvalidDataDir);
                return;
            }
            // R35: nor may the files it opens by name be links: a linked log is not written, linked settings are not read.
            links = DataDirectory.CheckFiles(dataDir, logFile, DataDirectory.IsLinkedFile);
        }
        var log = new RollingLog(links.Log ? null : Path.Combine(dataDir, logFile));
        if (links.History)
        {
            // The history is what the scheduled scan is for: without it there is nothing to run.
            log.Append("History database is a link; elevated scan not run");
            Shutdown(HeadlessExit.InvalidDataDir);
            return;
        }
        DispatcherUnhandledException += (_, args) =>
        {
            log.Append($"Unhandled: {args.Exception}");
            args.Handled = true;
            ReleaseHeadlessMutex();
            Shutdown(HeadlessExit.ScanFailed);
        };

        int code;
        try
        {
            try
            {
                using var self = Process.GetCurrentProcess();
                self.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (Exception ex) { log.Append($"Priority not lowered: {ex.Message}"); }

            // Same ACL'd mutex as the window, so the installer's AppMutex check sees a running scan too.
            _ownsHeadlessMutex = SingleInstance.TryAcquire(HeadlessMutexName, out _headlessMutex);
            if (!_ownsHeadlessMutex)
            {
                log.Append("Another headless scan is running; exiting");
                ReleaseHeadlessMutex();
                Shutdown(HeadlessExit.AlreadyRunning);
                return;
            }

            // Off the UI thread: the catalog refresh and the folder walk are long synchronous stretches.
            code = await Task.Run(() => ComposeHeadless(dataDir, log, links.Settings).RunAsync(CancellationToken.None));
        }
        catch (Exception ex)
        {
            log.Append($"Headless scan failed to start: {ex}");
            code = HeadlessExit.ScanFailed;
        }
        // Back on the dispatcher thread, the one that created and owns the mutex.
        ReleaseHeadlessMutex();
        Shutdown(code);
    }

    /// <summary>Releases the headless mutex if this process owns it, then closes the handle. Safe to call repeatedly.</summary>
    private void ReleaseHeadlessMutex()
    {
        if (_headlessMutex is null) return;
        try
        {
            if (_ownsHeadlessMutex) _headlessMutex.ReleaseMutex();
        }
        catch (ApplicationException) { /* not owned by the calling thread; closing the handle abandons it */ }
        _ownsHeadlessMutex = false;
        _headlessMutex.Dispose();
        _headlessMutex = null;
    }

    /// <summary>Stops the forwarding pipe and releases the window mutex. Safe to call repeatedly.</summary>
    private void ReleaseUiInstance()
    {
        _pipeServer?.Dispose();
        _pipeServer = null;
        if (_uiMutex is null) return;
        try { _uiMutex.ReleaseMutex(); }
        catch (ApplicationException) { /* not owned by the calling thread; closing the handle abandons it */ }
        _uiMutex.Dispose();
        _uiMutex = null;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ReleaseHeadlessMutex();
        ReleaseUiInstance();
        // The profile is emptied while the data-folder pins are still held; they are released inside (R21).
        RemoveAdminProfile();
        ReleaseDataPins();
        base.OnExit(e);
    }

    /// <param name="settingsLinked">
    /// The elevated copy found settings.json to be a link (R35): it is read once into memory (protection list kept), never
    /// written; when it cannot be read, defaults apply and the log says the protection list is not applied.
    /// </param>
    private static HeadlessScan ComposeHeadless(string dataDir, RollingLog log, bool settingsLinked)
    {
        const string root = @"C:\";
        Directory.CreateDirectory(dataDir);

        var env = new WindowsEnvironmentInfo();
        var settingsPath = Path.Combine(dataDir, DataDirectory.SettingsFile);
        var settingsStore = new SettingsStore(settingsPath);
        if (settingsLinked)
        {
            settingsStore = SettingsStore.InMemoryFrom(settingsPath, out var seeded);
            log.Append(seeded
                ? "settings.json is a link; settings read once, kept in memory"
                : "settings.json is a link and could not be read; defaults used, protection list not applied this session");
        }
        // Load() would move a corrupt settings.json aside; only the window may change the user's settings.
        var protection = new ProtectionService(env, settingsStore, readOnlySettings: true);
        var appHost = new AppHost(null);
        var elevated = appHost.IsElevated;
        var catalog = Composition.CreateCatalog(env, protection, new RegistryUninstallInventory(), new WinRtStorePackages(),
            new ShellLinkReader(), () => null, () => elevated, () => appHost.IsOtherAccount);
        var history = new HistoryService(new HistoryStore(Path.Combine(dataDir, DataDirectory.HistoryFile)), () => DateTime.UtcNow);

        return new HeadlessScan(() => ScannerSelector.Select(elevated, root), root, () => appHost.GetVolumeSpace(root),
            () => catalog.Refresh().Apps, history, settingsStore.LoadReadOnly,
            new WindowsToastNotifier(NotificationRegistration.Aumid), elevated, log, () => DateTime.UtcNow,
            // Elevated by hand: other accounts' profiles are recorded as their root alone (design note 2026-12-04, E).
            elevated ? new OtherProfiles(env.UserProfile, env.PublicDir) : null);
    }

    private void Compose(string[] args, string dataDir)
    {
        // After an elevated relaunch, let the old instance release its WebView2 profile first.
        if (StartupArgs.TryGetWaitPid(args, out var pid))
        {
            try { Process.GetProcessById(pid).WaitForExit(10_000); }
            catch (ArgumentException) { /* already gone */ }
        }

        string? startScreen = StartupArgs.TryGetScreen(args, out var screen) ? screen : null;
        string? originalSid = StartupArgs.TryGetUserSid(args, out var sid) ? sid : null;
        string userSid;
        if (originalSid is not null) userSid = originalSid;
        else
        {
            using var identity = WindowsIdentity.GetCurrent();
            userSid = identity.User!.Value;
        }

        if (!SingleInstance.TryAcquire(UiMutexName, out _uiMutex))
        {
            // Another window is running: hand it the screen and leave without a window.
            if (SingleInstance.TrySend(SingleInstance.PipeName(userSid), startScreen, TimeSpan.FromSeconds(2)))
            {
                Shutdown();
                return;
            }
            // It did not answer (still starting, or not reachable): open a normal window without the lock.
        }

        Directory.CreateDirectory(dataDir);
        var appHost = new AppHost(originalSid);
        var dataTrust = DataFolderTrust.All;
        var links = DataFileLinks.None;
        SettingsStore? linkedSettings = null;
        var settingsSeeded = true;
        if (appHost.IsElevated)
        {
            dataTrust = CheckDataFolder(dataDir, [DataDirectory.Icons, DataDirectory.Backups, DataDirectory.Sessions]);
            // Settings and history live there: without it the elevated window cannot run at all.
            if (!dataTrust.RootTrusted)
            {
                MessageBox.Show($"Güvenlik nedeniyle yönetici modunda açılamadı: veri klasörü ({dataDir}) bir bağlantı ya da başka bir hesaba ait.",
                    Product.Name, MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }
            // R20, R36: never the normal copy's profile; a fresh folder made exclusively for this session and pinned. WebView2
            // runs its browser de-elevated as this account, so the account gets full control too.
            try { _adminProfile = WebViewDataFolder.CreateAdminProfile(dataDir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _adminProfile = null; }
            if (_adminProfile is null || _dataPins!.IsReparse(_adminProfile))
            {
                MessageBox.Show("Güvenlik nedeniyle yönetici modunda açılamadı: tarayıcı profili klasörü oluşturulamadı.",
                    Product.Name, MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }
            // R35: the files opened by name must not be links either; each one that is turns its feature off.
            links = DataDirectory.CheckFiles(dataDir, null, DataDirectory.IsLinkedFile);
            // A linked settings.json is read once (reading is harmless) so the protection list still applies; changes stay
            // in memory.
            if (links.Settings) linkedSettings = SettingsStore.InMemoryFrom(Path.Combine(dataDir, DataDirectory.SettingsFile), out settingsSeeded);
            if (DisabledFeatures(dataTrust, links, settingsSeeded) is { Count: > 0 } off)
                MessageBox.Show("Güvenlik nedeniyle yönetici modunda bu oturumda kapalı: " + string.Join("; ", off)
                    + ". Veri klasöründeki ilgili klasör ya da dosya bir bağlantı ya da başka bir hesaba ait.",
                    Product.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        var env = new WindowsEnvironmentInfo();
        var settingsStore = linkedSettings ?? new SettingsStore(Path.Combine(dataDir, DataDirectory.SettingsFile));
        var protection = new ProtectionService(env, settingsStore);
        if (settingsStore.LoadedFromCorruptFile)
            MessageBox.Show("Ayar dosyası bozuktu; koruma listen sıfırlandı. Eski dosya settings.json.bad olarak saklandı.",
                Product.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        var personal = new PersonalDataClassifier(env);
        var recycleBin = new ShellRecycleBin();
        var recycleBinInfo = new ShellRecycleBinInfo();
        var actions = new DiskActions(protection, personal, recycleBin, elevated: appHost.IsElevated);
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

        var apps = Composition.CreateUninstallService(env, protection, personal, actions, recycleBin, recycleBinInfo, appHost, map, dataDir, dataTrust,
            !links.PackageSizes, () => cacheLocations.Value.Roots().Select(r => r.Path).ToList());

        var historyPath = Path.Combine(dataDir, DataDirectory.HistoryFile);
        var history = links.History ? null : new HistoryService(new HistoryStore(historyPath), () => DateTime.UtcNow);
        var schedule = CreateScheduleService(settingsStore, history, appHost, userSid);

        var router = new BridgeRouter(map, actions, protection, personal,
            appHost, () => ScannerSelector.Select(appHost.IsElevated, @"C:\"), settings: settingsStore,
            suggestions: CreateSuggestions, apps: apps, history: history, historyBadPath: history is null ? null : historyPath + ".bad",
            schedule: schedule, startScreen: startScreen, icons: CreateIconService(dataTrust.Trusts(DataDirectory.Icons) ? Path.Combine(dataDir, DataDirectory.Icons) : null, appHost),
            environment: env);
        // Brings the notification keys in line with the task: removed when it is gone, re-pointed when the app moved.
        _ = Task.Run(schedule.Reconcile);

        // Elevated and non-elevated instances never share a WebView2 profile: the old instance's
        // browser processes may still hold the non-elevated folder right after an elevated relaunch.
        var host = new WebViewHost(router, _adminProfile ?? WebViewDataFolder.Get(dataDir));
        var window = new MainWindow(host, () => router.IsDeleting);
        window.Show();

        if (_uiMutex is not null)
        {
            try
            {
                _pipeServer = new InstancePipeServer(SingleInstance.PipeName(userSid), userSid, requested =>
                    Dispatcher.InvokeAsync(() =>
                    {
                        window.BringToFront();
                        router.Navigate(requested);
                    }));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The pipe name is taken; later launches will open their own window.
                System.Diagnostics.Debug.WriteLine($"Instance pipe not started: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// The elevated copy's check of its data folder (spec §2.5 F3), through handles kept in <see cref="_dataPins"/> for the
    /// session; each trusted subfolder is also sealed (R18). A missing folder is created first, so it is checked (and pinned) too.
    /// </summary>
    private DataFolderTrust CheckDataFolder(string dataDir, IReadOnlyList<string> subfolders)
    {
        try { Directory.CreateDirectory(dataDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new DataFolderTrust(false, subfolders); }
        _dataPins ??= new DataFolderPins();
        using var identity = WindowsIdentity.GetCurrent();
        return DataDirectory.Check(dataDir, subfolders, _dataPins.IsReparse, _dataPins.OwnerSid, identity.User!.Value,
            p => Directory.CreateDirectory(p), _dataPins.Seal);
    }

    /// <summary>
    /// Deletes the elevated copy's WebView2 profile (R20, R21): its contents while the pins on the data folder and the
    /// profile are held (the user can rename neither away nor swap in a link), then the pins are released and only the
    /// empty folder is removed. Its browser processes may still be closing and holding files: a few short retries, all
    /// while pinned, then it is left (the user cannot read or change it).
    /// </summary>
    private void RemoveAdminProfile()
    {
        if (_adminProfile is null) return;
        WebViewDataFolder.RemoveAdminProfile(_adminProfile, ReleaseDataPins, attempts: 10, wait: () => Thread.Sleep(300));
        _adminProfile = null;
    }

    private void ReleaseDataPins()
    {
        _dataPins?.Dispose();
        _dataPins = null;
    }

    /// <summary>
    /// What the elevated copy turns off for this session: one entry per untrusted subfolder it uses and per linked file
    /// (R35). Shown in one warning.
    /// </summary>
    /// <param name="settingsSeeded">False: a linked settings.json could not be read, so the protection list is empty.</param>
    private static List<string> DisabledFeatures(DataFolderTrust trust, DataFileLinks links, bool settingsSeeded)
    {
        var off = new List<string>();
        if (!trust.Trusts(DataDirectory.Icons)) off.Add("program ikonlarının önbelleği");
        if (!trust.Trusts(DataDirectory.Backups)) off.Add("kalıntı temizliğinde registry, görev ve servis silme (yedek alınamıyor)");
        if (!trust.Trusts(DataDirectory.Sessions)) off.Add("kaldırma oturumlarının kaydı");
        if (links.History) off.Add("tarama geçmişi");
        if (links.Settings)
            off.Add(settingsSeeded
                ? "ayarların kaydı (değişiklikler yalnızca bu oturumda geçerli)"
                : "ayarların kaydı (ayarlar okunamadı, varsayılanlar kullanılıyor; koruma listen bu oturumda uygulanmıyor)");
        if (links.PackageSizes) off.Add("Store paket boyutlarının önbelleği");
        return off;
    }

    /// <summary>
    /// Program icons, cached in <paramref name="cacheDir"/> (<c>&lt;data&gt;\IkonOnbellegi</c>; null = nothing cached). That folder
    /// belongs to the service alone: it prunes old files there. Every file-system callback answers "nothing" instead of throwing.
    /// </summary>
    private static AppIconService CreateIconService(string? cacheDir, AppHost appHost)
    {
        static DriveType? DriveTypeOf(string root)
        {
            try { return new DriveInfo(root).DriveType; }
            catch (Exception) { return null; }
        }

        static string? ReadText(string path)
        {
            try { return File.ReadAllText(path); }
            catch (Exception) { return null; }
        }

        static IEnumerable<string> ListFiles(string dir)
        {
            // Materialized here, so an error while enumerating is caught too.
            try { return Directory.EnumerateFiles(dir).ToList(); }
            catch (Exception) { return []; }
        }

        static (long Length, DateTime LastWriteUtc)? FileInfoOf(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists ? (info.Length, info.LastWriteTimeUtc) : null;
            }
            catch (Exception) { return null; }
        }

        return new AppIconService(cacheDir, new WindowsIconExtractor(), () => appHost.IsElevated,
            () => DateTime.UtcNow, DriveTypeOf, Environment.ExpandEnvironmentVariables, ReadText, ListFiles, FileInfoOf);
    }

    /// <param name="userSid">
    /// The user this window serves: the account that asked for an elevated relaunch, else the current one. Its task is
    /// the one shown and changed.
    /// </param>
    private static ScheduleService CreateScheduleService(SettingsStore settings, HistoryService? history, AppHost appHost,
        string userSid)
    {
        var exePath = Environment.ProcessPath!;
        var registration = new NotificationRegistration(Registry.CurrentUser.CreateSubKey(@"Software\Classes"), exePath,
            Path.Combine(AppContext.BaseDirectory, "notify.png"));
        return new ScheduleService(new WindowsTaskScheduler(), registration, new WindowsToastNotifier(NotificationRegistration.Aumid),
            settings, history, () => appHost.IsOtherAccount, exePath, userSid, () => DateTime.Now);
    }
}
