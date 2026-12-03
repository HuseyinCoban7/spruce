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
