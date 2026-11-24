using System.Diagnostics;
using System.IO;
using System.Windows;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;

namespace PcCleaner.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // After an elevated relaunch, let the old instance release its WebView2 profile first.
        if (StartupArgs.TryGetWaitPid(e.Args, out var pid))
        {
            try { Process.GetProcessById(pid).WaitForExit(10_000); }
            catch (ArgumentException) { /* already gone */ }
        }

        var dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCCleaner");
        Directory.CreateDirectory(dataDir);

        var env = new WindowsEnvironmentInfo();
        var protection = new ProtectionService(env, new SettingsStore(Path.Combine(dataDir, "settings.json")));
        var personal = new PersonalDataClassifier(env);
        var actions = new DiskActions(protection, personal, new ShellRecycleBin());
        var router = new BridgeRouter(new DiskMapService(), actions, protection, personal,
            new AppHost(), () => new FolderWalkScanner());

        var host = new WebViewHost(router, Path.Combine(dataDir, "WebView2"));
        new MainWindow(host).Show();
    }
}
