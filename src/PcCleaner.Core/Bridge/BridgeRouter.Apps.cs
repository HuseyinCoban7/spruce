using System.Globalization;
using System.Text.Json;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Bridge;

/// <summary>The apps.* methods (spec §6.9): the "Uygulamalar" list, uninstall sessions and leftover cleaning.</summary>
public sealed partial class BridgeRouter
{
    private readonly UninstallService? _apps;

    private UninstallService Apps() => _apps ?? throw new BridgeException("internal", "Uninstall service not configured");

    /// <summary>Why this copy must not be relaunched elevated (app.info <c>elevateBlocked</c>), or <c>(null, null)</c>.</summary>
    private (string? Reason, string? Variable) ElevateBlocked() =>
        ElevatedEnvironment.CheckElevation(_host.CanElevate, _host.ElevatedEnvironmentBlock);

    private object RestartElevated()
    {
        // F1: a copy the user can change (development build, per-user install) is never elevated; the UI says so up front.
        if (!_host.CanElevate) throw new BridgeException("elevate_unavailable", "Only the copy installed under Program Files can be elevated");
        // Restarting would end this process while it waits for (and then verifies) an uninstaller, or mid-clean.
        if (_apps?.IsWaiting == true) throw new BridgeException("uninstall_busy", "An uninstall is in progress");
        lock (_stateGate)
            if (_cleaning || _emptying || _leftoverCleaning) throw new BridgeException("clean_busy", "A clean is running");
        // R34: judged again right before the start, on the environment the elevated copy would get now (the user may have
        // set a variable since app.info): a profiler or startup hook there would run as administrator before any check of
        // the elevated copy's own.
        if (ElevateBlocked() is (ElevatedEnvironment.UnsafeEnvironment, var variable))
            throw new BridgeException("elevate_unsafe_environment",
                variable is null ? "The elevated environment could not be checked" : $"{variable} is set in the elevated environment");
        return new { accepted = _host.RestartElevated() };
    }

    private object AppsList(JsonElement p)
    {
        Only(p);
        var apps = Apps();
        var list = Mapped(apps.List);
        List<PendingDto> pending;
        try { pending = apps.Pending().Select(s => new PendingDto(s.Id, s.Snapshot.DisplayName, s.Step)).ToList(); }
        catch (Exception e)
        {
            // Unreadable session folder: the list itself still works, only the "pending" strip is missing.
            System.Diagnostics.Debug.WriteLine($"Pending sessions unreadable: {e.Message}");
            pending = [];
        }
        return new { generation = list.Generation, elevated = _host.IsElevated, apps = list.Apps.Select(Row).ToList(), pending };
    }

    private object AppsUninstall(JsonElement p)
    {
        Only(p, "id", "acknowledgedProtected");
        var id = Str(p, "id");
        var acknowledged = Bool(p, "acknowledgedProtected");
        var apps = Apps();
        // Elevated, the uninstaller runs as administrator without a UAC prompt: the host's own window asks first.
        Func<AppRecord, bool>? confirm = _host.IsElevated ? app => Confirm(UninstallRequest(app)).ProtectedAcknowledged : null;
        return new { sessionId = Mapped(() => apps.Start(id, acknowledged, confirm)) };
    }

    private static AdminConsentRequest UninstallRequest(AppRecord app)
    {
        var detail = string.Join(" · ", new[] { app.Publisher, app.Version }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var row = new AdminConsentItem(app.Name, app.InstallFolder ?? "", app.SizeBytes, app.Kind.ToString(), IsPersonal: false,
            RequiresAdmin: true);
        return new AdminConsentRequest(AdminActionKind.Uninstall, app.Name, detail.Length == 0 ? null : detail, [row], app.SizeBytes, 1,
            AsksPersonal: false, ProtectedReason: app.Protection?.Reason.ToString(), Command: app.Entry?.UninstallString);
    }

    private static AdminConsentRequest LeftoverRequest(UninstallSnapshot snapshot, IReadOnlyList<LeftoverItem> selected, bool personalConfirmed)
    {
        var items = selected.Select(i => new AdminConsentItem(i.Name, i.Location, i.SizeBytes, i.Kind.ToString(),
            i.IsPersonalFolder || i.Label == LeftoverLabel.Personal, i.RequiresAdmin)).ToList();
        return new AdminConsentRequest(AdminActionKind.CleanLeftovers, snapshot.DisplayName, null, items, Total(items), items.Count,
            AsksPersonal: personalConfirmed && items.Any(i => i.IsPersonal), ProtectedReason: null);
    }

    private object AppsStopWaiting(JsonElement p)
    {
        Only(p, "sessionId");
        var sessionId = Str(p, "sessionId");
        var apps = Apps();
        Mapped(() => { apps.StopWaiting(sessionId); return 0; });
        return new { };
    }

    private object AppsLeftovers(JsonElement p)
    {
        Only(p, "sessionId");
        var sessionId = Str(p, "sessionId");
        var apps = Apps();
        var (items, budget) = Mapped(() => apps.Leftovers(sessionId));
        return new { items = items.Select(LeftoverRow).ToList(), budgetBytes = budget };
    }

    /// <summary>
    /// Answers once the clean is over (its result also arrives as <c>leftovers.done</c>, after the progress events), so a
    /// refused request (stale ids, busy, unknown session) is an error reply and never a silent event.
    /// </summary>
    private async Task<object> AppsCleanLeftoversAsync(JsonElement p)
    {
        Only(p, "sessionId", "ids", "personalConfirmed");
        var sessionId = Str(p, "sessionId");
        var (ids, personalConfirmed) = CleanParams(p);
        var apps = Apps();
        lock (_stateGate)
        {
            if (_scanning) throw new BridgeException("scan_busy", "A scan is running");
            if (_cleaning) throw new BridgeException("clean_busy", "A clean is running");
            if (_emptying) throw new BridgeException("clean_busy", "The Recycle Bin is being emptied");
            if (_leftoverCleaning) throw new BridgeException("clean_busy", "Leftovers are already being cleaned");
            _leftoverCleaning = true;
        }

        int? generation;
        try
        {
            var progress = new DirectProgress<(int Done, int Total, string Name)>(
                pr => Emit("leftovers.progress", new { done = pr.Done, total = pr.Total, name = pr.Name }));
            // Elevated: registry keys, services and tasks go too; the host's own window asks first.
            Func<UninstallSnapshot, IReadOnlyList<LeftoverItem>, bool>? confirm = _host.IsElevated
                ? (snapshot, selected) => Confirm(LeftoverRequest(snapshot, selected, personalConfirmed)).PersonalConfirmed
                : null;
            var r = await Task.Run(() => Mapped(() => apps.Clean(sessionId, ids, personalConfirmed, progress, confirm)));
            Emit("leftovers.done", new
            {
                recycledBytes = r.RecycledBytes, cleaned = r.Cleaned, backedUp = r.BackedUp,
                skipped = r.Skipped.Select(s => new { id = s.Id, name = s.Name, reason = s.Reason }).ToList(),
                kept = r.Kept.Select(k => new { name = k.Name, sizeBytes = k.SizeBytes }).ToList(),
            });
            // Recycled leftovers may have been suggestions too: the suggestion set is rebuilt from the last scan.
            generation = RebuildSuggestions();
        }
        finally
        {
            lock (_stateGate) _leftoverCleaning = false;
        }
        if (generation is { } g) Emit("suggestions.ready", new { generation = g });
        return new { };
    }

    private int? RebuildSuggestions()
    {
        if (_suggestions is null || _map.Last is not { } last) return null;
        lock (_stateGate)
        {
            if (_scanning) return null; // the running scan builds its own set
            _computing = true;
        }
        try { return BuildSuggestions(last); }
        finally
        {
            lock (_stateGate) _computing = false;
        }
    }

    private object AppsDismiss(JsonElement p)
    {
        Only(p, "sessionId");
        var sessionId = Str(p, "sessionId");
        var apps = Apps();
        Mapped(() => { apps.Dismiss(sessionId); return 0; });
        return new { };
    }

    private object AppsOpenBackupFolder(JsonElement p)
    {
        Only(p, "sessionId");
        var sessionId = Str(p, "sessionId");
        var apps = Apps();
        // The folder name comes from a user-writable session file: only an existing local folder is opened.
        var folder = Mapped(() => apps.BackupFolderOf(sessionId));
        return new { opened = IsLocalPath(folder) && _actions.OpenFolder(folder!) };
    }

    private object AppsOpenInExplorer(JsonElement p)
    {
        Only(p, "id");
        var id = Str(p, "id");
        var apps = Apps();
        var folder = Mapped(() => apps.InstallFolderOf(id));
        return new { opened = IsLocalPath(folder) && _actions.OpenFolder(folder!) };
    }

    private object AppsOpenLeftoverInExplorer(JsonElement p)
    {
        Only(p, "sessionId", "id");
        var sessionId = Str(p, "sessionId");
        var id = Str(p, "id");
        var apps = Apps();
        var path = Mapped(() => apps.LeftoverPathOf(sessionId, id));
        return new { opened = IsLocalPath(path) && _actions.OpenInExplorer(path!) };
    }

    // ---- shaping ----

    private static AppRowDto Row(AppRecord a) => new(
        a.Id, a.Name, a.Publisher, a.Version, a.SizeBytes, a.SizeSource, Date(a.InstalledOn), Date(a.LastUsedUtc), a.Kind, a.Scope,
        a.InstallFolder, a.Protection is { } pr ? new AppProtectionDto(pr.Reason, pr.Rule, pr.Dependents) : null,
        a.OlderVersion, a.Blocked is null, a.Blocked, a.AlsoRegisteredAs.Select(x => new SiblingDto(x.Name, x.Kind)).ToList());

    private static LeftoverRowDto LeftoverRow(LeftoverItem i) => new(
        i.Id, i.Group, i.Kind, i.Name, i.Location, i.SizeBytes, i.Label, i.Reason, i.Selectable, i.DefaultSelected,
        i.RequiresAdmin, i.IsPersonalFolder, i.Note);

    /// <summary>UTC times as ISO 8601 with "Z"; local / unspecified ones (registry install dates) without a zone.</summary>
    private static string? Date(DateTime? d) => d switch
    {
        null => null,
        { Kind: DateTimeKind.Utc } u => u.ToString("o", CultureInfo.InvariantCulture),
        { } l => DateTime.SpecifyKind(l, DateTimeKind.Unspecified).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
    };

    private static bool IsLocalPath(string? path) =>
        path is not null && System.IO.Path.IsPathFullyQualified(path) && LocalDrivePath.IsMatch(path);

    /// <summary>Maps the uninstall service's refusals to protocol errors.</summary>
    private static T Mapped<T>(Func<T> f)
    {
        try { return f(); }
        catch (StaleAppException e) { throw new BridgeException("stale", e.Message); }
        catch (UninstallBusyException e) { throw new BridgeException("uninstall_busy", e.Message); }
        catch (AppBlockedException e) { throw new BridgeException("blocked", e.Reason.ToString()); }
        catch (NotAcknowledgedException e) { throw new BridgeException("not_acknowledged", e.Message); }
        catch (SessionNotFoundException e) { throw new BridgeException("not_found", e.Message); }
        catch (SessionNotReadyException e) { throw new BridgeException("stale", e.Message); }
    }

    // ---- strict params ----

    /// <summary>Params other than an object (or none), or any field not in <paramref name="allowed"/>, are a bad request.</summary>
    private static void Only(JsonElement p, params string[] allowed)
    {
        if (p.ValueKind == JsonValueKind.Undefined) return;
        if (p.ValueKind != JsonValueKind.Object) throw new BridgeException("bad_request", "'params' must be an object");
        foreach (var f in p.EnumerateObject())
            if (!allowed.Contains(f.Name, StringComparer.Ordinal)) throw new BridgeException("bad_request", $"Unknown field '{f.Name}'");
    }

    private static string Str(JsonElement p, string name)
    {
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String
            || string.IsNullOrEmpty(v.GetString()))
            throw new BridgeException("bad_request", $"'{name}' must be a non-empty string");
        return v.GetString()!;
    }

    private static bool Bool(JsonElement p, string name)
    {
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty(name, out var v) || v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new BridgeException("bad_request", $"'{name}' must be a boolean");
        return v.GetBoolean();
    }
}

internal sealed record AppProtectionDto(ProtectionReason Reason, string Rule, IReadOnlyList<string> Dependents);

internal sealed record AppRowDto(string Id, string Name, string? Publisher, string? Version, long? SizeBytes, SizeSource SizeSource,
    string? InstalledOn, string? LastUsedOn, AppKind Kind, InstallScope Scope, string? InstallFolder, AppProtectionDto? Protection,
    bool OlderVersion, bool CanUninstall, BlockedReason? BlockedReason, IReadOnlyList<SiblingDto> AlsoRegisteredAs);

/// <summary>Only what the panel shows: registry keys and package names stay in the host.</summary>
internal sealed record SiblingDto(string Name, AppKind Kind);

internal sealed record PendingDto(string SessionId, string Name, SessionStep Step);

internal sealed record LeftoverRowDto(string Id, LeftoverGroup Group, LeftoverKind Kind, string Name, string Location, long? SizeBytes,
    LeftoverLabel Label, LeftoverReason Reason, bool Selectable, bool DefaultSelected, bool RequiresAdmin, bool IsPersonalFolder,
    string? Note);
