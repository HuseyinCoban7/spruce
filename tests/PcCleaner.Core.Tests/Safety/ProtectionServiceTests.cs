using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Safety;

public class ProtectionServiceTests : IDisposable
{
    private readonly List<string> _files = new();

    public void Dispose() { foreach (var f in _files) File.Delete(f); }

    private string TempFile() { var f = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"); _files.Add(f); return f; }

    private ProtectionService Svc(Dictionary<string, string>? env = null, string[]? dev = null) =>
        new(new FakeEnvironmentInfo
        {
            EnvironmentVariables = new Dictionary<string, string>(env ?? new(), StringComparer.OrdinalIgnoreCase),
            DevToolInstallDirs = dev ?? [],
        }, new SettingsStore(TempFile()));

    [Fact] public void Check_ProtectsWindowsDirAndBelow() => Assert.Equal(ProtectionReason.System, Svc().Check(@"C:\Windows\System32\x.dll")!.Reason);
    [Fact] public void Check_ProtectsPathUnderJavaHome() => Assert.Equal(ProtectionReason.EnvironmentVariable, Svc(env: new() { ["JAVA_HOME"] = @"C:\Java\jdk-21" }).Check(@"C:\Java\jdk-21\bin")!.Reason);
    [Fact] public void Check_DoesNotMatchSiblingWithSamePrefix() => Assert.Null(Svc(dev: [@"C:\Program Files\Git"]).Check(@"C:\Program Files\GitHub Desktop"));
    [Fact] public void Check_IsCaseInsensitive_AndIgnoresTrailingSeparator() => Assert.NotNull(Svc(dev: [@"C:\Program Files\Git\"]).Check(@"c:\program files\git"));

    [Fact]
    public void Check_IgnoresPathEntriesThatAreDriveRootOrUserProfile()
    {
        var s = Svc(env: new() { ["PATH"] = @"C:\;C:\Users\u;C:\tools\bin" });
        Assert.Null(s.Check(@"C:\Games\x"));
        Assert.Null(s.Check(@"C:\Users\u\Videos\clip.mp4"));
        Assert.NotNull(s.Check(@"C:\tools\bin\a.exe"));
    }

    [Fact]
    public void Check_ProtectsSshGitconfigAndGradleProperties_ButNotGradleCaches()
    {
        var s = Svc();
        Assert.Equal(ProtectionReason.DevConfig, s.Check(@"C:\Users\u\.ssh\id_ed25519")!.Reason);
        Assert.NotNull(s.Check(@"C:\Users\u\.gitconfig"));
        Assert.NotNull(s.Check(@"C:\Users\u\.gradle\gradle.properties"));
        Assert.Null(s.Check(@"C:\Users\u\.gradle\caches\modules-2"));
    }

    [Fact] public void Check_ProtectsAnyExt4Vhdx() => Assert.Equal(ProtectionReason.Wsl, Svc().Check(@"D:\wsl\Ubuntu\ext4.vhdx")!.Reason);

    [Fact]
    public void UserPaths_PersistAcrossInstances()
    {
        var file = TempFile();
        new ProtectionService(new FakeEnvironmentInfo(), new SettingsStore(file)).AddUserPath(@"C:\Projeler");
        Assert.Equal(ProtectionReason.User, new ProtectionService(new FakeEnvironmentInfo(), new SettingsStore(file)).Check(@"C:\Projeler\a")!.Reason);
    }

    [Fact]
    public void UserPaths_FailedSave_ChangesNothing()
    {
        var file = TempFile();
        var s = new ProtectionService(new FakeEnvironmentInfo(), new SettingsStore(file));
        s.AddUserPath(@"C:\Keep");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => s.AddUserPath(@"C:\New"));
            Assert.ThrowsAny<IOException>(() => s.RemoveUserPath(@"C:\Keep"));
        }
        Assert.Equal([@"C:\Keep"], s.UserPaths);
        Assert.Null(s.Check(@"C:\New"));
        Assert.Equal([@"C:\Keep"], new SettingsStore(file).Load().UserProtectedPaths);
    }

    [Fact]
    public void ReadOnlySettings_UsesUserPaths_NeverMovesCorruptFile()
    {
        var good = TempFile();
        File.WriteAllText(good, """{"userProtectedPaths":["C:\\Keep"]}""");
        Assert.NotNull(new ProtectionService(new FakeEnvironmentInfo(), new SettingsStore(good), readOnlySettings: true).Check(@"C:\Keep\a.txt"));

        var corrupt = TempFile();
        _files.Add(corrupt + ".bad");
        File.WriteAllText(corrupt, "{ not json");
        var store = new SettingsStore(corrupt);
        _ = new ProtectionService(new FakeEnvironmentInfo(), store, readOnlySettings: true);
        Assert.True(File.Exists(corrupt));
        Assert.False(File.Exists(corrupt + ".bad"));
        Assert.False(store.LoadedFromCorruptFile);
    }

    // A transient lock at startup (AV, indexer) makes the lenient Load() return an empty list. A later save must
    // merge with what is on disk instead of overwriting the user's whole protection list.
    private (string File, ProtectionService Service) StartedWhileSettingsLocked(params string[] onDisk)
    {
        var file = TempFile();
        var first = new ProtectionService(new FakeEnvironmentInfo(), new SettingsStore(file));
        foreach (var p in onDisk) first.AddUserPath(p);
        using var _ = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        var s = new ProtectionService(new FakeEnvironmentInfo(), new SettingsStore(file));
        Assert.Empty(s.UserPaths);
        return (file, s);
    }

    [Fact]
    public void StartupReadFailure_LaterAdd_KeepsOnDiskPaths()
    {
        var (file, s) = StartedWhileSettingsLocked(@"C:\Keep\A", @"C:\Keep\B");
        s.AddUserPath(@"C:\New");
        Assert.Equal([@"C:\Keep\A", @"C:\Keep\B", @"C:\New"], new SettingsStore(file).Load().UserProtectedPaths);
        Assert.Equal([@"C:\Keep\A", @"C:\Keep\B", @"C:\New"], s.UserPaths);
        Assert.Equal(ProtectionReason.User, s.Check(@"C:\Keep\A\x")!.Reason);
    }

    [Fact]
    public void StartupReadFailure_LaterRemove_KeepsOtherOnDiskPaths()
    {
        var (file, s) = StartedWhileSettingsLocked(@"C:\Keep\A", @"C:\Keep\B");
        s.RemoveUserPath(@"C:\Keep\A");
        Assert.Equal([@"C:\Keep\B"], new SettingsStore(file).Load().UserProtectedPaths);
        Assert.Equal([@"C:\Keep\B"], s.UserPaths);
        Assert.Null(s.Check(@"C:\Keep\A\x"));
    }

    [Fact]
    public void UserPaths_AddIsNormalizedAndDeduplicated_RemoveWorks()
    {
        var s = Svc();
        s.AddUserPath(@"C:\Projeler\");
        s.AddUserPath(@"c:\projeler");
        Assert.Equal([@"C:\Projeler"], s.UserPaths);
        s.RemoveUserPath(@"C:\PROJELER");
        Assert.Empty(s.UserPaths);
        Assert.Null(s.Check(@"C:\Projeler\a"));
    }

    [Theory]
    [InlineData(@"D:\System Volume Information\x")]
    [InlineData(@"E:\$Recycle.Bin\S-1-5\f")]
    [InlineData(@"C:\pagefile.sys")]
    [InlineData(@"d:\HIBERFIL.SYS")]
    [InlineData(@"F:\swapfile.sys")]
    public void Check_ProtectsSystemEntriesAtRootOfAnyDrive(string path) =>
        Assert.Equal(ProtectionReason.System, Svc().Check(path)!.Reason);

    [Fact]
    public void Check_SystemNamesBelowDriveRootAreNotMatched() =>
        Assert.Null(Svc().Check(@"D:\data\$Recycle.Bin\x"));

    [Fact]
    public void Check_EnvVarNamesAreCaseInsensitive_AndPathEntriesAreCleaned()
    {
        var s = Svc(env: new()
        {
            ["Path"] = @" ""C:\Quoted Dir\bin"" ;;%TOOLS%\sub\;%UNKNOWN_VAR_XYZ%\x;relative\bin",
            ["TOOLS"] = @"D:\tools",
            ["java_home"] = @"""C:\Java\jdk-17\""",
        });
        Assert.NotNull(s.Check(@"C:\Quoted Dir\bin\a"));
        Assert.NotNull(s.Check(@"D:\tools\sub\x"));
        Assert.NotNull(s.Check(@"C:\Java\jdk-17\bin"));
        Assert.Null(s.Check(@"D:\other"));
    }

    [Fact]
    public void Check_DoesNotProtectGradleUserHome() =>
        Assert.Null(Svc(env: new() { ["GRADLE_USER_HOME"] = @"C:\gradle-home" }).Check(@"C:\gradle-home\caches"));

    [Fact]
    public void Check_DevToolDriveRootIsIgnored() =>
        Assert.Null(Svc(dev: [@"C:\"]).Check(@"C:\Games\x"));

    [Fact]
    public void Check_ProtectsJdksAndAndroidSdk()
    {
        var s = Svc();
        Assert.Equal(ProtectionReason.DevTool, s.Check(@"C:\Users\u\.jdks\temurin-21\bin")!.Reason);
        Assert.Equal(ProtectionReason.DevTool, s.Check(@"C:\Users\u\AppData\Local\Android\Sdk\platforms")!.Reason);
    }

    [Fact]
    public void Check_ProtectsJetBrainsVsCodeUserAndNpmrcAndM2Settings()
    {
        var s = Svc();
        Assert.NotNull(s.Check(@"C:\Users\u\AppData\Roaming\JetBrains\IdeaIC\x"));
        Assert.NotNull(s.Check(@"C:\Users\u\AppData\Roaming\Code\User\settings.json"));
        Assert.Null(s.Check(@"C:\Users\u\AppData\Roaming\Code\Cache"));
        Assert.NotNull(s.Check(@"C:\Users\u\.npmrc"));
        Assert.NotNull(s.Check(@"C:\Users\u\.m2\settings.xml"));
        Assert.Null(s.Check(@"C:\Users\u\.m2\repository\x"));
        Assert.NotNull(s.Check(@"C:\Users\u\.vscode\extensions"));
    }

    [Fact]
    public void Check_ProtectsWslDistroPackagesAndDockerWsl()
    {
        var s = Svc();
        var pk = @"C:\Users\u\AppData\Local\Packages\";
        Assert.Equal(ProtectionReason.Wsl, s.Check(pk + @"CanonicalGroupLimited.Ubuntu_79rhkp1fndgsc\LocalState\x")!.Reason);
        Assert.Null(s.Check(pk + @"Microsoft.WindowsStore_8wekyb3d8bbwe\x"));
        Assert.Equal(ProtectionReason.System, s.Check(@"C:\Users\u\AppData\Local\Packages")!.Reason); // exact rule
        Assert.Equal(ProtectionReason.Wsl, s.Check(@"C:\Users\u\AppData\Local\Docker\wsl\data")!.Reason);
    }

    [Fact]
    public void Check_ReturnsMostSpecificMatch()
    {
        var s = Svc(env: new() { ["PATH"] = @"C:\Users\u\.ssh" });
        s.AddUserPath(@"C:\Users\u\.ssh\keys");
        Assert.Equal(ProtectionReason.User, s.Check(@"C:\Users\u\.ssh\keys\k")!.Reason);
    }

    [Fact]
    public void Check_RejectsRelativePath() =>
        Assert.Throws<ArgumentException>(() => Svc().Check(@"foo\bar"));

    private ProtectionService SvcAt(string profile, string[]? dev = null) =>
        new(new FakeEnvironmentInfo
        {
            UserProfile = profile, LocalAppData = profile + @"\AppData\Local", RoamingAppData = profile + @"\AppData\Roaming",
            DevToolInstallDirs = dev ?? [],
        }, new SettingsStore(TempFile()));

    [Fact]
    public void FindProtectedWithin_ParentOfProtectedRule_ReturnsRule()
    {
        using var t = new TempTree();
        Directory.CreateDirectory(Path.Combine(t.Root, "u", ".gradle"));
        var r = SvcAt(Path.Combine(t.Root, "u")).FindProtectedWithin(Path.Combine(t.Root, "u", ".gradle"));
        Assert.Equal(ProtectionReason.DevConfig, r!.Reason);
    }

    [Fact]
    public void FindProtectedWithin_SiblingPrefix_IsNull()
    {
        using var t = new TempTree();
        Directory.CreateDirectory(Path.Combine(t.Root, "pf", "GitHub"));
        var s = SvcAt(Path.Combine(t.Root, "u"), dev: [Path.Combine(t.Root, "pf", "GitHub Desktop")]);
        Assert.Null(s.FindProtectedWithin(Path.Combine(t.Root, "pf", "GitHub")));
    }

    [Fact]
    public void FindProtectedWithin_FindsNestedExt4Vhdx_AndIgnoresFilesAndEmptyDirs()
    {
        using var t = new TempTree();
        var f = t.File(@"a\b\ext4.vhdx", 1);
        Directory.CreateDirectory(Path.Combine(t.Root, "empty"));
        var s = SvcAt(Path.Combine(t.Root, "u"));
        Assert.Equal("ext4.vhdx", s.FindProtectedWithin(Path.Combine(t.Root, "a"))!.MatchedRule);
        Assert.Null(s.FindProtectedWithin(Path.Combine(t.Root, "empty")));
        Assert.Null(s.FindProtectedWithin(f));
    }

    [Fact]
    public void FindProtectedWithin_DriveRoot_IsProtected() =>
        Assert.NotNull(Svc().FindProtectedWithin(Path.GetPathRoot(Path.GetTempPath())!));

    [Fact]
    public void FindProtectedWithin_UserPathBelow_ReturnsUserRule()
    {
        using var t = new TempTree();
        Directory.CreateDirectory(Path.Combine(t.Root, "w", "keep"));
        var s = SvcAt(Path.Combine(t.Root, "u"));
        s.AddUserPath(Path.Combine(t.Root, "w", "keep"));
        Assert.Equal(ProtectionReason.User, s.FindProtectedWithin(Path.Combine(t.Root, "w"))!.Reason);
    }

    [Fact]
    public void FindProtectedWithin_EnumerationFailure_FailsClosed()
    {
        using var t = new TempTree();
        Directory.CreateDirectory(Path.Combine(t.Root, "w"));
        var s = SvcAt(Path.Combine(t.Root, "u"));
        s.EnumerateFiles = (_, _, _) => throw new IOException("boom");
        var r = s.FindProtectedWithin(Path.Combine(t.Root, "w"));
        Assert.Equal("could not verify contents", r!.MatchedRule);
    }

    [Fact]
    public void FindProtectedWithin_PackagesScanFailure_FailsClosed()
    {
        using var t = new TempTree();
        var profile = Path.Combine(t.Root, "u");
        Directory.CreateDirectory(Path.Combine(profile, @"AppData\Local\Packages"));
        var s = SvcAt(profile);
        s.EnumerateDirectories = (_, _) => throw new IOException("boom");
        Assert.Equal("could not verify contents", s.FindProtectedWithin(Path.Combine(profile, @"AppData\Local\Packages"))!.MatchedRule);
    }

    [Fact] public void FindRuleRootWithin_ReturnsRuleRootedBelowDirectory()
    {
        var r = Svc(dev: [@"D:\tools\Git"]).FindRuleRootWithin(@"D:\tools");
        Assert.Equal(ProtectionReason.DevTool, r!.Reason);
    }
    [Fact] public void FindRuleRootWithin_DirectoryEqualToRuleRoot_IsNotStrictlyBelow() => Assert.Null(Svc().FindRuleRootWithin(@"C:\Users\u\.ssh"));
    [Fact] public void FindRuleRootWithin_SiblingWithSamePrefix_IsNull() => Assert.Null(Svc(dev: [@"C:\Program Files\Git"]).FindRuleRootWithin(@"C:\Program Files\Gi"));
    [Fact] public void FindRuleRootWithin_ParentOfDevTool_IsFound() => Assert.Equal(ProtectionReason.DevTool, Svc(dev: [@"D:\tools\Git"]).FindRuleRootWithin(@"D:\tools")!.Reason);
    [Fact] public void FindRuleRootWithin_UnrelatedDirectory_IsNull() => Assert.Null(Svc().FindRuleRootWithin(@"C:\Games"));
    [Fact] public void FindRuleRootWithin_DriveRoot_ReportsSystem() => Assert.NotNull(Svc().FindRuleRootWithin(@"D:\"));
    [Fact] public void FindRuleRootWithin_FindsUserRule()
    {
        var s = Svc(); s.AddUserPath(@"C:\Games\Saves");
        Assert.Equal(ProtectionReason.User, s.FindRuleRootWithin(@"C:\Games")!.Reason);
    }
    [Fact] public void FindRuleRootWithin_NormalizesDotDotSegments_BeforeMatching() => Assert.NotNull(Svc().FindRuleRootWithin(@"C:\Windows\.."));

    [Theory]
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\ProgramData")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Program Files (x86)")]
    [InlineData(@"C:\Users\Public")]
    [InlineData(@"C:\Users\u")]
    [InlineData(@"C:\Users\u\AppData")]
    [InlineData(@"C:\Users\u\AppData\Roaming")]
    [InlineData(@"C:\Users\u\AppData\Local")]
    [InlineData(@"C:\Users\u\AppData\LocalLow")]
    [InlineData(@"C:\Users\u\Documents")]
    [InlineData(@"c:\users\u\downloads\")]
    public void Check_ExactSystemFolders_AreProtectedThemselves(string path) =>
        Assert.Equal(ProtectionReason.System, Svc().Check(path)!.Reason);

    [Theory]
    [InlineData(@"C:\ProgramData\SomeApp")]
    [InlineData(@"C:\Users\Public\Documents")]
    [InlineData(@"C:\Users\u\Documents\a.txt")]
    [InlineData(@"C:\Users\u\AppData\Local\Temp")]
    [InlineData(@"C:\Program Files\SomeApp")]
    [InlineData(@"C:\Users\other")]
    public void Check_ExactSystemFolders_DoNotProtectChildren(string path) => Assert.Null(Svc().Check(path));

    [Theory]
    [InlineData(@"C:\ProgramData\Microsoft\Windows\x")]
    [InlineData(@"C:\Program Files\WindowsApps\pkg")]
    [InlineData(@"C:\Program Files\Common Files\x")]
    [InlineData(@"C:\Program Files (x86)\Common Files\x")]
    [InlineData(@"C:\Program Files\Windows Defender\x")]
    [InlineData(@"C:\Program Files (x86)\Windows Defender")]
    [InlineData(@"C:\Users\Default\NTUSER.DAT")]
    [InlineData(@"C:\Recovery\x")]
    [InlineData(@"C:\Boot")]
    [InlineData(@"C:\$WinREAgent\x")]
    [InlineData(@"C:\Config.Msi\x")]
    public void Check_SubtreeSystemFolders_ProtectChildren(string path) =>
        Assert.Equal(ProtectionReason.System, Svc().Check(path)!.Reason);

    [Fact]
    public void Check_ReportsExactOnlyForFolderOnlyRules()
    {
        var s = Svc();
        Assert.True(s.Check(@"C:\Users\u")!.Exact);
        Assert.True(s.Check(@"C:\Users\u\Documents")!.Exact);
        Assert.False(s.Check(@"C:\Windows")!.Exact);
        Assert.False(s.Check(@"C:\Windows\System32")!.Exact);
        Assert.False(s.FindRuleRootWithin(@"C:\Users")!.Exact);
    }

    [Fact]
    public void Check_UserRuleOnExactSystemFolder_Wins()
    {
        var s = Svc();
        s.AddUserPath(@"C:\Users\u\Documents");
        var info = s.Check(@"C:\Users\u\Documents")!;
        Assert.Equal(ProtectionReason.User, info.Reason);
        Assert.False(info.Exact);
        Assert.Equal(ProtectionReason.User, s.Check(@"C:\Users\u\Documents\a.txt")!.Reason);
    }

    [Fact]
    public void Check_OneDriveRootIsExact()
    {
        var s = new ProtectionService(new FakeEnvironmentInfo { OneDriveDir = @"C:\Users\u\OneDrive" }, new SettingsStore(TempFile()));
        Assert.NotNull(s.Check(@"C:\Users\u\OneDrive"));
        Assert.Null(s.Check(@"C:\Users\u\OneDrive\x"));
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\Users\u")]
    [InlineData(@"C:\Users\u\AppData")]
    public void FindRuleRootWithin_ReportsContainedExactRoots(string dir) =>
        Assert.NotNull(Svc().FindRuleRootWithin(dir));

    [Fact]
    public void FindRuleRootWithin_NullForUnrelatedFolder() => Assert.Null(Svc().FindRuleRootWithin(@"C:\Games"));

    [Fact]
    public void FindProtectedWithin_ReportsContainedExactRoots_OnRealDirs()
    {
        using var t = new TempTree();
        var profile = Path.Combine(t.Root, "u");
        Directory.CreateDirectory(Path.Combine(profile, "Documents"));
        var s = new ProtectionService(new FakeEnvironmentInfo
        {
            UserProfile = profile,
            KnownFolders = new Dictionary<KnownFolder, string> { [KnownFolder.Documents] = Path.Combine(profile, "Documents") },
        }, new SettingsStore(TempFile()));
        Assert.NotNull(s.FindProtectedWithin(t.Root));
    }

    [Theory]
    [InlineData(@"C:\Users\u\AppData\Roaming\Microsoft\Protect\S-1-5-21\key")]
    [InlineData(@"C:\Users\u\AppData\Roaming\Microsoft\Protect")]
    [InlineData(@"C:\Users\u\AppData\Roaming\Microsoft\Credentials\ABC")]
    [InlineData(@"C:\Users\u\AppData\Roaming\Microsoft\Crypto\RSA\x")]
    [InlineData(@"C:\Users\u\AppData\Roaming\Microsoft\SystemCertificates\My")]
    [InlineData(@"C:\Users\u\AppData\Roaming\Microsoft\Windows\Start Menu")]
    [InlineData(@"C:\Users\u\AppData\Local\Microsoft\Windows\Explorer\thumbcache_256.db")]
    [InlineData(@"C:\Users\u\AppData\Local\Microsoft\Credentials\x")]
    [InlineData(@"C:\Users\u\AppData\Local\PCCleaner\settings.json")]
    [InlineData(@"C:\Users\u\AppData\Local\PCCleaner")]
    [InlineData(@"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe")]
    [InlineData(@"C:\Program Files (x86)\Microsoft\EdgeWebView\Application")]
    [InlineData(@"C:\Program Files (x86)\Microsoft\EdgeUpdate\x")]
    public void Check_PerUserWindowsData_AppDataAndEdge_AreProtectedSubtrees(string path) =>
        Assert.Equal(ProtectionReason.System, Svc().Check(path)!.Reason);

    [Theory]
    [InlineData(@"C:\Users\u\AppData\Roaming\Microsoft\Teams\cache")]
    [InlineData(@"C:\Users\u\AppData\Local\Microsoft\Edge\User Data\Default\Cache")]
    [InlineData(@"C:\Users\u\AppData\Local\PCCleanerOther")]
    [InlineData(@"C:\Program Files (x86)\Microsoft\Other")]
    public void Check_NeighboursOfPerUserWindowsData_AreNotProtected(string path) => Assert.Null(Svc().Check(path));

    [Theory]
    [InlineData(@"C:\Users\u\AppData\Roaming\Microsoft")]
    [InlineData(@"C:\Users\u\AppData\Local\Microsoft")]
    [InlineData(@"C:\Program Files (x86)\Microsoft")]
    public void FindRuleRootWithin_ParentsOfPerUserWindowsData_ReportContainedRule(string dir) =>
        Assert.Equal(ProtectionReason.System, Svc().FindRuleRootWithin(dir)!.Reason);

    [Fact]
    public void Check_PackagesIsExact_ChildrenStayRecyclable()
    {
        var s = Svc();
        Assert.Equal(ProtectionReason.System, s.Check(@"C:\Users\u\AppData\Local\Packages")!.Reason);
        Assert.Null(s.Check(@"C:\Users\u\AppData\Local\Packages\Microsoft.WindowsStore_8wekyb3d8bbwe"));
        Assert.Null(s.Check(@"C:\Users\u\AppData\Local\Packages\SomeApp_abc\LocalCache\x"));
    }

    // ---- R23: the Windows\Temp carve-out ----

    [Fact]
    public void CheckInWindowsTemp_IgnoresOnlyTheWindowsDirRule_ForWindowsTempAndBelow()
    {
        var s = Svc();
        Assert.Null(s.CheckInWindowsTemp(@"C:\Windows\Temp"));
        Assert.Null(s.CheckInWindowsTemp(@"C:\Windows\Temp\old.log"));
        Assert.Null(s.CheckInWindowsTemp(@"c:\windows\temp\Sub\x.tmp"));
    }

    [Fact]
    public void Check_DefaultBehavior_StillProtectsWindowsTemp()
    {
        // Disk map, recycling and every other category keep refusing Windows\Temp.
        var s = Svc();
        var info = s.Check(@"C:\Windows\Temp\old.log");
        Assert.Equal(ProtectionReason.System, info!.Reason);
        Assert.Equal("Windows", info.MatchedRule);
        Assert.Equal(ProtectionReason.System, s.Check(@"C:\Windows\Temp")!.Reason);
    }

    [Fact]
    public void CheckInWindowsTemp_OutsideWindowsTemp_IsTheFullCheck()
    {
        var s = Svc();
        Assert.Equal("Windows", s.CheckInWindowsTemp(@"C:\Windows\System32\x.dll")!.MatchedRule);
        Assert.Equal("Windows", s.CheckInWindowsTemp(@"C:\Windows")!.MatchedRule);
        Assert.Equal("Windows", s.CheckInWindowsTemp(@"C:\Windows\TempX\a")!.MatchedRule);   // sibling, same prefix
        Assert.Equal("Windows", s.CheckInWindowsTemp(@"C:\Windows\Temp2")!.MatchedRule);
        Assert.Equal(ProtectionReason.DevConfig, s.CheckInWindowsTemp(@"C:\Users\u\.ssh\id")!.Reason);
    }

    [Fact]
    public void CheckInWindowsTemp_EveryOtherRuleStillApplies()
    {
        var s = Svc(env: new() { ["PATH"] = @"C:\Windows\Temp\tools", ["JAVA_HOME"] = @"C:\Windows\Temp\jdk" },
            dev: [@"C:\Windows\Temp\devtool"]);
        s.AddUserPath(@"C:\Windows\Temp\keep");

        Assert.Equal(ProtectionReason.User, s.CheckInWindowsTemp(@"C:\Windows\Temp\keep\a.txt")!.Reason);
        Assert.Equal(ProtectionReason.EnvironmentVariable, s.CheckInWindowsTemp(@"C:\Windows\Temp\tools\x.exe")!.Reason);
        Assert.Equal(ProtectionReason.EnvironmentVariable, s.CheckInWindowsTemp(@"C:\Windows\Temp\jdk")!.Reason);
        Assert.Equal(ProtectionReason.DevTool, s.CheckInWindowsTemp(@"C:\Windows\Temp\devtool\bin")!.Reason);
        Assert.Equal(ProtectionReason.Wsl, s.CheckInWindowsTemp(@"C:\Windows\Temp\distro\ext4.vhdx")!.Reason);
        Assert.Null(s.CheckInWindowsTemp(@"C:\Windows\Temp\other.tmp"));
    }

    [Fact]
    public void CheckInWindowsTemp_DefaultPathEntryForTheWindowsDir_IsDroppedToo_ButNotDeeperOnes()
    {
        // The default PATH names %SystemRoot% itself: that entry protects the Windows directory, not its Temp folder.
        var s = Svc(env: new() { ["PATH"] = @"C:\Windows;C:\Windows\System32;C:\Windows\Temp" });
        Assert.Equal(ProtectionReason.EnvironmentVariable, s.CheckInWindowsTemp(@"C:\Windows\Temp\a.log")!.Reason);

        var s2 = Svc(env: new() { ["PATH"] = @"%SystemRoot%;C:\Windows\System32", ["SystemRoot"] = @"C:\Windows" });
        Assert.Null(s2.CheckInWindowsTemp(@"C:\Windows\Temp\a.log"));
        Assert.NotNull(s2.Check(@"C:\Windows\Temp\a.log"));
    }

    [Fact]
    public void CheckInWindowsTemp_UserRuleOnTheWindowsDirItself_StillProtects()
    {
        var s = Svc();
        s.AddUserPath(@"C:\Windows");
        Assert.Equal(ProtectionReason.User, s.CheckInWindowsTemp(@"C:\Windows\Temp\a.log")!.Reason);
    }

    [Fact]
    public void CheckInWindowsTemp_UsesTheEnvironmentsWindowsDir()
    {
        var s = new ProtectionService(new FakeEnvironmentInfo { WindowsDir = @"D:\Win" }, new SettingsStore(TempFile()));
        Assert.Null(s.CheckInWindowsTemp(@"D:\Win\Temp\a.log"));
        Assert.Equal(ProtectionReason.System, s.CheckInWindowsTemp(@"D:\Win\System32")!.Reason);
    }

    // --- ReloadAutoRules ---------------------------------------------------------------------------------------

    private static FakeEnvironmentInfo Env(string[]? dev = null, Dictionary<string, string>? vars = null) => new()
    {
        DevToolInstallDirs = dev ?? [],
        EnvironmentVariables = new Dictionary<string, string>(vars ?? new(), StringComparer.OrdinalIgnoreCase),
    };

    [Fact]
    public void ReloadAutoRules_DropsRemovedDevToolDir()
    {
        var s = new ProtectionService(Env(dev: [@"C:\Tools\jdk-11"]), new SettingsStore(TempFile()));
        Assert.NotNull(s.Check(@"C:\Tools\jdk-11\bin"));
        s.ReloadAutoRules(Env());
        Assert.Null(s.Check(@"C:\Tools\jdk-11\bin"));
    }

    [Fact]
    public void ReloadAutoRules_KeepsUserRules()
    {
        var s = new ProtectionService(Env(), new SettingsStore(TempFile()));
        s.AddUserPath(@"C:\Mine");
        s.ReloadAutoRules(Env());
        Assert.Equal(ProtectionReason.User, s.Check(@"C:\Mine\a")!.Reason);
    }

    [Fact]
    public void ReloadAutoRules_EnvVarStillProtects()
    {
        var s = new ProtectionService(Env(), new SettingsStore(TempFile()));
        Assert.Null(s.Check(@"C:\Tools\jdk-11\bin"));
        s.ReloadAutoRules(Env(vars: new() { ["JAVA_HOME"] = @"C:\Tools\jdk-11" }));
        Assert.Equal(ProtectionReason.EnvironmentVariable, s.Check(@"C:\Tools\jdk-11\bin")!.Reason);
    }

    [Fact]
    public void ReloadAutoRules_KeepsSystemRules()
    {
        var s = new ProtectionService(Env(), new SettingsStore(TempFile()));
        s.ReloadAutoRules(Env());
        Assert.Equal(ProtectionReason.System, s.Check(@"C:\Windows\System32\x.dll")!.Reason);
        Assert.NotNull(s.Check(@"C:\Users\u\.ssh\id_ed25519"));
    }

    // --- IdeConfig waiver --------------------------------------------------------------------------------------

    [Theory]
    [InlineData(@"C:\Users\u\AppData\Roaming\JetBrains\IntelliJIdea2024.1")]
    [InlineData(@"C:\Users\u\AppData\Roaming\Code\User\settings.json")]
    [InlineData(@"C:\Users\u\.vscode\extensions")]
    public void CheckWaivingIdeConfig_IdeConfig_IsNull(string path)
    {
        var s = Svc();
        Assert.NotNull(s.Check(path));
        Assert.Null(s.CheckWaiving(path, ProtectionWaiver.IdeConfig));
        Assert.NotNull(s.CheckWaiving(path, ProtectionWaiver.None));
    }

    [Theory]
    [InlineData(@"C:\Users\u\.ssh")]
    [InlineData(@"C:\Users\u\.gitconfig")]
    [InlineData(@"C:\Users\u\.npmrc")]
    [InlineData(@"C:\Users\u\.m2\settings.xml")]
    [InlineData(@"C:\Users\u\.gradle\gradle.properties")]
    [InlineData(@"C:\Users\u\.jdks\jdk-21")]
    [InlineData(@"C:\Windows\System32")]
    public void CheckWaivingIdeConfig_SshAndOtherRules_StillProtected(string path) =>
        Assert.NotNull(Svc().CheckWaiving(path, ProtectionWaiver.IdeConfig));

    [Fact]
    public void CheckWaivingIdeConfig_UserRuleInsideJetBrains_StillProtected()
    {
        var s = Svc();
        s.AddUserPath(@"C:\Users\u\AppData\Roaming\JetBrains\keep");
        Assert.Equal(ProtectionReason.User, s.CheckWaiving(@"C:\Users\u\AppData\Roaming\JetBrains\keep\a", ProtectionWaiver.IdeConfig)!.Reason);
    }

    [Fact]
    public void IsIdeConfigOnly_JetBrainsConfig_True() => Assert.True(Svc().IsIdeConfigOnly(@"C:\Users\u\AppData\Roaming\JetBrains\IntelliJIdea2024.1"));

    [Fact]
    public void IsIdeConfigOnly_FolderContainingSsh_False() => Assert.False(Svc().IsIdeConfigOnly(@"C:\Users\u"));

    [Fact]
    public void IsIdeConfigOnly_UnprotectedPath_False() => Assert.False(Svc().IsIdeConfigOnly(@"C:\Games\x"));

    [Fact]
    public void FindProtectedWithinWaiving_IdeConfig_SkipsIdeRoots_ButNotOtherConfig()
    {
        using var t = new TempTree();
        var profile = Path.Combine(t.Root, "u");
        var roaming = Path.Combine(t.Root, "Roaming");
        Directory.CreateDirectory(Path.Combine(roaming, "Code", "User"));
        Directory.CreateDirectory(Path.Combine(profile, ".m2"));
        var s = new ProtectionService(new FakeEnvironmentInfo { UserProfile = profile, RoamingAppData = roaming }, new SettingsStore(TempFile()));

        var code = Path.Combine(roaming, "Code");
        Assert.NotNull(s.FindProtectedWithin(code));
        Assert.Null(s.FindProtectedWithinWaiving(code, ProtectionWaiver.IdeConfig));
        Assert.NotNull(s.FindProtectedWithinWaiving(code, ProtectionWaiver.None));

        var m2 = Path.Combine(profile, ".m2");
        Assert.NotNull(s.FindProtectedWithinWaiving(m2, ProtectionWaiver.IdeConfig));
    }

    // --- StartMenuEntry waiver ---------------------------------------------------------------------------------

    private const string UserPrograms = @"C:\Users\u\AppData\Roaming\Microsoft\Windows\Start Menu\Programs";
    private const string CommonPrograms = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs";

    [Theory]
    [InlineData(UserPrograms + @"\Foo\Foo.lnk")]
    [InlineData(CommonPrograms + @"\Foo.LNK")]
    public void CheckWaivingStartMenu_LnkUnderPrograms_IsNull(string path)
    {
        var s = Svc();
        Assert.NotNull(s.Check(path));
        Assert.Null(s.CheckWaiving(path, ProtectionWaiver.StartMenuEntry));
        Assert.NotNull(s.CheckWaiving(path, ProtectionWaiver.None));
        Assert.NotNull(s.CheckWaiving(path, ProtectionWaiver.IdeConfig));
    }

    [Fact]
    public void CheckWaivingStartMenu_FolderUnderPrograms_IsNull()
    {
        using var t = new TempTree();
        var roaming = Path.Combine(t.Root, "Roaming");
        var programData = Path.Combine(t.Root, "ProgramData");
        var userFoo = Path.Combine(roaming, @"Microsoft\Windows\Start Menu\Programs\Foo");
        var commonFoo = Path.Combine(programData, @"Microsoft\Windows\Start Menu\Programs\Foo");
        Directory.CreateDirectory(userFoo);
        Directory.CreateDirectory(commonFoo);
        var s = new ProtectionService(new FakeEnvironmentInfo { RoamingAppData = roaming, ProgramData = programData }, new SettingsStore(TempFile()));
        foreach (var d in new[] { userFoo, commonFoo })
        {
            Assert.NotNull(s.Check(d));
            Assert.Null(s.CheckWaiving(d, ProtectionWaiver.StartMenuEntry));
            Assert.Null(s.FindProtectedWithinWaiving(d, ProtectionWaiver.StartMenuEntry));
            Assert.True(s.IsStartMenuEntry(d));
        }
    }

    [Fact]
    public void CheckWaivingStartMenu_OtherPathsStillProtected()
    {
        var s = Svc();
        s.AddUserPath(@"C:\Mine\keep.lnk");
        foreach (var path in new[]
                 {
                     UserPrograms, CommonPrograms,                                         // the Programs folders themselves
                     UserPrograms + @"\Foo\x.exe",                                          // not a shortcut
                     @"C:\Users\u\AppData\Roaming\Microsoft\Windows\Recent\x.lnk",          // not under Programs
                     @"C:\Users\u\AppData\Roaming\Microsoft\Windows\Start Menu\x.lnk",      // Start Menu, not Programs
                     @"C:\Users\u\AppData\Roaming\Microsoft\Credentials\x",
                     @"C:\Users\u\AppData\Roaming\Microsoft\Credentials\x.lnk",
                     @"C:\Mine\keep.lnk",                                                   // user rule
                 })
            Assert.True(s.CheckWaiving(path, ProtectionWaiver.StartMenuEntry) is not null, path);
    }

    [Fact]
    public void CheckWaivingStartMenu_UserRuleOnShortcut_StillProtects()
    {
        var s = Svc();
        s.AddUserPath(UserPrograms + @"\Foo\Foo.lnk");
        Assert.Equal(ProtectionReason.User, s.CheckWaiving(UserPrograms + @"\Foo\Foo.lnk", ProtectionWaiver.StartMenuEntry)!.Reason);
    }

    [Fact]
    public void IsStartMenuEntry_NonShortcutFileAndProgramsFolder_False()
    {
        var s = Svc();
        Assert.False(s.IsStartMenuEntry(UserPrograms));
        Assert.False(s.IsStartMenuEntry(CommonPrograms));
        Assert.False(s.IsStartMenuEntry(UserPrograms + @"\Foo\x.exe"));
        Assert.False(s.IsStartMenuEntry(@"C:\Users\u\AppData\Roaming\Microsoft\Windows\Recent\x.lnk"));
        Assert.True(s.IsStartMenuEntry(UserPrograms + @"\Foo\Foo.lnk"));
    }

    private ProtectionService StartMenuService(TempTree t, out string programs)
    {
        var roaming = Path.Combine(t.Root, "Roaming");
        programs = Path.Combine(roaming, @"Microsoft\Windows\Start Menu\Programs");
        Directory.CreateDirectory(programs);
        return new ProtectionService(new FakeEnvironmentInfo { RoamingAppData = roaming, ProgramData = Path.Combine(t.Root, "ProgramData") }, new SettingsStore(TempFile()));
    }

    [Fact]
    public void FindProtectedWithinWaiving_StartMenu_FolderHoldingExe_IsProtected()
    {
        using var t = new TempTree();
        var s = StartMenuService(t, out var programs);
        var foo = Path.Combine(programs, "Foo");
        Directory.CreateDirectory(Path.Combine(foo, "sub"));
        File.WriteAllText(Path.Combine(foo, "Foo.lnk"), "");
        File.WriteAllText(Path.Combine(foo, "sub", "x.exe"), "");
        Assert.Null(s.CheckWaiving(foo, ProtectionWaiver.StartMenuEntry));
        Assert.NotNull(s.FindProtectedWithinWaiving(foo, ProtectionWaiver.StartMenuEntry));
    }

    [Fact]
    public void FindProtectedWithinWaiving_StartMenu_FolderHoldingOnlyShortcuts_IsFree()
    {
        using var t = new TempTree();
        var s = StartMenuService(t, out var programs);
        var foo = Path.Combine(programs, "Foo");
        Directory.CreateDirectory(Path.Combine(foo, "sub"));
        File.WriteAllText(Path.Combine(foo, "Foo.lnk"), "");
        File.WriteAllText(Path.Combine(foo, "desktop.ini"), "");
        File.WriteAllText(Path.Combine(foo, "sub", "Bar.LNK"), "");
        Assert.Null(s.FindProtectedWithinWaiving(foo, ProtectionWaiver.StartMenuEntry));
    }

    [Fact]
    public void FindProtectedWithinWaiving_StartMenu_FolderHoldingJunction_IsProtected()
    {
        using var t = new TempTree();
        var s = StartMenuService(t, out var programs);
        var foo = Path.Combine(programs, "Foo");
        Directory.CreateDirectory(foo);
        var target = Path.Combine(t.Root, "target");
        Directory.CreateDirectory(target);
        t.Junction(Path.Combine(foo, "link"), target);
        Assert.NotNull(s.FindProtectedWithinWaiving(foo, ProtectionWaiver.StartMenuEntry));
    }

    [Fact]
    public void IsStartMenuEntry_AlternateDataStream_False()
    {
        var s = Svc();
        Assert.False(s.IsStartMenuEntry(UserPrograms + @"\Foo.exe:x.lnk"));
        Assert.NotNull(s.CheckWaiving(UserPrograms + @"\Foo.exe:x.lnk", ProtectionWaiver.StartMenuEntry));
    }

    [Fact]
    public void CheckWaivingStartMenu_DotDotEscapingPrograms_StillProtected()
    {
        var s = Svc();
        var p = UserPrograms + @"\..\..\Recent\x.lnk";
        Assert.False(s.IsStartMenuEntry(p));
        Assert.NotNull(s.CheckWaiving(p, ProtectionWaiver.StartMenuEntry));
    }
}
