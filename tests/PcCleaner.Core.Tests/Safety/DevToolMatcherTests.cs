using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Tests.Safety;

public class DevToolMatcherTests
{
    [Theory]
    [InlineData("Git version 2.47.0")]
    [InlineData("Python 3.12.4 (64-bit)")]
    [InlineData("Node.js")]
    [InlineData("Eclipse Temurin JDK with Hotspot 21.0.5+11 (x64)")]
    [InlineData("Java(TM) SE Development Kit 17")]
    [InlineData("Docker Desktop")]
    [InlineData("IntelliJ IDEA Community Edition 2025.2")]
    [InlineData("JetBrains Toolbox")]
    [InlineData("Microsoft Visual Studio Code (User)")]
    [InlineData("Android Studio")]
    [InlineData("OpenJDK 21")]
    [InlineData("my git client")]
    [InlineData("Digital Git")]
    public void IsDevTool_True(string name) => Assert.True(DevToolMatcher.IsDevTool(name));

    [Theory]
    [InlineData("Adobe Digital Editions")]
    [InlineData("GitHub Desktop")]
    [InlineData("Pythonista Helper")]
    [InlineData("Notepad++")]
    [InlineData(null)]
    [InlineData("")]
    public void IsDevTool_False(string? name) => Assert.False(DevToolMatcher.IsDevTool(name));
}
