using PcCleaner.Core;
using System.Windows;
using System.Windows.Interop;

namespace PcCleaner.App;

public partial class MainWindow : Window
{
    private readonly WebViewHost _host;

    public MainWindow(WebViewHost host)
    {
        _host = host;
        InitializeComponent();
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
