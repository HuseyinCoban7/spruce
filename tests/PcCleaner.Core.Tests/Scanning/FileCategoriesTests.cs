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
    [InlineData("disk.vmdk", FileCategory.Archive)]
    [InlineData("install.WIM", FileCategory.Archive)]
    [InlineData("app-release.apk", FileCategory.Developer)]
    [InlineData("classes.dex", FileCategory.Developer)]
    [InlineData("mail.pst", FileCategory.Document)]
    [InlineData("cache.ost", FileCategory.Document)]
    [InlineData("level.uasset", FileCategory.Application)]
    [InlineData("pak01_dir.vpk", FileCategory.Application)]
    [InlineData("data.bin", FileCategory.Other)]
    [InlineData("save.dat", FileCategory.Other)]
    public void Classify(string n, FileCategory c) => Assert.Equal(c, FileCategories.Classify(n));

    [Fact]
    public void Count_MatchesEnum() => Assert.Equal(FileCategories.Count, Enum.GetValues<FileCategory>().Length);
}
