using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PcCleaner.Core;
using PcCleaner.Core.Bridge;

namespace PcCleaner.App;

/// <summary>
/// The elevated copy's own confirmation (design note 2026-12-04, option A). It belongs to this (elevated) process, so
/// programs of the same user, which can drive the de-elevated WebView2 page, cannot click or type into it (UIPI). It shows
/// only what the host resolved itself; "Vazgeç" is the default button and the confirm button unlocks after a short delay,
/// so a click meant for something else cannot land on it.
/// </summary>
internal sealed class AdminConsentWindow : Window
{
    private static readonly TimeSpan UnlockDelay = TimeSpan.FromSeconds(1.5);

    private static readonly Brush Background0 = Hex("#111216");
    private static readonly Brush Panel = Hex("#1a1c22");
    private static readonly Brush Text0 = Hex("#e6e8ec");
    private static readonly Brush Muted = Hex("#9aa0ab");
    private static readonly Brush Warn = Hex("#f0b44c");

    private readonly CheckBox? _personal;
    private readonly CheckBox? _protected;
    private readonly Button _confirm;
    private bool _unlocked;

    /// <summary>The answer once the user confirmed; null otherwise.</summary>
    public AdminConsentAnswer? Answer { get; private set; }

    public AdminConsentWindow(AdminConsentRequest request)
    {
        Title = $"{Product.Name} — yönetici onayı";
        Width = 600;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Background0;
        Foreground = Text0;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        SourceInitialized += (_, _) => DarkTitleBar.Apply(new WindowInteropHelper(this).Handle);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Line(Heading(request), 16, Text0, FontWeights.SemiBold));
        foreach (var line in Details(request)) root.Children.Add(Line(line, 13, Muted));

        if (request.Items.Count > 0)
        {
            var list = new StackPanel();
            foreach (var item in request.Items) list.Children.Add(Row(item));
            root.Children.Add(new Border
            {
                Background = Panel, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 12, 0, 0),
                Child = new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list },
            });
        }

        if (request.ProtectedReason is { } reason)
        {
            _protected = Check($"Bu program korunuyor ({ProtectionText(reason)}). Kaldırılacağını biliyorum.");
            _protected.Checked += (_, _) => Refresh();
            _protected.Unchecked += (_, _) => Refresh();
            root.Children.Add(_protected);
        }
        if (request.AsksPersonal)
        {
            var count = request.Items.Count(i => i.IsPersonal);
            _personal = Check($"Kişisel veri içeren {count} öğeyi de gönder (işaretlemezsen atlanır).");
            root.Children.Add(_personal);
        }

        root.Children.Add(Line(
            "Yönetici modunda arayüz, bu hesapta çalışan başka bir program tarafından da yönlendirilebilir. Bu pencere yalnızca " +
            "senin tıklamanı kabul eder. Bu işlemi sen başlatmadıysan Vazgeç'e bas.", 12, Muted, margin: new Thickness(0, 14, 0, 0)));

        var cancel = new Button { Content = "Vazgeç", IsCancel = true, IsDefault = true, MinWidth = 96, Padding = new Thickness(12, 5, 12, 5) };
        cancel.Click += (_, _) => DialogResult = false;
        _confirm = new Button
        {
            Content = ConfirmText(request.Kind), IsEnabled = false, MinWidth = 96, Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 0, 8, 0),
        };
        _confirm.Click += (_, _) =>
        {
            Answer = new AdminConsentAnswer(_personal?.IsChecked == true, _protected?.IsChecked == true);
            DialogResult = true;
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(_confirm);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;

        var timer = new DispatcherTimer { Interval = UnlockDelay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _unlocked = true;
            Refresh();
        };
        Loaded += (_, _) =>
        {
            cancel.Focus();
            timer.Start();
        };
        Closed += (_, _) => timer.Stop();
    }

    private void Refresh() => _confirm.IsEnabled = _unlocked && (_protected is null || _protected.IsChecked == true);

    private static string Heading(AdminConsentRequest r) => r.Kind switch
    {
        AdminActionKind.Uninstall => $"{r.Subject} yönetici olarak kaldırılsın mı?",
        AdminActionKind.CleanLeftovers => $"{r.Subject} kalıntılarından {r.TotalCount} öğe yönetici olarak temizlensin mi?",
        AdminActionKind.CleanSuggestions => $"{r.TotalCount} öneri yönetici olarak temizlensin mi?",
        AdminActionKind.EmptyRecycleBin => "Geri Dönüşüm Kutusu kalıcı olarak boşaltılsın mı?",
        _ => "Bu işlem yönetici olarak yapılsın mı?",
    };

    private static IEnumerable<string> Details(AdminConsentRequest r)
    {
        switch (r.Kind)
        {
            case AdminActionKind.Uninstall:
                if (r.Detail is { } d) yield return d;
                if (r.Command is { } c) yield return $"Çalıştırılacak kaldırıcı: {c}";
                yield return "Kaldırıcı yönetici yetkisiyle, UAC sorusu olmadan başlar.";
                break;
            case AdminActionKind.CleanLeftovers:
                yield return $"Toplam: {Size(r.TotalBytes)}. Dosya ve klasörler Geri Dönüşüm Kutusu'na gider; registry, servis ve görevler yedeklenip silinir.";
                break;
            case AdminActionKind.CleanSuggestions:
                yield return $"Toplam: {Size(r.TotalBytes)}. Öğeler Geri Dönüşüm Kutusu'na gider; önbellekler doğrudan temizlenir.";
                break;
            case AdminActionKind.EmptyRecycleBin:
                yield return $"{r.TotalCount} öğe, {Size(r.TotalBytes)}. Bu işlem geri alınamaz.";
                break;
        }
    }

    private static string ConfirmText(AdminActionKind kind) => kind switch
    {
        AdminActionKind.Uninstall => "Kaldır",
        AdminActionKind.EmptyRecycleBin => "Kalıcı olarak boşalt",
        _ => "Temizle",
    };

    private static FrameworkElement Row(AdminConsentItem i)
    {
        var tags = new List<string> { KindText(i.Kind), Size(i.SizeBytes) };
        if (i.IsPersonal) tags.Add("kişisel");
        if (i.RequiresAdmin) tags.Add("yönetici");
        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        panel.Children.Add(new TextBlock { Text = i.Name, Foreground = i.IsPersonal ? Warn : Text0, TextTrimming = TextTrimming.CharacterEllipsis });
        panel.Children.Add(new TextBlock
        {
            Text = $"{i.Location}  ·  {string.Join(" · ", tags)}", Foreground = Muted, FontSize = 11.5,
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = i.Location,
        });
        return panel;
    }

    private static string KindText(string kind) => kind switch
    {
        "Folder" => "Klasör",
        "File" => "Dosya",
        "RegKey" => "Registry anahtarı",
        "RegValue" => "Registry değeri",
        "Shortcut" => "Kısayol",
        "Task" => "Zamanlanmış görev",
        "Service" => "Servis",
        "Leftovers" => "Kalıntı",
        "Caches" => "Önbellek",
        "StaleFiles" => "Uzun süredir açılmamış",
        "Classic" => "Program",
        "Store" => "Store uygulaması",
        _ => kind,
    };

    private static string ProtectionText(string reason) => reason switch
    {
        "System" => "Windows sistem dosyası",
        "DevTool" => "geliştirici aracı",
        "EnvironmentVariable" => "ortam değişkeni (PATH vb.)",
        "DevConfig" => "geliştirici yapılandırması",
        "Wsl" => "WSL / Docker diski",
        "User" => "koruma listende",
        _ => "korumalı",
    };

    private static string Size(long? bytes)
    {
        if (bytes is not { } b) return "boyut bilinmiyor";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double v = b;
        var u = 0;
        while (v >= 1024 && u < units.Length - 1)
        {
            v /= 1024;
            u++;
        }
        return u == 0 ? $"{b} B" : v.ToString(v >= 100 ? "0" : "0.#", CultureInfo.GetCultureInfo("tr-TR")) + " " + units[u];
    }

    private static TextBlock Line(string text, double size, Brush color, FontWeight? weight = null, Thickness? margin = null) => new()
    {
        Text = text, FontSize = size, Foreground = color, FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
        Margin = margin ?? new Thickness(0, 4, 0, 0),
    };

    private static CheckBox Check(string text) => new()
    {
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Warn },
        Margin = new Thickness(0, 12, 0, 0),
    };

    private static SolidColorBrush Hex(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }
}
