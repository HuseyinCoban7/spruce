using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Tests.Safety;

public class OtherProfilesTests
{
    private readonly OtherProfiles _p = new(@"C:\Users\u", @"C:\Users\Public");

    [Theory]
    [InlineData(@"C:\Users\other", @"C:\Users\other")]
    [InlineData(@"C:\Users\other\", @"C:\Users\other")]
    [InlineData(@"C:\Users\OTHER\Documents\secret.txt", @"C:\Users\OTHER")]
    [InlineData(@"c:\users\other\AppData", @"c:\users\other")]
    public void RootOf_AnotherAccountsProfile(string path, string root) => Assert.Equal(root, _p.RootOf(path));

    [Theory]
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\Users\")]
    [InlineData(@"C:\Users\u")]
    [InlineData(@"C:\Users\U\Documents")]
    [InlineData(@"C:\Users\Public\Videos")]
    [InlineData(@"C:\Users\Default\NTUSER.DAT")]
    [InlineData(@"C:\Users\Default User")]
    [InlineData(@"C:\Users\All Users")]
    [InlineData(@"C:\Users2\other")]
    [InlineData(@"C:\Windows\Temp")]
    [InlineData(@"D:\Users\other")]
    public void RootOf_NotAnotherAccount(string path) => Assert.Null(_p.RootOf(path));

    [Fact]
    public void IsInside_OnlyBelowTheProfileRoot()
    {
        Assert.False(_p.IsInside(@"C:\Users\other"));
        Assert.True(_p.IsInside(@"C:\Users\other\Documents"));
        Assert.False(_p.IsInside(@"C:\Users\u\Documents"));
    }

    [Fact]
    public void Redact_ShowsOnlyTheProfileRoot()
    {
        Assert.Equal(@"C:\Users\other", _p.Redact(@"C:\Users\other\Documents\secret.txt"));
        Assert.Equal(@"C:\Users\u\Documents\a.txt", _p.Redact(@"C:\Users\u\Documents\a.txt"));
    }
}
