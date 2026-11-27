using System.Diagnostics;
using System.Text.Json;
using PcCleaner.Core.History;
using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Bridge;

/// <summary>The history.* methods and the snapshot taken after every scan.</summary>
public sealed partial class BridgeRouter
{
    private const long BytesPerGb = 1024L * 1024 * 1024;

    private readonly HistoryService? _history;
    private readonly string? _historyBadPath;

    /// <summary>Stores the finished scan as a Manual snapshot. A failure never costs the scan its scan.done.</summary>
    private bool RecordHistory(ScanResult r)
    {
        if (_history is null) return false;
        try
        {
            var (free, total) = _host.GetVolumeSpace(_scanRoot);
            _history.Record(SnapshotFactory.Create(r, free, total, SnapshotKind.Manual, _host.IsElevated,
                _apps?.CurrentApps?.Apps, DateTime.UtcNow));
            return true;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"History record failed: {e}");
            return false;
        }
    }

    private bool HistoryReset()
    {
        if (_history is null) return false;
        try { return _history.TakeResetNotice(_historyBadPath); }
        catch (Exception e)
        {
            Debug.WriteLine($"History reset check failed: {e.Message}");
            return false;
        }
    }

    private object HistoryGet(JsonElement p)
    {
        var history = _history ?? throw new BridgeException("internal", "History not configured");
        Only(p, "period");
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("period", out var v) || v.ValueKind != JsonValueKind.String
            || !HistoryPeriods.TryParse(v.GetString(), out var period))
            throw new BridgeException("bad_request", "'period' must be \"1m\", \"3m\", \"1y\" or \"all\"");

        var threshold = Settings().Load().LowSpaceThresholdGb * BytesPerGb;
        var view = history.Get(period, threshold);
        return new
        {
            points = view.Points.Select(x => new { takenUtc = x.TakenUtc, usedBytes = x.UsedBytes, totalBytes = x.TotalBytes, kind = x.Kind }).ToList(),
            usedBytes = view.UsedBytes,
            freeBytes = view.FreeBytes,
            lowSpaceThresholdBytes = view.LowSpaceThresholdBytes,
            changeBytes = view.ChangeBytes,
            growth = view.Growth.Select(g => new { path = g.Path, deltaBytes = g.DeltaBytes }).ToList(),
            growthFromUtc = view.GrowthFromUtc,
            growthToUtc = view.GrowthToUtc,
            note = view.Note,
        };
    }
}
