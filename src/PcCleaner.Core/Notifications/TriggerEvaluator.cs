using PcCleaner.Core.History;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Settings;

namespace PcCleaner.Core.Notifications;

public enum TriggerKind { Growth, LowSpace, UnusedApps }

public record ToastMessage(TriggerKind Kind, string Title, string Body, string Screen);

public record TriggerInput(
    Snapshot Current,
    SnapshotHeader? Previous,
    IReadOnlyList<ProgramUsage>? PreviousPrograms,
    IReadOnlyList<GrowthRow> Growth,
    AppSettings Settings,
    bool LowSpaceNotified,
    DateTime NowUtc);

public record TriggerResult(IReadOnlyList<ToastMessage> Toasts, bool LowSpaceNotified);

/// <summary>Decides which notifications a finished scan raises. Pure: no I/O, no clock.</summary>
public static class TriggerEvaluator
{
    private const long Gib = 1024L * 1024 * 1024;

    public static TriggerResult Evaluate(TriggerInput i)
    {
        var toasts = new List<ToastMessage>();
        var s = i.Settings;

        if (s.NotifyGrowth && i.Previous != null)
        {
            var delta = i.Current.UsedBytes - i.Previous.UsedBytes;
            if (delta > s.GrowthThresholdGb * Gib)
                toasts.Add(new ToastMessage(TriggerKind.Growth, NotificationText.GrowthTitle(delta),
                    NotificationText.GrowthBody(i.Growth.Count > 0 ? i.Growth[0] : null), Screens.History));
        }

        var notified = i.LowSpaceNotified;
        var free = i.Current.TotalBytes - i.Current.UsedBytes;
        if (free >= s.LowSpaceThresholdGb * Gib)
        {
            notified = false;
        }
        else if (s.NotifyLowSpace && !i.LowSpaceNotified)
        {
            toasts.Add(new ToastMessage(TriggerKind.LowSpace, NotificationText.LowSpaceTitle(free),
                NotificationText.LowSpaceBody(s.LowSpaceThresholdGb), Screens.History));
            notified = true;
        }

        if (s.NotifyUnusedApps && i.Previous != null && i.Current.Programs != null && i.PreviousPrograms != null)
        {
            var before = new Dictionary<string, ProgramUsage>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in i.PreviousPrograms) before.TryAdd(p.Key, p);

            var names = i.Current.Programs
                .Where(p => IsUnused(p.LastUsedUtc, s.StaleThresholdMonths, i.NowUtc)
                            && before.TryGetValue(p.Key, out var old)
                            && !IsUnused(old.LastUsedUtc, s.StaleThresholdMonths, i.Previous.TakenUtc))
                .Select(p => p.Name)
                .Order(StringComparer.CurrentCulture)
                .ToList();
            if (names.Count > 0)
                toasts.Add(new ToastMessage(TriggerKind.UnusedApps, NotificationText.UnusedTitle(names.Count),
                    NotificationText.UnusedBody(names), Screens.Apps));
        }

        return new TriggerResult(toasts, notified);
    }

    public static bool IsUnused(DateTime? lastUsedUtc, int months, DateTime nowUtc) =>
        lastUsedUtc is { } last && nowUtc - last >= TimeSpan.FromDays(months * 30);
}
