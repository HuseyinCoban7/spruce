using PcCleaner.Core.Settings;

namespace PcCleaner.Core.Tests.Settings;

public class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-" + Guid.NewGuid());

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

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
}
