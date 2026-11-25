using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Tests.Scanning;

public class FileCategoriesTests
{
    [Theory]
    [InlineData("film.MKV", FileCategory.Video)]
    [InlineData("a.tar.gz", FileCategory.Archive)]
    [InlineData("README", FileCategory.Other)]
    [InlineData("x.dll", FileCategory.Application)]
    [InlineData("build.gradle", FileCategory.Developer)]
    [InlineData("y.unknownext", FileCategory.Other)]
    [InlineData("driver.sys", FileCategory.System)]
    [InlineData("song.flac", FileCategory.Audio)]
    [InlineData("pic.JPEG", FileCategory.Image)]
    [InlineData("notes.txt", FileCategory.Document)]
    [InlineData(".gitignore", FileCategory.Other)]
    [InlineData("trailing.", FileCategory.Other)]
    [InlineData("", FileCategory.Other)]
    public void Classify(string n, FileCategory c) => Assert.Equal(c, FileCategories.Classify(n));

    [Fact]
    public void Count_MatchesEnum() => Assert.Equal(FileCategories.Count, Enum.GetValues<FileCategory>().Length);
}
