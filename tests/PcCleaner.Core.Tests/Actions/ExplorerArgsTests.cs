using PcCleaner.Core.Actions;

namespace PcCleaner.Core.Tests.Actions;

public class ExplorerArgsTests
{
    [Fact]
    public void SelectArgs_QuotesPathWithSpaces() =>
        Assert.Equal(@"/select,""C:\Program Files (x86)\Steam""", ExplorerArgs.Select(@"C:\Program Files (x86)\Steam"));

    [Fact]
    public void FolderArgs_QuotesPathWithSpacesAndCommas() =>
        Assert.Equal(@"""C:\A, B\x""", ExplorerArgs.Folder(@"C:\A, B\x"));

    [Fact] public void Folder_DriveRoot_Unquoted() => Assert.Equal(@"C:\", ExplorerArgs.Folder(@"C:\"));

    [Fact] public void Select_DriveRoot_Unquoted() => Assert.Equal(@"/select,C:\", ExplorerArgs.Select(@"C:\"));

    [Fact]
    public void Args_TrailingBackslashTrimmed()
    {
        Assert.Equal(@"""C:\a b""", ExplorerArgs.Folder(@"C:\a b\"));
        Assert.Equal(@"/select,""C:\a b""", ExplorerArgs.Select(@"C:\a b\"));
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\a\")]
    [InlineData(@"C:\a b\\")]
    [InlineData(@"C:\a b/")]
    [InlineData(@"C:\a b")]
    public void Args_NeverContainEscapedQuote(string path)
    {
        Assert.DoesNotContain("\\\"", ExplorerArgs.Folder(path));
        Assert.DoesNotContain("\\\"", ExplorerArgs.Select(path));
    }

    [Theory]
    [InlineData("C:\\a\"b")]
    [InlineData(@"\\srv\x")]
    [InlineData(@"a\b")]
    [InlineData("C:\\a\u0001")]
    [InlineData("")]
    public void Args_RejectQuotesUncRelativeAndControlChars(string path)
    {
        Assert.Null(ExplorerArgs.Select(path));
        Assert.Null(ExplorerArgs.Folder(path));
    }
}
