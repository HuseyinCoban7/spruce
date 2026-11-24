using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using PcCleaner.Core.Bridge;

namespace PcCleaner.App;

public sealed class AppHost : IAppHost
{
    private const int ErrorCancelled = 1223;

    public bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public bool RestartElevated()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"--wait-pid {Environment.ProcessId}",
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

    public (long Free, long Total) GetVolumeSpace(string root)
    {
        var drive = new DriveInfo(root);
        return (drive.AvailableFreeSpace, drive.TotalSize);
    }
}
