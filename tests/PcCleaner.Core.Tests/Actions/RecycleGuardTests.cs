using PcCleaner.Core.Actions;

namespace PcCleaner.Core.Tests.Actions;

public class RecycleGuardTests
{
    private const string Expected = @"C:\Users\u\Downloads\old\victim.dat";

    private static GuardResult Decide(string? finalPath, bool reparseAbove = false, Func<string, bool>? isProtected = null,
        Func<string, bool>? isPersonal = null, bool personalConfirmed = false) =>
        RecycleGuard.Decide(Expected, finalPath, reparseAbove, isProtected ?? (_ => false), isPersonal ?? (_ => false), personalConfirmed);

    // The PoC: a parent folder swapped for a junction, so the handle lands in an admin-only folder.
    [Theory]
    [InlineData(@"\\?\C:\Windows\System32\config\victim.dat")]
    [InlineData(@"\\?\C:\Users\u\Downloads\other\victim.dat")]
    [InlineData(@"\\?\UNC\srv\share\Users\u\Downloads\old\victim.dat")]
    [InlineData(@"\\?\Volume{0b1a2c3d-0000-0000-0000-100000000000}\Users\u\Downloads\old\victim.dat")]
    public void Decide_FinalPathDiffers_Skips(string finalPath) => Assert.Equal(GuardResult.Skip("changed"), Decide(finalPath));

    [Fact]
    public void Decide_NoFinalPath_Skips() => Assert.Equal(GuardResult.Skip("changed"), Decide(null));

    [Fact]
    public void Decide_ReparseAbove_Skips() => Assert.Equal(GuardResult.Skip("changed"), Decide(@"\\?\" + Expected, reparseAbove: true));

    [Fact]
    public void Decide_ProtectedFinalPath_Skips()
    {
        var seen = new List<string>();
        var r = Decide(@"\\?\C:\USERS\u\Downloads\old\victim.dat", isProtected: p => { seen.Add(p); return true; });
        Assert.Equal(GuardResult.Skip("protected"), r);
        // Judged on the real path (its own spelling), not on the string the scan reported.
        Assert.Equal([@"C:\USERS\u\Downloads\old\victim.dat"], seen);
    }

    [Fact]
    public void Decide_PersonalUnconfirmed_Skips() => Assert.Equal(GuardResult.Skip("personal"), Decide(@"\\?\" + Expected, isPersonal: _ => true));

    [Fact]
    public void Decide_PersonalConfirmed_Proceeds() =>
        Assert.Equal(GuardResult.Go, Decide(@"\\?\" + Expected, isPersonal: _ => true, personalConfirmed: true));

    [Theory]
    [InlineData(@"\\?\C:\Users\u\Downloads\old\victim.dat")]
    [InlineData(@"\\?\c:\users\U\downloads\OLD\victim.DAT")]
    [InlineData(@"C:\Users\u\Downloads\old\victim.dat")]
    [InlineData(@"\\?\C:\Users\u\Downloads\old\victim.dat\")]
    public void Decide_SamePath_Proceeds(string finalPath) => Assert.Equal(GuardResult.Go, Decide(finalPath));

    [Fact]
    public void Decide_DriveRootFolder_ComparesWithItsSeparator() =>
        Assert.Equal(GuardResult.Go, RecycleGuard.Decide(@"C:\", @"\\?\C:\", false, _ => false, _ => false, false));
}
