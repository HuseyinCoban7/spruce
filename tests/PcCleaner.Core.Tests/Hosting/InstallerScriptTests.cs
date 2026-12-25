using System.Text.RegularExpressions;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Notifications;

namespace PcCleaner.Core.Tests.Hosting;

/// <summary>Keeps installer\PCCleaner.iss in step with the constants the app uses to recognise its own install.</summary>
public class InstallerScriptTests
{
    private static string ReadScript()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "installer", "PCCleaner.iss");
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new FileNotFoundException(@"installer\PCCleaner.iss not found above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void AppId_MatchesSelfIdentityUninstallKey()
    {
        var match = Regex.Match(ReadScript(), @"^AppId=(.+?)\s*$", RegexOptions.Multiline);
        Assert.True(match.Success, "AppId= not found");

        var appId = match.Groups[1].Value.Replace("{{", "{"); // "{{" is Inno's escape for a literal brace
        const string suffix = "_is1";
        Assert.EndsWith(suffix, SelfIdentity.InnoUninstallKeyName);
        Assert.Equal(SelfIdentity.InnoUninstallKeyName[..^suffix.Length], appId);
    }

    [Fact]
    public void EveryShortcutAumid_MatchesNotificationRegistration()
    {
        var values = Regex.Matches(ReadScript(), @"AppUserModelID:\s*""([^""]*)""")
            .Select(m => m.Groups[1].Value).ToList();

        Assert.NotEmpty(values);
        Assert.All(values, v => Assert.Equal(NotificationRegistration.Aumid, v));
    }

    /// <summary>The value of a <c>[Setup]</c> directive, or null.</summary>
    private static string? Directive(string script, string name) =>
        Regex.Match(script, $@"^{Regex.Escape(name)}=(.*?)\s*$", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>The lines of a section (from its header to the next one), or null when the script has no such section.</summary>
    private static string? Section(string script, string name)
    {
        var m = Regex.Match(script, $@"^\[{Regex.Escape(name)}\]\s*$(.*?)(?=^\[[A-Za-z]+\]\s*$|\z)", RegexOptions.Multiline | RegexOptions.Singleline);
        return m.Success ? m.Groups[1].Value : null;
    }

    // Spec §6.6 / R25: per-machine in C:\Program Files (64-bit mode, so {autopf} is what InstallLocation.IsProtected checks).
    [Theory]
    [InlineData("PrivilegesRequired", "admin")]
    [InlineData("DefaultDirName", @"{autopf}\Spruce")]
    [InlineData("DisableDirPage", "yes")]
    [InlineData("UsePreviousAppDir", "no")]
    [InlineData("ArchitecturesAllowed", "x64compatible")]
    [InlineData("ArchitecturesInstallIn64BitMode", "x64compatible")]
    public void Setup_InstallsPerMachineIntoProgramFiles(string name, string value) =>
        Assert.Equal(value, Directive(ReadScript(), name));

    // Windows 10 2004 and later: setup refuses anything older than the Windows version the app is built against.
    [Fact]
    public void Setup_MinVersion_MatchesTheTargetFramework()
    {
        var script = ReadScript();
        var framework = System.Reflection.CustomAttributeExtensions
            .GetCustomAttribute<System.Runtime.Versioning.SupportedOSPlatformAttribute>(typeof(SelfIdentity).Assembly);
        Assert.NotNull(framework);
        Assert.Equal(framework.PlatformName, "Windows" + Directive(script, "MinVersion") + ".0");
        Assert.Contains("Windows 10 sürüm 2004", Directive(script, "WinVersionTooLowError"));
    }

    // Renamed from "PC Cleaner" to Spruce: the old machine-wide folder and shortcuts go, and only admin-only places are named.
    [Fact]
    public void Install_RemovesTheOldPcCleanerFolderAndShortcuts()
    {
        var section = Section(ReadScript(), "InstallDelete");
        Assert.NotNull(section);
        Assert.Contains(@"Type: filesandordirs; Name: ""{autopf}\PC Cleaner""", section);
        Assert.Contains(@"Type: files; Name: ""{autoprograms}\PC Cleaner.lnk""", section);
        Assert.Contains(@"Type: files; Name: ""{autodesktop}\PC Cleaner.lnk""", section);
        var names = Regex.Matches(section, @"Name:\s*""([^""]*)""").Select(m => m.Groups[1].Value).ToList();
        Assert.All(names, n => Assert.Matches(@"^\{(app|autopf|autoprograms|autodesktop)\}\\", n));
    }

    [Fact]
    public void Run_StartsTheAppAsTheOriginalUser()
    {
        var run = Section(ReadScript(), "Run");
        Assert.NotNull(run);
        var line = Assert.Single(run.Split('\n'), l => l.Contains(@"{app}\PcCleaner.App.exe", StringComparison.Ordinal));
        Assert.Matches(@"Flags:[^;]*\brunasoriginaluser\b", line);
    }

    // R29/R30: the uninstaller runs as administrator; it must never delete or write in a user-writable folder itself.
    [Fact]
    public void Uninstaller_NeverTouchesUserFoldersItself()
    {
        var script = ReadScript();
        Assert.Null(Section(script, "UninstallDelete"));
        Assert.Null(Section(script, "UninstallRun"));
        Assert.Null(Section(script, "Registry"));
        foreach (var call in new[] { "DelTree", "DeleteFile", "RemoveDir", "CreateDir", "ForceDirectories", "SaveStringToFile", "SaveStringsToFile" })
            Assert.DoesNotMatch($@"\b{call}\s*\(", script);
        foreach (var constant in new[] { "localappdata", "userappdata", "autoappdata", "userdocs", "userdesktop", "userprograms", "userstartmenu", "userpf", "usercf" })
            Assert.DoesNotContain("{" + constant + "}", script, StringComparison.OrdinalIgnoreCase);
    }

    // R30: the data question is asked before the files go; only a yes adds --delete-data to the app's cleanup.
    [Fact]
    public void Uninstall_PassesDeleteDataToTheCleanupOnlyOnYes()
    {
        var script = ReadScript();
        var body = Regex.Match(script, @"procedure CurUninstallStepChanged\(.*?^end;", RegexOptions.Multiline | RegexOptions.Singleline).Value;
        Assert.Contains("if CurUninstallStep = usUninstall then", body);

        Assert.Single(Regex.Matches(script, "--delete-data"));
        Assert.Matches(@"Params := '--uninstall-cleanup';", body);
        Assert.Matches(new Regex(@"\(not UninstallSilent\) and\s*\(MsgBox\('Geçmiş ve ayarlar da silinsin mi\?'.*?Yedekler klasörü\) silinmez\.'.*?MB_DEFBUTTON2\) = IDYES\) then\s*Params := Params \+ ' --delete-data';",
            RegexOptions.Singleline), body);
        Assert.Matches(@"Exec\(ExpandConstant\('\{app\}\\PcCleaner\.App\.exe'\), Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode\)", body);
    }

    // R32: the elevated uninstaller's environment comes partly from the user-writable HKCU\Environment. A profiler loads as
    // a native DLL before the app's own refusal can run, so the uninstaller checks first and never starts the app then.
    [Fact]
    public void Uninstall_DangerousEnvironment_GuardsTheAppExec()
    {
        var script = ReadScript();
        var check = Regex.Match(script, @"function FirstDangerousVariable\(\): String;.*?^end;", RegexOptions.Multiline | RegexOptions.Singleline).Value;
        Assert.NotEmpty(check);
        // Switches: off only when blank or exactly 0; code paths: any non-blank value. The first one set is named.
        Assert.Matches(new Regex(@"DangerousSwitches\(Switches\);\s*for I := 0 to GetArrayLength\(Switches\) - 1 do\s*begin\s*" +
            @"Value := TrimBlanks\(GetEnv\(Switches\[I\]\)\);\s*if \(Value <> ''\) and \(Value <> '0'\) then\s*begin\s*" +
            @"Result := Switches\[I\];\s*Exit;", RegexOptions.Singleline), check);
        Assert.Matches(new Regex(@"DangerousCodePaths\(CodePaths\);\s*for I := 0 to GetArrayLength\(CodePaths\) - 1 do\s*" +
            @"if TrimBlanks\(GetEnv\(CodePaths\[I\]\)\) <> '' then\s*begin\s*Result := CodePaths\[I\];\s*Exit;", RegexOptions.Singleline), check);
        Assert.True(check.IndexOf("DangerousSwitches(", StringComparison.Ordinal) < check.IndexOf("DangerousCodePaths(", StringComparison.Ordinal));

        var body = Regex.Match(script, @"procedure CurUninstallStepChanged\(.*?^end;", RegexOptions.Multiline | RegexOptions.Singleline).Value;
        Assert.Matches(new Regex(
            @"Dangerous := FirstDangerousVariable\(\);\s*if Dangerous <> '' then\s*Log\([^;]*Dangerous[^;]*\)\s*else\s*begin" +
            @"(?:(?!\bend;).)*?Exec\(ExpandConstant\('\{app\}\\PcCleaner\.App\.exe'\)", RegexOptions.Singleline), body);
        // The task fallback runs either way: after the guarded block, not inside it.
        Assert.Matches(new Regex(@"end;\s*\{[^}]*\}\s*Exec\(ExpandConstant\('\{sys\}\\schtasks\.exe'\)", RegexOptions.Singleline), body);
        Assert.Single(Regex.Matches(script, @"\{app\}\\PcCleaner\.App\.exe'\), Params"));
    }

    // R32, R34: the installer and the app judge the same variables, in the same order, the same way.
    [Theory]
    [InlineData("DangerousSwitches")]
    [InlineData("DangerousCodePaths")]
    public void Uninstall_DangerousVariables_MatchTheApp(string procedure)
    {
        var expected = procedure == "DangerousSwitches" ? ElevatedEnvironment.Switches : ElevatedEnvironment.CodePaths;
        var body = Regex.Match(ReadScript(), $@"^procedure {procedure}\(var Names: TArrayOfString\);.*?^end;",
            RegexOptions.Multiline | RegexOptions.Singleline).Value;
        Assert.NotEmpty(body);
        Assert.Matches($@"SetArrayLength\(Names, {expected.Count}\);", body);
        var names = Regex.Matches(body, @"Names\[(\d+)\] := '([A-Za-z0-9_]+)';").ToList();
        Assert.Equal(Enumerable.Range(0, expected.Count).Select(i => i.ToString()), names.Select(m => m.Groups[1].Value));
        Assert.Equal(expected, names.Select(m => m.Groups[2].Value));
        // Every assignment in the procedure is one of those plain names.
        Assert.Equal(names.Count, Regex.Matches(body, ":=").Count);
        foreach (var name in expected)
            Assert.Equal(name, ElevatedEnvironment.FirstDangerous(n => n.Equals(name, StringComparison.OrdinalIgnoreCase) ? "1" : null));
    }

    // Spec §6.6: the old per-user install (same AppId, under HKCU) is removed silently, as the user it belongs to.
    [Fact]
    public void Install_RemovesTheOldPerUserInstallSilentlyAsTheOriginalUser()
    {
        var script = ReadScript();
        var key = Regex.Match(script, @"OldUninstallKey = '([^']*)';");
        Assert.True(key.Success, "OldUninstallKey not found");
        Assert.Equal(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + SelfIdentity.InnoUninstallKeyName, key.Groups[1].Value);

        Assert.Contains("RegQueryStringValue(HKCU, OldUninstallKey, 'UninstallString', UninstallString)", script);
        Assert.Matches(@"ExecAsOriginalUser\(UninstallString, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE,\s*ewWaitUntilTerminated, ResultCode\)", script);
        Assert.Matches(new Regex(@"if CurStep = ssInstall then\s*RemoveOldPerUserInstall\(\);"), script);
    }
}
