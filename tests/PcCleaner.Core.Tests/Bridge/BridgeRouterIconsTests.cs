using System.Text.Json;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Bridge;

public class BridgeRouterIconsTests : IDisposable
{
    private const string DiscordExe = @"C:\x\Discord.exe";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 7];

    private readonly SuggestionRig _s = new();
    private readonly UninstallRig _u = new();

    public void Dispose()
    {
        _s.Dispose();
        _u.Dispose();
    }

    private sealed class FixedExtractor : IIconExtractor
    {
        public int Calls;
        public byte[]? ExtractPng(IconSource source, int size)
        {
            Interlocked.Increment(ref Calls);
            return source.Path == DiscordExe ? Png : null;
        }
    }

    private BridgeRouter Router(bool withApps = true, bool withIcons = true)
    {
        var engine = _s.Engine();
        var scan = _s.Scan();
        var store = new SettingsStore(Path.Combine(_s.Tree.Root, "router-settings.json"));
        var personal = new PersonalDataClassifier(_s.Env);
        var icons = new AppIconService(_u.P("IkonOnbellegi"), new FixedExtractor(), () => false, () => DateTime.UtcNow,
            _ => DriveType.Fixed, s => s, _ => null, _ => [],
            p => p == DiscordExe || p == @"C:\x\Slack.exe" ? (1000, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)) : null);
        return new BridgeRouter(new DiskMapService(), new DiskActions(_s.Protection, personal, _s.Bin), _s.Protection, personal,
            new FakeAppHost(), () => new TreeScanner(scan), settings: store, suggestions: () => engine,
            apps: withApps ? _u.Service() : null, icons: withIcons ? icons : null);
    }

    private void AddApp(string name, string? displayIcon)
    {
        var e = _u.AddApp(name);
        _u.Inventory.Remove(e.Key);
        _u.Inventory.Add(e with { DisplayIcon = displayIcon });
    }

    private static string Req(string method, object? p) => JsonSerializer.Serialize(new { id = "1", method, @params = p });
    private static string Raw(string paramsJson) => $$"""{"id":"1","method":"apps.icons","params":{{paramsJson}}}""";
    private static string? ErrCode(string json) =>
        JsonDocument.Parse(json).RootElement.TryGetProperty("error", out var e) ? e.GetProperty("code").GetString() : null;
    private static JsonElement Result(string json) => JsonDocument.Parse(json).RootElement.GetProperty("result").Clone();

    [Fact]
    public async Task Icons_ReturnsDataUrisForCurrentGeneration()
    {
        AddApp("Discord", "\"" + DiscordExe + "\",0");
        AddApp("Slack", @"C:\x\Slack.exe,0");   // extractor cannot read it: no entry
        AddApp("Notes", null);                   // no source at all: no entry
        var r = Router();
        var list = Result(await r.HandleAsync(Req("apps.list", null)));
        var generation = list.GetProperty("generation").GetInt32();
        var discordId = list.GetProperty("apps").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "Discord").GetProperty("id").GetString()!;

        var reply = await r.HandleAsync(Req("apps.icons", new { generation }));
        Assert.Null(ErrCode(reply));
        var icons = Result(reply).GetProperty("icons");
        var entries = icons.EnumerateObject().ToList();
        Assert.Equal([discordId], entries.Select(e => e.Name));
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(Png), entries[0].Value.GetString());
    }

    [Fact]
    public async Task Icons_StaleGeneration()
    {
        AddApp("Discord", DiscordExe);
        var r = Router();
        // The catalog has never been loaded: nothing is current.
        Assert.Equal("stale", ErrCode(await r.HandleAsync(Req("apps.icons", new { generation = 1 }))));
        var generation = Result(await r.HandleAsync(Req("apps.list", null))).GetProperty("generation").GetInt32();
        Assert.Equal("stale", ErrCode(await r.HandleAsync(Req("apps.icons", new { generation = generation + 1 }))));
        await r.HandleAsync(Req("apps.list", null));
        Assert.Equal("stale", ErrCode(await r.HandleAsync(Req("apps.icons", new { generation }))));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"generation":"1"}""")]
    [InlineData("""{"generation":1.5}""")]
    [InlineData("""{"generation":null}""")]
    [InlineData("""{"generation":1,"extra":true}""")]
    [InlineData("[]")]
    public async Task Icons_BadParams(string paramsJson)
    {
        var r = Router();
        await r.HandleAsync(Req("apps.list", null));
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Raw(paramsJson))));
    }

    [Fact]
    public async Task Icons_MissingParams_BadRequest()
    {
        Assert.Equal("bad_request", ErrCode(await Router().HandleAsync("""{"id":"1","method":"apps.icons"}""")));
    }

    [Fact]
    public async Task Icons_NotConfigured_Internal()
    {
        Assert.Equal("internal", ErrCode(await Router(withIcons: false).HandleAsync(Req("apps.icons", new { generation = 1 }))));
        Assert.Equal("internal", ErrCode(await Router(withApps: false).HandleAsync(Req("apps.icons", new { generation = 1 }))));
    }
}
