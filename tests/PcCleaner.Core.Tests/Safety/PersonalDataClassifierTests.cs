using PcCleaner.Core.Safety;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Safety;

public class PersonalDataClassifierTests
{
    [Fact]
    public void IsPersonal_TrueUnderKnownFoldersAndOneDrive_FalseElsewhere()
    {
        var c = new PersonalDataClassifier(new FakeEnvironmentInfo { OneDriveDir = @"C:\Users\u\OneDrive" });
        Assert.True(c.IsPersonal(@"C:\Users\u\Documents\a.docx"));
        Assert.True(c.IsPersonal(@"C:\Users\u\OneDrive\x"));
        Assert.False(c.IsPersonal(@"C:\Users\u\AppData\Local\Temp"));
    }

    [Fact]
    public void IsPersonal_SavedGamesIsAPersonalFolder()
    {
        var c = new PersonalDataClassifier(new FakeEnvironmentInfo());
        Assert.True(c.IsPersonal(@"C:\Users\u\Saved Games\Game\slot1.sav"));
        Assert.True(c.ContainsPersonal(@"C:\Users\u"));
    }

    [Fact]
    public void IsPersonal_FolderItselfAndCaseInsensitive_NotSiblingPrefix()
    {
        var c = new PersonalDataClassifier(new FakeEnvironmentInfo());
        Assert.True(c.IsPersonal(@"c:\users\u\downloads\"));
        Assert.False(c.IsPersonal(@"C:\Users\u\DocumentsBackup\a"));
    }

    [Fact]
    public void ContainsPersonal_TrueForStrictAncestors_FalseForSelfSiblingAndDescendants()
    {
        var c = new PersonalDataClassifier(new FakeEnvironmentInfo { OneDriveDir = @"C:\Data\OneDrive" });
        Assert.True(c.ContainsPersonal(@"C:\Data"));
        Assert.True(c.ContainsPersonal(@"C:\Users\u"));
        Assert.True(c.ContainsPersonal(@"C:\"));
        Assert.False(c.ContainsPersonal(@"C:\Data\OneDrive"));
        Assert.False(c.ContainsPersonal(@"C:\Data\OneDrive\x"));
        Assert.False(c.ContainsPersonal(@"C:\Data\One"));
        Assert.False(c.ContainsPersonal(@"C:\Users\u\AppData"));
    }
}
