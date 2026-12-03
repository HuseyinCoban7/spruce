using PcCleaner.Core.Hosting;

namespace PcCleaner.Core.Tests.Hosting;

public class ElevatedEnvironmentTests
{
    private static Func<string, string?> Env(params (string Name, string Value)[] vars) =>
        name => vars.FirstOrDefault(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

    [Theory]
    [InlineData("CORECLR_ENABLE_PROFILING", "1", "CORECLR_ENABLE_PROFILING")]
    [InlineData("COR_ENABLE_PROFILING", "1", "COR_ENABLE_PROFILING")]
    [InlineData("DOTNET_STARTUP_HOOKS", @"C:\x\hook.dll", "DOTNET_STARTUP_HOOKS")]
    [InlineData("DOTNET_ADDITIONAL_DEPS", @"C:\x\deps.json", "DOTNET_ADDITIONAL_DEPS")]
    [InlineData("CORECLR_ENABLE_PROFILING", "01", "CORECLR_ENABLE_PROFILING")]   // parsed as a number: still on
    [InlineData("CORECLR_ENABLE_PROFILING", "0x1", "CORECLR_ENABLE_PROFILING")]
    [InlineData("COR_ENABLE_PROFILING", " 2 ", "COR_ENABLE_PROFILING")]
    // R28: the app is published self-contained, so DOTNET_ROOT* cannot bring in another runtime; developers keep them.
    [InlineData("DOTNET_ROOT", @"C:\x\dotnet", null)]
    [InlineData("DOTNET_ROOT(x86)", @"C:\x\dotnet", null)]
    [InlineData("DOTNET_ROOT_X64", @"C:\x\dotnet", null)]
    [InlineData("CORECLR_ENABLE_PROFILING", "0", null)]  // profiler switched off
    [InlineData("CORECLR_ENABLE_PROFILING", " 0 ", null)]
    [InlineData("COR_ENABLE_PROFILING", "", null)]
    [InlineData("DOTNET_STARTUP_HOOKS", "", null)]
    [InlineData("DOTNET_ADDITIONAL_DEPS", "   ", null)]
    [InlineData("PATH", @"C:\Windows", null)]
    // R32: blank means only space, tab, CR, LF, VT, FF (the uninstaller's Pascal check uses the same set).
    [InlineData("DOTNET_STARTUP_HOOKS", "\t\r\n\v\f ", null)]
    [InlineData("DOTNET_STARTUP_HOOKS", "\u00A0", "DOTNET_STARTUP_HOOKS")]
    [InlineData("CORECLR_ENABLE_PROFILING", "\u00A00", "CORECLR_ENABLE_PROFILING")]
    [InlineData("CORECLR_ENABLE_PROFILING", "\t0\r\n", null)]
    [InlineData("CORECLR_ENABLE_PROFILING", "00", "CORECLR_ENABLE_PROFILING")]   // only the literal 0 is off
    [InlineData("CORECLR_ENABLE_PROFILING", "0x0", "CORECLR_ENABLE_PROFILING")]
    public void FirstDangerous_Detects(string name, string value, string? expected) =>
        Assert.Equal(expected, ElevatedEnvironment.FirstDangerous(Env((name, value))));

    [Fact]
    public void FirstDangerous_NothingSet_Null() => Assert.Null(ElevatedEnvironment.FirstDangerous(_ => null));

    [Fact]
    public void Scrub_ClearsWebViewVariablesAndTheDataDirOverride()
    {
        var cleared = new List<string>();
        ElevatedEnvironment.Scrub((name, value) =>
        {
            Assert.Null(value);
            cleared.Add(name);
        });

        Assert.Equal(
        [
            "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", "WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", "WEBVIEW2_USER_DATA_FOLDER",
            "WEBVIEW2_RELEASE_CHANNEL_PREFERENCE", "WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER", DataDirectory.EnvVar, "PCCLEANER_UI_URL",
        ], cleared);
        Assert.Equal(cleared.Take(5), ElevatedEnvironment.WebViewVars);
    }

    [Theory]
    [InlineData(@"C:\Program Files\PC Cleaner\x.exe", true)]
    [InlineData(@"c:\program files\pc cleaner\PcCleaner.App.exe", true)]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\PC Cleaner\x.exe", false)]
    [InlineData(@"C:\Program Files Evil\x.exe", false)]
    [InlineData(@"C:\Program Files", false)]
    [InlineData(@"C:\Program Files\x.exe", true)]
    [InlineData(@"C:\Program Files\..\Users\u\x.exe", false)]
    [InlineData(@"\\?\C:\Program Files\PC Cleaner\x.exe", false)]
    [InlineData(@"\\server\share\Program Files\x.exe", false)]
    [InlineData(@"Program Files\PC Cleaner\x.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsProtected_ProgramFilesOnly(string? exePath, bool expected) =>
        Assert.Equal(expected, InstallLocation.IsProtected(exePath, @"C:\Program Files"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"Program Files")]
    [InlineData(@"C:\")]
    public void IsProtected_NoUsableProgramFiles_False(string? programFiles) =>
        Assert.False(InstallLocation.IsProtected(@"C:\Program Files\PC Cleaner\x.exe", programFiles));
}
