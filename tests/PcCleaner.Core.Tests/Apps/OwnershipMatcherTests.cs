using PcCleaner.Core.Apps;

namespace PcCleaner.Core.Tests.Apps;

public class OwnershipMatcherTests
{
    [Theory]
    [InlineData("Discord 1.0.9172 (x64)", "Discord")]
    [InlineData("7-Zip 23.01 (x64)", "7-Zip")]
    [InlineData("Python 3.12.1 (64-bit)", "Python")]
    [InlineData("Zoom Workplace", "Zoom Workplace")]
    [InlineData("Node.js", "Node.js")]
    [InlineData("Mozilla Firefox (x64 tr)", "Mozilla Firefox")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("(x64)", "(x64)")]
    public void ProductName_StripsVersionArchitectureAndParentheses(string input, string expected) =>
        Assert.Equal(expected, OwnershipMatcher.ProductName(input));

    private static readonly OwnershipIdentity Discord = new("Discord", "Discord Inc.", ["Update", "Discord"]);

    [Theory]
    [InlineData("discord", OwnershipMatch.Exact)]
    [InlineData("Update", OwnershipMatch.Exact)]
    [InlineData("DiscordPTB", OwnershipMatch.Partial)]
    [InlineData("Data", OwnershipMatch.None)]
    [InlineData("dis", OwnershipMatch.None)]
    [InlineData("Unrelated Thing", OwnershipMatch.None)]
    public void Match_ClassifiesNames(string name, OwnershipMatch expected) =>
        Assert.Equal(expected, OwnershipMatcher.Match(name, Discord));

    [Fact]
    public void Match_SharedTokenIsPartial() =>
        Assert.Equal(OwnershipMatch.Partial, OwnershipMatcher.Match("Mozilla", new OwnershipIdentity("Mozilla Firefox", null, [])));

    [Fact]
    public void IsPublisher_IgnoresCorporateSuffix()
    {
        Assert.True(OwnershipMatcher.IsPublisher("Discord Inc", Discord));
        Assert.True(OwnershipMatcher.IsPublisher("discord", Discord));
        Assert.False(OwnershipMatcher.IsPublisher("Other", Discord));
        Assert.False(OwnershipMatcher.IsPublisher("Inc", Discord));
        Assert.False(OwnershipMatcher.IsPublisher("Discord", new OwnershipIdentity("Discord", null, [])));
    }
}
