using System.Diagnostics;
using System.Globalization;

namespace PcCleaner.Core.History;

public enum HistoryPeriod { Month, Quarter, Year, All }

public static class HistoryPeriods
{
    public static bool TryParse(string? s, out HistoryPeriod period)
    {
        switch (s)
        {
            case "1m": period = HistoryPeriod.Month; return true;
            case "3m": period = HistoryPeriod.Quarter; return true;
            case "1y": period = HistoryPeriod.Year; return true;
            case "all": period = HistoryPeriod.All; return true;
            default: period = default; return false;
        }
    }

    /// <summary>Start of the period, or null for <see cref="HistoryPeriod.All"/>.</summary>
    public static DateTime? Start(HistoryPeriod period, DateTime nowUtc) => period switch
    {
        HistoryPeriod.Month => nowUtc.AddDays(-30),
        HistoryPeriod.Quarter => nowUtc.AddDays(-91),
        HistoryPeriod.Year => nowUtc.AddDays(-365),
        _ => null,
    };
}

public record HistoryPoint(DateTime TakenUtc, long UsedBytes, long TotalBytes, SnapshotKind Kind);

public record HistoryView(
    IReadOnlyList<HistoryPoint> Points,
    long? UsedBytes,
    long? FreeBytes,
    long LowSpaceThresholdBytes,
    long? ChangeBytes,
    IReadOnlyList<GrowthRow> Growth,
    DateTime? GrowthFromUtc,
    DateTime? GrowthToUtc,
    GrowthNote Note);

/// <summary>Records snapshots (thinning old ones) and builds the history view. Thread-safe through the store.</summary>
public sealed class HistoryService(HistoryStore store, Func<DateTime> clock)
{
    private const string VolumeRoot = "C:\\";
    private const string BadSeenTicksKey = "badSeenTicks";

    private readonly object _noticeLock = new();
    private bool _resetNoticed;

    public long Record(Snapshot s)
    {
        var id = store.Add(s);
        try
        {
            var doomed = Retention.ToDelete(store.Headers(), clock());
            if (doomed.Count > 0) store.Delete(doomed);
        }
        catch (Exception e)
        {
            Debug.WriteLine($"History thinning failed: {e.Message}");
        }
        return id;
    }

    public HistoryView Get(HistoryPeriod period, long lowSpaceThresholdBytes)
    {
        var all = store.Headers();
        var since = HistoryPeriods.Start(period, clock());
        var inPeriod = since is null ? all : all.Where(h => h.TakenUtc >= since).ToList();

        var latest = all.Count > 0 ? all[^1] : null;
        var points = inPeriod.Select(h => new HistoryPoint(h.TakenUtc, h.UsedBytes, h.TotalBytes, h.Kind)).ToList();
        long? change = inPeriod.Count >= 2 ? inPeriod[^1].UsedBytes - inPeriod[0].UsedBytes : null;

        IReadOnlyList<GrowthRow> growth = [];
        DateTime? from = null, to = null;
        var pair = GrowthCalculator.PickPair(inPeriod, out var note);
        if (pair is { } p)
        {
            growth = GrowthCalculator.Compute(store.Data(p.A.Id), store.Data(p.B.Id), VolumeRoot);
            from = p.A.TakenUtc;
            to = p.B.TakenUtc;
        }

        return new HistoryView(points, latest?.UsedBytes, latest?.FreeBytes, lowSpaceThresholdBytes, change, growth, from, to, note);
    }

    /// <summary>The newest scheduled snapshot; with <paramref name="beforeId"/>, the newest one taken before that snapshot.</summary>
    public SnapshotHeader? LastScheduled(long? beforeId = null)
    {
        var all = store.Headers();
        if (beforeId is { } id)
        {
            var index = all.ToList().FindIndex(h => h.Id == id);
            if (index >= 0) all = all.Take(index).ToList();
        }
        return all.LastOrDefault(h => h.Kind == SnapshotKind.Scheduled);
    }

    public SnapshotData Data(long id) => store.Data(id);

    public IReadOnlyList<ProgramUsage>? Programs(long id) => store.Programs(id);

    /// <summary>True when this process found the database unreadable and set it aside (see <see cref="HistoryStore.ResetFromCorrupt"/>).</summary>
    public bool ResetFromCorrupt => store.ResetFromCorrupt;

    public string? GetState(string key) => store.GetState(key);

    public void SetState(string key, string? value) => store.SetState(key, value);

    /// <summary>
    /// True once per corrupt-database reset: when the store set a bad file aside, or when the
    /// <c>.bad</c> file's write time differs from the one last announced.
    /// </summary>
    public bool TakeResetNotice(string? badPath)
    {
        var reset = store.ResetFromCorrupt;
        if (badPath is not null && File.Exists(badPath))
        {
            var ticks = File.GetLastWriteTimeUtc(badPath).Ticks.ToString(CultureInfo.InvariantCulture);
            if (ticks == store.GetState(BadSeenTicksKey)) return false;
            store.SetState(BadSeenTicksKey, ticks);
            return true;
        }

        if (!reset) return false;
        lock (_noticeLock)
        {
            if (_resetNoticed) return false;
            _resetNoticed = true;
            return true;
        }
    }
}
