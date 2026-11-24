using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PcCleaner.Core.Bridge;

namespace PcCleaner.App;

/// <summary>Owns WebView2 setup, the origin guard and the bridge message pump.</summary>
public sealed class WebViewHost
{
    private const string VirtualHost = "app.pccleaner.local";

    private readonly BridgeRouter _router;
    private readonly string _userDataFolder;
    private readonly string _expectedOrigin;
    private readonly string _startUrl;
    private WebView2? _webView;
    private volatile bool _closed;

    public WebViewHost(BridgeRouter router, string userDataFolder)
    {
        _router = router;
        _userDataFolder = userDataFolder;

        var devUrl = Environment.GetEnvironmentVariable("PCCLEANER_UI_URL");
        if (!string.IsNullOrWhiteSpace(devUrl) && Uri.TryCreate(devUrl, UriKind.Absolute, out var dev))
        {
            _startUrl = dev.AbsoluteUri;
            _expectedOrigin = dev.GetLeftPart(UriPartial.Authority);
        }
        else
        {
            _startUrl = $"https://{VirtualHost}/index.html";
            _expectedOrigin = $"https://{VirtualHost}";
        }
    }

    public async Task InitializeAsync(WebView2 webView)
    {
        _webView = webView;
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, _userDataFolder);
            webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x1b, 0x1b, 0x1f);
            await webView.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show("WebView2 çalışma zamanı bulunamadı. Lütfen Microsoft Edge WebView2 Runtime'ı yükleyin.",
                "PC Cleaner", MessageBoxButton.OK, MessageBoxImage.Error);
            Application.Current.Shutdown();
            return;
        }

        var core = webView.CoreWebView2;
        var settings = core.Settings;
#if DEBUG
        settings.AreDevToolsEnabled = true;
        settings.AreDefaultContextMenusEnabled = true;
#else
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
#endif
        settings.IsStatusBarEnabled = false;

        core.SetVirtualHostNameToFolderMapping(VirtualHost,
            Path.Combine(AppContext.BaseDirectory, "wwwroot"), CoreWebView2HostResourceAccessKind.Deny);

        core.NavigationStarting += (_, e) =>
        {
            if (!BridgeOriginPolicy.IsAllowed(e.Uri, _expectedOrigin)) e.Cancel = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += OnWebMessageReceived;
        _router.EventEmitted += OnRouterEvent;

        core.Navigate(_startUrl);
    }

    public void Detach()
    {
        _closed = true;
        _router.EventEmitted -= OnRouterEvent;
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!BridgeOriginPolicy.IsAllowed(e.Source, _expectedOrigin)) return;
        string request;
        try { request = e.TryGetWebMessageAsString(); }
        catch (ArgumentException) { return; }

        var response = await _router.HandleAsync(request); // resumes on the UI thread
        Post(response);
    }

    private void OnRouterEvent(string json)
    {
        if (_closed) return;
        Application.Current?.Dispatcher.InvokeAsync(() => Post(json));
    }

    private void Post(string json)
    {
        if (_closed || _webView?.CoreWebView2 is not { } core) return;
        core.PostWebMessageAsString(json);
    }
}
