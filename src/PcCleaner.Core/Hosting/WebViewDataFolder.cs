namespace PcCleaner.Core.Hosting;

public static class WebViewDataFolder
{
    /// <summary>
    /// WebView2 user-data folder. The elevated instance gets its own folder so it never shares a profile
    /// (and its lock) with the non-elevated instance that relaunched it, or with browser processes it left behind.
    /// </summary>
    public static string Get(string dataDir, bool elevated) =>
        Path.Combine(dataDir, elevated ? "WebView2-admin" : "WebView2");
}
