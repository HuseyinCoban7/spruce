using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Suggestions;

public class StaleFileDetectorTests
{
    private const long MB = 1_048_576;
    private const long GB = 1024 * MB;
    private static readonly DateTime Now = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Old = Now.AddDays(-400);

    private static StaleFileDetector Detector(FakeEnvironmentInfo? env = null, IEnumerable<string>? excludedRoots = null)
    {
        env ??= new FakeEnvironmentInfo();
        // Missing settings file: Load returns defaults and nothing is written.
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "pcc-test-" + Guid.NewGuid().ToString("N") + ".json"));
        return new StaleFileDetector(env, new ProtectionService(env, store), new PersonalDataClassifier(env), excludedRoots);
    }

    [Fact]
    public void Stale_ProfileDotFoldersAndToolchainRoots_AreNotSuggested()
    {
        // Real shapes from E2E data (C1 / R18): environments, package caches and wrapper dists are dev internals.
        var t = new TreeBuilder();
        foreach (var p in new[]
                 {
                     @"C:\Users\u\miniconda3\envs\dl\Lib\site-packages\torch\lib\dnnl.lib",
                     @"C:\Users\u\miniconda3\pkgs\pytorch-2.1.0-py3.11_cuda12.1_0\Lib\site-packages\torch\lib\torch_cuda.dll",
                     @"C:\Users\u\.gradle\caches\modules-2\files-2.1\com.android.tools\r8\abc\r8.jar",
                     @"C:\Users\u\.gradle\wrapper\dists\gradle-8.12-all\ejgaeai\gradle-8.12-all.zip",
                     @"C:\Users\u\.expo\versions\big.tgz",
                     @"C:\Users\u\.vscode\extensions\ms-toolsai\big.vsix",
                     @"C:\Users\u\anaconda3\pkgs\mkl\big.dll",
                     @"C:\Users\u\MINIFORGE3\envs\x\big.dll",
                     @"C:\Users\u\mambaforge\pkgs\big.conda",
                     @"C:\Users\u\scoop\apps\nodejs\current\node.exe",
                     @"C:\Users\u\go\pkg\mod\cache\download\big.zip",
                     @"C:\Users\u\.conda\pkgs\big.tar.bz2",
                 })
            t.File(p, 2 * GB, Old);
        t.File(@"C:\Users\u\Downloads\old.iso", 2 * GB, Old);       // personal folder: still suggested
        t.File(@"C:\Users\u\golang-notes\talk.mp4", 2 * GB, Old);   // "go" matches a whole folder name only

        var found = Detector().Find(t.Scan(), 3, Now).Select(c => c.FullPath).Order().ToArray();

        Assert.Equal([@"C:\Users\u\Downloads\old.iso", @"C:\Users\u\golang-notes\talk.mp4"], found);
    }

    [Fact]
    public void Stale_OneDriveBusinessAndConsumerFolders_AreNotSuggested()
    {
        var env = new FakeEnvironmentInfo
        {
            EnvironmentVariables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["OneDriveCommercial"] = @"C:\Sync\Contoso Work",
                ["OneDriveConsumer"] = @"C:\Sync\Home Cloud",
                ["Unrelated"] = @"C:\Data",
            },
        };
        var t = new TreeBuilder();
        t.File(@"C:\Sync\Contoso Work\Videos\allhands.mp4", 2 * GB, Old);       // OneDriveCommercial
        t.File(@"C:\Sync\Home Cloud\Backups\phone.zip", 2 * GB, Old);           // OneDriveConsumer
        t.File(@"C:\Users\u\OneDrive - Fabrikam\Share\big.pptx", 2 * GB, Old);  // business folder, no variable
        t.File(@"C:\Users\u\OneDrive\Pictures\big.raw", 2 * GB, Old);           // consumer default name
        t.File(@"C:\Data\old.iso", 2 * GB, Old);

        Assert.Equal(@"C:\Data\old.iso", Assert.Single(Detector(env).Find(t.Scan(), 3, Now)).FullPath);
    }

    [Fact]
    public void Stale_FoldersToolVariablesPointAt_AreNotSuggested()
    {
        var env = new FakeEnvironmentInfo
        {
            EnvironmentVariables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["GRADLE_USER_HOME"] = @"C:\dev\gradle-home",
                ["GOPATH"] = @"C:\go-one;""C:\go-two""",
                ["CARGO_HOME"] = @"C:\",          // drive root, profile and Users: too broad, ignored
                ["HF_HOME"] = @"C:\Users\u",
                ["OLLAMA_MODELS"] = @"C:\Users",
                ["PUB_CACHE"] = @"relative\path",
            },
        };
        var t = new TreeBuilder();
        t.File(@"C:\dev\gradle-home\wrapper\dists\gradle.zip", 2 * GB, Old);
        t.File(@"C:\go-one\pkg\mod\big.zip", 2 * GB, Old);
        t.File(@"C:\go-two\pkg\mod\big.zip", 2 * GB, Old);
        t.File(@"C:\Users\u\Downloads\old.iso", 2 * GB, Old);

        Assert.Equal(@"C:\Users\u\Downloads\old.iso", Assert.Single(Detector(env).Find(t.Scan(), 3, Now)).FullPath);
    }

    [Fact]
    public void Stale_OtherUsersProfiles_AreNotSuggested_PublicAndOwnAre()
    {
        var t = new TreeBuilder();
        t.File(@"C:\Users\other\Downloads\their.iso", 2 * GB, Old);
        t.File(@"C:\Users\Default\big.dat\inner.bin", 2 * GB, Old);
        t.File(@"C:\Users\u2\Videos\movie.mkv", 2 * GB, Old);                   // prefix of "u" must not count as own
        t.File(@"C:\Users\Public\Videos\shared.mp4", 2 * GB, Old);
        t.File(@"C:\Users\u\Downloads\mine.iso", 2 * GB, Old);

        var found = Detector().Find(t.Scan(), 3, Now).Select(c => c.FullPath).Order().ToArray();

        Assert.Equal([@"C:\Users\Public\Videos\shared.mp4", @"C:\Users\u\Downloads\mine.iso"], found);
    }

    [Fact]
    public void Stale_ProfileInMovedUsersFolder_OtherProfilesNextToItAreExcluded()
    {
        // Profiles moved off <system drive>\Users (e.g. D:\Users): the folder holding the profile is named Users too.
        var env = new FakeEnvironmentInfo
        {
            UserProfile = @"C:\Moved\Users\u",
            KnownFolders = Enum.GetValues<KnownFolder>().ToDictionary(k => k, k => $@"C:\Moved\Users\u\{k}"),
        };
        var t = new TreeBuilder();
        t.File(@"C:\Moved\Users\x\Downloads\their.iso", 2 * GB, Old);
        t.File(@"C:\Users\y\Downloads\their.iso", 2 * GB, Old);
        t.File(@"C:\Moved\Users\u\Downloads\mine.iso", 2 * GB, Old);
        t.File(@"C:\Moved\Other\old.iso", 2 * GB, Old);

        var found = Detector(env).Find(t.Scan(), 3, Now).Select(c => c.FullPath).Order().ToArray();

        Assert.Equal([@"C:\Moved\Other\old.iso", @"C:\Moved\Users\u\Downloads\mine.iso"], found);
    }

    [Fact]
    public void Stale_FileDirectlyInProfile_DotNameIsNotAFolderRule()
    {
        var t = new TreeBuilder();
        t.File(@"C:\Users\u\.bigdump", 2 * GB, Old); // a file, not a dot-folder: the folder rule does not apply

        Assert.Equal(@"C:\Users\u\.bigdump", Assert.Single(Detector().Find(t.Scan(), 3, Now)).FullPath);
    }

    [Fact]
    public void Stale_CacheLocationRoots_AreNotSuggested()
    {
        var t = new TreeBuilder();
        t.File(@"C:\DevCache\pip\http\big.whl", 2 * GB, Old);
        t.File(@"C:\Users\u\Downloads\npm-cache\_cacache\big", 2 * GB, Old);
        t.File(@"C:\Data\old.iso", 2 * GB, Old);

        var found = Detector(excludedRoots: [@"C:\DevCache\pip", @"C:\Users\u\Downloads\npm-cache", @"relative\ignored", ""])
            .Find(t.Scan(), 3, Now);

        Assert.Equal(@"C:\Data\old.iso", Assert.Single(found).FullPath);
    }

    [Fact]
    public void Stale_BelowPythonEnvironment_IsNotSuggested()
    {
        // conda-meta (folder) and pyvenv.cfg (file) are environment markers: the scanner flags the folder holding them.
        Assert.True(ProjectMarkers.IsMarker("conda-meta", isDirectory: true));
        Assert.True(ProjectMarkers.IsMarker("pyvenv.cfg", isDirectory: false));
        var t = new TreeBuilder();
        t.Dir(@"C:\Tools\envs\ml", projectMarker: true);
        t.File(@"C:\Tools\envs\ml\Lib\site-packages\torch\lib\dnnl.lib", 2 * GB, Old);

        Assert.Empty(Detector().Find(t.Scan(), 3, Now));
    }

    [Fact]
    public void Stale_BigOldFileInDownloads_IsSuggestedUnselectedAndPersonal()
    {
        var t = new TreeBuilder();
        t.File(@"C:\Users\u\Downloads\old.iso", 2 * GB, Old);

        var c = Assert.Single(Detector().Find(t.Scan(), 12, Now));

        Assert.Equal(SuggestionCategory.StaleFiles, c.Category);
        Assert.Equal("old.iso", c.Name);
        Assert.Equal(@"C:\Users\u\Downloads\old.iso", c.FullPath);
        Assert.Equal(2 * GB, c.SizeBytes);
        Assert.Equal(Old, c.LastUsedUtc);
        Assert.Equal(ReasonCode.StaleFile, c.Reason);
        Assert.False(c.DefaultSelected);
        Assert.True(c.IsPersonal);
        Assert.False(c.RequiresAdmin);
    }

    [Fact]
    public void Stale_UnderSavedGames_IsPersonal()
    {
        var t = new TreeBuilder();
        t.File(@"C:\Users\u\Saved Games\Game\replay.bin", 2 * GB, Old);

        var c = Assert.Single(Detector().Find(t.Scan(), 12, Now));

        Assert.True(c.IsPersonal);
        Assert.False(c.DefaultSelected);
    }

    [Fact]
    public void Stale_OutsidePersonalFolders_IsNotPersonal()
    {
        var t = new TreeBuilder();
        t.File(@"C:\Data\old.iso", 2 * GB, Old);

        var c = Assert.Single(Detector().Find(t.Scan(), 12, Now));

        Assert.False(c.IsPersonal);
        Assert.False(c.DefaultSelected);
    }

    [Fact]
    public void Stale_RespectsThresholdMonths()
    {
        var t = new TreeBuilder();
        t.File(@"C:\Data\mid.bin", 500 * MB, Now.AddDays(-200));

        Assert.Single(Detector().Find(t.Scan(), 6, Now));   // 180 days
        Assert.Empty(Detector().Find(t.Scan(), 12, Now));   // 360 days
    }

    [Fact]
    public void Stale_InvalidLastUsed_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.File(@"C:\Data\unknown.bin", 2 * GB, DateTime.MinValue);
        t.File(@"C:\Data\filetime-zero.bin", 2 * GB, new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Empty(Detector().Find(t.Scan(), 3, Now));
    }

    [Fact]
    public void Stale_ExcludedLocationsAndExtensions()
    {
        var env = new FakeEnvironmentInfo { OneDriveDir = @"C:\Users\u\OneDrive" };
        var t = new TreeBuilder();
        foreach (var p in new[]
                 {
                     @"C:\Program Files\Tool\big.bin",
                     @"C:\Program Files (x86)\Tool\big.bin",
                     @"C:\Windows\Installer\big.msi",
                     @"C:\ProgramData\Vendor\big.bin",
                     @"C:\Users\u\AppData\Roaming\App\big.bin",
                     @"C:\Users\u\AppData\Local\App\big.bin",
                     @"C:\Users\u\AppData\LocalLow\App\big.bin",
                     @"C:\Users\u\OneDrive\Videos\big.mp4",
                     @"C:\VMs\disk.vhdx",
                     @"C:\VMs\disk.VHD",
                     @"C:\VMs\disk.vmdk",
                     @"C:\VMs\disk.vdi",
                     @"C:\VMs\disk.qcow2",
                     @"C:\Users\u\Documents\Outlook\mail.PST",
                     @"C:\Users\u\Documents\Outlook\mail.ost",
                     @"C:\Games\Steam\steamapps\common\Game\data.pak",
                     @"C:\Games\EPIC GAMES\Game\data.pak",
                     @"C:\XboxGames\Game\Content\data.pak",
                 })
            t.File(p, 2 * GB, Old);
        t.File(@"C:\Games\SteamappsBackup\data.pak", 2 * GB, Old); // segment must match whole, not prefix

        var found = Detector(env).Find(t.Scan(), 3, Now);

        Assert.Equal(@"C:\Games\SteamappsBackup\data.pak", Assert.Single(found).FullPath);
    }

    [Fact]
    public void Stale_Under100MB_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.File(@"C:\Data\small.bin", 104_857_599, Old);
        t.File(@"C:\Data\exact.bin", 104_857_600, Old);

        Assert.Equal(@"C:\Data\exact.bin", Assert.Single(Detector().Find(t.Scan(), 3, Now)).FullPath);
    }

    [Fact]
    public void Stale_InsideProject_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.Dir(@"C:\Code\app", projectMarker: true);
        t.File(@"C:\Code\app\build\out\big.bin", 2 * GB, Old);   // marker on an ancestor
        t.File(@"C:\Code\app\dump.bin", 2 * GB, Old);             // marker on the containing folder

        Assert.Empty(Detector().Find(t.Scan(), 3, Now));
        // Scan rooted below the marked folder: the marker sits above the scan root.
        var sub = new ScanResult(t.Dir(@"C:\Code\app\build"), [], TimeSpan.Zero, "fake");
        Assert.Empty(Detector().Find(sub, 3, Now));
    }

    [Fact]
    public void Stale_ProfileRootMarker_OnlyExcludesItsOwnFiles()
    {
        var t = new TreeBuilder();
        t.Dir(@"C:\Users\u", projectMarker: true);               // accidental .git in the home folder (R14)
        t.File(@"C:\Users\u\Downloads\old.iso", 2 * GB, Old);   // deeper: still suggested
        t.File(@"C:\Users\u\home.bin", 2 * GB, Old);             // directly in the marked folder: excluded

        var c = Assert.Single(Detector().Find(t.Scan(), 3, Now));
        Assert.Equal(@"C:\Users\u\Downloads\old.iso", c.FullPath);
    }

    [Fact]
    public void Stale_DriveAndUsersRootMarkers_DoNotBlock_ButProjectFolderDoes()
    {
        var t = new TreeBuilder();
        t.Dir(@"C:\", projectMarker: true);
        t.Dir(@"C:\Users", projectMarker: true);
        t.Dir(@"C:\Users\u\Projects\x", projectMarker: true);
        t.File(@"C:\Users\u\Projects\x\out\big.bin", 2 * GB, Old); // below a real project: excluded
        t.File(@"C:\Data\old.iso", 2 * GB, Old);

        var c = Assert.Single(Detector().Find(t.Scan(), 3, Now));
        Assert.Equal(@"C:\Data\old.iso", c.FullPath);
        // scan rooted below the project: the marker above the scan root still excludes everything
        var sub = new ScanResult(t.Dir(@"C:\Users\u\Projects\x\out"), [], TimeSpan.Zero, "fake");
        Assert.Empty(Detector().Find(sub, 3, Now));
    }

    [Fact]
    public void Stale_ProtectedPath_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.File(@"C:\Users\u\.jdks\jdk-21\lib\big.bin", 2 * GB, Old); // under the .jdks dev-tool rule
        t.File(@"C:\Data\ext4.vhdx", 2 * GB, Old);                    // protected by name (also an excluded extension)
        t.File(@"C:\pagefile.sys", 2 * GB, Old);                      // drive-root system file

        Assert.Empty(Detector().Find(t.Scan(), 3, Now));
    }

    [Fact]
    public void Stale_SortedBySizeDescending()
    {
        var t = new TreeBuilder();
        t.File(@"C:\Data\a.bin", 200 * MB, Old);
        t.File(@"C:\Data\b.bin", 900 * MB, Old);
        t.File(@"C:\Data\sub\c.bin", 500 * MB, Old);

        Assert.Equal(["b.bin", "c.bin", "a.bin"], Detector().Find(t.Scan(), 3, Now).Select(c => c.Name).ToArray());
    }

    [Fact]
    public void Stale_NonPositiveThreshold_Throws()
    {
        var t = new TreeBuilder();
        Assert.Throws<ArgumentOutOfRangeException>(() => Detector().Find(t.Scan(), 0, Now));
    }
}
