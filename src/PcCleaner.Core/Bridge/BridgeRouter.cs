using System.Diagnostics;
using System.Text.Json;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Apps;
using PcCleaner.Core.History;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Scheduling;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Bridge;

/// <summary>Parses JSON requests, dispatches to the services and shapes responses/events. Never throws from HandleAsync.</summary>
public sealed partial class BridgeRouter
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
    private readonly string? _startScreen;
    private readonly SettingsStore? _settings;
    private readonly Lazy<SuggestionEngine>? _suggestions;
    private readonly OtherProfiles? _otherProfiles;

    /// <summary>The other-account filter, in the elevated copy only (design note 2026-12-04, E).</summary>
    private OtherProfiles? Hidden => _host.IsElevated ? _otherProfiles : null;

    // Busy state; every transition happens under _stateGate so scan/clean exclusion has no check-then-set race.
    private readonly object _stateGate = new();
    private bool _scanning;   // scan.start accepted until scan.done / scan.failed / scan.cancelled
    private CancellationTokenSource? _scanCancel; // set while the disk is read; null once the result is taken
    private bool _computing;  // scan running or suggestions being built: suggestions.get answers { computing: true }
    private bool _cleaning;   // suggestions.clean accepted until clean.done / clean.failed
    private bool _emptying;   // suggestions.emptyRecycleBin running: recycling now could land in a bin being emptied
    private bool _leftoverCleaning; // apps.cleanLeftovers running: it uses the same Recycle Bin budget as suggestions.clean

    /// <summary>A clean, a leftover clean or emptying the Recycle Bin is running: closing now would stop it halfway.</summary>
    public bool IsDeleting
    {
        get { lock (_stateGate) return _cleaning || _emptying || _leftoverCleaning; }
    }

    /// <param name="suggestions">
    /// Creates the suggestion engine on first use (off the UI thread; building it may run npm / pip). A failed creation
    /// is not cached: the next use tries again. Null: the
    /// suggestions.* methods fail with <c>internal</c> and no <c>suggestions.ready</c> event is sent.
    /// </param>
    /// <param name="apps">Uninstall service; null: the apps.* methods fail with <c>internal</c>.</param>
    /// <param name="history">History service; null: history.get fails with <c>internal</c> and scans are not recorded.</param>
    /// <param name="schedule">Scheduled-scan service; null: schedule.* and notifications.test fail with <c>internal</c>.</param>
    /// <param name="historyBadPath">The <c>.bad</c> file a corrupt database was moved to; used to announce a reset once.</param>
    /// <param name="startScreen">The screen this launch asked for (<c>pccleaner:&lt;screen&gt;</c>); reported by app.info.</param>
    /// <param name="icons">Program icon service; null: apps.icons fails with <c>internal</c>.</param>
    /// <param name="environment">
    /// This account's folders. Elevated, other accounts' profiles next to its own are shown only as their root and total
    /// (design note 2026-12-04, E). Null: nothing hidden.
    /// </param>
    public BridgeRouter(DiskMapService map, DiskActions actions, ProtectionService protection,
                        PersonalDataClassifier personal, IAppHost host, Func<IDiskScanner> scannerFactory,
                        string scanRoot = @"C:\", SettingsStore? settings = null, Func<SuggestionEngine>? suggestions = null,
                        UninstallService? apps = null, HistoryService? history = null, string? historyBadPath = null,
                        ScheduleService? schedule = null, string? startScreen = null, AppIconService? icons = null,
                        IEnvironmentInfo? environment = null)
    {
        _otherProfiles = environment is null ? null : new OtherProfiles(environment.UserProfile, environment.PublicDir);
        _icons = icons;
        _startScreen = startScreen;
        _schedule = schedule;
        _history = history;
        _historyBadPath = historyBadPath;
        _apps = apps;
        if (apps is not null) apps.EventRaised += Emit;
        _settings = settings;
        _suggestions = suggestions is null ? null : new Lazy<SuggestionEngine>(suggestions, LazyThreadSafetyMode.PublicationOnly);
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
        "app.info" => Task.Run(AppInfo),
        "app.restartElevated" => Task.FromResult(RestartElevated()),
        "scan.start" => Task.FromResult(StartScan()),
        "scan.cancel" => Task.FromResult(CancelScan()),
        "disk.children" => Task.Run(() => Children(Path(p))),
        "disk.openInExplorer" => Task.Run<object>(() => new { opened = _actions.OpenInExplorer(Path(p)) }),
        "protection.add" => Task.Run<object>(() => { _protection.AddUserPath(Path(p)); return new { }; }),
        "protection.remove" => Task.Run<object>(() => { _protection.RemoveUserPath(Path(p)); return new { }; }),
        "settings.get" => Task.Run<object>(GetSettings),
        "settings.set" => Task.Run<object>(() => SetSettings(p)),
        "protection.list" => Task.Run<object>(() => new { paths = _protection.UserPaths }),
        "suggestions.get" => Task.Run(GetSuggestions),
        "suggestions.clean" => Task.Run(() => StartClean(p)),
        "suggestions.emptyRecycleBin" => Task.Run(EmptyRecycleBin),
        "history.get" => Task.Run(() => HistoryGet(p)),
        "schedule.get" => Task.Run(() => ScheduleGet(p)),
        "schedule.set" => Task.Run(() => ScheduleSet(p)),
        "schedule.dismissOffer" => Task.Run(() => ScheduleDismissOffer(p)),
        "notifications.test" => Task.Run(() => NotificationsTest(p)),
        "apps.list" => Task.Run(() => AppsList(p)),
        "apps.uninstall" => Task.Run(() => AppsUninstall(p)),
        "apps.stopWaiting" => Task.Run(() => AppsStopWaiting(p)),
        "apps.leftovers" => Task.Run(() => AppsLeftovers(p)),
        "apps.cleanLeftovers" => Task.Run(() => AppsCleanLeftoversAsync(p)),
        "apps.dismiss" => Task.Run(() => AppsDismiss(p)),
        "apps.openBackupFolder" => Task.Run(() => AppsOpenBackupFolder(p)),
        "apps.openInExplorer" => Task.Run(() => AppsOpenInExplorer(p)),
        "apps.openLeftoverInExplorer" => Task.Run(() => AppsOpenLeftoverInExplorer(p)),
        "apps.icons" => Task.Run(() => AppsIcons(p)),
        _ => throw new BridgeException("unknown_method", $"Unknown method '{method}'"),
    };

    private object AppInfo()
    {
        var (free, total) = _host.GetVolumeSpace(_scanRoot);
        // R34: the reason is shown next to every elevate button; the variable's name only, never its value.
        var (elevateBlocked, elevateBlockedVariable) = ElevateBlocked();
        return new { isElevated = _host.IsElevated, canElevate = _host.CanElevate, elevateBlocked, elevateBlockedVariable,
            volume = _scanRoot, freeBytes = free, totalBytes = total, historyReset = HistoryReset(), startScreen = _startScreen };
    }

    /// <summary>Asks the UI to open <paramref name="screen"/> (null: stay where it is); sent when a later launch is forwarded here.</summary>
    public void Navigate(string? screen) => Emit("app.navigate", new { screen });

    // ---- scan ----

    private object StartScan()
    {
        var cancel = new CancellationTokenSource();
        lock (_stateGate)
        {
            if (_scanning) throw new BridgeException("scan_busy", "A scan is already running");
            // Not scan_busy: the page takes that as "a scan is running" and waits for its scan.done.
            if (_cleaning || _emptying || _leftoverCleaning) throw new BridgeException("clean_busy", "A clean is running");
            _scanning = true;
            _computing = true;
            _scanCancel = cancel;
        }
        _ = Task.Run(() => RunScanAsync(cancel));
        return new { started = true };
    }

    /// <summary>
    /// Stops the running scan; scan.cancelled follows and the last result stays. False when none is reading the disk
    /// (none started, or the result is already in and only the suggestions are being built).
    /// </summary>
    private object CancelScan()
    {
        CancellationTokenSource? cancel;
        lock (_stateGate) cancel = _scanCancel;
        cancel?.Cancel();
        return new { cancelled = cancel is not null };
    }

    private void EndScan()
    {
        lock (_stateGate) { _scanning = false; _computing = false; _scanCancel = null; }
    }

    private async Task RunScanAsync(CancellationTokenSource cancel)
    {
        try
        {
            var progress = new ThrottledProgress(pr => Emit("scan.progress", new { filesSeen = pr.FilesSeen, bytesSeen = pr.BytesSeen, currentPath = Hidden?.Redact(pr.CurrentPath) ?? pr.CurrentPath }));
            var scanner = _scannerFactory();
            if (scanner is FallbackScanner fs) fs.FallbackStarted += reason => Emit("scan.fallback", new { reason });
            var r = await scanner.ScanAsync(_scanRoot, progress, cancel.Token);
            // From here on a cancel comes too late; one that came before wins even if the scanner finished anyway.
            lock (_stateGate) _scanCancel = null;
            cancel.Token.ThrowIfCancellationRequested();
            _map.SetResult(r);
            var recorded = RecordHistory(r);
            // Suggestions are ready before scan.done; a failed build never costs the scan its scan.done.
            var generation = BuildSuggestions(r);
            EndScan();
            if (recorded) Emit("history.updated", new { });
            if (generation is { } g) Emit("suggestions.ready", new { generation = g });
            Emit("scan.done", new
            {
                rootPath = r.Root.FullPath, totalBytes = r.Root.SizeBytes, elapsedMs = (long)r.Elapsed.TotalMilliseconds,
                scannerName = r.ScannerName, skippedCount = r.SkippedPaths.Count, fallbackReason = r.FallbackReason,
            });
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            EndScan();
            Emit("scan.cancelled", new { });
        }
        catch (Exception e)
        {
            EndScan();
            Emit("scan.failed", new { message = e.Message });
        }
    }

    private int? BuildSuggestions(ScanResult r)
    {
        if (_suggestions is null) return null;
        try { return _suggestions.Value.Build(r).Generation; }
        catch (Exception e)
        {
            Debug.WriteLine($"Suggestion build failed: {e}");
            return null;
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

    // ---- suggestions ----

    private const int MaxCleanIds = 10_000;

    private SuggestionEngine Engine() =>
        _suggestions?.Value ?? throw new BridgeException("internal", "Suggestion engine not configured");

    private object GetSuggestions()
    {
        if (_suggestions is null) throw new BridgeException("internal", "Suggestion engine not configured");
        lock (_stateGate)
            if (_computing) return new { computing = true };
        // Never created means never built: no need to create it (and run npm / pip) just to say so.
        var set = (_suggestions.IsValueCreated ? _suggestions.Value.Current : null)
                  ?? throw new BridgeException("no_scan", "No suggestions; run a scan first");
        var items = set.Items.Select(i => new SuggestionItemDto(i.Id, i.Category, i.Name, i.FullPath, i.SizeBytes,
            i.LastUsedUtc is { } t ? Iso(t) : null, i.Reason, i.Confidence, i.DefaultSelected, i.IsPersonal,
            i.TooLargeForRecycleBin, i.RequiresAdmin, i.SizeUnknown)).ToList();
        return new
        {
            computing = false, generation = set.Generation,
            recycleBin = new { bytes = set.RecycleBinBytes, count = set.RecycleBinCount },
            recycleBudgetBytes = set.RecycleBudgetBytes, items,
        };
    }

    private object StartClean(JsonElement p)
    {
        var (ids, personalConfirmed) = CleanParams(p);
        var engine = Engine();
        int? confirmedGeneration = null;
        if (_host.IsElevated)
        {
            // Refusals that need no question come first.
            lock (_stateGate) RefuseCleanWhileBusy();
            (int Generation, IReadOnlyList<(SuggestionItem Item, bool NeedsAdmin)> Items) d;
            try { d = engine.Describe(ids); }
            catch (StaleSuggestionsException e) { throw new BridgeException("stale", e.Message); }
            var items = d.Items.Select(i => new AdminConsentItem(i.Item.Name, i.Item.FullPath, i.Item.SizeUnknown ? null : i.Item.SizeBytes,
                i.Item.Category.ToString(), i.Item.IsPersonal, i.NeedsAdmin)).ToList();
            var answer = Confirm(new AdminConsentRequest(AdminActionKind.CleanSuggestions, null, null, items, Total(items), items.Count,
                AsksPersonal: personalConfirmed && items.Any(i => i.IsPersonal), ProtectedReason: null));
            personalConfirmed &= answer.PersonalConfirmed;
            confirmedGeneration = d.Generation;
        }
        lock (_stateGate)
        {
            RefuseCleanWhileBusy();
            try { engine.Validate(ids); }
            catch (StaleSuggestionsException e) { throw new BridgeException("stale", e.Message); }
            // While _cleaning is set no new set is built: the confirmed items are the ones cleaned.
            if (confirmedGeneration is { } g && engine.Current?.Generation != g)
                throw new BridgeException("stale", "The suggestions changed while waiting for the confirmation");
            _cleaning = true;
        }
        _ = Task.Run(() => RunClean(engine, ids, personalConfirmed));
        return new { started = true };
    }

    /// <summary>suggestions.clean's busy refusals. Caller holds <see cref="_stateGate"/>.</summary>
    private void RefuseCleanWhileBusy()
    {
        if (_scanning) throw new BridgeException("scan_busy", "A scan is running");
        if (_cleaning) throw new BridgeException("clean_busy", "A clean is already running");
        if (_emptying) throw new BridgeException("clean_busy", "The Recycle Bin is being emptied");
        if (_leftoverCleaning) throw new BridgeException("clean_busy", "Leftovers are being cleaned");
    }

    // ---- the elevated copy's own confirmation (design note 2026-12-04, option A) ----

    private bool _confirming; // a confirmation window is open: one question at a time

    /// <summary>
    /// Asks the user in the host's own window. Only the elevated copy asks: its browser runs de-elevated, so a page
    /// request (and the page's own confirmation) may come from any program of the same user. Refused, already asking,
    /// or the window failed: <c>not_confirmed</c>, and nothing has changed.
    /// </summary>
    private AdminConsentAnswer Confirm(AdminConsentRequest request)
    {
        lock (_stateGate)
        {
            if (_confirming) throw new BridgeException("not_confirmed", "Another confirmation is open");
            _confirming = true;
        }
        try
        {
            AdminConsentAnswer? answer;
            try { answer = _host.ConfirmAdminAction(request); }
            catch (Exception e) { throw new BridgeException("not_confirmed", $"The confirmation could not be shown: {e.Message}"); }
            return answer ?? throw new BridgeException("not_confirmed", "Not confirmed");
        }
        finally
        {
            lock (_stateGate) _confirming = false;
        }
    }

    /// <summary>The rows' total; null when any size is unknown.</summary>
    private static long? Total(IReadOnlyList<AdminConsentItem> items) =>
        items.Any(i => i.SizeBytes is null) ? null : items.Sum(i => i.SizeBytes!.Value);

    private void RunClean(SuggestionEngine engine, IReadOnlyList<string> ids, bool personalConfirmed)
    {
        try
        {
            var progress = new DirectProgress<(int Done, int Total, string Name)>(
                pr => Emit("clean.progress", new { done = pr.Done, total = pr.Total, name = pr.Name }));
            var r = engine.Clean(ids, personalConfirmed, progress, CancellationToken.None);
            EndClean();
            Emit("clean.done", new { freedBytes = r.FreedBytes, cleaned = r.Cleaned, skipped = r.Skipped });
        }
        catch (Exception e)
        {
            EndClean();
            Emit("clean.failed", new { message = e.Message });
        }
    }

    private void EndClean()
    {
        lock (_stateGate) _cleaning = false;
    }

    private object EmptyRecycleBin()
    {
        var engine = Engine();
        if (_host.IsElevated)
        {
            lock (_stateGate) RefuseEmptyWhileBusy();
            var (bytes, count) = engine.RecycleBinNow();
            Confirm(new AdminConsentRequest(AdminActionKind.EmptyRecycleBin, null, null, [], bytes, count, AsksPersonal: false, ProtectedReason: null));
        }
        lock (_stateGate)
        {
            RefuseEmptyWhileBusy();
            _emptying = true;
        }
        try
        {
            return new { emptied = engine.EmptyRecycleBin(out _) };
        }
        finally
        {
            lock (_stateGate) _emptying = false;
        }
    }

    /// <summary>suggestions.emptyRecycleBin's busy refusals. Caller holds <see cref="_stateGate"/>.</summary>
    private void RefuseEmptyWhileBusy()
    {
        if (_cleaning) throw new BridgeException("clean_busy", "A clean is running");
        if (_emptying) throw new BridgeException("clean_busy", "The Recycle Bin is already being emptied");
        if (_leftoverCleaning) throw new BridgeException("clean_busy", "Leftovers are being cleaned");
    }

    /// <summary>Reports synchronously on the calling thread (no SynchronizationContext hop, unlike Progress&lt;T&gt;).</summary>
    private sealed class DirectProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    // ---- disk ----

    private const int MaxChildItems = 200;
    private static readonly int[] AllowedStaleMonths = [3, 6, 12, 24];

    private object Children(string path)
    {
        if (_map.Last is null) throw new BridgeException("no_scan", "No scan result yet");
        if (Hidden?.RootOf(path) is not null)
            throw new BridgeException("hidden", "Another account's files are not listed in the elevated copy");
        var l = _map.ListChildren(path) ?? throw new BridgeException("not_found", "Folder not in scan result");
        var shown = l.Items.Take(MaxChildItems);
        var items = shown.Select(i =>
        {
            var info = _protection.Check(i.FullPath);
            var contains = false;
            if (info is null && i.IsDirectory) { info = _protection.FindRuleRootWithin(i.FullPath); contains = info is not null; }
            return new ChildItemDto(i.Name, i.FullPath, i.SizeBytes, i.IsDirectory, i.FileCount,
                info is null ? null : new ProtectionDto(info.Reason, contains, info.Exact),
                _personal.IsPersonal(i.FullPath) || (i.IsDirectory && _personal.ContainsPersonal(i.FullPath)),
                Iso(i.LastUsedUtc));
        }).ToList();
        var restItems = l.Items.Skip(MaxChildItems).ToList();
        RestDto? rest = restItems.Count == 0 ? null : new RestDto(restItems.Count, restItems.Sum(i => i.SizeBytes));
        var breakdown = new BreakdownDto(l.CategoryBytes, l.AgeBytes);
        return new { path = l.Path, sizeBytes = l.SizeBytes, smallFilesBytes = l.SmallFilesBytes, smallFilesCount = l.SmallFilesCount, breakdown, items, rest };
    }

    private static string? Iso(DateTime utc) =>
        utc == DateTime.MinValue ? null : DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("o", System.Globalization.CultureInfo.InvariantCulture);

    // ---- settings ----

    private SettingsStore Settings() => _settings ?? throw new BridgeException("internal", "Settings store not configured");

    private static readonly int[] AllowedGrowthGb = [5, 10, 20, 50];
    private static readonly int[] AllowedLowSpaceGb = [25, 50, 100];

    private object GetSettings()
    {
        var s = Settings().Load();
        return new
        {
            staleThresholdMonths = s.StaleThresholdMonths,
            notifyGrowth = s.NotifyGrowth,
            growthThresholdGb = s.GrowthThresholdGb,
            notifyLowSpace = s.NotifyLowSpace,
            lowSpaceThresholdGb = s.LowSpaceThresholdGb,
            notifyUnusedApps = s.NotifyUnusedApps,
        };
    }

    /// <summary>Accepts one or more of the six settings; every field is validated before anything is written.</summary>
    private object SetSettings(JsonElement p)
    {
        if (p.ValueKind != JsonValueKind.Object) throw new BridgeException("bad_request", "params must be an object");
        var changes = new List<Func<AppSettings, AppSettings>>();
        foreach (var prop in p.EnumerateObject())
        {
            var v = prop.Value;
            switch (prop.Name)
            {
                case "staleThresholdMonths":
                    var months = AllowedInt(v, AllowedStaleMonths, "staleThresholdMonths", "3, 6, 12 or 24");
                    changes.Add(c => c with { StaleThresholdMonths = months });
                    break;
                case "growthThresholdGb":
                    var growth = AllowedInt(v, AllowedGrowthGb, "growthThresholdGb", "5, 10, 20 or 50");
                    changes.Add(c => c with { GrowthThresholdGb = growth });
                    break;
                case "lowSpaceThresholdGb":
                    var low = AllowedInt(v, AllowedLowSpaceGb, "lowSpaceThresholdGb", "25, 50 or 100");
                    changes.Add(c => c with { LowSpaceThresholdGb = low });
                    break;
                case "notifyGrowth":
                    var g = SettingBool(v, "notifyGrowth");
                    changes.Add(c => c with { NotifyGrowth = g });
                    break;
                case "notifyLowSpace":
                    var l = SettingBool(v, "notifyLowSpace");
                    changes.Add(c => c with { NotifyLowSpace = l });
                    break;
                case "notifyUnusedApps":
                    var u = SettingBool(v, "notifyUnusedApps");
                    changes.Add(c => c with { NotifyUnusedApps = u });
                    break;
                default:
                    throw new BridgeException("bad_request", $"unknown setting '{prop.Name}'");
            }
        }
        if (changes.Count == 0) throw new BridgeException("bad_request", "at least one setting is required");
        Settings().Update(cur => changes.Aggregate(cur, (acc, f) => f(acc)));
        return new { };
    }

    private static int AllowedInt(JsonElement v, int[] allowed, string name, string hint)
    {
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var n) || !allowed.Contains(n))
            throw new BridgeException("bad_request", $"'{name}' must be {hint}");
        return n;
    }

    private static bool SettingBool(JsonElement v, string name) =>
        v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : throw new BridgeException("bad_request", $"'{name}' must be a boolean");

    // ---- param helpers ----

    private static (IReadOnlyList<string> Ids, bool PersonalConfirmed) CleanParams(JsonElement p)
    {
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("ids", out var idsEl) || idsEl.ValueKind != JsonValueKind.Array)
            throw new BridgeException("bad_request", "'ids' must be an array of strings");
        if (idsEl.GetArrayLength() is 0 or > MaxCleanIds)
            throw new BridgeException("bad_request", $"'ids' must hold 1 to {MaxCleanIds} items");
        var ids = new List<string>(idsEl.GetArrayLength());
        foreach (var e in idsEl.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.String) throw new BridgeException("bad_request", "'ids' must be an array of strings");
            ids.Add(e.GetString()!);
        }
        if (!p.TryGetProperty("personalConfirmed", out var pc) || (pc.ValueKind != JsonValueKind.True && pc.ValueKind != JsonValueKind.False))
            throw new BridgeException("bad_request", "'personalConfirmed' must be a boolean");
        return (ids, pc.GetBoolean());
    }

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

    private static string Error(string? id, string code, string message) =>
        JsonSerializer.Serialize(new { id, error = new { code, message } }, BridgeJson.Options);
}
