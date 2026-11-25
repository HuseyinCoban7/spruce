using System.Diagnostics;
using System.Text.Json;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;

namespace PcCleaner.Core.Bridge;

/// <summary>Parses JSON requests, dispatches to the services and shapes responses/events. Never throws from HandleAsync.</summary>
public sealed class BridgeRouter
{
    private const long ProgressIntervalMs = 250; // at most 4 progress events per second

    private static readonly System.Text.RegularExpressions.Regex LocalDrivePath = new(@"^[A-Za-z]:\\", System.Text.RegularExpressions.RegexOptions.Compiled);

    private readonly DiskMapService _map;
    private readonly DiskActions _actions;
    private readonly ProtectionService _protection;
    private readonly PersonalDataClassifier _personal;
    private readonly IAppHost _host;
    private readonly Func<IDiskScanner> _scannerFactory;
    private readonly string _scanRoot;
    private readonly SettingsStore? _settings;
    private int _scanning;

    public BridgeRouter(DiskMapService map, DiskActions actions, ProtectionService protection,
                        PersonalDataClassifier personal, IAppHost host, Func<IDiskScanner> scannerFactory,
                        string scanRoot = @"C:\", SettingsStore? settings = null)
    {
        _settings = settings;
        _map = map; _actions = actions; _protection = protection; _personal = personal;
        _host = host; _scannerFactory = scannerFactory; _scanRoot = scanRoot;
    }

    public event Action<string>? EventEmitted;

    public async Task<string> HandleAsync(string requestJson)
    {
        string? id = null;
        try
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(requestJson ?? ""); }
            catch (JsonException) { return Error(null, "bad_request", "Malformed JSON"); }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return Error(null, "bad_request", "Request must be a JSON object");
                if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String) id = idEl.GetString();
                if (!root.TryGetProperty("method", out var m) || m.ValueKind != JsonValueKind.String)
                    return Error(id, "bad_request", "Missing method");
                var p = default(JsonElement);
                if (root.TryGetProperty("params", out var pe) && pe.ValueKind != JsonValueKind.Null)
                {
                    if (pe.ValueKind != JsonValueKind.Object) return Error(id, "bad_request", "'params' must be an object");
                    p = pe;
                }
                var result = await DispatchAsync(m.GetString()!, p);
                return JsonSerializer.Serialize(new { id, result }, BridgeJson.Options);
            }
        }
        catch (BridgeException e) { return Error(id, e.Code, e.Message); }
        catch (Exception e) { return Error(id, "internal", e.Message); }
    }

    private Task<object> DispatchAsync(string method, JsonElement p) => method switch
    {
        "app.info" => Task.FromResult<object>(AppInfo()),
        "app.restartElevated" => Task.FromResult<object>(new { accepted = _host.RestartElevated() }),
        "scan.start" => Task.FromResult(StartScan()),
        "disk.children" => Task.Run(() => Children(Path(p))),
        "disk.openInExplorer" => Task.Run<object>(() => new { opened = _actions.OpenInExplorer(Path(p)) }),
        "protection.add" => Task.Run<object>(() => { _protection.AddUserPath(Path(p)); return new { }; }),
        "protection.remove" => Task.Run<object>(() => { _protection.RemoveUserPath(Path(p)); return new { }; }),
        "settings.get" => Task.Run<object>(() => new { staleThresholdMonths = Settings().Load().StaleThresholdMonths }),
        "settings.set" => Task.Run<object>(() => SetSettings(p)),
        "protection.list" => Task.Run<object>(() => new { paths = _protection.UserPaths }),
        _ => throw new BridgeException("unknown_method", $"Unknown method '{method}'"),
    };

    private object AppInfo()
    {
        var (free, total) = _host.GetVolumeSpace(_scanRoot);
        return new { isElevated = _host.IsElevated, volume = _scanRoot, freeBytes = free, totalBytes = total };
    }

    // ---- scan ----

    private object StartScan()
    {
        if (Interlocked.CompareExchange(ref _scanning, 1, 0) != 0)
            throw new BridgeException("scan_busy", "A scan is already running");
        _ = Task.Run(RunScanAsync);
        return new { started = true };
    }

    private async Task RunScanAsync()
    {
        try
        {
            var progress = new ThrottledProgress(pr => Emit("scan.progress", new { filesSeen = pr.FilesSeen, bytesSeen = pr.BytesSeen, currentPath = pr.CurrentPath }));
            var scanner = _scannerFactory();
            if (scanner is FallbackScanner fs) fs.FallbackStarted += reason => Emit("scan.fallback", new { reason });
            var r = await scanner.ScanAsync(_scanRoot, progress, CancellationToken.None);
            _map.SetResult(r);
            Volatile.Write(ref _scanning, 0);
            Emit("scan.done", new
            {
                rootPath = r.Root.FullPath, totalBytes = r.Root.SizeBytes, elapsedMs = (long)r.Elapsed.TotalMilliseconds,
                scannerName = r.ScannerName, skippedCount = r.SkippedPaths.Count, fallbackReason = r.FallbackReason,
            });
        }
        catch (Exception e)
        {
            Volatile.Write(ref _scanning, 0);
            Emit("scan.failed", new { message = e.Message });
        }
    }

    private sealed class ThrottledProgress(Action<ScanProgress> emit) : IProgress<ScanProgress>
    {
        private long _lastMs = -ProgressIntervalMs;
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public void Report(ScanProgress value)
        {
            var now = _clock.ElapsedMilliseconds;
            var last = Interlocked.Read(ref _lastMs);
            if (now - last < ProgressIntervalMs || Interlocked.CompareExchange(ref _lastMs, now, last) != last) return;
            emit(value);
        }
    }

    private void Emit(string name, object data)
    {
        try { EventEmitted?.Invoke(JsonSerializer.Serialize(new { @event = name, data }, BridgeJson.Options)); }
        catch (Exception) { /* a faulty subscriber must not break the scan */ }
    }

    // ---- disk ----

    private const int MaxChildItems = 200;
    private static readonly int[] AllowedStaleMonths = [3, 6, 12, 24];

    private object Children(string path)
    {
        if (_map.Last is null) throw new BridgeException("no_scan", "No scan result yet");
        var l = _map.ListChildren(path) ?? throw new BridgeException("not_found", "Folder not in scan result");
        var node = _map.Find(l.Path);
        var shown = l.Items.Take(MaxChildItems);
        var items = shown.Select(i =>
        {
            var info = _protection.Check(i.FullPath);
            var contains = false;
            if (info is null && i.IsDirectory) { info = _protection.FindRuleRootWithin(i.FullPath); contains = info is not null; }
            return new ChildItemDto(i.Name, i.FullPath, i.SizeBytes, i.IsDirectory, i.FileCount,
                info is null ? null : new ProtectionDto(info.Reason, contains),
                _personal.IsPersonal(i.FullPath) || (i.IsDirectory && _personal.ContainsPersonal(i.FullPath)),
                Iso(i.LastUsedUtc));
        }).ToList();
        var restItems = l.Items.Skip(MaxChildItems).ToList();
        RestDto? rest = restItems.Count == 0 ? null : new RestDto(restItems.Count, restItems.Sum(i => i.SizeBytes));
        var breakdown = new BreakdownDto(node?.CategoryBytes.ToArray() ?? new long[FileCategories.Count], node?.AgeBytes.ToArray() ?? new long[AgeBuckets.Count]);
        return new { path = l.Path, sizeBytes = l.SizeBytes, smallFilesBytes = l.SmallFilesBytes, smallFilesCount = l.SmallFilesCount, breakdown, items, rest };
    }

    private static string? Iso(DateTime utc) =>
        utc == DateTime.MinValue ? null : DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("o", System.Globalization.CultureInfo.InvariantCulture);

    // ---- settings ----

    private SettingsStore Settings() => _settings ?? throw new BridgeException("internal", "Settings store not configured");

    private object SetSettings(JsonElement p)
    {
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("staleThresholdMonths", out var v)
            || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var months) || !AllowedStaleMonths.Contains(months))
            throw new BridgeException("bad_request", "'staleThresholdMonths' must be 3, 6, 12 or 24");
        Settings().Update(cur => cur with { StaleThresholdMonths = months });
        return new { };
    }

    // ---- param helpers ----

    private static string Path(JsonElement p)
    {
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("path", out var v) || v.ValueKind != JsonValueKind.String)
            throw new BridgeException("bad_request", "Missing 'path'");
        var s = v.GetString()!;
        // Local drive-letter paths only: no UNC (\host\share), \?\ or \.\ forms from web content.
        if (!System.IO.Path.IsPathFullyQualified(s) || !LocalDrivePath.IsMatch(s))
            throw new BridgeException("bad_request", "'path' must be an absolute local drive path");
        return s;
    }

    // Missing key -> default; present with the wrong JSON kind -> bad_request.
    private static long OptionalLong(JsonElement p, string name)
    {
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt64(out var n) || n < 0)
            throw new BridgeException("bad_request", $"'{name}' must be a non-negative integer");
        return n;
    }

    private static bool OptionalBool(JsonElement p, string name)
    {
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty(name, out var v)) return false;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new BridgeException("bad_request", $"'{name}' must be a boolean"),
        };
    }

    private static string Error(string? id, string code, string message) =>
        JsonSerializer.Serialize(new { id, error = new { code, message } }, BridgeJson.Options);
}
