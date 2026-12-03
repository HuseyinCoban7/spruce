using PcCleaner.Core.Notifications;
using PcCleaner.Core.Scheduling;

namespace PcCleaner.Core.Hosting;

/// <summary>
/// What the uninstaller runs through <c>--uninstall-cleanup</c>: removes the scheduled task and the toast / protocol
/// registry keys. Each step is independent and best effort; the result is always 0 so it can never block the uninstall.
/// <paramref name="log"/> is null when there is no trusted place to write it (the elevated copy, spec §2.5 F3).
/// </summary>
public sealed class UninstallCleanup(ITaskScheduler tasks, NotificationRegistration registration, RollingLog? log)
{
    public const int Ok = 0;

    /// <summary>Started elevated with a variable that loads foreign code into .NET (spec §2.5 F1, R30); nothing was done.</summary>
    public const int UnsafeEnvironment = 5;

    /// <summary>
    /// The whole <c>--uninstall-cleanup</c> run. The Program Files uninstaller starts it as administrator (R30), so an elevated
    /// copy whose environment would load foreign code (<see cref="ElevatedEnvironment.FirstDangerous"/>) refuses: it does
    /// not call <paramref name="run"/> and returns <see cref="UnsafeEnvironment"/>. The uninstaller goes on either way.
    /// </summary>
    public static int Execute(bool elevated, Func<string, string?> getEnv, Func<int> run) =>
        elevated && ElevatedEnvironment.FirstDangerous(getEnv) is not null ? UnsafeEnvironment : run();

    /// <summary>The user said yes to deleting the data, but the data folder was not (fully) deleted; the uninstaller logs it.</summary>
    public const int DataNotDeleted = 6;

    /// <summary>
    /// <paramref name="cleanupCode"/>, then, when <paramref name="requested"/> (<c>--delete-data</c>), the data deletion:
    /// <see cref="DataNotDeleted"/> when <paramref name="delete"/> reports that something other than the backups is left.
    /// </summary>
    public static int WithDataDeletion(int cleanupCode, bool requested, Func<bool> delete) =>
        requested && !delete() ? DataNotDeleted : cleanupCode;

    public int Run()
    {
        var failures = 0;
        try
        {
            tasks.Delete();
            log?.Append("Scheduled task removed (or was absent)");
        }
        catch (Exception ex)
        {
            failures++;
            log?.Append($"Scheduled task not removed: {ex.Message}");
        }

        try
        {
            registration.Unregister();
            log?.Append("Notification and protocol keys removed");
        }
        catch (Exception ex)
        {
            failures++;
            log?.Append($"Notification keys not removed: {ex.Message}");
        }

        log?.Append(failures == 0 ? "Cleanup finished" : $"Cleanup finished with {failures} failure(s)");
        return Ok;
    }
}
