using System.Text.Json;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Bridge;

/// <summary>
/// The elevated copy's own confirmation (design note 2026-12-04, option A): its browser runs de-elevated, so the page's
/// yes is not enough for an action that writes. Never starts the app elevated: the host is a fake.
/// </summary>
public class BridgeRouterAdminConsentTests : IDisposable
{
    private readonly SuggestionRig _s = new();
    private readonly UninstallRig _u = new();
    private readonly List<string> _events = [];
    private readonly FakeAppHost _host = new() { IsElevated = true };

    public void Dispose()
    {
        _s.Dispose();
        _u.Dispose();
    }

    private BridgeRouter Router(FakeAppHost? host = null)
    {
        var engine = _s.Engine();
        var scan = _s.Scan();
        var store = new SettingsStore(Path.Combine(_s.Tree.Root, "router-settings.json"));
        var personal = new PersonalDataClassifier(_s.Env);
        var router = new BridgeRouter(new DiskMapService(), new DiskActions(_s.Protection, personal, _s.Bin), _s.Protection, personal,
            host ?? _host, () => new TreeScanner(scan), settings: store, suggestions: () => engine, apps: _u.Service());
        router.EventEmitted += e => { lock (_events) _events.Add(e); };
        return router;
    }

    private static string Req(string method, object? p) => JsonSerializer.Serialize(new { id = "1", method, @params = p });
    private static string ErrCode(string json) =>
        JsonDocument.Parse(json).RootElement.TryGetProperty("error", out var e) ? e.GetProperty("code").GetString()! : "none";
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

    private async Task<BridgeRouter> Scanned(FakeAppHost? host = null)
    {
        var r = Router(host);
        await r.HandleAsync(Req("scan.start", null));
        await WaitEvent("scan.done");
        return r;
    }

    private static async Task<JsonElement[]> Suggestions(BridgeRouter r) =>
        Result(await r.HandleAsync(Req("suggestions.get", null))).GetProperty("items").EnumerateArray().ToArray();

    private static async Task<string> AppId(BridgeRouter r, string name) =>
        Result(await r.HandleAsync(Req("apps.list", null))).GetProperty("apps").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == name).GetProperty("id").GetString()!;

    // ---- suggestions.clean ----

    [Fact]
    public async Task Clean_Refused_IsNotConfirmed_NothingRecycled_AndCanBeAskedAgain()
    {
        var dir = _s.Leftover(_s.Roaming, "Postman");
        var r = await Scanned();
        var ids = (await Suggestions(r)).Select(i => i.GetProperty("id").GetString()!).ToArray();
        _host.Consent = _ => null;

        Assert.Equal("not_confirmed", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))));

        Assert.Empty(_s.Bin.Sent);
        Assert.True(Directory.Exists(dir));
        Assert.DoesNotContain("clean.progress", EventNames());
        // Nothing stays busy: the same request runs once the user says yes.
        _host.Consent = _ => new AdminConsentAnswer(false, false);
        Assert.Equal("none", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))));
        await WaitEvent("clean.done");
        Assert.Single(_s.Bin.Sent);
    }

    [Fact]
    public async Task Clean_RequestIsBuiltFromTheHostsOwnSuggestions()
    {
        var dir = _s.Leftover(_s.Roaming, "Postman");
        var r = await Scanned();
        var item = Assert.Single(await Suggestions(r));

        await r.HandleAsync(Req("suggestions.clean", new { ids = new[] { item.GetProperty("id").GetString() }, personalConfirmed = false }));
        await WaitEvent("clean.done");

        var request = Assert.Single(_host.ConsentRequests);
        Assert.Equal(AdminActionKind.CleanSuggestions, request.Kind);
        var row = Assert.Single(request.Items);
        Assert.Equal("Postman", row.Name);
        Assert.Equal(dir, row.Location);
        Assert.Equal(item.GetProperty("sizeBytes").GetInt64(), row.SizeBytes);
        Assert.Equal("Leftovers", row.Kind);
        Assert.Equal(1, request.TotalCount);
        Assert.Equal(row.SizeBytes, request.TotalBytes);
        Assert.False(request.AsksPersonal);
    }

    [Fact]
    public async Task Clean_PersonalRows_NeedThePagesAndTheWindowsYes()
    {
        _s.StaleFile(_s.Docs, "old.iso");
        var r = await Scanned();
        var ids = (await Suggestions(r)).Select(i => i.GetProperty("id").GetString()!).ToArray();
        Assert.Single(ids);

        // The page says yes, the window does not: the personal file stays.
        _host.Consent = _ => new AdminConsentAnswer(false, false);
        await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = true }));
        await WaitEvent("clean.done");
        Assert.Empty(_s.Bin.Sent);
        Assert.True(Assert.Single(_host.ConsentRequests).AsksPersonal);
    }

    [Fact]
    public async Task Clean_PersonalRows_NotAskedWhenThePageSaidNo()
    {
        _s.StaleFile(_s.Docs, "old.iso");
        var r = await Scanned();
        var ids = (await Suggestions(r)).Select(i => i.GetProperty("id").GetString()!).ToArray();

        await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }));
        await WaitEvent("clean.done");

        Assert.False(Assert.Single(_host.ConsentRequests).AsksPersonal);
        Assert.Empty(_s.Bin.Sent);
    }

    [Fact]
    public async Task Clean_StaleIds_AreRefusedBeforeAnyQuestion()
    {
        _s.Leftover(_s.Roaming, "Postman");
        var r = await Scanned();

        Assert.Equal("stale", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids = new[] { "nope" }, personalConfirmed = false }))));
        Assert.Empty(_host.ConsentRequests);
    }

    [Fact]
    public async Task NormalCopy_NeverAsks()
    {
        _s.Leftover(_s.Roaming, "Postman");
        var host = new FakeAppHost { IsElevated = false, Consent = _ => null };
        var r = await Scanned(host);
        var ids = (await Suggestions(r)).Select(i => i.GetProperty("id").GetString()!).ToArray();

        await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }));
        await WaitEvent("clean.done");
        Assert.True(Result(await r.HandleAsync(Req("suggestions.emptyRecycleBin", null))).GetProperty("emptied").GetBoolean());

        Assert.Empty(host.ConsentRequests);
        Assert.Single(_s.Bin.Sent);
    }

    [Fact]
    public async Task WindowFailure_FailsClosed()
    {
        _s.Leftover(_s.Roaming, "Postman");
        var r = await Scanned();
        var ids = (await Suggestions(r)).Select(i => i.GetProperty("id").GetString()!).ToArray();
        _host.Consent = _ => throw new InvalidOperationException("no window");

        Assert.Equal("not_confirmed", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))));
        Assert.Empty(_s.Bin.Sent);
    }

    [Fact]
    public async Task OneQuestionAtATime_ASecondRequestWhileOpenIsNotConfirmed()
    {
        _s.Leftover(_s.Roaming, "Postman");
        var r = await Scanned();
        var ids = (await Suggestions(r)).Select(i => i.GetProperty("id").GetString()!).ToArray();
        using var open = new ManualResetEventSlim();
        using var answer = new ManualResetEventSlim();
        _host.Consent = _ =>
        {
            open.Set();
            answer.Wait(TimeSpan.FromSeconds(10));
            return null;
        };

        var first = r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }));
        Assert.True(open.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal("not_confirmed", ErrCode(await r.HandleAsync(Req("suggestions.emptyRecycleBin", null))));
        answer.Set();

        Assert.Equal("not_confirmed", ErrCode(await first));
        Assert.Single(_host.ConsentRequests);
        Assert.Equal(0, _s.BinInfo.EmptyCalls);
    }

    // ---- suggestions.emptyRecycleBin ----

    [Fact]
    public async Task EmptyRecycleBin_Refused_DoesNotEmpty_AndAsksWithTheBinsSize()
    {
        var r = await Scanned();
        _host.Consent = _ => null;

        Assert.Equal("not_confirmed", ErrCode(await r.HandleAsync(Req("suggestions.emptyRecycleBin", null))));

        Assert.Equal(0, _s.BinInfo.EmptyCalls);
        var request = Assert.Single(_host.ConsentRequests);
        Assert.Equal(AdminActionKind.EmptyRecycleBin, request.Kind);
        Assert.Equal(_s.BinInfo.Bytes, request.TotalBytes);
        Assert.Equal(_s.BinInfo.Count, request.TotalCount);
    }

    // ---- apps.uninstall ----

    [Fact]
    public async Task Uninstall_Refused_StartsNothing()
    {
        _u.AddApp();
        var r = Router();
        var id = await AppId(r, "Discord");
        _host.Consent = _ => null;

        Assert.Equal("not_confirmed", ErrCode(await r.HandleAsync(Req("apps.uninstall", new { id, acknowledgedProtected = false }))));

        Assert.DoesNotContain(EventNames(), n => n.StartsWith("uninstall.", StringComparison.Ordinal));
        Assert.Empty(Result(await r.HandleAsync(Req("apps.list", null))).GetProperty("pending").EnumerateArray());
        var request = Assert.Single(_host.ConsentRequests);
        Assert.Equal(AdminActionKind.Uninstall, request.Kind);
        Assert.Equal("Discord", request.Subject);
        Assert.Null(request.ProtectedReason);
    }

    [Fact]
    public async Task Uninstall_Protected_NeedsTheWindowsAcknowledgementToo()
    {
        _u.AddApp("Node.js 20");
        var r = Router();
        var id = await AppId(r, "Node.js 20");
        _host.Consent = _ => new AdminConsentAnswer(true, false);

        Assert.Equal("not_acknowledged", ErrCode(await r.HandleAsync(Req("apps.uninstall", new { id, acknowledgedProtected = true }))));

        Assert.NotNull(Assert.Single(_host.ConsentRequests).ProtectedReason);
        Assert.DoesNotContain(EventNames(), n => n.StartsWith("uninstall.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Uninstall_NotAcknowledgedByThePage_IsRefusedWithoutAQuestion()
    {
        _u.AddApp("Node.js 20");
        var r = Router();

        Assert.Equal("not_acknowledged",
            ErrCode(await r.HandleAsync(Req("apps.uninstall", new { id = await AppId(r, "Node.js 20"), acknowledgedProtected = false }))));
        Assert.Empty(_host.ConsentRequests);
    }

    // ---- apps.cleanLeftovers ----

    [Fact]
    public async Task CleanLeftovers_Refused_KeepsTheFolder_ThenRunsOnYes()
    {
        var local = Path.Combine(_u.Env.LocalAppData, "Discord");
        _u.AddApp();
        var r = Router();
        var sessionId = Result(await r.HandleAsync(Req("apps.uninstall", new { id = await AppId(r, "Discord"), acknowledgedProtected = false })))
            .GetProperty("sessionId").GetString()!;
        Assert.Equal("Removed", (await WaitEvent("uninstall.done")).GetProperty("outcome").GetString());
        var own = Result(await r.HandleAsync(Req("apps.leftovers", new { sessionId }))).GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("location").GetString()!.Contains("Discord") && i.GetProperty("kind").GetString() == "Folder");
        var ids = new[] { own.GetProperty("id").GetString() };
        _host.Consent = _ => null;

        Assert.Equal("not_confirmed", ErrCode(await r.HandleAsync(Req("apps.cleanLeftovers", new { sessionId, ids, personalConfirmed = false }))));
        Assert.True(Directory.Exists(local));
        var request = _host.ConsentRequests[^1];
        Assert.Equal(AdminActionKind.CleanLeftovers, request.Kind);
        Assert.Equal("Discord", request.Subject);
        var row = Assert.Single(request.Items);
        Assert.Equal(own.GetProperty("location").GetString(), row.Location);
        Assert.Equal("Folder", row.Kind);

        _host.Consent = _ => new AdminConsentAnswer(false, false);
        Assert.Equal("none", ErrCode(await r.HandleAsync(Req("apps.cleanLeftovers", new { sessionId, ids, personalConfirmed = false }))));
        Assert.False(Directory.Exists(local));
    }
}
