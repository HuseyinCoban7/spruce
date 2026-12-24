using System.Text.Json;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Bridge;

public class BridgeRouterAppsTests : IDisposable
{
    private readonly SuggestionRig _s = new();
    private readonly UninstallRig _u = new();
    private readonly List<string> _events = [];
    private readonly FakeAppHost _host = new() { IsElevated = false };

    public void Dispose()
    {
        _s.Dispose();
        _u.Dispose();
    }

    private BridgeRouter Router(FakeAppHost? host = null, AppCatalog? catalog = null)
    {
        var engine = _s.Engine();
        var scan = _s.Scan();
        var store = new SettingsStore(Path.Combine(_s.Tree.Root, "router-settings.json"));
        var personal = new PersonalDataClassifier(_s.Env);
        var router = new BridgeRouter(new DiskMapService(), new DiskActions(_s.Protection, personal, _s.Bin), _s.Protection, personal,
            host ?? _host, () => new TreeScanner(scan), settings: store, suggestions: () => engine, apps: _u.Service(catalog));
        router.EventEmitted += e => { lock (_events) _events.Add(e); };
        return router;
    }

    private static string Req(string method, object? p, string id = "1") =>
        JsonSerializer.Serialize(new { id, method, @params = p });

    private static string Raw(string method, string paramsJson) =>
        $$"""{"id":"1","method":"{{method}}","params":{{paramsJson}}}""";

    private static string ErrCode(string json) => JsonDocument.Parse(json).RootElement.GetProperty("error").GetProperty("code").GetString()!;
    private static string ErrMessage(string json) => JsonDocument.Parse(json).RootElement.GetProperty("error").GetProperty("message").GetString()!;
    private static JsonElement Result(string json) => JsonDocument.Parse(json).RootElement.GetProperty("result").Clone();

    private List<string> EventNames()
    {
        lock (_events) return _events.Select(e => JsonDocument.Parse(e).RootElement.GetProperty("event").GetString()!).ToList();
    }

    private async Task<JsonElement> WaitEvent(string name)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            lock (_events)
            {
                var hit = _events.FirstOrDefault(e => e.Contains($"\"event\":\"{name}\""));
                if (hit is not null) return JsonDocument.Parse(hit).RootElement.GetProperty("data").Clone();
            }
            await Task.Delay(10);
        }
        throw new TimeoutException(name);
    }

    private static async Task<string> AppId(BridgeRouter r, string name) =>
        Result(await r.HandleAsync(Req("apps.list", null))).GetProperty("apps").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == name).GetProperty("id").GetString()!;

    /// <summary>Uninstalls Discord (removed, leftovers scanned) and returns the session id.</summary>
    private async Task<string> Removed(BridgeRouter r)
    {
        var id = await AppId(r, "Discord");
        var sessionId = Result(await r.HandleAsync(Req("apps.uninstall", new { id, acknowledgedProtected = false })))
            .GetProperty("sessionId").GetString()!;
        Assert.Equal("Removed", (await WaitEvent("uninstall.done")).GetProperty("outcome").GetString());
        return sessionId;
    }

    private static async Task<JsonElement[]> Leftovers(BridgeRouter r, string sessionId) =>
        Result(await r.HandleAsync(Req("apps.leftovers", new { sessionId }))).GetProperty("items").EnumerateArray().ToArray();

    [Fact]
    public async Task AppsList_ShapesRows()
    {
        var folder = _u.Folder(Path.Combine(_u.Env.ProgramFiles, "Zoom"));
        _u.AddApp("Zoom", InstallScope.Machine, location: folder);
        _u.Elevated = true;
        var tree = new TreeBuilder();
        tree.Dir(folder, 42_000_000);
        var scan = tree.Scan();
        var r = Router(new FakeAppHost { IsElevated = true }, _u.Catalog(() => scan));

        var result = Result(await r.HandleAsync(Req("apps.list", null)));

        Assert.True(result.GetProperty("generation").GetInt32() > 0);
        Assert.True(result.GetProperty("elevated").GetBoolean());
        Assert.Equal(0, result.GetProperty("pending").GetArrayLength());
        var app = result.GetProperty("apps")[0];
        Assert.Equal("Zoom", app.GetProperty("name").GetString());
        Assert.Equal("Zoom Inc.", app.GetProperty("publisher").GetString());
        Assert.Equal("1.0", app.GetProperty("version").GetString());
        Assert.Equal("Machine", app.GetProperty("scope").GetString());
        Assert.Equal("Classic", app.GetProperty("kind").GetString());
        Assert.Equal("Measured", app.GetProperty("sizeSource").GetString());
        Assert.Equal(42_000_000, app.GetProperty("sizeBytes").GetInt64());
        Assert.Equal(JsonValueKind.Null, app.GetProperty("blockedReason").ValueKind);
        Assert.True(app.GetProperty("canUninstall").GetBoolean());
        Assert.False(app.GetProperty("olderVersion").GetBoolean());
        Assert.Equal(JsonValueKind.Null, app.GetProperty("protection").ValueKind);
        Assert.Equal(JsonValueKind.Null, app.GetProperty("lastUsedOn").ValueKind);
        Assert.StartsWith("2025-03-12", app.GetProperty("installedOn").GetString());
        Assert.Equal(folder, app.GetProperty("installFolder").GetString());
        Assert.Equal(0, app.GetProperty("alsoRegisteredAs").GetArrayLength());
    }

    [Fact]
    public async Task AppsList_MergedRowListsAlsoRegisteredAs()
    {
        var folder = _u.Folder(Path.Combine(_u.Env.ProgramFiles, "Game"));
        _u.AddApp("Game", location: folder);
        _u.AddApp("Game EA", uninstall: null, location: folder);
        var r = Router();

        var apps = Result(await r.HandleAsync(Req("apps.list", null))).GetProperty("apps").EnumerateArray().ToList();

        var game = Assert.Single(apps);
        var also = Assert.Single(game.GetProperty("alsoRegisteredAs").EnumerateArray());
        Assert.Equal("Game EA", also.GetProperty("name").GetString());
        Assert.Equal("Classic", also.GetProperty("kind").GetString());
        Assert.Equal(2, also.EnumerateObject().Count()); // no registry path or package name crosses the bridge
    }

    [Fact]
    public async Task AppsList_BlockedAndProtectedRows()
    {
        _u.AddApp("Zoom", InstallScope.Machine); // not elevated
        _u.AddApp("Node.js 20");
        var r = Router();

        var apps = Result(await r.HandleAsync(Req("apps.list", null))).GetProperty("apps").EnumerateArray().ToList();

        var zoom = apps.Single(a => a.GetProperty("name").GetString() == "Zoom");
        Assert.Equal("NeedsAdmin", zoom.GetProperty("blockedReason").GetString());
        Assert.False(zoom.GetProperty("canUninstall").GetBoolean());
        var node = apps.Single(a => a.GetProperty("name").GetString() == "Node.js 20");
        Assert.Equal("DevTool", node.GetProperty("protection").GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Array, node.GetProperty("protection").GetProperty("dependents").ValueKind);
        Assert.True(node.GetProperty("canUninstall").GetBoolean());
    }

    [Fact]
    public async Task AppsList_UnknownField_BadRequest()
    {
        var r = Router();
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Raw("apps.list", """{"x":1}"""))));
    }

    [Fact]
    public async Task AppsUninstall_UnknownField_BadRequest()
    {
        _u.AddApp();
        var r = Router();
        var id = await AppId(r, "Discord");

        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("apps.uninstall", new { id, acknowledgedProtected = false, force = true }))));
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("apps.uninstall", new { id }))));
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("apps.uninstall", new { id, acknowledgedProtected = "yes" }))));
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("apps.uninstall", new { id = 5, acknowledgedProtected = false }))));
        Assert.Equal(0, _u.Launcher.Starts);
    }

    [Fact]
    public async Task AppsUninstall_StaleId_Stale()
    {
        _u.AddApp();
        var r = Router();
        var old = await AppId(r, "Discord");
        await r.HandleAsync(Req("apps.list", null));

        Assert.Equal("stale", ErrCode(await r.HandleAsync(Req("apps.uninstall", new { id = old, acknowledgedProtected = false }))));
        Assert.Equal("stale", ErrCode(await r.HandleAsync(Req("apps.openInExplorer", new { id = old }))));
        Assert.Equal(0, _u.Launcher.Starts);
    }

    [Fact]
    public async Task AppsUninstall_BlockedAndNotAcknowledged()
    {
        _u.AddApp("Zoom", InstallScope.Machine);
        _u.AddApp("Node.js 20");
        var r = Router();

        var blocked = await r.HandleAsync(Req("apps.uninstall", new { id = await AppId(r, "Zoom"), acknowledgedProtected = true }));
        Assert.Equal("blocked", ErrCode(blocked));
        Assert.Equal("NeedsAdmin", ErrMessage(blocked));
        Assert.Equal("not_acknowledged",
            ErrCode(await r.HandleAsync(Req("apps.uninstall", new { id = await AppId(r, "Node.js 20"), acknowledgedProtected = false }))));
    }

    [Fact]
    public async Task Uninstall_EventsAndLeftovers_Shape()
    {
        var local = Path.Combine(_u.Env.LocalAppData, "Discord");
        _u.AddApp();
        var r = Router();

        var sessionId = await Removed(r);

        var steps = EventNames().Where(n => n.StartsWith("uninstall.")).ToList();
        Assert.Equal(["uninstall.step", "uninstall.step", "uninstall.step", "uninstall.done"], steps);
        Assert.Equal("Uninstaller", (await WaitEvent("uninstall.step")).GetProperty("step").GetString());
        var done = await WaitEvent("uninstall.done");
        Assert.Equal(sessionId, done.GetProperty("sessionId").GetString());
        Assert.False(done.GetProperty("rebootPending").GetBoolean());

        var res = Result(await r.HandleAsync(Req("apps.leftovers", new { sessionId })));
        Assert.Equal(123_456, res.GetProperty("budgetBytes").GetInt64());
        var row = res.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("location").GetString()!.Contains("Discord")
                                                                         && i.GetProperty("kind").GetString() == "Folder");
        Assert.Equal("Files", row.GetProperty("group").GetString());
        Assert.Equal("Certain", row.GetProperty("label").GetString());
        Assert.Equal("InstallFolder", row.GetProperty("reason").GetString());
        Assert.True(row.GetProperty("selectable").GetBoolean());
        Assert.True(row.GetProperty("defaultSelected").GetBoolean());
        Assert.False(row.GetProperty("requiresAdmin").GetBoolean());
        Assert.False(row.GetProperty("isPersonalFolder").GetBoolean());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("note").ValueKind);
        Assert.Equal(10, row.GetProperty("sizeBytes").GetInt64());
        Assert.False(row.TryGetProperty("target", out _));

        var list = Result(await r.HandleAsync(Req("apps.list", null)));
        var pending = Assert.Single(list.GetProperty("pending").EnumerateArray().ToList());
        Assert.Equal(sessionId, pending.GetProperty("sessionId").GetString());
        Assert.Equal("Discord", pending.GetProperty("name").GetString());
        Assert.Equal("Removed", pending.GetProperty("step").GetString());
        Assert.True(Directory.Exists(local));
    }

    [Fact]
    public async Task Sessions_UnknownId_NotFound()
    {
        var r = Router();
        const string none = "0123456789abcdef0123456789abcdef";
        Assert.Equal("not_found", ErrCode(await r.HandleAsync(Req("apps.leftovers", new { sessionId = none }))));
        Assert.Equal("not_found", ErrCode(await r.HandleAsync(Req("apps.stopWaiting", new { sessionId = none }))));
        Assert.Equal("not_found", ErrCode(await r.HandleAsync(Req("apps.openBackupFolder", new { sessionId = none }))));
        Assert.Equal("not_found", ErrCode(await r.HandleAsync(Req("apps.cleanLeftovers", new { sessionId = none, ids = new[] { "x" }, personalConfirmed = false }))));
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("apps.leftovers", new { sessionId = none, extra = 1 }))));
    }

    [Fact]
    public async Task CleanLeftovers_Done_ShapesResult_AndRebuildsSuggestions()
    {
        var local = Path.Combine(_u.Env.LocalAppData, "Discord");
        _u.AddApp();
        var r = Router();
        await r.HandleAsync(Req("scan.start", null));
        await WaitEvent("scan.done");
        var sessionId = await Removed(r);
        var own = (await Leftovers(r, sessionId)).Single(i => i.GetProperty("location").GetString()!.Contains("Discord")
                                                               && i.GetProperty("kind").GetString() == "Folder");
        lock (_events) _events.Clear();

        var res = Result(await r.HandleAsync(Req("apps.cleanLeftovers",
            new { sessionId, ids = new[] { own.GetProperty("id").GetString() }, personalConfirmed = false })));

        Assert.Equal(JsonValueKind.Object, res.ValueKind);
        var done = await WaitEvent("leftovers.done");
        Assert.Equal(1, done.GetProperty("cleaned").GetInt32());
        Assert.Equal(10, done.GetProperty("recycledBytes").GetInt64());
        Assert.Equal(0, done.GetProperty("backedUp").GetInt32());
        Assert.Equal(JsonValueKind.Array, done.GetProperty("skipped").ValueKind);
        Assert.Equal(JsonValueKind.Array, done.GetProperty("kept").ValueKind);
        Assert.False(Directory.Exists(local));
        Assert.Equal(2, (await WaitEvent("suggestions.ready")).GetProperty("generation").GetInt32());
        var names = EventNames();
        Assert.Contains("leftovers.progress", names);
        Assert.True(names.IndexOf("leftovers.done") < names.IndexOf("suggestions.ready"));

        // Ids of the scan before the clean are refused.
        Assert.Equal("stale", ErrCode(await r.HandleAsync(Req("apps.cleanLeftovers",
            new { sessionId, ids = new[] { own.GetProperty("id").GetString() }, personalConfirmed = false }))));
    }

    [Fact]
    public async Task CleanLeftovers_BadParams_BadRequest()
    {
        var r = Router();
        const string s = "0123456789abcdef0123456789abcdef";
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("apps.cleanLeftovers", new { sessionId = s, ids = Array.Empty<string>(), personalConfirmed = false }))));
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("apps.cleanLeftovers", new { sessionId = s, ids = new[] { "a" } }))));
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("apps.cleanLeftovers", new { ids = new[] { "a" }, personalConfirmed = false }))));
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("apps.cleanLeftovers", new { sessionId = s, ids = new[] { "a" }, personalConfirmed = false, all = true }))));
    }

    [Fact]
    public async Task CleanLeftovers_WhileSuggestionsClean_CleanBusy()
    {
        _s.Leftover(_s.Roaming, "Postman");
        _s.Bin.Gate = new ManualResetEventSlim(false);
        _u.AddApp();
        var r = Router();
        await r.HandleAsync(Req("scan.start", null));
        await WaitEvent("scan.done");
        var sessionId = await Removed(r);
        var own = (await Leftovers(r, sessionId))[0].GetProperty("id").GetString();
        var ids = Result(await r.HandleAsync(Req("suggestions.get", null))).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("id").GetString()).ToArray();

        Assert.True(Result(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))).GetProperty("started").GetBoolean());
        Assert.True(_s.Bin.Entered.Wait(TimeSpan.FromSeconds(10)));

        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("apps.cleanLeftovers", new { sessionId, ids = new[] { own }, personalConfirmed = false }))));
        Assert.Empty(_u.Bin.Sent);

        _s.Bin.Gate.Set();
        await WaitEvent("clean.done");
        Result(await r.HandleAsync(Req("apps.cleanLeftovers", new { sessionId, ids = new[] { own }, personalConfirmed = false })));
        await WaitEvent("leftovers.done");
    }

    [Fact]
    public async Task SuggestionsClean_WhileLeftoverClean_CleanBusy()
    {
        _s.Leftover(_s.Roaming, "Postman");
        _u.AddApp();
        var r = Router();
        await r.HandleAsync(Req("scan.start", null));
        await WaitEvent("scan.done");
        var sessionId = await Removed(r);
        var own = (await Leftovers(r, sessionId)).Single(i => i.GetProperty("kind").GetString() == "Folder").GetProperty("id").GetString();
        var ids = Result(await r.HandleAsync(Req("suggestions.get", null))).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("id").GetString()).ToArray();
        _u.Bin.Gate = new ManualResetEventSlim(false);

        var cleaning = r.HandleAsync(Req("apps.cleanLeftovers", new { sessionId, ids = new[] { own }, personalConfirmed = false }));
        Assert.True(_u.Bin.Entered.Wait(TimeSpan.FromSeconds(10)));

        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))));
        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("suggestions.emptyRecycleBin", null))));
        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("apps.cleanLeftovers", new { sessionId, ids = new[] { own }, personalConfirmed = false }))));
        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("scan.start", null))));
        Assert.True(r.IsDeleting);
        Assert.Equal(0, _s.BinInfo.EmptyCalls);
        Assert.Empty(_s.Bin.Sent);

        _u.Bin.Gate.Set();
        Result(await cleaning);
        await WaitEvent("leftovers.done");
        // The suggestion set was rebuilt: the old ids are stale, the new ones clean.
        Assert.Equal("stale", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))));
        ids = Result(await r.HandleAsync(Req("suggestions.get", null))).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("id").GetString()).ToArray();
        Assert.True(Result(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))).GetProperty("started").GetBoolean());
        await WaitEvent("clean.done");
    }

    [Fact]
    public async Task RestartElevated_WhileWaiting_UninstallBusy()
    {
        _u.AddApp();
        _u.Launcher.AutoComplete = false;
        var r = Router();
        var sessionId = Result(await r.HandleAsync(Req("apps.uninstall", new { id = await AppId(r, "Discord"), acknowledgedProtected = false })))
            .GetProperty("sessionId").GetString()!;
        await WaitEvent("uninstall.step");

        Assert.Equal("uninstall_busy", ErrCode(await r.HandleAsync(Req("app.restartElevated", null))));
        Assert.Equal(0, _host.RestartCalls);
        Assert.Equal("uninstall_busy", ErrCode(await r.HandleAsync(Req("apps.uninstall", new { id = await AppId(r, "Discord"), acknowledgedProtected = false }))));

        Assert.Equal(JsonValueKind.Object, Result(await r.HandleAsync(Req("apps.stopWaiting", new { sessionId }))).ValueKind);
        Assert.Equal("StoppedWaiting", (await WaitEvent("uninstall.done")).GetProperty("outcome").GetString());
        Assert.True(Result(await r.HandleAsync(Req("app.restartElevated", null))).GetProperty("accepted").GetBoolean());
        Assert.Equal(1, _host.RestartCalls);
    }

    [Fact]
    public async Task RestartElevated_WhileCleaning_CleanBusy()
    {
        _s.Leftover(_s.Roaming, "Postman");
        _u.AddApp();
        var r = Router();
        await r.HandleAsync(Req("scan.start", null));
        await WaitEvent("scan.done");
        var sessionId = await Removed(r);
        var own = (await Leftovers(r, sessionId)).Single(i => i.GetProperty("kind").GetString() == "Folder").GetProperty("id").GetString();

        // Leftover clean running
        _u.Bin.Gate = new ManualResetEventSlim(false);
        var cleaning = r.HandleAsync(Req("apps.cleanLeftovers", new { sessionId, ids = new[] { own }, personalConfirmed = false }));
        Assert.True(_u.Bin.Entered.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("app.restartElevated", null))));
        Assert.Equal("uninstall_busy", ErrCode(await r.HandleAsync(Req("apps.dismiss", new { sessionId }))));
        _u.Bin.Gate.Set();
        Result(await cleaning);
        await WaitEvent("suggestions.ready");

        // Suggestions clean running
        var ids = Result(await r.HandleAsync(Req("suggestions.get", null))).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("id").GetString()).ToArray();
        _s.Bin.Gate = new ManualResetEventSlim(false);
        Result(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false })));
        Assert.True(_s.Bin.Entered.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("app.restartElevated", null))));
        _s.Bin.Gate.Set();
        await WaitEvent("clean.done");

        // Recycle Bin being emptied
        _s.BinInfo.EmptyGate = new ManualResetEventSlim(false);
        var emptying = r.HandleAsync(Req("suggestions.emptyRecycleBin", null));
        Assert.True(_s.BinInfo.EmptyEntered.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("app.restartElevated", null))));
        _s.BinInfo.EmptyGate.Set();
        await emptying;

        Assert.Equal(0, _host.RestartCalls);
        Assert.True(Result(await r.HandleAsync(Req("app.restartElevated", null))).GetProperty("accepted").GetBoolean());
        Assert.Equal(1, _host.RestartCalls);
    }

    [Fact]
    public async Task Dismiss_WhileRunning_UninstallBusy()
    {
        _u.AddApp();
        _u.Launcher.AutoComplete = false;
        var r = Router();
        var sessionId = Result(await r.HandleAsync(Req("apps.uninstall", new { id = await AppId(r, "Discord"), acknowledgedProtected = false })))
            .GetProperty("sessionId").GetString()!;
        await WaitEvent("uninstall.step");

        Assert.Equal("uninstall_busy", ErrCode(await r.HandleAsync(Req("apps.dismiss", new { sessionId }))));

        _u.Launcher.Release();
        await WaitEvent("uninstall.done");
    }

    [Fact]
    public async Task AppsList_SessionsUnreadable_EmptyPending()
    {
        _u.AddApp();
        var r = Router();
        await Removed(r);
        _u.AddApp("Zoom");
        _u.SessionClock = () => throw new IOException("sessions unreadable");

        var result = Result(await r.HandleAsync(Req("apps.list", null)));

        Assert.Equal(0, result.GetProperty("pending").GetArrayLength());
        Assert.Single(result.GetProperty("apps").EnumerateArray().ToList());
    }

    [Fact]
    public async Task AppsList_NonObjectParams_BadRequest()
    {
        var r = Router();
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Raw("apps.list", "[]"))));
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Raw("apps.list", "5"))));
        Assert.Equal(JsonValueKind.Object, Result(await r.HandleAsync(Raw("apps.list", "{}"))).ValueKind);
        Assert.Equal(JsonValueKind.Object, Result(await r.HandleAsync(Raw("apps.list", "null"))).ValueKind);
    }

    [Fact]
    public async Task Dismiss_RemovesPending()
    {
        _u.AddApp();
        var r = Router();
        var sessionId = await Removed(r);

        Assert.Equal(JsonValueKind.Object, Result(await r.HandleAsync(Req("apps.dismiss", new { sessionId }))).ValueKind);

        Assert.Equal(0, Result(await r.HandleAsync(Req("apps.list", null))).GetProperty("pending").GetArrayLength());
        Assert.Equal("not_found", ErrCode(await r.HandleAsync(Req("apps.leftovers", new { sessionId }))));
    }

    [Fact]
    public async Task OpenBackupFolder_NoBackup_NotOpened()
    {
        _u.AddApp();
        var r = Router();
        var sessionId = await Removed(r);

        Assert.False(Result(await r.HandleAsync(Req("apps.openBackupFolder", new { sessionId }))).GetProperty("opened").GetBoolean());
    }

    [Fact]
    public async Task OpenLeftoverInExplorer_UnknownId_Stale()
    {
        _u.AddApp();
        var r = Router();
        var sessionId = await Removed(r);
        await Leftovers(r, sessionId);

        Assert.Equal("stale", ErrCode(await r.HandleAsync(Req("apps.openLeftoverInExplorer", new { sessionId, id = "s99-L1" }))));
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("apps.openLeftoverInExplorer", new { sessionId }))));
    }

    [Fact]
    public async Task AppsMethods_WithoutService_Internal()
    {
        var personal = new PersonalDataClassifier(_s.Env);
        var r = new BridgeRouter(new DiskMapService(), new DiskActions(_s.Protection, personal, _s.Bin), _s.Protection, personal,
            new FakeAppHost(), () => new FakeScanner());

        Assert.Equal("internal", ErrCode(await r.HandleAsync(Req("apps.list", null))));
        Assert.True(Result(await r.HandleAsync(Req("app.restartElevated", null))).GetProperty("accepted").GetBoolean());
    }
}
