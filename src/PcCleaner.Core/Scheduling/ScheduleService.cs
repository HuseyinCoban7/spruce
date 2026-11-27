using PcCleaner.Core.History;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Notifications;
using PcCleaner.Core.Settings;

namespace PcCleaner.Core.Scheduling;

public record ScheduleStatus(TaskPresence State, ScheduleFrequency? Frequency, DateTime? LastRunUtc,
                             bool PathMismatch, bool OfferVisible, bool OtherAccount);

public sealed class ScheduleService(ITaskScheduler tasks, NotificationRegistration registration, INotifier notifier,
                                    SettingsStore settings, HistoryService? history, Func<bool> isOtherAccount,
                                    string exePath, string userSid, Func<DateTime> localNow)
{
    public ScheduleStatus Get()
    {
        var other = isOtherAccount();
        var task = tasks.Query();
        var state = task.Presence;
        ScheduleFrequency? frequency = null;
        var mismatch = false;

        if (state == TaskPresence.Registered)
        {
            var parsed = task.Xml is null ? null : TaskXml.Parse(task.Xml);
            if (parsed is null) state = TaskPresence.Unknown;
            else
            {
                frequency = parsed.Value.Frequency;
                mismatch = !string.Equals(parsed.Value.ExePath, exePath, StringComparison.OrdinalIgnoreCase);
            }
        }

        var offer = state == TaskPresence.Absent && !settings.Load().ScheduleOfferDismissed && !other;
        return new ScheduleStatus(state, frequency, LastRunUtc(), mismatch, offer, other);
    }

    /// <summary>A broken history database must not lock the schedule card.</summary>
    private DateTime? LastRunUtc()
    {
        try
        {
            return history?.LastScheduled()?.TakenUtc;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Set(ScheduleFrequency f)
    {
        if (isOtherAccount()) throw new OtherAccountException();
        if (f == ScheduleFrequency.Off)
        {
            tasks.Delete();
            registration.Unregister();
        }
        else
        {
            tasks.Register(TaskXml.Build(f, exePath, userSid, localNow()));
            registration.Register();
        }
        settings.Update(s => s with { ScheduleOfferDismissed = true });
    }

    public void DismissOffer() => settings.Update(s => s with { ScheduleOfferDismissed = true });

    /// <summary>
    /// Brings the notification keys in line with the task at startup. Task gone: removes the keys.
    /// Task runs this exe but the keys are stale: re-writes them. Task runs another exe, task state
    /// unknown, or the app was opened as another account: leaves everything alone. Never throws.
    /// </summary>
    public void Reconcile()
    {
        try
        {
            if (isOtherAccount()) return;
            var task = tasks.Query();
            switch (task.Presence)
            {
                case TaskPresence.Absent:
                    registration.Unregister();
                    break;
                case TaskPresence.Registered:
                    var taskExe = task.Xml is null ? null : TaskXml.Parse(task.Xml)?.ExePath;
                    if (string.Equals(taskExe, exePath, StringComparison.OrdinalIgnoreCase) && !registration.IsCurrent())
                        registration.Register();
                    break;
            }
        }
        catch (Exception) { /* best effort */ }
    }

    public bool SendTest()
    {
        registration.Register();
        return notifier.Show(new ToastMessage(TriggerKind.Growth, NotificationText.TestTitle, NotificationText.TestBody, Screens.History));
    }
}
