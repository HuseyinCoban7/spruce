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
    /// The first variable that loads foreign code into a .NET process (a profiler, a startup hook, extra dependencies), or
    /// null. They act before managed code runs, so the elevated copy can only refuse to go on.
    /// </summary>
    public static string? FirstDangerous(Func<string, string?> getEnv)
    {
        if (getEnv("CORECLR_ENABLE_PROFILING")?.Trim() == "1") return "CORECLR_ENABLE_PROFILING";
        if (getEnv("COR_ENABLE_PROFILING")?.Trim() == "1") return "COR_ENABLE_PROFILING";
        if (!string.IsNullOrWhiteSpace(getEnv("DOTNET_STARTUP_HOOKS"))) return "DOTNET_STARTUP_HOOKS";
        if (!string.IsNullOrWhiteSpace(getEnv("DOTNET_ADDITIONAL_DEPS"))) return "DOTNET_ADDITIONAL_DEPS";
        return null;
    }

    /// <summary>
    /// Clears <see cref="WebViewVars"/> and <see cref="DataDirectory.EnvVar"/> (the elevated copy always uses the default
    /// data folder) through <paramref name="setEnv"/>, e.g. <see cref="Environment.SetEnvironmentVariable(string, string?)"/>.
    /// </summary>
    public static void Scrub(Action<string, string?> setEnv)
    {
        foreach (var name in WebViewVars) setEnv(name, null);
        setEnv(DataDirectory.EnvVar, null);
    }
}
