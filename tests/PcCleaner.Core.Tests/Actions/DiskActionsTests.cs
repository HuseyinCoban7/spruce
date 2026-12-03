using PcCleaner.Core.Actions;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Actions;

public class DiskActionsTests : IDisposable
{
    private readonly List<string> _files = new();

    public void Dispose()
    {
        foreach (var f in _files) File.Delete(f);
    }

    private (DiskActions, FakeRecycleBin) Make(string? existing = null, long? capacity = long.MaxValue, string? sendFails = null,
        string? oneDrive = null, bool realPaths = false, Func<string, long>? measure = null)
    {
        var settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        _files.Add(settings);
        var env = new FakeEnvironmentInfo { OneDriveDir = oneDrive };
        var bin = new FakeRecycleBin { Capacity = capacity, FailWith = sendFails };
        Func<string, bool> exists = realPaths
            ? p => p == existing || File.Exists(p) || Directory.Exists(p)
            : p => existing is not null && string.Equals(p, existing, StringComparison.OrdinalIgnoreCase);
        // Made-up paths cannot be opened: the guard is told they are where they claim to be. Real paths use the real handle check.
        Func<string, PinnedPath>? pin = realPaths ? null : SamePath;
        return (new DiskActions(new ProtectionService(env, new SettingsStore(settings)), new PersonalDataClassifier(env), bin, exists, measure ?? (_ => 0), pin), bin);
    }

    private static PinnedPath SamePath(string p) => new(p, @"\\?\" + p, false);

    // Only rejected inputs here: a valid call would launch the real explorer.exe.
    [Theory]
    [InlineData(@"rel\x")]
    [InlineData(@"\\srv\share\x")]
    [InlineData("C:\\a\"b")]
    public void OpenInExplorer_InvalidPath_ReturnsFalse(string path) => Assert.False(Make().Item1.OpenInExplorer(path));

    [Fact]
    public void OpenFolder_MissingOrInvalidFolder_ReturnsFalse()
    {
        var a = Make().Item1;
        Assert.False(a.OpenFolder(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        Assert.False(a.OpenFolder(@"\\srv\share"));
    }

    [Fact] public void Protected_IsRefused_AndBinNotCalled()      { var (a, bin) = Make(existing: @"C:\Windows\x"); Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(@"C:\Windows\x", 1, true).Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void ProgramData_IsRefused_AndBinNotCalled()    { var (a, bin) = Make(existing: @"C:\ProgramData"); Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(@"C:\ProgramData", 1, true).Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void PublicUserFolder_IsRefused_AndBinNotCalled() { var (a, bin) = Make(existing: @"C:\Users\Public"); Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(@"C:\Users\Public", 1, true).Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void ProgramDataChild_IsRecycled()               { var (a, bin) = Make(existing: @"C:\ProgramData\SomeApp"); Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(@"C:\ProgramData\SomeApp", 1, true).Outcome); Assert.Single(bin.Sent); }
    [Fact] public void Personal_WithoutConfirmation_NeedsConfirmation() { var (a, bin) = Make(existing: @"C:\Users\u\Documents\a"); Assert.Equal(DeleteOutcome.NeedsPersonalConfirmation, a.SendToRecycleBin(@"C:\Users\u\Documents\a", 1, false).Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void Personal_WithConfirmation_IsRecycled()       { var (a, bin) = Make(existing: @"C:\Users\u\Documents\a"); Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(@"C:\Users\u\Documents\a", 1, true).Outcome); Assert.Single(bin.Sent); }
    [Fact] public void LargerThanBinCapacity_IsRefused_NeverDeleted() { var (a, bin) = Make(existing: @"C:\big.iso", capacity: 1000); Assert.Equal(DeleteOutcome.TooLargeForRecycleBin, a.SendToRecycleBin(@"C:\big.iso", 1001, false).Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void UnknownCapacity_IsRefused()                  { var (a, _) = Make(existing: @"C:\x", capacity: null); Assert.Equal(DeleteOutcome.TooLargeForRecycleBin, a.SendToRecycleBin(@"C:\x", 1, false).Outcome); }
    [Fact] public void UnknownCapacity_HasCapacityUnknownDetail()   { var (a, bin) = Make(existing: @"C:\x", capacity: null); Assert.Equal("capacity unknown", a.SendToRecycleBin(@"C:\x", 1, false).Detail); Assert.Empty(bin.Sent); }
    [Fact] public void TooLarge_HasNoDetail()                       { var (a, _) = Make(existing: @"C:\x", capacity: 10); Assert.Null(a.SendToRecycleBin(@"C:\x", 11, false).Detail); }
    // Capacity 0 means the bin is disabled (NukeOnDelete / NoRecycleFiles): the shell would delete even an empty folder permanently.
    [Fact] public void ZeroCapacity_EmptyItem_IsRefused_NeverDeleted() { var (a, bin) = Make(existing: @"C:\empty", capacity: 0); var r = a.SendToRecycleBin(@"C:\empty", 0, false); Assert.Equal(DeleteOutcome.TooLargeForRecycleBin, r.Outcome); Assert.Equal("recycling disabled", r.Detail); Assert.Empty(bin.Sent); }
    [Fact] public void MissingPath_IsNotFound()                     { var (a, _) = Make(); Assert.Equal(DeleteOutcome.NotFound, a.SendToRecycleBin(@"C:\yok", 1, false).Outcome); }
    [Fact] public void LockedFile_ReturnsFailedWithDetail()         { var (a, _) = Make(existing: @"C:\x", sendFails: "in use"); var r = a.SendToRecycleBin(@"C:\x", 1, false); Assert.Equal(DeleteOutcome.Failed, r.Outcome); Assert.Equal("in use", r.Detail); }
    // R19: a batch keeps a budget (free room left in the bin); an item over it is refused, never recycled.
    [Fact] public void OverRemainingBudget_IsBinFull_NeverSent()    { var (a, bin) = Make(existing: @"C:\x", measure: _ => 500); var r = a.SendToRecycleBin(@"C:\x", 100, false, budgetBytes: 499); Assert.Equal(DeleteOutcome.BinFull, r.Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void WithinBudget_IsRecycled_WithMeasuredBytes()  { var (a, bin) = Make(existing: @"C:\x", measure: _ => 500); var r = a.SendToRecycleBin(@"C:\x", 100, false, budgetBytes: 500); Assert.Equal(DeleteOutcome.Recycled, r.Outcome); Assert.Equal(500, r.MeasuredBytes); Assert.Single(bin.Sent); }
    [Fact] public void NoBudget_KeepsPerItemCheckOnly()             { var (a, bin) = Make(existing: @"C:\x", capacity: 1000, measure: _ => 900); Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(@"C:\x", 1, false).Outcome); Assert.Single(bin.Sent); }
    [Fact] public void PlainFile_IsRecycled()                       { var (a, bin) = Make(existing: @"C:\Games\x.bin"); Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(@"C:\Games\x.bin", 1, false).Outcome); Assert.Equal([@"C:\Games\x.bin"], bin.Sent); }

    // F2 (PoC): after the scan, a parent folder is swapped for a junction into a protected folder holding a file of the same name.
    [Fact]
    public void ParentSwappedForJunction_IsSkippedAsChanged_BinNotCalled()
    {
        using var t = new TempTree();
        var guarded = t.File(@"guarded\victim.dat", 10);
        var scanned = t.File(@"userdir\old\victim.dat", 10);
        var (a, bin) = Make(realPaths: true);
        Directory.Delete(Path.GetDirectoryName(scanned)!, recursive: true);
        t.Junction(@"userdir\old", "guarded");

        var r = a.SendToRecycleBin(scanned, 10, true);

        Assert.Equal(DeleteOutcome.Changed, r.Outcome);
        Assert.Empty(bin.Sent);
        Assert.True(File.Exists(guarded));
    }

    [Fact]
    public void RealFile_NothingChanged_IsRecycled()
    {
        using var t = new TempTree();
        var file = t.File(@"userdir\old\a.dat", 10);
        var (a, bin) = Make(realPaths: true);
        Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(file, 10, true).Outcome);
        Assert.Equal([file], bin.Sent);
    }

    // R18: the elevated copy keeps a sentinel in the item's parent until the bin call returns.
    [Fact]
    public void Elevated_ParentHoldsSentinelDuringTheBinCall()
    {
        using var t = new TempTree();
        var file = t.File(@"userdir\old\a.dat", 10);
        var parent = Path.GetDirectoryName(file)!;
        var seen = new List<string>();
        var bin = new CallbackRecycleBin(() => seen.AddRange(Directory.GetFiles(parent).Select(Path.GetFileName)!));
        var a = Elevated(bin);

        Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(file, 10, true).Outcome);
        Assert.Equal(2, seen.Count);
        Assert.Contains("a.dat", seen);
        Assert.Equal([file], Directory.GetFiles(parent)); // the sentinel is gone afterwards
    }

    [Fact]
    public void Elevated_SentinelCannotBePlanted_IsChanged_BinNotCalled()
    {
        using var t = new TempTree();
        var file = t.File(@"userdir\old\a.dat", 10);
        t.DenyCreate(@"userdir\old");
        var bin = new FakeRecycleBin();
        Assert.Equal(DeleteOutcome.Changed, Elevated(bin).SendToRecycleBin(file, 10, true).Outcome);
        Assert.Empty(bin.Sent);
    }

    [Fact]
    public void NotElevated_SentinelNotNeeded_IsRecycled()
    {
        using var t = new TempTree();
        var file = t.File(@"userdir\old\a.dat", 10);
        t.DenyCreate(@"userdir\old");
        var (a, bin) = Make(realPaths: true);
        Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(file, 10, true).Outcome);
        Assert.Equal([file], bin.Sent);
    }

    private DiskActions Elevated(IRecycleBin bin)
    {
        var settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        _files.Add(settings);
        var env = new FakeEnvironmentInfo();
        return new DiskActions(new ProtectionService(env, new SettingsStore(settings)), new PersonalDataClassifier(env), bin, elevated: true);
    }

    [Fact]
    public void Guard_HandleHeldUntilTheBinCallReturns()
    {
        var settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        _files.Add(settings);
        var env = new FakeEnvironmentInfo();
        var pin = new PinnedPath(@"C:\Games\x.bin", @"\\?\C:\Games\x.bin", false);
        var heldDuringSend = new List<bool>();
        var bin = new CallbackRecycleBin(() => heldDuringSend.Add(!pin.IsDisposed));
        var a = new DiskActions(new ProtectionService(env, new SettingsStore(settings)), new PersonalDataClassifier(env), bin,
            _ => true, _ => 0, _ => pin);

        Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(@"C:\Games\x.bin", 1, false).Outcome);
        Assert.Equal([true], heldDuringSend);
        Assert.True(pin.IsDisposed);
    }

    [Theory]
    [InlineData(@"\\?\C:\Windows\x.bin", false)] // lands elsewhere
    [InlineData(@"\\?\C:\Games\x.bin", true)]    // a link above
    [InlineData(null, false)]                    // could not be opened
    public void Guard_Skips_AsChanged_BinNotCalled(string? finalPath, bool reparseAbove)
    {
        var settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        _files.Add(settings);
        var env = new FakeEnvironmentInfo();
        var bin = new FakeRecycleBin();
        var a = new DiskActions(new ProtectionService(env, new SettingsStore(settings)), new PersonalDataClassifier(env), bin,
            _ => true, _ => 0, p => new PinnedPath(p, finalPath, reparseAbove));
        var r = a.SendToRecycleBin(@"C:\Games\x.bin", 1, true);
        Assert.Equal(DeleteOutcome.Changed, r.Outcome);
        Assert.Empty(bin.Sent);
    }

    [Fact]
    public void Changed_MapsToTheChangedSkipReason() => Assert.Equal("changed", PcCleaner.Core.Suggestions.SkipReasons.From(DeleteOutcome.Changed));

    private sealed class CallbackRecycleBin(Action onSend) : IRecycleBin
    {
        public long? GetMaxCapacityBytes(string path) => long.MaxValue;
        public bool TrySend(string path, out string? error) { onSend(); error = null; return true; }
    }

    [ShortNamesFact]
    public void ShortNameOfProtectedFolder_IsRefused_AndBinNotCalled()
    {
        // .ssh is protected under %USERPROFILE%; its 8.3 alias (SSH~1) names the same folder.
        using var t = new TempTree();
        var settings = Path.Combine(t.Root, "settings.json");
        var profile = Path.Combine(t.Root, "u");
        var ssh = Path.Combine(profile, ".ssh");
        Directory.CreateDirectory(ssh);
        File.WriteAllText(Path.Combine(ssh, "id_ed25519"), "key");
        var alias = ShortNames.Of(ssh);
        Assert.Contains("~", Path.GetFileName(alias));
        var env = new FakeEnvironmentInfo { UserProfile = profile };
        var bin = new FakeRecycleBin { Capacity = long.MaxValue };
        var a = new DiskActions(new ProtectionService(env, new SettingsStore(settings)), new PersonalDataClassifier(env), bin,
            p => File.Exists(p) || Directory.Exists(p), _ => 0);

        Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(alias, 1, true).Outcome);
        Assert.Empty(bin.Sent);
    }

    private const string JetBrains = @"C:\Users\u\AppData\Roaming\JetBrains\IntelliJIdea2024.1";
    private const string Shortcut = @"C:\Users\u\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Foo\Foo.lnk";

    [Fact] public void Recycle_WaiveIdeConfig_JetBrainsRecycled()   { var (a, bin) = Make(existing: JetBrains); Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(JetBrains, 1, true, null, ProtectionWaiver.IdeConfig).Outcome); Assert.Equal([JetBrains], bin.Sent); }
    [Fact] public void Recycle_NoWaiver_JetBrainsRefused()          { var (a, bin) = Make(existing: JetBrains); Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(JetBrains, 1, true, null, ProtectionWaiver.None).Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void Recycle_FourArgOverload_JetBrainsRefused()   { var (a, bin) = Make(existing: JetBrains); Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(JetBrains, 1, true).Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void Recycle_WaiveIdeConfig_SshRefused()          { const string ssh = @"C:\Users\u\.ssh\id_ed25519"; var (a, bin) = Make(existing: ssh); Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(ssh, 1, true, null, ProtectionWaiver.IdeConfig).Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void Recycle_WaiveStartMenu_ShortcutRecycled()    { var (a, bin) = Make(existing: Shortcut); Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(Shortcut, 1, true, null, ProtectionWaiver.StartMenuEntry).Outcome); Assert.Equal([Shortcut], bin.Sent); }
    [Fact] public void Recycle_NoWaiver_ShortcutRefused()           { var (a, bin) = Make(existing: Shortcut); Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(Shortcut, 1, true, null, ProtectionWaiver.None).Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void Recycle_WaiveStartMenu_RecentShortcutRefused() { const string p = @"C:\Users\u\AppData\Roaming\Microsoft\Windows\Recent\x.lnk"; var (a, bin) = Make(existing: p); Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(p, 1, true, null, ProtectionWaiver.StartMenuEntry).Outcome); Assert.Empty(bin.Sent); }

    [Fact]
    public void Recycle_WaiveIdeConfig_FolderHoldingSsh_Refused()
    {
        using var t = new TempTree();
        var profile = Path.Combine(t.Root, "u");
        Directory.CreateDirectory(Path.Combine(profile, ".ssh"));
        Directory.CreateDirectory(Path.Combine(profile, ".vscode"));
        var (a, bin) = MakeWithProfile(profile);
        Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(profile, 1, true, null, ProtectionWaiver.IdeConfig).Outcome);
        Assert.Empty(bin.Sent);
    }

    [Theory]
    [InlineData(false, DeleteOutcome.RefusedProtected)]
    [InlineData(true, DeleteOutcome.Recycled)]
    public void Recycle_WaiveStartMenu_Folder_OnlyWhenHoldingShortcutsOnly(bool shortcutsOnly, DeleteOutcome expected)
    {
        using var t = new TempTree();
        var profile = Path.Combine(t.Root, "u");
        var foo = Path.Combine(profile, @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Foo");
        Directory.CreateDirectory(foo);
        File.WriteAllText(Path.Combine(foo, "Foo.lnk"), "");
        File.WriteAllText(Path.Combine(foo, shortcutsOnly ? "desktop.ini" : "x.exe"), "");
        var (a, bin) = MakeWithProfile(profile);
        Assert.Equal(expected, a.SendToRecycleBin(foo, 1, true, null, ProtectionWaiver.StartMenuEntry).Outcome);
        Assert.Equal(shortcutsOnly ? 1 : 0, bin.Sent.Count);
    }

    [Fact]
    public void ParentOfProtectedRule_IsRefused()
    {
        // Real dir needed: FindProtectedWithin only looks at directories.
        using var t = new TempTree();
        var dir = Path.Combine(t.Root, "u", ".gradle");
        Directory.CreateDirectory(dir);
        var (a, bin) = MakeWithProfile(t.Root + @"\u");
        Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(dir, 1, true).Outcome);
        Assert.Empty(bin.Sent);
    }

    [Fact]
    public void AncestorOfPersonalFolder_NeedsConfirmation()
    {
        var (a, bin) = Make(existing: @"C:\Data", oneDrive: @"C:\Data\OneDrive");
        Assert.Equal(DeleteOutcome.NeedsPersonalConfirmation, a.SendToRecycleBin(@"C:\Data", 1, false).Outcome);
        Assert.Empty(bin.Sent);
        Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(@"C:\Data", 1, true).Outcome);
    }

    [Fact]
    public void DirectoryContainingExt4Vhdx_IsRefused()
    {
        using var t = new TempTree();
        t.File(@"distro\sub\ext4.vhdx", 10);
        var (a, bin) = Make(existing: Path.Combine(t.Root, "distro"), realPaths: true);
        Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(Path.Combine(t.Root, "distro"), 10, true).Outcome);
        Assert.Empty(bin.Sent);
    }

    [Fact]
    public void StaleSmallerSize_IsRemeasured_AndRefused()
    {
        var (a, bin) = Make(existing: @"C:\x", capacity: 1000, measure: _ => 2000);
        Assert.Equal(DeleteOutcome.TooLargeForRecycleBin, a.SendToRecycleBin(@"C:\x", 1, false).Outcome);
        Assert.Empty(bin.Sent);
    }

    [Fact]
    public void NegativeSize_IsNotTrusted()
    {
        var (a, bin) = Make(existing: @"C:\x", capacity: 1000, measure: _ => 5000);
        Assert.Equal(DeleteOutcome.TooLargeForRecycleBin, a.SendToRecycleBin(@"C:\x", -1, false).Outcome);
        Assert.Empty(bin.Sent);
    }

    [Fact]
    public void MeasureFailure_RefusesFailClosed()
    {
        var (a, bin) = Make(existing: @"C:\x", measure: _ => throw new IOException("boom"));
        Assert.Equal(DeleteOutcome.TooLargeForRecycleBin, a.SendToRecycleBin(@"C:\x", 1, false).Outcome);
        Assert.Empty(bin.Sent);
    }

    [Fact]
    public void RealMeasurer_SumsFiles_AndDoesNotFollowJunctions()
    {
        using var t = new TempTree();
        var f1 = t.File(@"d\a.bin", 100);
        t.File(@"d\sub\b.bin", 250);
        t.File(@"other\big.bin", 100000);
        t.Junction(@"d\link", "other");
        Assert.Equal(350, DiskActions.MeasureOnDisk(Path.Combine(t.Root, "d")));
        Assert.Equal(100, DiskActions.MeasureOnDisk(f1));
    }

    [Theory]
    [InlineData(@"\\?\C:\Windows\x")]
    [InlineData(@"\\.\C:\Windows\x")]
    [InlineData(@"\\localhost\c$\Users\u\.ssh")]
    [InlineData(@"\\server\share\x")]
    [InlineData("//server/share/x")]
    [InlineData(@"\/server\share\x")]
    [InlineData(@"relative\path")]
    [InlineData(@"C:foo")]
    public void UnsupportedPaths_AreRejected_WithoutThrowing(string path)
    {
        var (a, bin) = Make(existing: path);
        var r = a.SendToRecycleBin(path, 1, true);
        Assert.Equal(DeleteOutcome.Failed, r.Outcome);
        Assert.Equal("unsupported path", r.Detail);
        Assert.Empty(bin.Sent);
    }

    // Profile under a real temp dir so .gradle exists on disk; Check/FindProtectedWithin only need rules from env.
    private (DiskActions, FakeRecycleBin) MakeWithProfile(string profile)
    {
        var settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        _files.Add(settings);
        var env = new FakeEnvironmentInfo { UserProfile = profile, LocalAppData = profile + @"\AppData\Local", RoamingAppData = profile + @"\AppData\Roaming" };
        var bin = new FakeRecycleBin();
        return (new DiskActions(new ProtectionService(env, new SettingsStore(settings)), new PersonalDataClassifier(env), bin, p => Directory.Exists(p), _ => 0), bin);
    }

    [Fact] public void ShellRecycleBin_DoubleNull_AppendsTwoNulls() => Assert.Equal("C:\\a\0\0", ShellRecycleBin.DoubleNull(@"C:\a"));
    [Fact] public void ShellRecycleBin_ExtractVolumeGuid()
    {
        Assert.Equal("{1234-abcd}", ShellRecycleBin.ExtractVolumeGuid(@"\\?\Volume{1234-abcd}\"));
        Assert.Null(ShellRecycleBin.ExtractVolumeGuid(@"C:\"));
    }

    [Theory]
    [InlineData(0x78, "access denied")]   // DE_ACCESSDENIEDSRC
    [InlineData(0x5, "access denied")]    // ERROR_ACCESS_DENIED
    [InlineData(0x20, "SHFileOperation 0x20")]
    [InlineData(0x7C, "SHFileOperation 0x7C")]
    public void ShellRecycleBin_DescribeError(int code, string expected) => Assert.Equal(expected, ShellRecycleBin.DescribeError(code));

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(0, 0, false)]
    [InlineData(1, null, true)]
    [InlineData(null, 1, true)]
    [InlineData(0, 1, true)]
    [InlineData("1", null, false)]  // policy is a REG_DWORD; other kinds are ignored
    [InlineData(2, null, false)]
    public void ShellRecycleBin_NoRecycleFilesPolicy(object? hkcu, object? hklm, bool disabled) =>
        Assert.Equal(disabled, ShellRecycleBin.PolicyDisablesRecycling(hkcu, hklm));
}
