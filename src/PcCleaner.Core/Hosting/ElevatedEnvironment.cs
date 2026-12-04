namespace PcCleaner.Core.Hosting;

/// <summary>
/// What the elevated copy does with environment variables it inherited from the unelevated user (spec §2.5 F1). Those come
/// partly from <c>HKCU\Environment</c>, which any program the user runs can write.
/// </summary>
public static class ElevatedEnvironment
{
    /// <summary>
    /// Read by the WebView2 loader when the browser environment is created: extra Chromium switches (a remote debugging
    /// port), another browser runtime, another profile folder. Cleared before any WebView2 environment exists.
    /// </summary>
    public static readonly string[] WebViewVars =
    [
        "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", "WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", "WEBVIEW2_USER_DATA_FOLDER",
        "WEBVIEW2_RELEASE_CHANNEL_PREFERENCE", "WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER",
    ];

    /// <summary>
    /// Switches the runtime or its host reads as numbers (so <c>01</c> or <c>0x1</c> turn them on too): a profiler, notification
    /// profilers, host tracing (written to a file the user names), EventPipe output files, crash dumps written as the process.
    /// One is off only when blank or exactly <c>0</c> after trimming. <c>COR_ENABLE_PROFILING</c> is not listed (R34): .NET
    /// (Core) never reads it, and .NET Framework monitoring agents set it machine-wide. The uninstaller (installer\PCCleaner.iss,
    /// <c>DangerousSwitches</c>) holds the same names in the same order: keep them in step.
    /// </summary>
    public static IReadOnlyList<string> Switches { get; } =
    [
        "CORECLR_ENABLE_PROFILING", "CORECLR_ENABLE_NOTIFICATION_PROFILERS", "COREHOST_TRACE", "DOTNET_HOST_TRACE",
        "DOTNET_EnableEventPipe", "COMPlus_EnableEventPipe", "DOTNET_DbgEnableMiniDump", "COMPlus_DbgEnableMiniDump",
    ];

    /// <summary>
    /// Any non-blank value loads foreign code or opens a way in: a startup hook, extra dependencies, another garbage collector
    /// DLL, a diagnostic port. <c>DOTNET_ROOT*</c> is not listed (R28): the installed app is self-contained and carries its own
    /// runtime, so those variables do not reach it. The uninstaller (<c>DangerousCodePaths</c>) holds the same names in the
    /// same order: keep them in step.
    /// </summary>
    public static IReadOnlyList<string> CodePaths { get; } =
    [
        "DOTNET_STARTUP_HOOKS", "DOTNET_ADDITIONAL_DEPS", "DOTNET_GCPath", "COMPlus_GCPath", "DOTNET_DiagnosticPorts",
        "COMPlus_DiagnosticPorts",
    ];

    /// <summary>
    /// The first variable (<see cref="Switches"/>, then <see cref="CodePaths"/>) that would load foreign code into a .NET
    /// process or make it write where the user says, or null. These act while the runtime starts, before any of the app's
    /// own code runs: when the elevated copy sees one and refuses, a profiler or hook has already run as administrator. The
    /// refusal is only a last line; the protection is the check before the relaunch (<see cref="CheckElevation"/>, done by the
    /// normal copy on the environment the elevated copy will get) and, for the uninstaller's cleanup, the same check in
    /// installer\PCCleaner.iss (<c>FirstDangerousVariable</c>, R32) before it starts the app.
    /// </summary>
    public static string? FirstDangerous(Func<string, string?> getEnv)
    {
        foreach (var name in Switches)
            if (IsDangerous(name, getEnv(name))) return name;
        foreach (var name in CodePaths)
            if (IsDangerous(name, getEnv(name))) return name;
        return null;
    }

    /// <summary>Whether <paramref name="value"/> of the listed variable <paramref name="name"/> counts as set (case ignored).</summary>
    private static bool IsDangerous(string name, string? value)
    {
        var v = TrimBlanks(value);
        if (v.Length == 0) return false;
        return !Switches.Contains(name, StringComparer.OrdinalIgnoreCase) || v != "0";
    }

    /// <summary>
    /// Like <see cref="FirstDangerous"/>, over the entries of an environment block (<see cref="ParseBlock"/>). A name listed
    /// twice counts as set when any of its values does.
    /// </summary>
    public static string? FirstDangerousIn(IReadOnlyList<KeyValuePair<string, string>> entries)
    {
        foreach (var name in Switches.Concat(CodePaths))
            if (entries.Any(e => e.Key.Equals(name, StringComparison.OrdinalIgnoreCase) && IsDangerous(name, e.Value))) return name;
        return null;
    }

    /// <summary>
    /// The entries of a Windows environment block (<c>name=value\0name=value\0\0</c>, as <c>CreateEnvironmentBlock</c> gives
    /// it), in order. Parsing stops at the first empty entry. The name ends at the first <c>=</c> after its first character
    /// (so the hidden <c>=C:=C:\x</c> entries keep their name); an entry without one is skipped.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ParseBlock(string block)
    {
        var entries = new List<KeyValuePair<string, string>>();
        var start = 0;
        while (start < block.Length)
        {
            var end = block.IndexOf('\0', start);
            if (end < 0) end = block.Length;
            if (end == start) break;
            var entry = block[start..end];
            var eq = entry.IndexOf('=', 1);
            if (eq > 0) entries.Add(new(entry[..eq], entry[(eq + 1)..]));
            start = end + 1;
        }
        return entries;
    }

    public const string NotInstalled = "notInstalled";
    public const string UnsafeEnvironment = "unsafeEnvironment";

    /// <summary>
    /// Why this copy must not be relaunched elevated, or <c>(null, null)</c> when it may (spec §2.5 F1, R34):
    /// <see cref="NotInstalled"/> when it is not the Program Files install; <see cref="UnsafeEnvironment"/> when the
    /// environment the elevated copy would get (<paramref name="elevatedBlock"/>: built from the registry, user-writable
    /// <c>HKCU\Environment</c> included) sets one of the variables <see cref="FirstDangerous"/> knows, named in
    /// <c>Variable</c>. A block that cannot be read (null, or the reader throws) is unsafe too, with no name.
    /// </summary>
    public static (string? Reason, string? Variable) CheckElevation(bool installed, Func<string?> elevatedBlock)
    {
        if (!installed) return (NotInstalled, null);
        string? block;
        try { block = elevatedBlock(); }
        catch (Exception) { block = null; }
        if (block is null) return (UnsafeEnvironment, null);
        return FirstDangerousIn(ParseBlock(block)) is { } name ? (UnsafeEnvironment, name) : (null, null);
    }

    /// <summary>The characters trimmed as blank: space, tab, LF, VT, FF, CR (what the installer's Pascal check can match).</summary>
    private static readonly char[] Blanks = [' ', '\t', '\n', '\v', '\f', '\r'];

    private static string TrimBlanks(string? value) => value?.Trim(Blanks) ?? "";

    /// <summary>
    /// Clears <see cref="WebViewVars"/>, <see cref="DataDirectory.EnvVar"/> (the elevated copy always uses the default data
    /// folder) and <c>PCCLEANER_UI_URL</c> (a Debug build's dev-server page would get the bridge) through
    /// <paramref name="setEnv"/>, e.g. <see cref="Environment.SetEnvironmentVariable(string, string?)"/>.
    /// </summary>
    public static void Scrub(Action<string, string?> setEnv)
    {
        foreach (var name in WebViewVars) setEnv(name, null);
        setEnv(DataDirectory.EnvVar, null);
        setEnv(DevUiUrl.EnvVar, null);
    }
}
