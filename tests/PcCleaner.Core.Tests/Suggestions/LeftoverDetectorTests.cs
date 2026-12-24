using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Suggestions;

public class LeftoverDetectorTests
{
    private const long MB = 1_048_576;
    private const string Roaming = @"C:\Users\u\AppData\Roaming";
    private const string Local = @"C:\Users\u\AppData\Local";
    private const string LocalLow = @"C:\Users\u\AppData\LocalLow";
    private const string ProgramData = @"C:\ProgramData";
    private static readonly DateTime Now = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Old = Now.AddDays(-400);

    // An empty inventory means the registry read failed (detector returns nothing), so tests default to one program
    // whose name matches none of the test folders.
    private static readonly InstalledProgram Unrelated = new("Qwxyz Placeholder", null, null);

    private static LeftoverDetector Detector(IEnumerable<string>? excludedRoots = null, params InstalledProgram[] programs) =>
        DetectorWith(excludedRoots, programs.Length == 0 ? [Unrelated] : programs);

    private static LeftoverDetector DetectorWith(IEnumerable<string>? excludedRoots, InstalledProgram[] programs)
    {
        var env = new FakeEnvironmentInfo();
        // Missing settings file: Load returns defaults and nothing is written.
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "pcc-test-" + Guid.NewGuid().ToString("N") + ".json"));
        return new LeftoverDetector(env, new ProtectionService(env, store), new FakeInstalledPrograms(programs), excludedRoots);
    }

    [Fact]
    public void Leftover_ContainingProtectedFile_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.Dir(Local + @"\WslData", 50 * MB, Old);
        t.File(Local + @"\WslData\ext4.vhdx", 40 * MB, Old); // protected by name anywhere

        Assert.Empty(Detector().Find(t.Scan(), Now));
    }

    [Fact]
    public void Leftover_RecentlyAccessedBytes_IsNotSuggested()
    {
        var t = new TreeBuilder();
        var dir = t.Dir(Roaming + @"\Postman", 50 * MB, Old); // old write time ...
        dir.AgeBytes[0] = 5 * MB;                             // ... but some bytes used within 30 days

        Assert.Empty(Detector().Find(t.Scan(), Now));
    }

    [Fact]
    public void Leftover_UnderLocalLow_IsSuspiciousAndUnselected()
    {
        // R20: LocalLow is where games keep their data (saves, profiles): never preselected.
        var t = new TreeBuilder();
        t.Dir(LocalLow + @"\OldGame", 30 * MB, Old);
        t.Dir(Roaming + @"\Postman", 30 * MB, Old);

        var found = Detector().Find(t.Scan(), Now).ToDictionary(c => c.Name);

        Assert.Equal(Confidence.Suspicious, found["OldGame"].Confidence);
        Assert.False(found["OldGame"].DefaultSelected);
        Assert.Equal(Confidence.Certain, found["Postman"].Confidence);
        Assert.True(found["Postman"].DefaultSelected);
    }

    [Theory]
    [InlineData(Local, "pypa")]
    [InlineData(Local, "pip")]
    [InlineData(Local, "ms-playwright")]
    [InlineData(Local, "pnpm")]
    [InlineData(Local, "Yarn")]
    [InlineData(Local, "node-gyp")]
    [InlineData(Local, "Cypress")]
    [InlineData(Local, "electron-builder")]
    [InlineData(Local, "go-build")]
    [InlineData(Local, "uv")]
    [InlineData(Local, "Pub")]
    [InlineData(Roaming, "npm")]
    [InlineData(Roaming, "NUGET")]
    [InlineData(Roaming, "Composer")]
    public void Leftover_DeveloperToolData_IsNotSuggested(string root, string name)
    {
        // Command-line tools have no uninstall entry: "not installed" says nothing about them.
        var t = new TreeBuilder();
        t.Dir(root + "\\" + name, 50 * MB, Old);

        Assert.Empty(Detector().Find(t.Scan(), Now));
    }

    [Fact]
    public void Leftover_FolderAToolVariablePointsAt_IsNotSuggested()
    {
        var env = new FakeEnvironmentInfo
        {
            EnvironmentVariables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["PLAYWRIGHT_BROWSERS_PATH"] = Local + @"\qa-browsers",
                ["HF_HOME"] = @"C:\Users\u", // the whole profile: too broad, must not silence everything
            },
        };
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "pcc-test-" + Guid.NewGuid().ToString("N") + ".json"));
        var detector = new LeftoverDetector(env, new ProtectionService(env, store), new FakeInstalledPrograms([Unrelated]));
        var t = new TreeBuilder();
        t.Dir(Local + @"\qa-browsers", 50 * MB, Old);
        t.Dir(Roaming + @"\Postman", 50 * MB, Old);

        Assert.Equal("Postman", Assert.Single(detector.Find(t.Scan(), Now)).Name);
    }

    [Theory]
    [InlineData(@"\Saved")]
    [InlineData(@"\WWE2K24\SaveGames")]
    [InlineData(@"\a\b\saves")]                 // third level, any case
    [InlineData(@"\Profiles")]
    [InlineData(@"\Chromium\User Data")]
    public void Leftover_HoldingSaveOrProfileFolder_IsSuspiciousAndUnselected(string sub)
    {
        var t = new TreeBuilder();
        t.Dir(Local + @"\OldGame", 50 * MB, Old);
        t.Dir(Local + @"\OldGame" + sub, 0, Old);

        var c = Assert.Single(Detector().Find(t.Scan(), Now));

        Assert.Equal(Confidence.Suspicious, c.Confidence);
        Assert.False(c.DefaultSelected);
    }

    [Fact]
    public void Leftover_SaveFolderDeeperThanThreeLevels_DoesNotCount()
    {
        var t = new TreeBuilder();
        t.Dir(Local + @"\OldTool", 50 * MB, Old);
        t.Dir(Local + @"\OldTool\a\b\c\Saved", 0, Old);
        t.Dir(Local + @"\OldTool\SavedState", 0, Old);  // whole name only

        var c = Assert.Single(Detector().Find(t.Scan(), Now));

        Assert.Equal(Confidence.Certain, c.Confidence);
        Assert.True(c.DefaultSelected);
    }

    [Fact]
    public void Leftover_HoldingLargeSavFileInScan_IsSuspicious()
    {
        var t = new TreeBuilder();
        t.Dir(Local + @"\OldGame", 50 * MB, Old);
        t.File(Local + @"\OldGame\slot\profile1.SAV", 2 * MB, Old);

        Assert.Equal(Confidence.Suspicious, Assert.Single(Detector().Find(t.Scan(), Now)).Confidence);
    }

    [Fact]
    public void Leftover_SmallSavFileOnDisk_IsSuspicious_DeeperOneOrLinkedOneIsNot()
    {
        // *.sav files are usually under 1 MB (not in the scan tree): the live folder is checked too, three levels deep,
        // without entering reparse points.
        using var tree = new TempTree();
        var local = Path.Combine(tree.Root, "Local");
        var env = new FakeEnvironmentInfo { UserProfile = Path.Combine(tree.Root, "profile"), LocalAppData = local };
        var store = new SettingsStore(Path.Combine(tree.Root, "settings.json"));
        var detector = new LeftoverDetector(env, new ProtectionService(new FakeEnvironmentInfo(), store),
            new FakeInstalledPrograms(Unrelated));
        tree.File(@"Local\SaveGame\a\b\slot1.sav", 10);           // level 3: counts
        tree.File(@"Local\DeepTool\a\b\c\slot1.sav", 10);         // level 4: does not
        tree.File(@"elsewhere\x\y.sav", 10);
        tree.File(@"Local\LinkTool\readme.txt", 10);
        tree.Junction(@"Local\LinkTool\link", "elsewhere");      // never entered
        var t = new TreeBuilder();
        foreach (var name in new[] { "SaveGame", "DeepTool", "LinkTool" })
            t.Dir(Path.Combine(local, name), 50 * MB, Old);

        var found = detector.Find(t.Scan(), Now).ToDictionary(c => c.Name, c => c.Confidence);

        Assert.Equal(Confidence.Suspicious, found["SaveGame"]);
        Assert.Equal(Confidence.Certain, found["DeepTool"]);
        Assert.Equal(Confidence.Certain, found["LinkTool"]);
    }

    [Fact]
    public void Leftover_EmptyProgramInventory_FindsNothing()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Postman", 50 * MB, Old);

        Assert.Empty(DetectorWith(null, []).Find(t.Scan(), Now));
    }

    [Fact]
    public void Leftover_UninstalledOldFolder_IsCertainAndSelected()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Postman", 50 * MB, Old);

        var c = Assert.Single(Detector().Find(t.Scan(), Now));

        Assert.Equal(SuggestionCategory.Leftovers, c.Category);
        Assert.Equal("Postman", c.Name);
        Assert.Equal(Roaming + @"\Postman", c.FullPath);
        Assert.Equal(50 * MB, c.SizeBytes);
        Assert.Equal(Old, c.LastUsedUtc);
        Assert.Equal(ReasonCode.NotInstalled, c.Reason);
        Assert.Equal(Confidence.Certain, c.Confidence);
        Assert.True(c.DefaultSelected);
        Assert.False(c.IsPersonal);
        Assert.False(c.RequiresAdmin);
    }

    [Fact]
    public void Leftover_InstalledPublisherFolder_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\JetBrains", 50 * MB, Old);
        t.Dir(Local + @"\JetBrains", 50 * MB, Old); // not covered by a protection rule: only the matcher can hide it
        var intellij = new InstalledProgram("IntelliJ IDEA", "JetBrains s.r.o.", null);

        Assert.Empty(Detector(null, intellij).Find(t.Scan(), Now));
        // Control: without the installed program the unprotected one would be suggested.
        Assert.Equal(Local + @"\JetBrains", Assert.Single(Detector().Find(t.Scan(), Now)).FullPath);
    }

    [Fact]
    public void Leftover_RecentlyWritten_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Postman", 50 * MB, Now.AddDays(-10));
        t.Dir(Roaming + @"\Edge30", 50 * MB, Now.AddDays(-30).AddMinutes(1)); // just inside the 30-day window
        t.Dir(Roaming + @"\FutureStamp", 50 * MB, Now.AddDays(5));

        Assert.Empty(Detector().Find(t.Scan(), Now));
    }

    [Fact]
    public void Leftover_UnknownWriteTime_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Postman", 50 * MB, DateTime.MinValue);
        t.Dir(Roaming + @"\Ancient", 50 * MB, new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Empty(Detector().Find(t.Scan(), Now));
    }

    [Fact]
    public void Leftover_WithSkippedSubtree_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Old", 50 * MB, Old);
        t.Dir(Roaming + @"\Gone", 50 * MB, Old);

        var found = Detector().Find(t.Scan(Roaming + @"\Old\locked", Roaming + @"\Gone"), Now);

        Assert.Empty(found);
    }

    [Fact]
    public void Leftover_SkippedSiblingWithSharedPrefix_DoesNotExclude()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Old", 50 * MB, Old);

        var found = Detector().Find(t.Scan(Roaming + @"\Older\locked"), Now);

        Assert.Equal(Roaming + @"\Old", Assert.Single(found).FullPath);
    }

    [Fact]
    public void Leftover_ContainingProjectMarker_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Old", 50 * MB, Old);
        t.Dir(Roaming + @"\Old\src\app", projectMarker: true); // deep in the subtree

        Assert.Empty(Detector().Find(t.Scan(), Now));
    }

    [Fact]
    public void Leftover_UnderFolderWithProjectMarker_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Postman", 50 * MB, Old);
        t.Dir(Roaming, projectMarker: true); // ancestor carries the marker

        Assert.Empty(Detector().Find(t.Scan(), Now));
    }

    [Fact]
    public void Leftover_KnownWindowsName_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.Dir(Local + @"\Microsoft", 50 * MB, Old);
        t.Dir(Local + @"\Packages", 50 * MB, Old);
        t.Dir(ProgramData + @"\regid.1991-06.com.microsoft", 50 * MB, Old);
        t.Dir(Local + @"\d3dscache", 50 * MB, Old);           // name list is case-insensitive
        t.Dir(Local + @"\CrashDumps", 50 * MB, Old);
        t.Dir(ProgramData + @"\Package Cache", 50 * MB, Old);
        t.Dir(LocalLow + @"\Temp", 50 * MB, Old);

        Assert.Empty(Detector().Find(t.Scan(), Now));
    }

    [Fact]
    public void Leftover_ShortOrGenericName_IsSuspiciousAndUnselected()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Logs", 50 * MB, Old);
        t.Dir(Roaming + @"\abc", 40 * MB, Old);
        t.Dir(Local + @"\CONFIG", 30 * MB, Old);

        var found = Detector().Find(t.Scan(), Now);

        Assert.Equal(3, found.Count);
        Assert.All(found, c =>
        {
            Assert.Equal(Confidence.Suspicious, c.Confidence);
            Assert.False(c.DefaultSelected);
        });
    }

    [Fact]
    public void Leftover_NameMatcherCannotVouchFor_IsSuspiciousAndUnselected()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Qt", 50 * MB, Old);       // no tokens
        t.Dir(Roaming + @"\a_b_c", 40 * MB, Old);    // 5 chars, but no tokens and compact "abc" < 4
        t.Dir(Roaming + @"\The App", 30 * MB, Old);  // only stopwords: no tokens

        var found = Detector().Find(t.Scan(), Now);

        Assert.Equal(3, found.Count);
        Assert.All(found, c =>
        {
            Assert.Equal(Confidence.Suspicious, c.Confidence);
            Assert.False(c.DefaultSelected);
        });
    }

    [Fact]
    public void Leftover_SmallerThan1MB_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Tiny", MB - 1, Old);
        t.Dir(Roaming + @"\Exact", MB, Old);

        Assert.Equal(Roaming + @"\Exact", Assert.Single(Detector().Find(t.Scan(), Now)).FullPath);
    }

    [Fact]
    public void Leftover_OnlyDirectChildrenOfRoots()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Postman", 50 * MB, Old);
        t.Dir(Roaming + @"\Postman\sub", 40 * MB, Old);
        t.Dir(Roaming + @"\Active", 50 * MB, Now.AddDays(-1));
        t.Dir(Roaming + @"\Active\oldsub", 40 * MB, Old);

        Assert.Equal(Roaming + @"\Postman", Assert.Single(Detector().Find(t.Scan(), Now)).FullPath);
    }

    [Fact]
    public void Leftover_AllFourRoots_AreScanned_SortedBySizeDescending()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Postman", 10 * MB, Old);
        t.Dir(Local + @"\OldTool", 40 * MB, Old);
        t.Dir(LocalLow + @"\OldGame", 30 * MB, Old);
        t.Dir(ProgramData + @"\OldVendor", 20 * MB, Old);
        t.Dir(@"C:\Users\u\Documents\Stuff", 99 * MB, Old); // not a leftover root

        var found = Detector().Find(t.Scan(), Now);

        Assert.Equal(
            [Local + @"\OldTool", LocalLow + @"\OldGame", ProgramData + @"\OldVendor", Roaming + @"\Postman"],
            found.Select(c => c.FullPath).ToArray());
    }

    [Theory]
    [InlineData(@"C:\Users\u")]   // the profile root (an accidental dotfiles .git)
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\")]
    public void Leftover_MarkerInBroadRoot_DoesNotBlock(string broadRoot)
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Postman", 50 * MB, Old);
        t.Dir(broadRoot, projectMarker: true);

        Assert.Single(Detector().Find(t.Scan(), Now));
    }

    [Fact]
    public void Leftover_MarkerInAppData_StillBlocks()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Postman", 50 * MB, Old);
        t.Dir(@"C:\Users\u\AppData", projectMarker: true);

        Assert.Empty(Detector().Find(t.Scan(), Now));
    }

    [Fact]
    public void Leftover_InProgramData_RequiresAdmin_OthersDoNot()
    {
        var t = new TreeBuilder();
        t.Dir(Roaming + @"\Postman", 10 * MB, Old);
        t.Dir(ProgramData + @"\OldVendor", 20 * MB, Old);

        var found = Detector().Find(t.Scan(), Now).ToDictionary(c => c.Name);

        Assert.True(found["OldVendor"].RequiresAdmin);
        Assert.False(found["Postman"].RequiresAdmin);
    }

    [Fact]
    public void Leftover_ProtectedOrContainingProtected_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.Dir(Local + @"\PCCleaner", 50 * MB, Old);    // protected itself
        t.Dir(Local + @"\Docker", 50 * MB, Old);       // contains the Docker\wsl rule root
        t.Dir(Local + @"\Android", 50 * MB, Old);      // contains the Android\Sdk rule root

        Assert.Empty(Detector().Find(t.Scan(), Now));
    }

    [Fact]
    public void Leftover_ExcludedRootIsOrContainedInFolder_IsNotSuggested()
    {
        var t = new TreeBuilder();
        t.Dir(Local + @"\OldToolA", 50 * MB, Old);
        t.Dir(Local + @"\OldToolB", 50 * MB, Old);
        var excluded = new[] { Local + @"\OldToolA", Local + @"\OldToolB\cache" };

        Assert.Empty(Detector(excluded).Find(t.Scan(), Now));
        // Control: without the excluded roots both would be suggested.
        Assert.Equal(2, Detector().Find(t.Scan(), Now).Count);
    }

    [Fact]
    public void Leftover_RootLookupIsCaseInsensitive()
    {
        var t = new TreeBuilder();
        t.Dir(@"C:\USERS\U\appdata\ROAMING\Postman", 50 * MB, Old);

        Assert.Equal("Postman", Assert.Single(Detector().Find(t.Scan(), Now)).Name);
    }

    [Fact]
    public void Leftover_ScanRootOutsideLeftoverRoots_FindsNothing()
    {
        var t = new TreeBuilder();
        t.Dir(@"C:\Data\Postman", 50 * MB, Old);

        Assert.Empty(Detector().Find(t.Scan(), Now));
    }
}
