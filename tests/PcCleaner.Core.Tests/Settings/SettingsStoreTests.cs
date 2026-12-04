using PcCleaner.Core.Settings;

namespace PcCleaner.Core.Tests.Settings;

public class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-" + Guid.NewGuid());

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void InMemory_StartsFromDefaults_KeepsUpdatesWithoutAnyFile()
    {
        // R35: the elevated copy's choice when settings.json is a link: neither read nor written.
        var store = SettingsStore.InMemory();
        Assert.Equal(new AppSettings().StaleThresholdMonths, store.Load().StaleThresholdMonths);

        store.Update(s => s with { StaleThresholdMonths = 3 });

        Assert.Equal(3, store.Load().StaleThresholdMonths);
        Assert.Equal(3, store.LoadReadOnly().StaleThresholdMonths);
        Assert.False(store.LoadedFromCorruptFile);
        Assert.False(Directory.Exists(_dir));
    }

    // R35 follow-up: a linked settings.json is read once, so the user's protection list still applies; nothing is written.
    [Fact]
    public void InMemoryFrom_SeedsFromTheFile_ChangesStayInMemory()
    {
        Directory.CreateDirectory(_dir);
        var f = Path.Combine(_dir, "settings.json");
        const string json = """{"userProtectedPaths":["D:\\Projeler"],"staleThresholdMonths":9}""";
        File.WriteAllText(f, json);

        var store = SettingsStore.InMemoryFrom(f, out var seeded);

        Assert.True(seeded);
        Assert.Equal([@"D:\Projeler"], store.Load().UserProtectedPaths);
        Assert.Equal(9, store.LoadReadOnly().StaleThresholdMonths);
        store.Update(s => s with { StaleThresholdMonths = 3 });
        Assert.Equal(3, store.Load().StaleThresholdMonths);
        Assert.Equal([@"D:\Projeler"], store.Load().UserProtectedPaths);
        Assert.Equal(json, File.ReadAllText(f));
        Assert.Equal(["settings.json"], Directory.EnumerateFileSystemEntries(_dir).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("corrupt")]
    [InlineData("folder")]
    [InlineData("huge")]
    public void InMemoryFrom_Unreadable_DefaultsNotSeeded_FileUntouched(string kind)
    {
        Directory.CreateDirectory(_dir);
        var f = Path.Combine(_dir, "settings.json");
        if (kind == "corrupt") File.WriteAllText(f, "{ not json");
        if (kind == "folder") Directory.CreateDirectory(f);
        if (kind == "huge")
        {
            using var fs = new FileStream(f, FileMode.CreateNew);
            fs.SetLength(4 * 1024 * 1024 + 1);
        }
        var before = Directory.EnumerateFileSystemEntries(_dir).ToList();

        var store = SettingsStore.InMemoryFrom(f, out var seeded);

        Assert.False(seeded);
        Assert.Empty(store.Load().UserProtectedPaths);
        Assert.Equal(new AppSettings().StaleThresholdMonths, store.Load().StaleThresholdMonths);
        Assert.False(store.LoadedFromCorruptFile);
        store.Update(s => s with { StaleThresholdMonths = 2 });
        Assert.Equal(before, Directory.EnumerateFileSystemEntries(_dir).ToList());
    }

    [Fact]
    public void Load_OldFile_NewFieldsDefault()
    {
        Directory.CreateDirectory(_dir);
        var f = Path.Combine(_dir, "s.json");
        File.WriteAllText(f, """{"userProtectedPaths":["C:\\x"],"staleThresholdMonths":12}""");
        var s = new SettingsStore(f).Load();
        Assert.True(s.NotifyGrowth);
        Assert.Equal(10, s.GrowthThresholdGb);
        Assert.True(s.NotifyLowSpace);
        Assert.Equal(50, s.LowSpaceThresholdGb);
        Assert.True(s.NotifyUnusedApps);
        Assert.False(s.ScheduleOfferDismissed);
        Assert.Equal(12, s.StaleThresholdMonths);
    }

    [Fact]
    public void LoadReadOnly_CorruptFile_KeepsFileAndReturnsDefaults()
    {
        Directory.CreateDirectory(_dir);
        var f = Path.Combine(_dir, "s.json");
        File.WriteAllText(f, "{bozuk");
        var store = new SettingsStore(f);
        var s = store.LoadReadOnly();
        Assert.Equal(new AppSettings().StaleThresholdMonths, s.StaleThresholdMonths);
        Assert.Empty(s.UserProtectedPaths);
        Assert.Equal("{bozuk", File.ReadAllText(f));
        Assert.False(File.Exists(f + ".bad"));
        Assert.False(store.LoadedFromCorruptFile);
    }

    [Fact]
    public void LoadReadOnly_MissingFile_Defaults()
    {
        var f = Path.Combine(_dir, "s.json");
        var s = new SettingsStore(f).LoadReadOnly();
        Assert.Equal(new AppSettings().GrowthThresholdGb, s.GrowthThresholdGb);
        Assert.False(File.Exists(f));
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults() =>
        Assert.Empty(new SettingsStore(Path.Combine(_dir, "s.json")).Load().UserProtectedPaths);

    [Fact]
    public void Load_CorruptFile_ReturnsDefaults()
    {
        Directory.CreateDirectory(_dir);
        var f = Path.Combine(_dir, "s.json");
        File.WriteAllText(f, "{ not json");
        Assert.Empty(new SettingsStore(f).Load().UserProtectedPaths);
    }

    [Fact]
    public void Load_CorruptFile_IsRenamedToBad_OverwritingOldBackup_AndFlagged()
    {
        Directory.CreateDirectory(_dir);
        var f = Path.Combine(_dir, "settings.json");
        File.WriteAllText(f + ".bad", "older backup");
        File.WriteAllText(f, "{ not json");
        var store = new SettingsStore(f);
        Assert.False(store.LoadedFromCorruptFile);
        Assert.Empty(store.Load().UserProtectedPaths);
        Assert.True(store.LoadedFromCorruptFile);
        Assert.False(File.Exists(f));
        Assert.Equal("{ not json", File.ReadAllText(Path.Combine(_dir, "settings.json.bad")));
    }

    [Fact]
    public void Load_ValidOrMissingFile_IsNotFlagged()
    {
        var f = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(f);
        store.Load();
        Assert.False(store.LoadedFromCorruptFile);
        store.Save(new AppSettings { UserProtectedPaths = { @"C:\A" } });
        store.Load();
        Assert.False(store.LoadedFromCorruptFile);
        Assert.False(File.Exists(f + ".bad"));
    }

    [Fact]
    public void Save_CreatesDirectory_RoundTrips_AndLeavesNoTempFiles()
    {
        var f = Path.Combine(_dir, "sub", "s.json");
        var store = new SettingsStore(f);
        store.Save(new AppSettings { UserProtectedPaths = { @"C:\A" } });
        store.Save(new AppSettings { UserProtectedPaths = { @"C:\A", @"C:\B" } });
        Assert.Equal([@"C:\A", @"C:\B"], store.Load().UserProtectedPaths);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(f)!));
    }

    [Fact]
    public void Load_OldFileWithoutThreshold_DefaultsToSix()
    {
        Directory.CreateDirectory(_dir);
        var f = Path.Combine(_dir, "s.json");
        File.WriteAllText(f, "{\"userProtectedPaths\":[\"C:\\\\Keep\"]}");
        var s = new SettingsStore(f).Load();
        Assert.Equal(6, s.StaleThresholdMonths);
        Assert.Equal([@"C:\Keep"], s.UserProtectedPaths);
    }

    [Fact]
    public void Update_PreservesOtherFields()
    {
        var store = new SettingsStore(Path.Combine(_dir, "s.json"));
        store.Update(c => c with { UserProtectedPaths = [@"C:\Keep"] });
        store.Update(c => c with { StaleThresholdMonths = 24 });
        var s = store.Load();
        Assert.Equal(24, s.StaleThresholdMonths);
        Assert.Equal([@"C:\Keep"], s.UserProtectedPaths);
    }

    [Fact]
    public void Update_WhenFileIsLocked_Throws_AndKeepsTheProtectionList()
    {
        var f = Path.Combine(_dir, "s.json");
        var store = new SettingsStore(f);
        store.Update(c => c with { UserProtectedPaths = [@"C:\Keep"] });
        var before = File.ReadAllText(f);

        AppSettings? seen = null;
        using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => store.Update(c => { seen = c; return c with { StaleThresholdMonths = 24 }; }));

        Assert.Null(seen);   // the change never ran on made-up defaults
        Assert.Equal(before, File.ReadAllText(f));
        Assert.Equal([@"C:\Keep"], store.Load().UserProtectedPaths);
        Assert.False(store.LoadedFromCorruptFile);
    }

    [Fact]
    public void Update_MissingFile_StartsFromDefaults()
    {
        var store = new SettingsStore(Path.Combine(_dir, "s.json"));
        store.Update(c => c with { StaleThresholdMonths = 12 });
        var s = store.Load();
        Assert.Equal(12, s.StaleThresholdMonths);
        Assert.Empty(s.UserProtectedPaths);
    }
}
