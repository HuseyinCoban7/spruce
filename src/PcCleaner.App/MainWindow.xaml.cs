using System.Windows;

namespace PcCleaner.App;

public partial class MainWindow : Window
{
    private readonly WebViewHost _host;

    public MainWindow(WebViewHost host)
    {
        _host = host;
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += (_, _) => _host.Detach();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _host.InitializeAsync(WebView);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Startup failed: {ex}");
            MessageBox.Show($"Uygulama başlatılamadı: {ex.Message}", "PC Cleaner",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Application.Current.Shutdown();
        }
    }
}
