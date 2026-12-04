using System.Diagnostics;
using System.Globalization;
using PcCleaner.Core.Apps;
using PcCleaner.Core.History;
using PcCleaner.Core.Notifications;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;

namespace PcCleaner.Core.Hosting;

/// <summary>Process exit codes of <c>--scan-headless</c>.</summary>
public static class HeadlessExit
{
    public const int Ok = 0, ScanFailed = 1, SaveFailed = 2, AlreadyRunning = 3;

    /// <summary><c>PCCLEANER_DATA_DIR</c> is set but not a fully qualified drive path; nothing was read or written.</summary>
    public const int InvalidDataDir = 4;

    /// <summary>Started elevated with a variable that loads foreign code into .NET (spec §2.5 F1); nothing was read or written.</summary>
    public const int UnsafeEnvironment = 5;
}

/// <summary>
/// The scheduled scan: scans the volume, stores a <see cref="SnapshotKind.Scheduled"/> snapshot, compares it with the
/// previous scheduled one and shows the notifications that raises. Every step is logged; nothing is ever shown on screen
/// besides toasts.
/// </summary>
public sealed class HeadlessScan(Func<IDiskScanner> scanner, string root, Func<(long Free, long Total)> space,
                                 Func<IReadOnlyList<AppRecord>?> apps, HistoryService history, Func<AppSettings> settings,
                                 INotifier notifier, bool elevated, RollingLog log, Func<DateTime> clock,
                                 PcCleaner.Core.Safety.OtherProfiles? otherProfiles = null)
{
    private const string LowSpaceKey = "lowSpaceNotified";
    private const double Gib = 1024d * 1024 * 1024;

    public async Task<int> RunAsync(CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();

        ScanResult scan;
        long free, total;
        try
        {
            scan = await scanner().ScanAsync(root, null, ct);
            (free, total) = space();
        }
        catch (Exception e)
        {
            log.Append($"Scan failed: {e}");
            return HeadlessExit.ScanFailed;
        }

        IReadOnlyList<AppRecord>? appList;
        try { appList = apps(); }
        catch (Exception e)
        {
            log.Append($"App list unavailable, programs unknown: {e.Message}");
            appList = null;
        }

        Snapshot current;
        long id;
        try
        {
            current = SnapshotFactory.Create(scan, free, total, SnapshotKind.Scheduled, elevated, appList, clock(), otherProfiles);
            id = history.Record(current);
        }
        catch (Exception e)
        {
            log.Append($"Saving the snapshot failed: {e}");
            return HeadlessExit.SaveFailed;
        }

        if (history.ResetFromCorrupt)
            log.Append("History database was unreadable; set aside as gecmis.db.bad and started fresh");

        var shown = 0;
        try { shown = Notify(current, id); }
        catch (Exception e)
        {
            // The snapshot is saved; a failed comparison only costs this run its notifications.
            log.Append($"Notification step failed: {e}");
        }

        log.Append(string.Create(CultureInfo.InvariantCulture,
            $"Scan done: scanner={scan.ScannerName}, elapsed={watch.Elapsed.TotalSeconds:F1} s, " +
            $"used={(total - free) / Gib:F1} GB, free={free / Gib:F1} GB, notifications={shown}"));
        return HeadlessExit.Ok;
    }

    /// <summary>Evaluates the triggers against the previous scheduled snapshot; returns how many toasts were shown.</summary>
    private int Notify(Snapshot current, long id)
    {
        var prev = history.LastScheduled(beforeId: id);
        var comparable = prev is not null
                         && prev.Family == ScannerFamilies.Of(current.ScannerName)
                         && prev.Elevated == current.Elevated;
        var growth = comparable
            ? GrowthCalculator.Compute(history.Data(prev!.Id), history.Data(id), root)
            : [];

        var result = TriggerEvaluator.Evaluate(new TriggerInput(
            current, prev, prev is null ? null : history.Programs(prev.Id), growth, settings(),
            LowSpaceNotified: history.GetState(LowSpaceKey) == "1", NowUtc: current.TakenUtc));

        var shown = 0;
        var lowSpaceShown = false;
        foreach (var toast in result.Toasts)
        {
            if (notifier.Show(toast))
            {
                shown++;
                if (toast.Kind == TriggerKind.LowSpace) lowSpaceShown = true;
            }
            else log.Append($"Notification {toast.Kind} not shown");
        }

        // A low-space toast that never reached the screen is retried next run: keep the previous flag.
        var lowSpaceToastRaised = result.Toasts.Any(t => t.Kind == TriggerKind.LowSpace);
        if (!lowSpaceToastRaised || lowSpaceShown)
            history.SetState(LowSpaceKey, result.LowSpaceNotified ? "1" : null);
        return shown;
    }
}
