using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Tests.Suggestions;

public class ProgramMatcherTests
{
    private static readonly InstalledProgram[] Sample =
    [
        new("IntelliJ IDEA", "JetBrains s.r.o.", null),
        new("Microsoft Visual Studio Code", "Microsoft Corporation", null),
        new("NVIDIA Graphics Driver", "NVIDIA Corporation", null),
        new("Discord", null, null),
    ];

    [Theory]
    [InlineData("JetBrains", true)]
    [InlineData("Postman", false)]
    [InlineData("Code", true)]
    [InlineData("NVIDIA Corporation", true)]
    [InlineData("Zoom", false)]
    [InlineData("discord", true)]
    public void IsInstalled_ByNameOrPublisher(string folder, bool expected) =>
        Assert.Equal(expected, ProgramMatcher.IsInstalled(folder, @"C:\Users\u\AppData\Roaming\" + folder, Sample));

    [Theory]
    [InlineData("TurkceProgrami")]   // compact form, folded
    [InlineData("Turkce")]           // token
    [InlineData("TÜRKÇE PROGRAMI")]
    [InlineData("Programi Data")]    // ı folds to i
    public void IsInstalled_FoldsDiacriticsAndDotlessI(string folder)
    {
        var progs = new[] { new InstalledProgram("Türkçe Programı", "İnönü Yazılım", null) };
        Assert.True(ProgramMatcher.IsInstalled(folder, @"C:\Users\u\AppData\Roaming\" + folder, progs));
    }

    [Fact]
    public void IsInstalled_FoldsPublisherWithDottedCapitalI()
    {
        var progs = new[] { new InstalledProgram("Qwxyz", "İnönü Yazılım", null) };
        Assert.True(ProgramMatcher.IsInstalled("Inonu", @"C:\Users\u\AppData\Roaming\Inonu", progs));
        Assert.Equal(["inonu", "yazilim"], ProgramMatcher.Tokens("İnönü Yazılım"));
    }

    [Fact]
    public void IsInstalled_ByInstallLocation()
    {
        var progs = new[] { new InstalledProgram("Xyzzy Tool", null, @"C:\Users\u\AppData\Local\Programs\Foo") };
        Assert.True(ProgramMatcher.IsInstalled("Foo", @"C:\Users\u\AppData\Local\Programs\Foo", progs));
        Assert.True(ProgramMatcher.IsInstalled("Sub", @"C:\Users\u\AppData\Local\Programs\Foo\Sub", progs));
        Assert.True(ProgramMatcher.IsInstalled("Programs", @"C:\Users\u\AppData\Local\Programs", progs));
        Assert.False(ProgramMatcher.IsInstalled("Bar", @"C:\Users\u\AppData\Local\Programs\Bar", progs));
        Assert.False(ProgramMatcher.IsInstalled("Foo2", @"C:\Users\u\AppData\Local\Programs\Foo2", progs));
    }

    [Fact]
    public void IsInstalled_IgnoresRelativeInstallLocation()
    {
        var progs = new[] { new InstalledProgram("Xyzzy Tool", null, "relative\\dir") };
        Assert.False(ProgramMatcher.IsInstalled("Bar", @"C:\Users\u\AppData\Roaming\Bar", progs));
    }

    [Fact]
    public void IsInstalled_ShortFolderNameDoesNotSubstringMatch()
    {
        var progs = new[] { new InstalledProgram("Photoshop Express", null, null) };
        Assert.False(ProgramMatcher.IsInstalled("Pho", @"C:\x\Pho", progs));
    }

    [Fact]
    public void Tokens_DropsShortAndStopwords() =>
        Assert.Equal(["visual", "studio", "code", "user"], ProgramMatcher.Tokens("Visual Studio Code x64 (User)"));

    [Fact]
    public void Tokens_SymbolsSeparate_NoDuplicates() =>
        Assert.Equal(["adobe", "acrobat"], ProgramMatcher.Tokens("Adobe® Acrobat Adobe"));

    [Theory]
    [InlineData("Link2EA")]
    [InlineData("EA Desktop")]
    [InlineData("Origin")]
    public void IsInstalled_FolderNamedUnlikeItsProgram_IsKnownByItsPublisher(string folder)
    {
        var ea = new InstalledProgram("EA app", "Electronic Arts", @"C:\Program Files\Electronic Arts\EA Desktop");
        var other = new InstalledProgram("Zoom", "Zoom Video Communications", null);
        Assert.True(ProgramMatcher.IsInstalled(folder, @"C:\ProgramData\" + folder, [other, ea]));
        Assert.False(ProgramMatcher.IsInstalled(folder, @"C:\ProgramData\" + folder, [other]));
    }
}
