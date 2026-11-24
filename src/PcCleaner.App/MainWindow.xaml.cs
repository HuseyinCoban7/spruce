using System.Windows;

namespace PcCleaner.App;

public partial class MainWindow : Window
{
    private readonly WebViewHost _host;

    public MainWindow(WebViewHost host)
    {
        _host = host;
        InitializeComponent();
        Loaded += async (_, _) => await _host.InitializeAsync(WebView);
        Closed += (_, _) => _host.Detach();
    }
}
