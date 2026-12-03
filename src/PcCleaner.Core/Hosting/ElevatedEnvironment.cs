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

    /// <summary>Profiler switches: the runtime reads them as numbers, so <c>01</c> or <c>0x1</c> turn a profiler on too.</summary>
    private static readonly string[] ProfilerSwitches = ["CORECLR_ENABLE_PROFILING", "COR_ENABLE_PROFILING"];

    /// <summary>
    /// Any non-blank value loads foreign code: a startup hook, extra dependencies, or another .NET runtime for the apphost
    /// (defence in depth: a framework-dependent apphost has already used <c>DOTNET_ROOT*</c> before managed code runs).
    /// </summary>
    private static readonly string[] CodePathVars =
        ["DOTNET_STARTUP_HOOKS", "DOTNET_ADDITIONAL_DEPS", "DOTNET_ROOT", "DOTNET_ROOT(x86)", "DOTNET_ROOT_X64"];

    /// <summary>
    /// The first variable that loads foreign code into a .NET process (a profiler, a startup hook, extra dependencies,
    /// another runtime), or null. They act before managed code runs, so the elevated copy can only refuse to go on.
    /// </summary>
    public static string? FirstDangerous(Func<string, string?> getEnv)
    {
        foreach (var name in ProfilerSwitches)
            if (getEnv(name)?.Trim() is { Length: > 0 } v && v != "0") return name;
        foreach (var name in CodePathVars)
            if (!string.IsNullOrWhiteSpace(getEnv(name))) return name;
        return null;
    }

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
