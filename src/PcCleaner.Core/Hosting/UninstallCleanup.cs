using PcCleaner.Core.Notifications;
using PcCleaner.Core.Scheduling;

namespace PcCleaner.Core.Hosting;

/// <summary>
/// What the uninstaller runs through <c>--uninstall-cleanup</c>: removes the scheduled task and the toast / protocol
/// registry keys. Each step is independent and best effort; the result is always 0 so it can never block the uninstall.
/// </summary>
public sealed class UninstallCleanup(ITaskScheduler tasks, NotificationRegistration registration, RollingLog log)
{
    public int Run()
    {
        var failures = 0;
        try
        {
            tasks.Delete();
            log.Append("Scheduled task removed (or was absent)");
        }
        catch (Exception ex)
        {
            failures++;
            log.Append($"Scheduled task not removed: {ex.Message}");
        }

        try
        {
            registration.Unregister();
            log.Append("Notification and protocol keys removed");
        }
        catch (Exception ex)
        {
            failures++;
            log.Append($"Notification keys not removed: {ex.Message}");
        }

        log.Append(failures == 0 ? "Cleanup finished" : $"Cleanup finished with {failures} failure(s)");
        return 0;
    }
}
