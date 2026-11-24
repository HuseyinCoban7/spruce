using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Tests.Safety;

public class PathUtilTests
{
    [Theory]
    [InlineData(@"C:\a\b\", @"C:\a\b")]
    [InlineData(@"C:\a\b", @"C:\a\b")]
    [InlineData(@"C:\a\.\b\..\b\\", @"C:\a\b")]
    [InlineData(@"C:/a/b/", @"C:\a\b")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData(@"c:\", @"c:\")]
    public void Normalize_TrimsTrailingSeparatorExceptDriveRoot(string input, string expected) =>
        Assert.Equal(expected, PathUtil.Normalize(input));

    [Theory]
    [InlineData(@"relative\path")]
    [InlineData(@"C:drive-relative")]
    [InlineData(@"\rooted-no-drive")]
    [InlineData("")]
    [InlineData("  ")]
    public void Normalize_RejectsNonAbsolute(string input) =>
        Assert.Throws<ArgumentException>(() => PathUtil.Normalize(input));

    [Theory]
    [InlineData(@"C:\Program Files\Git", @"C:\Program Files\Git", true)]
    [InlineData(@"C:\Program Files\Git\bin\git.exe", @"C:\Program Files\Git", true)]
    [InlineData(@"c:\PROGRAM files\git", @"C:\Program Files\Git\", true)]
    [InlineData(@"C:\Program Files\GitHub Desktop", @"C:\Program Files\Git", false)]
    [InlineData(@"C:\Program Files", @"C:\Program Files\Git", false)]
    [InlineData(@"C:\Games\x", @"C:\", true)]
    [InlineData(@"C:\", @"C:\", true)]
    [InlineData(@"D:\x", @"C:\", false)]
    public void IsSameOrUnder_Cases(string path, string root, bool expected) =>
        Assert.Equal(expected, PathUtil.IsSameOrUnder(path, root));

    [Fact]
    public void IsDriveRoot_OnlyForRoots()
    {
        Assert.True(PathUtil.IsDriveRoot(@"C:\"));
        Assert.False(PathUtil.IsDriveRoot(@"C:\Users"));
    }
}
