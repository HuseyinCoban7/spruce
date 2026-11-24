using PcCleaner.Core.Actions;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Actions;

public class DiskActionsTests : IDisposable
{
    private readonly List<string> _files = new();
    private readonly List<TempTree> _trees = new();

    public void Dispose()
    {
        foreach (var f in _files) File.Delete(f);
        foreach (var t in _trees) t.Dispose();
    }

    private (DiskActions, FakeRecycleBin) Make(string? existing = null, long? capacity = long.MaxValue, string? sendFails = null,
        string? oneDrive = null, bool realPaths = false)
    {
        var settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        _files.Add(settings);
        var env = new FakeEnvironmentInfo { OneDriveDir = oneDrive };
        var bin = new FakeRecycleBin { Capacity = capacity, FailWith = sendFails };
        Func<string, bool> exists = realPaths
            ? p => p == existing || File.Exists(p) || Directory.Exists(p)
            : p => existing is not null && string.Equals(p, existing, StringComparison.OrdinalIgnoreCase);
        return (new DiskActions(new ProtectionService(env, new SettingsStore(settings)), new PersonalDataClassifier(env), bin, exists), bin);
    }

    [Fact] public void Protected_IsRefused_AndBinNotCalled()       { var (a, bin) = Make(existing: @"C:\Windows\x"); Assert.Equal(DeleteOutcome.RefusedProtected, a.SendToRecycleBin(@"C:\Windows\x", 1, true).Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void Personal_WithoutConfirmation_NeedsConfirmation() { var (a, bin) = Make(existing: @"C:\Users\u\Documents\a"); Assert.Equal(DeleteOutcome.NeedsPersonalConfirmation, a.SendToRecycleBin(@"C:\Users\u\Documents\a", 1, false).Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void Personal_WithConfirmation_IsRecycled()       { var (a, bin) = Make(existing: @"C:\Users\u\Documents\a"); Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(@"C:\Users\u\Documents\a", 1, true).Outcome); Assert.Single(bin.Sent); }
    [Fact] public void LargerThanBinCapacity_IsRefused_NeverDeleted() { var (a, bin) = Make(existing: @"C:\big.iso", capacity: 1000); Assert.Equal(DeleteOutcome.TooLargeForRecycleBin, a.SendToRecycleBin(@"C:\big.iso", 1001, false).Outcome); Assert.Empty(bin.Sent); }
    [Fact] public void UnknownCapacity_IsRefused()                  { var (a, _) = Make(existing: @"C:\x", capacity: null); Assert.Equal(DeleteOutcome.TooLargeForRecycleBin, a.SendToRecycleBin(@"C:\x", 1, false).Outcome); }
    [Fact] public void MissingPath_IsNotFound()                     { var (a, _) = Make(); Assert.Equal(DeleteOutcome.NotFound, a.SendToRecycleBin(@"C:\yok", 1, false).Outcome); }
    [Fact] public void LockedFile_ReturnsFailedWithDetail()         { var (a, _) = Make(existing: @"C:\x", sendFails: "in use"); var r = a.SendToRecycleBin(@"C:\x", 1, false); Assert.Equal(DeleteOutcome.Failed, r.Outcome); Assert.Equal("in use", r.Detail); }
    [Fact] public void PlainFile_IsRecycled()                       { var (a, bin) = Make(existing: @"C:\Games\x.bin"); Assert.Equal(DeleteOutcome.Recycled, a.SendToRecycleBin(@"C:\Games\x.bin", 1, false).Outcome); Assert.Equal([@"C:\Games\x.bin"], bin.Sent); }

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

    // Profile under a real temp dir so .gradle exists on disk; Check/FindProtectedWithin only need rules from env.
    private (DiskActions, FakeRecycleBin) MakeWithProfile(string profile)
    {
        var settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        _files.Add(settings);
        var env = new FakeEnvironmentInfo { UserProfile = profile, LocalAppData = profile + @"\AppData\Local", RoamingAppData = profile + @"\AppData\Roaming" };
        var bin = new FakeRecycleBin();
        return (new DiskActions(new ProtectionService(env, new SettingsStore(settings)), new PersonalDataClassifier(env), bin, p => Directory.Exists(p)), bin);
    }

    [Fact] public void ShellRecycleBin_DoubleNull_AppendsTwoNulls() => Assert.Equal("C:\\a\0\0", ShellRecycleBin.DoubleNull(@"C:\a"));
    [Fact] public void ShellRecycleBin_ExtractVolumeGuid()
    {
        Assert.Equal("{1234-abcd}", ShellRecycleBin.ExtractVolumeGuid(@"\\?\Volume{1234-abcd}\"));
        Assert.Null(ShellRecycleBin.ExtractVolumeGuid(@"C:\"));
    }
}
