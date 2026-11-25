using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Suggestions;

public class CacheDetectorTests
{
    private static readonly DateTime Now = DateTime.UtcNow;

    private static CacheRoot RootOf(CacheSandbox s, ReasonCode reason) => s.Locations().Roots().Single(r => r.Reason == reason);

    private static string[] Names(IEnumerable<CacheEntry> entries, string root) =>
        entries.Select(e => Path.GetRelativePath(root, e.Path)).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    [Fact]
    public void Temp_OnlyEntriesOlderThan7Days()
    {
        using var s = new CacheSandbox();
        var old = Now.AddDays(-10);
        s.File(@"temp\old.tmp", 100, old);
        s.File(@"temp\new.tmp", 100, Now.AddDays(-1));
        s.Tree.File(@"temp\read-recently.tmp", 100, old, Now.AddDays(-2));
        s.File(@"temp\olddir\a.bin", 200, old);
        s.File(@"temp\olddir\sub\b.bin", 300, old);
        s.Age(@"temp\olddir\sub", old);
        s.Age(@"temp\olddir", old);
        s.File(@"temp\mixed\a.bin", 200, old);
        s.File(@"temp\mixed\deep\fresh.bin", 1, Now.AddDays(-3));
        s.Age(@"temp\mixed\deep", old);
        s.Age(@"temp\mixed", old);
        s.Dir(@"temp\olddir-recently-written");
        s.File(@"temp\olddir-recently-written\a.bin", 1, old); // directory write time stays "now"

        var detector = new CacheDetector(s.Locations(), s.Protection());
        var entries = detector.Entries(RootOf(s, ReasonCode.TempOld), Now);

        Assert.Equal(["old.tmp", "olddir"], Names(entries, s.TempDir));
        var dir = entries.Single(e => e.Path.EndsWith("olddir"));
        Assert.Equal(500, dir.SizeBytes);
        Assert.Equal(old, dir.LastUsedUtc, TimeSpan.FromSeconds(2));
        Assert.Equal(100, entries.Single(e => e.Path.EndsWith("old.tmp")).SizeBytes);
    }

    [Fact]
    public void Temp_EntryHoldingProjectOrEnvironmentMarker_IsNotAnEntry()
    {
        // I3 / R22: Temp entries are deleted permanently, so a project kept in %TEMP% must never be one.
        using var s = new CacheSandbox();
        var old = Now.AddDays(-10);
        s.File(@"temp\proto\.git\HEAD", 10, old);                 // %TEMP%\proto\.git, untouched for 10 days
        s.File(@"temp\proto\src\main.c", 10, old);
        s.Age(@"temp\proto\.git", old);
        s.Age(@"temp\proto\src", old);
        s.Age(@"temp\proto", old);
        s.File(@"temp\web\deep\app\package.json", 10, old);       // marker three levels down
        s.Age(@"temp\web\deep\app", old);
        s.Age(@"temp\web\deep", old);
        s.Age(@"temp\web", old);
        s.File(@"temp\env\pyvenv.cfg", 10, old);                  // environment marker
        s.Age(@"temp\env", old);
        s.File(@"temp\fine\a.bin", 10, old);
        s.Age(@"temp\fine", old);

        var entries = new CacheDetector(s.Locations(), s.Protection()).Entries(RootOf(s, ReasonCode.TempOld), Now);

        Assert.Equal(["fine"], Names(entries, s.TempDir));
    }

    [Fact]
    public void Temp_MarkerDirectlyInTempRoot_NoEntriesAtAll()
    {
        using var s = new CacheSandbox();
        var old = Now.AddDays(-10);
        s.File(@"temp\old.tmp", 10, old);
        s.File(@"temp\package.json", 10, old); // the Temp folder itself looks like a project: touch nothing

        Assert.Empty(new CacheDetector(s.Locations(), s.Protection()).Entries(RootOf(s, ReasonCode.TempOld), Now));
    }

    [Fact]
    public void Temp_DoesNotDescendIntoJunction()
    {
        using var s = new CacheSandbox();
        var old = Now.AddDays(-10);
        s.File(@"outside\big.bin", 5000, Now);       // new and big: must neither count nor make the entry "used"
        s.File(@"temp\olddir\a.bin", 10, old);
        s.Tree.Junction(@"temp\olddir\link", "outside");
        s.Age(@"temp\olddir", old);

        var entries = new CacheDetector(s.Locations(), s.Protection()).Entries(RootOf(s, ReasonCode.TempOld), Now);

        var e = Assert.Single(entries);
        Assert.Equal(10, e.SizeBytes);
    }

    [Fact]
    public void Temp_UnreadableSubtree_IsNotAnEntry()
    {
        using var s = new CacheSandbox();
        var old = Now.AddDays(-10);
        s.File(@"temp\locked\inner\a.bin", 10, old);
        s.Age(@"temp\locked\inner", old);
        s.Age(@"temp\locked", old);
        s.File(@"temp\fine\a.bin", 10, old);
        s.Age(@"temp\fine", old);
        s.Tree.DenyList(@"temp\locked\inner");

        var entries = new CacheDetector(s.Locations(), s.Protection()).Entries(RootOf(s, ReasonCode.TempOld), Now);

        Assert.Equal(["fine"], Names(entries, s.TempDir));
    }

    [Fact]
    public void Temp_ProtectedEntries_AreNotEntries()
    {
        using var s = new CacheSandbox();
        var old = Now.AddDays(-10);
        s.File(@"temp\keep.tmp", 10, old);
        s.File(@"temp\holder\inner\x.bin", 10, old);
        s.Age(@"temp\holder\inner", old);
        s.Age(@"temp\holder", old);
        s.File(@"temp\free.tmp", 10, old);

        var protection = s.Protection(Path.Combine(s.TempDir, "keep.tmp"), Path.Combine(s.TempDir, @"holder\inner"));
        var entries = new CacheDetector(s.Locations(), protection).Entries(RootOf(s, ReasonCode.TempOld), Now);

        Assert.Equal(["free.tmp"], Names(entries, s.TempDir));
    }

    [Fact]
    public void Npm_AllChildren_NoAgeLimit()
    {
        using var s = new CacheSandbox();
        s.File(@"local\npm-cache\_cacache\index\a", 100, Now);
        s.File(@"local\npm-cache\_logs\x.log", 5, Now.AddDays(-1));

        var entries = new CacheDetector(s.Locations(), s.Protection()).Entries(RootOf(s, ReasonCode.NpmCache), Now);

        Assert.Equal(["_cacache", "_logs"], Names(entries, Path.Combine(s.Local, "npm-cache")));
        Assert.Equal(100, entries.Single(e => e.Path.EndsWith("_cacache")).SizeBytes);
    }

    [Fact]
    public void Gradle_DistOlderThan90Days_IsEntry_NewerIsNot()
    {
        using var s = new CacheSandbox();
        var old = Now.AddDays(-100);
        s.File(@"profile\.gradle\wrapper\dists\gradle-7.0-bin\abc\gradle-7.0.zip", 1000, old);
        s.Age(@"profile\.gradle\wrapper\dists\gradle-7.0-bin\abc", old);
        s.Age(@"profile\.gradle\wrapper\dists\gradle-7.0-bin", old);
        s.File(@"profile\.gradle\wrapper\dists\gradle-8.5-bin\def\gradle-8.5.zip", 1000, Now.AddDays(-30));
        s.Age(@"profile\.gradle\wrapper\dists\gradle-8.5-bin\def", old);
        s.Age(@"profile\.gradle\wrapper\dists\gradle-8.5-bin", old);

        var root = RootOf(s, ReasonCode.GradleDistUnused);
        var entries = new CacheDetector(s.Locations(), s.Protection()).Entries(root, Now);

        Assert.Equal(["gradle-7.0-bin"], Names(entries, root.Path));
        Assert.Equal(1000, entries[0].SizeBytes);
    }

    [Fact]
    public void Gradle_ModuleGroupOlderThan90Days_IsEntry()
    {
        using var s = new CacheSandbox();
        var old = Now.AddDays(-100);
        s.File(@"profile\.gradle\caches\modules-2\files-2.1\com.old\lib\1.0\h\lib.jar", 700, old);
        foreach (var d in new[] { @"1.0\h", "1.0", "" })
            s.Age(Path.Combine(@"profile\.gradle\caches\modules-2\files-2.1\com.old\lib", d), old);
        s.Age(@"profile\.gradle\caches\modules-2\files-2.1\com.old", old);
        s.File(@"profile\.gradle\caches\modules-2\files-2.1\com.used\lib\lib.jar", 700, Now.AddDays(-5));
        s.File(@"profile\.gradle\caches\modules-2\metadata-2.97\descriptors\x.bin", 50, old); // not under files-2.1

        var root = RootOf(s, ReasonCode.GradleCacheUnused);
        var entries = new CacheDetector(s.Locations(), s.Protection()).Entries(root, Now);

        Assert.Equal([@"files-2.1\com.old"], Names(entries, root.Path));
        Assert.Equal(700, entries[0].SizeBytes);
    }

    [Fact]
    public void Maven_VersionFolderOlderThan180Days_IsEntry()
    {
        using var s = new CacheSandbox();
        var old = Now.AddDays(-200);
        const string Art = @"profile\.m2\repository\org\acme\widget";
        s.File(Art + @"\1.0\widget-1.0.pom", 10, old);
        s.File(Art + @"\1.0\widget-1.0.jar", 990, old);
        s.Age(Art + @"\1.0", old);
        s.File(Art + @"\2.0\widget-2.0.pom", 10, Now.AddDays(-100)); // 100 days: kept
        s.Age(Art + @"\2.0", old);
        s.File(Art + @"\maven-metadata-central.xml", 5, old);         // no .pom in the artifact folder itself
        s.File(@"profile\.m2\repository\org\acme\nopom\3.0\x.jar", 10, old);
        s.Age(@"profile\.m2\repository\org\acme\nopom\3.0", old);

        var root = RootOf(s, ReasonCode.MavenUnused);
        var entries = new CacheDetector(s.Locations(), s.Protection()).Entries(root, Now);

        Assert.Equal([@"org\acme\widget\1.0"], Names(entries, root.Path));
        Assert.Equal(1000, entries[0].SizeBytes);
    }

    [Fact]
    public void Maven_LocallyInstalledVersions_AreNotEntries()
    {
        // `mvn install` output (maven-metadata-local.xml) is not re-downloadable: never offered (R22).
        using var s = new CacheSandbox();
        var old = Now.AddDays(-200);
        const string Repo = @"profile\.m2\repository\org\acme";
        s.File(Repo + @"\mine\1.0-SNAPSHOT\mine-1.0-SNAPSHOT.pom", 10, old);
        s.File(Repo + @"\mine\1.0-SNAPSHOT\maven-metadata-local.xml", 1, old);   // in the version folder
        s.Age(Repo + @"\mine\1.0-SNAPSHOT", old);
        s.File(Repo + @"\lib\2.0\lib-2.0.pom", 10, old);
        s.File(Repo + @"\lib\maven-metadata-local.xml", 1, old);                 // in the artifact folder above
        s.Age(Repo + @"\lib\2.0", old);
        s.File(Repo + @"\widget\1.0\widget-1.0.pom", 10, old);                   // downloaded: still an entry
        s.Age(Repo + @"\widget\1.0", old);

        var root = RootOf(s, ReasonCode.MavenUnused);
        var entries = new CacheDetector(s.Locations(), s.Protection()).Entries(root, Now);

        Assert.Equal([@"org\acme\widget\1.0"], Names(entries, root.Path));
    }

    [Fact]
    public void Detector_WindowsTemp_RequiresAdmin_WhenNotElevated()
    {
        using var s = new CacheSandbox();
        var old = Now.AddDays(-10);
        s.File(@"win\Temp\a.log", 300, old);
        s.File(@"temp\b.tmp", 100, old.AddDays(-1));
        s.File(@"temp\c.tmp", 50, old);
        var detector = new CacheDetector(s.Locations(), s.Protection());

        var notElevated = detector.Find(isElevated: false, Now);
        var win = notElevated.Single(c => c.Reason == ReasonCode.WindowsTemp);
        Assert.True(win.RequiresAdmin);
        Assert.False(win.DefaultSelected);
        Assert.Equal(300, win.SizeBytes);
        Assert.Equal(SuggestionCategory.Caches, win.Category);
        Assert.Equal(Path.Combine(s.WinDir, "Temp"), win.FullPath, ignoreCase: true);

        var temp = notElevated.Single(c => c.Reason == ReasonCode.TempOld);
        Assert.False(temp.RequiresAdmin);
        Assert.True(temp.DefaultSelected);
        Assert.Equal(150, temp.SizeBytes);
        Assert.Equal("Temp", temp.Name);
        Assert.Equal(Confidence.Certain, temp.Confidence);
        Assert.False(temp.IsPersonal);
        Assert.Equal(old, temp.LastUsedUtc!.Value, TimeSpan.FromSeconds(2));

        var elevatedWin = detector.Find(isElevated: true, Now).Single(c => c.Reason == ReasonCode.WindowsTemp);
        Assert.False(elevatedWin.RequiresAdmin);
        Assert.True(elevatedWin.DefaultSelected);
    }

    [Fact]
    public void Detector_RootWithoutBytes_IsNotACandidate()
    {
        using var s = new CacheSandbox();
        s.File(@"temp\new.tmp", 100, Now);               // too new
        s.Dir(@"local\npm-cache\empty");                // an entry, but 0 bytes

        Assert.Empty(new CacheDetector(s.Locations(), s.Protection()).Find(isElevated: true, Now));
    }

    [Fact]
    public void Detector_WindowsTempUnderProtectedWindowsDir_IsNotSuggested()
    {
        // With the real rules the Windows directory is protected as a whole subtree, so nothing under Windows\Temp
        // can be an entry (fail closed). The protection here is built from the sandbox environment itself.
        using var s = new CacheSandbox();
        s.File(@"win\Temp\a.log", 300, Now.AddDays(-10));
        var protection = new ProtectionService(s.Env, new SettingsStore(Path.Combine(s.Tree.Root, "settings.json")));

        var candidates = new CacheDetector(s.Locations(), protection).Find(isElevated: true, Now);

        Assert.DoesNotContain(candidates, c => c.Reason == ReasonCode.WindowsTemp);
    }
}
