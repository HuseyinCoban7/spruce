using PcCleaner.Core;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.Hosting;

namespace PcCleaner.App;

/// <summary>Owns WebView2 setup, the origin guard and the bridge message pump.</summary>
public sealed class WebViewHost
{
    private const string VirtualHost = "app.pccleaner.local";
    private const string WebView2DownloadPage = "https://developer.microsoft.com/microsoft-edge/webview2/consumer/";

    private readonly BridgeRouter _router;
    private readonly string _userDataFolder;
    private readonly string _expectedOrigin;
    private readonly string _startUrl;
    private readonly bool _usesDevServer;
    private WebView2? _webView;
    private volatile bool _closed;
    private readonly RestartLimit _reloads = new(3, TimeSpan.FromMinutes(1), () => DateTime.UtcNow);

    public WebViewHost(BridgeRouter router, string userDataFolder)
    {
        _router = router;
        _userDataFolder = userDataFolder;

        _startUrl = $"https://{VirtualHost}/index.html";
        _expectedOrigin = $"https://{VirtualHost}";
        _usesDevServer = false;
#if DEBUG
        // Dev-server override: Debug builds only, loopback http origins only; anything else is ignored.
        if (DevUiUrl.TryParse(Environment.GetEnvironmentVariable(DevUiUrl.EnvVar), out var dev))
        {
            _startUrl = dev!.AbsoluteUri;
            _expectedOrigin = dev.GetLeftPart(UriPartial.Authority);
            _usesDevServer = true;
        }
#endif
    }

    private static string WwwRoot => Path.Combine(AppContext.BaseDirectory, "wwwroot");

    public async Task InitializeAsync(WebView2 webView)
    {
        _webView = webView;
        if (!_usesDevServer && !File.Exists(Path.Combine(WwwRoot, "index.html")))
        {
            MessageBox.Show("Arayüz dosyaları bulunamadı. Önce 'npm --prefix ui run build' çalıştırın.",
                Product.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            Application.Current.Shutdown();
            return;
        }
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, _userDataFolder);
            webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x11, 0x12, 0x16);
            await webView.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            OfferWebView2Download();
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
        settings.AreBrowserAcceleratorKeysEnabled = false;
#endif
        settings.IsStatusBarEnabled = false;

        core.SetVirtualHostNameToFolderMapping(VirtualHost, WwwRoot, CoreWebView2HostResourceAccessKind.Deny);

        core.NavigationStarting += OnNavigationStarting;
        // Spec §2.5 F6, with the CSP in index.html: no frame leaves the app's origin and nothing is downloaded.
        core.FrameNavigationStarting += OnNavigationStarting;
        core.DownloadStarting += OnDownloadStarting;
        core.NewWindowRequested += OnNewWindowRequested;
        core.WebMessageReceived += OnWebMessageReceived;
        core.ProcessFailed += OnProcessFailed;
        _router.EventEmitted += OnRouterEvent;

        core.Navigate(_startUrl);
    }

    /// <summary>
    /// Part of Windows 11, but a few Windows 10 computers lack the runtime: Microsoft's download page is offered. Not from
    /// an elevated copy, which must not start a browser with administrator rights.
    /// </summary>
    private static void OfferWebView2Download()
    {
        const string missing = "Spruce'un penceresi Microsoft Edge WebView2 Runtime ile çizilir ve bu bilgisayarda bulunamadı.";
        if (new AppHost(null).IsElevated)
        {
            MessageBox.Show($"{missing}\n\nŞu adresten yükleyip Spruce'u yeniden aç:\n{WebView2DownloadPage}",
                Product.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var answer = MessageBox.Show(
            $"{missing}\n\nMicrosoft'un indirme sayfası açılsın mı? Yükledikten sonra Spruce'u yeniden aç.",
            Product.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            using var _ = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(WebView2DownloadPage) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show($"Sayfa açılamadı. Adres:\n{WebView2DownloadPage}", Product.Name, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public void Detach()
    {
        _closed = true;
        _router.EventEmitted -= OnRouterEvent;
        if (_webView?.CoreWebView2 is { } core)
        {
            core.WebMessageReceived -= OnWebMessageReceived;
            core.ProcessFailed -= OnProcessFailed;
            core.NavigationStarting -= OnNavigationStarting;
            core.FrameNavigationStarting -= OnNavigationStarting;
            core.DownloadStarting -= OnDownloadStarting;
            core.NewWindowRequested -= OnNewWindowRequested;
        }
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!BridgeOriginPolicy.IsAllowed(e.Uri, _expectedOrigin)) e.Cancel = true;
    }

    private static void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        e.Cancel = true;
        e.Handled = true; // no download UI either
    }

    private static void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
        => e.Handled = true;

    /// <summary>
    /// A crashed page would leave an empty window: it is loaded again (a few times at most; the router's state lives in
    /// this process, so nothing is lost). When the browser itself is gone, or the page keeps crashing, the user is told
    /// and the app ends, after any deletion that is still running.
    /// </summary>
    private async void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        try
        {
            if (_closed) return;
            var pageGone = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited;
            var browserGone = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
            if (!pageGone && !browserGone) return; // WebView2 restarts its helper processes itself
            System.Diagnostics.Debug.WriteLine($"WebView2 process failed: {e.ProcessFailedKind} ({e.Reason})");
            if (pageGone && _reloads.TryUse())
            {
                _webView?.CoreWebView2?.Reload();
                return;
            }
            _closed = true;
            await System.Windows.Threading.Dispatcher.Yield(); // the control must not be disposed inside its own event
            DropWebView();
            MessageBox.Show("Arayüz beklenmedik şekilde kapandı. Uygulama kapatılıyor; yeniden açabilirsin.",
                Product.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            while (_router.IsDeleting) await Task.Delay(200);
            Application.Current?.Shutdown();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Handling a WebView2 failure failed: {ex}");
        }
    }

    /// <summary>
    /// Takes the dead control out of the window. Every later use of it, also by <see cref="Detach"/> when the window
    /// closes, would throw and show the user a second, technical error.
    /// </summary>
    private void DropWebView()
    {
        if (_webView is not { } dead) return;
        _webView = null;
        try
        {
            if (dead.Parent is System.Windows.Controls.ContentControl parent) parent.Content = null;
            dead.Dispose();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Disposing the dead WebView2 failed: {ex}");
        }
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_closed) return;
        string? request = null;
        try
        {
            if (!BridgeOriginPolicy.IsAllowed(e.Source, _expectedOrigin)) return;
            request = e.TryGetWebMessageAsString();
            var response = await _router.HandleAsync(request); // resumes on the UI thread
            Post(response);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Bridge message failed: {ex}");
            TryPostInternalError(request, ex.Message);
        }
    }

    private void TryPostInternalError(string? request, string message)
    {
        try
        {
            if (request is null) return;
            using var doc = JsonDocument.Parse(request);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("id", out var id)) return;
            Post(JsonSerializer.Serialize(new
            {
                id,
                error = new { code = "internal", message },
            }));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Posting error response failed: {ex}");
        }
    }

    private void OnRouterEvent(string json)
    {
        if (_closed) return;
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            try { Post(json); }
            catch (Exception ex) when (!_closed)
            {
                System.Diagnostics.Debug.WriteLine($"Posting event failed: {ex}");
            }
            catch { /* window closed meanwhile */ }
        });
    }

    private void Post(string json)
    {
        if (_closed || _webView?.CoreWebView2 is not { } core) return;
        core.PostWebMessageAsString(json);
    }
}
