using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.Hosting;

namespace PcCleaner.App;

/// <param name="originalSid">
/// The account that asked for this elevated relaunch (<c>--user-sid</c>); null when this process was not started by
/// <see cref="RestartElevated"/>.
/// </param>
public sealed class AppHost(string? originalSid) : IAppHost
{
    private const int ErrorCancelled = 1223;

    private static string? CurrentSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value;
    }

    public bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>
    /// The UAC prompt may have been answered with another administrator's credentials: that process's per-user apps,
    /// profile and registry are not the ones the user was looking at.
    /// </summary>
    public bool IsOtherAccount =>
        IsElevated && originalSid is not null && !string.Equals(originalSid, CurrentSid(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Only the copy installed under Program Files may be elevated (spec §2.5 F1): anywhere else the user, and so any program
    /// they run, can replace the exe or a DLL next to it before the elevated copy loads them.
    /// </summary>
    public bool CanElevate =>
        InstallLocation.IsProtected(Environment.ProcessPath, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));

    /// <summary>
    /// Built fresh for this account (<see cref="NativeMethods.FreshEnvironmentBlock"/>): the elevated copy does not inherit
    /// this process's environment, UAC gives it one rebuilt from the registry, user-writable <c>HKCU\Environment</c> included.
    /// </summary>
    public string? ElevatedEnvironmentBlock() => NativeMethods.FreshEnvironmentBlock();

    public bool RestartElevated()
    {
        // R34: the last check before the start. A profiler or startup hook in the elevated copy's environment would run as
        // administrator before that copy's own refusal (App.ScrubElevatedEnvironment) could act.
        if (ElevatedEnvironment.CheckElevation(CanElevate, ElevatedEnvironmentBlock).Reason is not null) return false;
        try
        {
            // The elevated instance compares its own account with this one (IsOtherAccount).
            var sid = originalSid ?? CurrentSid();
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"--wait-pid {Environment.ProcessId}" + (sid is null ? "" : $" --user-sid {sid}"),
            });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return false; // UAC prompt cancelled
        }
        catch
        {
            return false;
        }

        Application.Current.Dispatcher.Invoke(() => Application.Current.Shutdown());
        return true;
    }

    /// <summary>
    /// Shows <see cref="AdminConsentWindow"/> on the UI thread, owned by the main window, and waits for the answer (design
    /// note 2026-12-04). Throws when there is no UI thread any more: the router then refuses.
    /// </summary>
    public AdminConsentAnswer? ConfirmAdminAction(AdminConsentRequest request)
    {
        var app = Application.Current ?? throw new InvalidOperationException("No application");
        return app.Dispatcher.Invoke(() =>
        {
            var window = new AdminConsentWindow(request);
            if (app.MainWindow is { IsLoaded: true } owner) window.Owner = owner;
            else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return window.ShowDialog() == true ? window.Answer : null;
        });
    }

    public (long Free, long Total) GetVolumeSpace(string root)
    {
        var drive = new DriveInfo(root);
        return (drive.AvailableFreeSpace, drive.TotalSize);
    }
}
