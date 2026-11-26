using PcCleaner.Core.Apps;
using Microsoft.Win32;

namespace PcCleaner.Core.Tests.Apps;

public class UninstallCommandTests
{
    private const string Win = @"C:\Windows";

    private static UninstallEntry Entry(string? uninstall, bool msi = false, string? code = null) =>
        new("App", null, null, null, null, null, uninstall, msi, code, null, false, InstallScope.Machine,
            new UninstallKeyRef(RegistryHive.LocalMachine, RegistryView.Default, @"SOFTWARE\x"));

    private static Func<string, bool> Exists(params string[] files) =>
        p => files.Contains(p, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Quoted_SplitsPathAndArguments()
    {
        var c = UninstallCommandParser.Parse(Entry("\"C:\\a b\\unins000.exe\" /S"), Win, Exists(@"C:\a b\unins000.exe"));
        Assert.Equal(new UninstallCommand(@"C:\a b\unins000.exe", "/S"), c);
    }

    [Fact]
    public void Unquoted_FindsLongestExistingExePrefix()
    {
        var c = UninstallCommandParser.Parse(Entry(@"C:\Program Files\X App\uninst.exe /x"), Win,
            Exists(@"C:\Program Files\X App\uninst.exe"));
        Assert.Equal(new UninstallCommand(@"C:\Program Files\X App\uninst.exe", "/x"), c);
    }

    [Theory]
    [InlineData("{ABC-1}")]
    [InlineData("ABC-1")]
    public void Msi_UsesMsiexecWithX_IgnoringTheCommandsOwnSwitch(string code)
    {
        var c = UninstallCommandParser.Parse(Entry("MsiExec.exe /I{OTHER}", msi: true, code: code), Win, _ => false);
        Assert.Equal(new UninstallCommand(@"C:\Windows\System32\msiexec.exe", "/X{ABC-1}"), c);
    }

    [Fact]
    public void Empty_Missing_AndNonExe_AreNull()
    {
        Assert.Null(UninstallCommandParser.Parse(Entry(null), Win, _ => true));
        Assert.Null(UninstallCommandParser.Parse(Entry("  "), Win, _ => true));
        Assert.Null(UninstallCommandParser.Parse(Entry("\"C:\\gone\\u.exe\" /S"), Win, _ => false));
        Assert.Null(UninstallCommandParser.Parse(Entry("\"C:\\x\\u.bat\" /S"), Win, _ => true));
        Assert.Null(UninstallCommandParser.Parse(Entry("u.exe /S"), Win, _ => true)); // not absolute
    }

    [Theory]
    [InlineData("\"C:\\x\\a.exe\" --min", @"C:\x\a.exe")]
    [InlineData(@"C:\Program Files\Foo Bar\bin\foobar.exe,0", @"C:\Program Files\Foo Bar\bin\foobar.exe")]
    [InlineData("\"C:\\x\\a.exe\",-3", @"C:\x\a.exe")]
    [InlineData("C:\\x\\a.exe --min", @"C:\x\a.exe")]
    public void ExePathOf_HandlesRunValuesAndIconReferences(string line, string expected) =>
        Assert.Equal(expected, UninstallCommandParser.ExePathOf(line, p => p.EndsWith(".exe") && p.Contains(@"\x\") || p.Contains("foobar")));

    [Fact]
    public void ExePathOf_NullForBlankOrMissing()
    {
        Assert.Null(UninstallCommandParser.ExePathOf(null, _ => true));
        Assert.Null(UninstallCommandParser.ExePathOf("", _ => true));
        Assert.Null(UninstallCommandParser.ExePathOf("\"C:\\x\\a.exe\"", _ => false));
    }
}
