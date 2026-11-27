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
        return new ScheduleStatus(state, frequency, history?.LastScheduled()?.TakenUtc, mismatch, offer, other);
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
    }

    public void DismissOffer() => settings.Update(s => s with { ScheduleOfferDismissed = true });

    /// <summary>Re-writes the notification keys when the task exists but the exe moved. Never throws.</summary>
    public void RefreshRegistration()
    {
        try
        {
            if (tasks.Query().Presence == TaskPresence.Registered && !registration.IsCurrent()) registration.Register();
        }
        catch (Exception) { /* best effort */ }
    }

    public bool SendTest()
    {
        registration.Register();
        return notifier.Show(new ToastMessage(TriggerKind.Growth, NotificationText.TestTitle, NotificationText.TestBody, Screens.History));
    }
}
