using PcCleaner.Core.Hosting;

namespace PcCleaner.Core.Tests.Hosting;

public class ElevatedEnvironmentTests
{
    private static Func<string, string?> Env(params (string Name, string Value)[] vars) =>
        name => vars.FirstOrDefault(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

    [Theory]
    [InlineData("CORECLR_ENABLE_PROFILING", "1", "CORECLR_ENABLE_PROFILING")]
    [InlineData("DOTNET_STARTUP_HOOKS", @"C:\x\hook.dll", "DOTNET_STARTUP_HOOKS")]
    [InlineData("DOTNET_ADDITIONAL_DEPS", @"C:\x\deps.json", "DOTNET_ADDITIONAL_DEPS")]
    [InlineData("CORECLR_ENABLE_PROFILING", "01", "CORECLR_ENABLE_PROFILING")]   // parsed as a number: still on
    [InlineData("CORECLR_ENABLE_PROFILING", "0x1", "CORECLR_ENABLE_PROFILING")]
    [InlineData("coreclr_enable_profiling", "1", "CORECLR_ENABLE_PROFILING")]   // names are case-insensitive
    // R34: notification profilers, host tracing, EventPipe and dump files, another GC, diagnostic ports.
    [InlineData("CORECLR_ENABLE_NOTIFICATION_PROFILERS", " 2 ", "CORECLR_ENABLE_NOTIFICATION_PROFILERS")]
    [InlineData("COREHOST_TRACE", "1", "COREHOST_TRACE")]
    [InlineData("DOTNET_HOST_TRACE", "1", "DOTNET_HOST_TRACE")]
    [InlineData("DOTNET_EnableEventPipe", "1", "DOTNET_EnableEventPipe")]
    [InlineData("COMPlus_EnableEventPipe", "1", "COMPlus_EnableEventPipe")]
    [InlineData("DOTNET_DbgEnableMiniDump", "1", "DOTNET_DbgEnableMiniDump")]
    [InlineData("COMPlus_DbgEnableMiniDump", "1", "COMPlus_DbgEnableMiniDump")]
    [InlineData("DOTNET_GCPath", @"C:\x\gc.dll", "DOTNET_GCPath")]
    [InlineData("COMPlus_GCPath", @"C:\x\gc.dll", "COMPlus_GCPath")]
    [InlineData("DOTNET_DiagnosticPorts", @"\\.\pipe\x", "DOTNET_DiagnosticPorts")]
    [InlineData("COMPlus_DiagnosticPorts", @"\\.\pipe\x", "COMPlus_DiagnosticPorts")]
    [InlineData("COREHOST_TRACE", "0", null)]
    [InlineData("DOTNET_EnableEventPipe", " 0 ", null)]
    [InlineData("DOTNET_GCPath", "  ", null)]
    // R34: .NET (Core) never reads COR_ENABLE_PROFILING; .NET Framework monitoring agents set it machine-wide.
    [InlineData("COR_ENABLE_PROFILING", "1", null)]
    // R28: the app is published self-contained, so DOTNET_ROOT* cannot bring in another runtime; developers keep them.
    [InlineData("DOTNET_ROOT", @"C:\x\dotnet", null)]
    [InlineData("DOTNET_ROOT(x86)", @"C:\x\dotnet", null)]
    [InlineData("DOTNET_ROOT_X64", @"C:\x\dotnet", null)]
    [InlineData("CORECLR_ENABLE_PROFILING", "0", null)]  // profiler switched off
    [InlineData("CORECLR_ENABLE_PROFILING", " 0 ", null)]
    [InlineData("CORECLR_ENABLE_PROFILING", "", null)]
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
    public void FirstDangerous_Detects(string name, string value, string? expected)
    {
        Assert.Equal(expected, ElevatedEnvironment.FirstDangerous(Env((name, value))));
        // The block check judges the same way.
        Assert.Equal(expected, ElevatedEnvironment.FirstDangerousIn([new(name, value)]));
    }

    [Fact]
    public void FirstDangerous_NothingSet_Null() => Assert.Null(ElevatedEnvironment.FirstDangerous(_ => null));

    [Fact]
    public void FirstDangerous_SwitchesBeforeCodePaths_InListOrder()
    {
        var all = ElevatedEnvironment.Switches.Concat(ElevatedEnvironment.CodePaths).ToList();
        for (var i = 0; i < all.Count; i++)
        {
            var set = all.Skip(i).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.Equal(all[i], ElevatedEnvironment.FirstDangerous(n => set.Contains(n) ? "1" : null));
            Assert.Equal(all[i], ElevatedEnvironment.FirstDangerousIn(set.Reverse().Select(n => new KeyValuePair<string, string>(n, "1")).ToList()));
        }
    }

    [Fact]
    public void ParseBlock_ReadsEntriesUpToTheDoubleNul()
    {
        var entries = ElevatedEnvironment.ParseBlock("=C:=C:\\x\0Path=C:\\Windows\0A=b=c\0EMPTY=\0noequals\0\0After=ignored\0\0");
        Assert.Equal(
        [
            new("=C:", "C:\\x"), new("Path", "C:\\Windows"), new("A", "b=c"), new("EMPTY", ""),
        ], entries);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\0")]
    [InlineData("\0\0")]
    public void ParseBlock_Empty_NoEntries(string block) => Assert.Empty(ElevatedEnvironment.ParseBlock(block));

    [Fact]
    public void ParseBlock_WithoutTerminator_KeepsTheLastEntry() =>
        Assert.Equal([new("A", "1"), new("B", "2")], ElevatedEnvironment.ParseBlock("A=1\0B=2"));

    [Fact]
    public void FirstDangerousIn_DuplicateName_AnySetValueCounts()
    {
        List<KeyValuePair<string, string>> entries = [new("CORECLR_ENABLE_PROFILING", "0"), new("coreclr_enable_profiling", "1")];
        Assert.Equal("CORECLR_ENABLE_PROFILING", ElevatedEnvironment.FirstDangerousIn(entries));
    }

    // R34 (a): the normal copy judges the environment the elevated copy will get, before it offers or performs the relaunch.
    [Fact]
    public void CheckElevation_NotInstalled_WinsAndNeverReadsTheBlock()
    {
        var read = false;
        Assert.Equal(("notInstalled", (string?)null), ElevatedEnvironment.CheckElevation(false, () => { read = true; return "CORECLR_ENABLE_PROFILING=1\0\0"; }));
        Assert.False(read);
    }

    [Fact]
    public void CheckElevation_SafeBlock_NotBlocked() =>
        Assert.Equal(((string?)null, (string?)null), ElevatedEnvironment.CheckElevation(true, () => "Path=C:\\Windows\0COR_ENABLE_PROFILING=1\0\0"));

    [Fact]
    public void CheckElevation_DangerousBlock_NamesTheVariable() =>
        Assert.Equal(("unsafeEnvironment", (string?)"CORECLR_ENABLE_PROFILING"),
            ElevatedEnvironment.CheckElevation(true, () => "Path=C:\\Windows\0CORECLR_PROFILER_PATH=C:\\x.dll\0CORECLR_ENABLE_PROFILING=1\0\0"));

    [Fact]
    public void CheckElevation_UnreadableBlock_UnsafeWithoutName()
    {
        Assert.Equal(("unsafeEnvironment", (string?)null), ElevatedEnvironment.CheckElevation(true, () => null));
        Assert.Equal(("unsafeEnvironment", (string?)null), ElevatedEnvironment.CheckElevation(true, () => throw new InvalidOperationException("boom")));
    }

    [Fact]
    public void Lists_AreDistinctPlainNames()
    {
        var all = ElevatedEnvironment.Switches.Concat(ElevatedEnvironment.CodePaths).ToList();
        Assert.Equal(all.Count, all.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(all, n => Assert.Matches("^[A-Za-z0-9_]+$", n));
        Assert.DoesNotContain("COR_ENABLE_PROFILING", all);
    }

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
