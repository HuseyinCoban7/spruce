using PcCleaner.Core;
using System.Windows;
using System.Windows.Interop;

namespace PcCleaner.App;

public partial class MainWindow : Window
{
    private readonly WebViewHost _host;
    private readonly Func<bool> _isDeleting;
    private bool _sessionEnding;

    /// <param name="isDeleting">A clean is running: closing the window then asks first.</param>
    public MainWindow(WebViewHost host, Func<bool> isDeleting)
    {
        _host = host;
        _isDeleting = isDeleting;
        InitializeComponent();
        // Signing out or shutting down must not be held up by a question.
        Application.Current.SessionEnding += (_, _) => _sessionEnding = true;
        Closing += OnClosing;
        Loaded += OnLoaded;
        SourceInitialized += (_, _) => ApplyTitleBar();
        Activated += (_, _) => ApplyTitleBar();
        Closed += (_, _) => _host.Detach();
    }

    /// <summary>Restores and raises the window when a later launch is forwarded to this one.</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        // Toggling Topmost raises the window even when Windows refuses to hand over the foreground.
        Topmost = true;
        Topmost = false;
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_sessionEnding || !_isDeleting()) return;
        var answer = MessageBox.Show(this,
            "Temizlik sürüyor. Şimdi kapatırsan yarıda kalır: silinenler geri gelmez, kalanlar yerinde durur.\n\nYine de kapatılsın mı?",
            Product.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) e.Cancel = true;
    }

    private void ApplyTitleBar() => DarkTitleBar.Apply(new WindowInteropHelper(this).Handle);

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _host.InitializeAsync(WebView);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Startup failed: {ex}");
            MessageBox.Show($"Uygulama başlatılamadı: {ex.Message}", Product.Name,
                MessageBoxButton.OK, MessageBoxImage.Error);
            Application.Current.Shutdown();
        }
    }
}
