using System.Globalization;
using PcCleaner.Core.History;

namespace PcCleaner.Core.Notifications;

/// <summary>All Windows notification texts. Numbers use tr-TR with one decimal; GB is 1024^3 bytes.</summary>
public static class NotificationText
{
    private const double Gib = 1024d * 1024 * 1024;
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public const string TestTitle = "Bildirimler çalışıyor";
    public const string TestBody = Product.Name + " bildirimleri bu bilgisayarda açık.";

    private static string Gb(long bytes) => (bytes / Gib).ToString("F1", Tr);

    public static string GrowthTitle(long bytes) => $"Disk {Gb(bytes)} GB büyüdü";

    public static string GrowthBody(GrowthRow? top) =>
        top is null ? "Ayrıntılar Geçmiş'te" : $"En çok: {top.Path} (+{Gb(top.DeltaBytes)} GB)";

    public static string LowSpaceTitle(long freeBytes) => $"Boş alan {Gb(freeBytes)} GB'a düştü";

    public static string LowSpaceBody(int thresholdGb) => $"C: sürücüsünde eşik {thresholdGb} GB";

    public static string UnusedTitle(int n) => $"{n} program uzun süredir açılmadı";

    public static string UnusedBody(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        2 => $"{names[0]}, {names[1]}",
        _ => $"{names[0]}, {names[1]} ve {names.Count - 2} tane daha",
    };
}
