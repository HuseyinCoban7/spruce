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
    [InlineData("PostgreSQL 17 ")]
    [InlineData("MySQL Server 8.4")]
    [InlineData("MongoDB 8.0.4 2008R2Plus SSL (64 bit)")]
    [InlineData("Microsoft .NET SDK 10.0.100 (x64)")]
    [InlineData("Microsoft SQL Server 2022 (64-bit)")]
    [InlineData("CMake")]
    [InlineData("Go Programming Language amd64 go1.25")]
    [InlineData("Rust 1.91 (MSVC 64-bit)")]
    [InlineData("DBeaver 25.2.0")]
    [InlineData("Postman x86_64 11.60")]
    [InlineData("Cursor (User)")]
    [InlineData("Windows Subsystem for Linux")]
    [InlineData("PowerShell 7-x64")]
    [InlineData("Inno Setup version 6.5.0")]
    public void IsDevTool_True(string name) => Assert.True(DevToolMatcher.IsDevTool(name));

    [Theory]
    [InlineData("Adobe Digital Editions")]
    [InlineData("GitHub Desktop")]
    [InlineData("Pythonista Helper")]
    [InlineData("Notepad++")]
    [InlineData("Rust")]                       // the game
    [InlineData("Custom Cursor for Windows")]
    [InlineData("Microsoft Windows Desktop Runtime - 10.0.1 (x64)")]
    [InlineData(null)]
    [InlineData("")]
    public void IsDevTool_False(string? name) => Assert.False(DevToolMatcher.IsDevTool(name));
}
