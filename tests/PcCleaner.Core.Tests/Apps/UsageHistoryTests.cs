using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public sealed class UsageHistoryTests : IDisposable
{
    private static readonly Guid ProgramFilesGuid = Guid.Parse("6D809377-6AF0-444B-8957-A3773F02200E");
    private readonly TestRegistryKey _reg = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-usage-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _reg.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static string Rot13(string s) => new(s.Select(c =>
        c is >= 'a' and <= 'z' ? (char)('a' + (c - 'a' + 13) % 26)
        : c is >= 'A' and <= 'Z' ? (char)('A' + (c - 'A' + 13) % 26) : c).ToArray());

    private static byte[] Data(DateTime utc, int length = 72)
    {
        var b = new byte[length];
        BitConverter.GetBytes(utc.ToFileTimeUtc()).CopyTo(b, 60);
        return b;
    }

    private void Put(string guid, string plainName, byte[] data)
    {
        using var count = _reg.Key.CreateSubKey(guid + @"\Count");
        count.SetValue(Rot13(plainName), data, RegistryValueKind.Binary);
    }

    private UserAssistReader Reader(IShortcutReader? shortcuts = null) =>
        new(() => _reg.Key, shortcuts ?? new FakeShortcuts(),
            new Dictionary<Guid, string>
            {
                [ProgramFilesGuid] = @"C:\Program Files",
                [Guid.Parse("F1B32785-6FBA-4FCF-9D55-7B8E7F157091")] = @"C:\Users\u\AppData\Local",
            });

    private sealed class FakeShortcuts(params (string Lnk, string Target)[] map) : IShortcutReader
    {
        public string? TargetOf(string lnkPath) => map.FirstOrDefault(m => m.Lnk == lnkPath).Target;
    }

    [Fact]
    public void UserAssist_DecodesRot13AndFiletime()
    {
        Put("{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}", @"C:\X\Discord.exe", Data(new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc)));
        var d = Reader().LastRunByPath();
        Assert.Equal(new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc), d[@"c:\x\discord.exe"]);
    }

    [Fact]
    public void UserAssist_KnownFolderGuidPrefix_Expanded()
    {
        Put("{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}", @"{6D809377-6AF0-444B-8957-A3773F02200E}\Foo\foo.exe", Data(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Contains(@"C:\Program Files\Foo\foo.exe", Reader().LastRunByPath().Keys);
    }

    [Fact]
    public void UserAssist_ShortcutEntry_ResolvedToTarget()
    {
        Put("{F4E57C4B-2036-45F0-A9AB-443BCFE33D9F}", @"C:\Menu\Foo.lnk", Data(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc)));
        var d = Reader(new FakeShortcuts((@"C:\Menu\Foo.lnk", @"C:\Foo\foo.exe"))).LastRunByPath();
        Assert.Equal(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), d[@"C:\Foo\foo.exe"]);
        Assert.DoesNotContain(@"C:\Menu\Foo.lnk", d.Keys);
    }

    [Fact]
    public void UserAssist_ShortValue_Skipped()
    {
        Put("{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}", @"C:\X\Short.exe", new byte[16]);
        Assert.Empty(Reader().LastRunByPath());
    }

    [Fact]
    public void Prefetch_MapsExeName()
    {
        Directory.CreateDirectory(_dir);
        var pf = Path.Combine(_dir, "DISCORD.EXE-1A2B3C4D.pf");
        File.WriteAllText(pf, "x");
        var when = new DateTime(2026, 4, 2, 10, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(pf, when);
        File.WriteAllText(Path.Combine(_dir, "readme.txt"), "x");

        var map = new PrefetchReader(_dir).LastRunByExeName();
        Assert.Equal(when, map["DISCORD.EXE"]);
        Assert.Single(map);
        Assert.Empty(new PrefetchReader(Path.Combine(_dir, "nope")).LastRunByExeName());
    }

    private sealed class FakeUsage(Dictionary<string, DateTime> d) : IUsageSource
    {
        public IReadOnlyDictionary<string, DateTime> LastRunByPath() => d;
    }

    [Fact]
    public void Resolve_TakesNewest()
    {
        var folder = @"C:\Apps\Foo";
        var ua = new FakeUsage(new(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\Apps\Foo\discord.exe"] = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            [@"C:\Other\newer.exe"] = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
        });
        Directory.CreateDirectory(_dir);
        var pf = Path.Combine(_dir, "DISCORD.EXE-AAAA1111.pf");
        File.WriteAllText(pf, "x");
        File.SetLastWriteTimeUtc(pf, new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));
        var exes = new[] { @"C:\Apps\Foo\discord.exe", @"C:\Other\newer.exe" };

        Assert.Equal(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
            new LastUsedResolver(ua, new PrefetchReader(_dir)).Resolve(folder, exes));
        // UserAssist only, outside-folder exe ignored.
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new LastUsedResolver(ua, null).Resolve(folder, exes));
        Assert.Null(new LastUsedResolver(new FakeUsage(new()), null).Resolve(folder, exes));
        Assert.Null(new LastUsedResolver(ua, null).Resolve(null, exes));
    }

    [Fact]
    public void UserAssist_LocalAppDataPrefix_Expanded()
    {
        Put("{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}", @"{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}\Discord\Update.exe", Data(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Contains(@"C:\Users\u\AppData\Local\Discord\Update.exe", Reader().LastRunByPath().Keys);
    }

    [Fact]
    public void UserAssist_ZeroFiletime_And_UnknownGuid_Skipped()
    {
        Put("{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}", @"C:\X\Zero.exe", Data(DateTime.FromFileTimeUtc(0)));
        Put("{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}", @"{11111111-2222-3333-4444-555555555555}\Foo\foo.exe", Data(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Empty(Reader().LastRunByPath());
    }

    private sealed class CountingUsage(Dictionary<string, DateTime> d) : IUsageSource
    {
        public int Calls;
        public IReadOnlyDictionary<string, DateTime> LastRunByPath() { Calls++; return d; }
    }

    [Fact]
    public void Resolve_ReadsSourcesOnce()
    {
        var ua = new CountingUsage(new(StringComparer.OrdinalIgnoreCase) { [@"C:\Apps\Foo\a.exe"] = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) });
        var r = new LastUsedResolver(ua, null);
        for (var i = 0; i < 3; i++) r.Resolve(@"C:\Apps\Foo", new[] { @"C:\Apps\Foo\a.exe" });
        Assert.Equal(1, ua.Calls);
    }

    [Fact]
    public void Resolve_IgnoresOutsideAndSiblingPrefix_NormalisesLookup()
    {
        Directory.CreateDirectory(_dir);
        var pf = Path.Combine(_dir, "OUT.EXE-AAAA1111.pf");
        File.WriteAllText(pf, "x");
        File.SetLastWriteTimeUtc(pf, new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc));
        var ua = new FakeUsage(new(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\Apps\FooBar\x.exe"] = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc),
            [@"C:\Apps\Foo\a.exe"] = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        });
        var r = new LastUsedResolver(ua, new PrefetchReader(_dir));
        var exes = new[] { @"C:\Apps\Foo\sub\..\a.exe", @"C:\Apps\FooBar\x.exe", @"C:\Elsewhere\out.exe" };
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), r.Resolve(@"C:\Apps\Foo", exes));
    }
}
