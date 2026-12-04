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

    private const string ExeGuid = "{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}";
    private const string LnkGuid = "{F4E57C4B-2036-45F0-A9AB-443BCFE33D9F}";
    private static readonly Guid UserPinnedGuid = Guid.Parse("9E3995AB-1F9C-4F13-B827-48B24B6C7174");
    private static readonly Guid ProgramsGuid = Guid.Parse("A77F5D77-2E2B-44C3-A6A2-ABA601054A51");
    private static readonly Guid CommonProgramsGuid = Guid.Parse("0139D44E-6AFE-49F2-8690-3DAFCAE6FFB8");
    private const string UserPinned = @"C:\Users\u\AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\User Pinned";
    private const string Programs = @"C:\Users\u\AppData\Roaming\Microsoft\Windows\Start Menu\Programs";
    private const string CommonPrograms = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs";

    /// <summary>Shortcut folders as listed by the reader: folder → .lnk files (nothing real is listed).</summary>
    private readonly Dictionary<string, string[]> _lnkFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _listed = [];

    private UserAssistReader Reader(IShortcutReader? shortcuts = null) =>
        new(() => _reg.Key, shortcuts ?? new FakeShortcuts(),
            new Dictionary<Guid, string>
            {
                [ProgramFilesGuid] = @"C:\Program Files",
                [Guid.Parse("F1B32785-6FBA-4FCF-9D55-7B8E7F157091")] = @"C:\Users\u\AppData\Local",
                [UserPinnedGuid] = UserPinned,
                [ProgramsGuid] = Programs,
                [CommonProgramsGuid] = CommonPrograms,
            },
            folder =>
            {
                _listed.Add(folder);
                return _lnkFiles.GetValueOrDefault(folder) ?? [];
            });

    private sealed class FakeShortcuts(params (string Lnk, string Target)[] map) : IShortcutReader
    {
        public Dictionary<string, string> AppIds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string? TargetOf(string lnkPath) => map.FirstOrDefault(m => m.Lnk == lnkPath).Target;
        public string? AppIdOf(string lnkPath) => AppIds.GetValueOrDefault(lnkPath);
    }

    private static DateTime Utc(int y, int m, int d) => new(y, m, d, 0, 0, 0, DateTimeKind.Utc);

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

    private sealed class FakeUsage(Dictionary<string, DateTime> d, Dictionary<string, DateTime>? aumids = null) : IUsageSource
    {
        public IReadOnlyDictionary<string, DateTime> LastRunByPath() => d;
        public IReadOnlyDictionary<string, DateTime> LastByAumid() => aumids ?? new Dictionary<string, DateTime>();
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
            new LastUsedResolver(ua, new PrefetchReader(_dir), _ => true).Resolve(folder, exes));
        // UserAssist only, outside-folder exe ignored.
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new LastUsedResolver(ua, null, _ => true).Resolve(folder, exes));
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
        public int AumidCalls;
        public IReadOnlyDictionary<string, DateTime> LastRunByPath() { Calls++; return d; }
        public IReadOnlyDictionary<string, DateTime> LastByAumid() { AumidCalls++; return new Dictionary<string, DateTime>(); }
    }

    [Fact]
    public void Resolve_ReadsSourcesOnce()
    {
        var ua = new CountingUsage(new(StringComparer.OrdinalIgnoreCase) { [@"C:\Apps\Foo\a.exe"] = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) });
        var r = new LastUsedResolver(ua, null);
        for (var i = 0; i < 3; i++)
        {
            r.Resolve(@"C:\Apps\Foo", new[] { @"C:\Apps\Foo\a.exe" });
            r.ForPackageFamily("Fam_abc");
        }
        Assert.Equal(1, ua.Calls);
        Assert.Equal(1, ua.AumidCalls);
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
        var r = new LastUsedResolver(ua, new PrefetchReader(_dir), _ => true);
        var exes = new[] { @"C:\Apps\Foo\sub\..\a.exe", @"C:\Apps\FooBar\x.exe", @"C:\Elsewhere\out.exe" };
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), r.Resolve(@"C:\Apps\Foo", exes));
    }

    [Fact]
    public void KnownFolders_IncludeShortcutFolders()
    {
        // Taskbar pins and Start menu shortcuts are recorded under these folders' ids.
        Assert.Contains(UserPinnedGuid, UserAssistReader.KnownFolderIds);
        Assert.Contains(ProgramsGuid, UserAssistReader.KnownFolderIds);
        Assert.Contains(CommonProgramsGuid, UserAssistReader.KnownFolderIds);
    }

    [Fact]
    public void UserAssist_TaskbarPinnedShortcut_Resolved()
    {
        Put(LnkGuid, @"{9E3995AB-1F9C-4F13-B827-48B24B6C7174}\TaskBar\Steam.lnk", Data(Utc(2026, 11, 30)));
        Put(LnkGuid, @"{A77F5D77-2E2B-44C3-A6A2-ABA601054A51}\Discord Inc\Discord.lnk", Data(Utc(2026, 11, 24)));
        var shortcuts = new FakeShortcuts(
            (UserPinned + @"\TaskBar\Steam.lnk", @"C:\Program Files (x86)\Steam\steam.exe"),
            (Programs + @"\Discord Inc\Discord.lnk", @"C:\Users\u\AppData\Local\Discord\Update.exe"));

        var d = Reader(shortcuts).LastRunByPath();

        Assert.Equal(Utc(2026, 11, 30), d[@"C:\Program Files (x86)\Steam\steam.exe"]);
        Assert.Equal(Utc(2026, 11, 24), d[@"C:\Users\u\AppData\Local\Discord\Update.exe"]);
    }

    [Fact]
    public void UserAssist_AumidEntry_MapsToStoreFamily()
    {
        Put(ExeGuid, "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", Data(Utc(2026, 12, 1)));
        Put(ExeGuid, "Microsoft.WindowsCalculator_8wekyb3d8bbwe!Other", Data(Utc(2026, 10, 1)));
        Put(ExeGuid, "Microsoft.WindowsCalculatorPro_8wekyb3d8bbwe!App", Data(Utc(2026, 12, 2)));
        Put(ExeGuid, "UEME_CTLSESSION", Data(Utc(2026, 12, 2)));

        var reader = Reader();
        var aumids = reader.LastByAumid();
        Assert.Equal(Utc(2026, 12, 1), aumids["microsoft.windowscalculator_8wekyb3d8bbwe!app"]);
        Assert.DoesNotContain("UEME_CTLSESSION", aumids.Keys);
        // An app id is no path: never in the path map.
        Assert.Empty(reader.LastRunByPath());

        var r = new LastUsedResolver(reader, null);
        // The newest of the family's apps; another family sharing a prefix does not count.
        Assert.Equal(Utc(2026, 12, 1), r.ForPackageFamily("Microsoft.WindowsCalculator_8wekyb3d8bbwe"));
        Assert.Equal(Utc(2026, 12, 1), r.ForPackageFamily("MICROSOFT.WINDOWSCALCULATOR_8WEKYB3D8BBWE"));
        Assert.Null(r.ForPackageFamily("Microsoft.WindowsCalc"));
        Assert.Null(r.ForPackageFamily(null));
    }

    [Fact]
    public void UserAssist_AumidEntry_MapsToShortcutWithThatAppId()
    {
        // Chrome and Discord record their runs under the app id their Start menu shortcut carries.
        Put(ExeGuid, "Chrome", Data(Utc(2026, 12, 3)));
        Put(ExeGuid, "com.squirrel.Discord.Discord", Data(Utc(2026, 11, 24)));
        Put(ExeGuid, "Microsoft.AutoGenerated.{99A2C15A-D735-1A5A-6FC3-B485FC2E0FEA}", Data(Utc(2026, 12, 1)));
        _lnkFiles[CommonPrograms] = [CommonPrograms + @"\Google Chrome.lnk", CommonPrograms + @"\Other.lnk"];
        _lnkFiles[Programs] = [Programs + @"\Discord Inc\Discord.lnk"];
        _lnkFiles[UserPinned] = [UserPinned + @"\TaskBar\Chrome.lnk"];
        var shortcuts = new FakeShortcuts(
            (CommonPrograms + @"\Google Chrome.lnk", @"C:\Program Files\Google\Chrome\Application\chrome.exe"),
            (CommonPrograms + @"\Other.lnk", @"C:\Other\other.exe"),
            (Programs + @"\Discord Inc\Discord.lnk", @"C:\Users\u\AppData\Local\Discord\Update.exe"),
            (UserPinned + @"\TaskBar\Chrome.lnk", @"C:\Elsewhere\chrome.exe"));
        shortcuts.AppIds[CommonPrograms + @"\Google Chrome.lnk"] = "Chrome";
        shortcuts.AppIds[Programs + @"\Discord Inc\Discord.lnk"] = "com.squirrel.Discord.Discord";
        shortcuts.AppIds[UserPinned + @"\TaskBar\Chrome.lnk"] = "Chrome";

        var d = Reader(shortcuts).LastRunByPath();

        Assert.Equal(Utc(2026, 12, 3), d[@"C:\Program Files\Google\Chrome\Application\chrome.exe"]);
        Assert.Equal(Utc(2026, 11, 24), d[@"C:\Users\u\AppData\Local\Discord\Update.exe"]);
        // Same app id on two shortcuts: the first folder's (Start menu before taskbar) wins; no shortcut, no path.
        Assert.DoesNotContain(@"C:\Elsewhere\chrome.exe", d.Keys);
        Assert.DoesNotContain(@"C:\Other\other.exe", d.Keys);
        Assert.Equal(2, d.Count);
    }

    [Fact]
    public void UserAssist_NoAppIdEntries_ShortcutFoldersNotListed()
    {
        Put(ExeGuid, @"C:\X\Discord.exe", Data(Utc(2026, 5, 1)));
        Reader().LastRunByPath();
        Assert.Empty(_listed);
    }

    [Fact]
    public void Resolve_TakesNewestOfSources()
    {
        var folder = @"C:\Apps\Foo";
        var exes = new[] { @"C:\Apps\Foo\foo.exe" };
        var ua = new FakeUsage(new(StringComparer.OrdinalIgnoreCase) { [@"C:\Apps\Foo\foo.exe"] = Utc(2024, 7, 28) });
        var r = new LastUsedResolver(ua, null, _ => true, () => Utc(2026, 12, 3));

        // Steam's LastPlayed is newer than the exe's own run.
        Assert.Equal(Utc(2026, 12, 2), r.Resolve(folder, exes, Utc(2026, 12, 2)));
        // The exe's run is newer than the extra date.
        Assert.Equal(Utc(2024, 7, 28), r.Resolve(folder, exes, Utc(2023, 1, 1)));
        // The extra date stands alone without a folder or exes.
        Assert.Equal(Utc(2026, 12, 2), r.Resolve(null, [], Utc(2026, 12, 2)));
        Assert.Null(r.Resolve(null, [], null));
    }

    [Fact]
    public void Resolve_IgnoresDateFromMissingExe()
    {
        Directory.CreateDirectory(_dir);
        var pf = Path.Combine(_dir, "GONE.EXE-AAAA1111.pf");
        File.WriteAllText(pf, "x");
        File.SetLastWriteTimeUtc(pf, Utc(2026, 9, 1));
        var folder = @"C:\Apps\Foo";
        var ua = new FakeUsage(new(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\Apps\Foo\gone.exe"] = Utc(2026, 8, 1),
            [@"C:\Apps\Foo\here.exe"] = Utc(2026, 1, 1),
        });
        var r = new LastUsedResolver(ua, new PrefetchReader(_dir), p => !p.EndsWith("gone.exe", StringComparison.OrdinalIgnoreCase),
            () => Utc(2026, 12, 3));

        Assert.Equal(Utc(2026, 1, 1), r.Resolve(folder, [@"C:\Apps\Foo\gone.exe", @"C:\Apps\Foo\here.exe"]));
        Assert.Null(r.Resolve(folder, [@"C:\Apps\Foo\gone.exe"]));
    }

    [Fact]
    public void Resolve_CapsFutureDatesAtNow()
    {
        // R35: a date ahead of the clock (skew or a forged value) counts as now; dropping it could make an app in use look unused.
        var now = Utc(2026, 12, 3);
        var folder = @"C:\Apps\Foo";
        var ua = new FakeUsage(new(StringComparer.OrdinalIgnoreCase)
            {
                [@"C:\Apps\Foo\a.exe"] = now.AddDays(400),
                [@"C:\Apps\Foo\b.exe"] = Utc(2026, 6, 1),
            },
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["Fam_abc!App"] = now.AddYears(5), ["Fam_abc!Two"] = Utc(2026, 2, 1),
                ["Old_xyz!App"] = Utc(2026, 3, 1),
            });
        var r = new LastUsedResolver(ua, null, _ => true, () => now);

        Assert.Equal(now, r.Resolve(folder, [@"C:\Apps\Foo\a.exe", @"C:\Apps\Foo\b.exe"]));
        Assert.Equal(now, r.Resolve(folder, [@"C:\Apps\Foo\b.exe"], now.AddDays(3)));
        Assert.Equal(now, r.Resolve(folder, [@"C:\Apps\Foo\b.exe"], now.AddHours(20)));
        Assert.Equal(now, r.Resolve(null, [], now.AddYears(1)));
        Assert.Equal(Utc(2026, 6, 1), r.Resolve(folder, [@"C:\Apps\Foo\b.exe"], Utc(2026, 1, 1)));
        Assert.Equal(now, r.ForPackageFamily("Fam_abc"));
        Assert.Equal(Utc(2026, 3, 1), r.ForPackageFamily("Old_xyz"));
    }
}
