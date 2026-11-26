using PcCleaner.Core.Apps;

namespace PcCleaner.Core.Tests.Apps;

public class DevToolVersionsTests
{
    private static IReadOnlySet<string> Older(params (string Name, string? Version)[] apps) =>
        DevToolVersions.OlderIds(apps.Select((a, i) => ("id" + i, a.Name, a.Version)));

    [Fact]
    public void OlderJdkMarked() =>
        Assert.Equal(["id0"], Older(("Java SE Development Kit 11.0.2", null), ("Eclipse Temurin JDK 21", null)));

    [Fact]
    public void OlderNodeMarked() =>
        Assert.Equal(["id0"], Older(("Node.js 18", null), ("Node.js 20", null)));

    [Fact]
    public void OlderPythonMarked_ByMajorMinor() =>
        Assert.Equal(["id0"], Older(("Python 3.11.4", null), ("Python 3.12.1", null)));

    [Fact]
    public void PythonPatchDifference_NotOlder() =>
        Assert.Empty(Older(("Python 3.11.4", null), ("Python 3.11.9", null)));

    [Fact]
    public void OlderDotNetSdkMarked() =>
        Assert.Equal(["id0"], Older(("Microsoft .NET SDK 6.0.400 (x64)", null), ("Microsoft .NET SDK 8.0.100 (x64)", null)));

    [Fact]
    public void DotNetFrameworkSdk_NotInDotNetSdkFamily() =>
        Assert.Empty(Older(("Microsoft .NET Framework 4.8 SDK", null), ("Microsoft .NET SDK 8.0.100 (x64)", null)));

    [Fact]
    public void DotNetCoreSdk_JoinsFamily() =>
        Assert.Equal(["id0"], Older(("Microsoft .NET Core SDK 3.1.400", null), ("Microsoft .NET SDK 8.0.100 (x64)", null)));

    [Fact]
    public void SingleVersion_Empty() => Assert.Empty(Older(("Node.js 20", null)));

    [Fact]
    public void FamiliesAreIndependent() => Assert.Empty(Older(("Node.js 18", null), ("Python 3.12.1", null)));

    [Fact]
    public void VersionFieldUsedWhenNameHasNone() =>
        Assert.Equal(["id0"], Older(("Eclipse Temurin JDK with Hotspot", "11.0.2.0"), ("Eclipse Temurin JDK with Hotspot", "21.0.1.12")));

    [Fact]
    public void OldStyleJavaVersion_IsEight() =>
        Assert.Equal(["id0"], Older(("Java SE Development Kit", "1.8.0_211"), ("Java SE Development Kit 17", "17.0.1")));

    [Fact]
    public void WindowsSdk_IsNotAJdk() =>
        Assert.Empty(Older(("Windows Software Development Kit - Windows 10.0.19041", null), ("Eclipse Temurin JDK 21", null)));

    [Fact]
    public void UnrelatedApps_Empty() => Assert.Empty(Older(("Discord", "1.0"), ("Foo", "2.0")));
}
