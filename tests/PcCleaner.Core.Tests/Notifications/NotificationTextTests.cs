using PcCleaner.Core.History;
using PcCleaner.Core.Notifications;

namespace PcCleaner.Core.Tests.Notifications;

public class NotificationTextTests
{
    private const long Gb = 1024L * 1024 * 1024;

    [Fact]
    public void UnusedBody_OneTwoAndMany()
    {
        Assert.Equal("A", NotificationText.UnusedBody(["A"]));
        Assert.Equal("A, B", NotificationText.UnusedBody(["A", "B"]));
        Assert.Equal("A, B ve 2 tane daha", NotificationText.UnusedBody(["A", "B", "C", "D"]));
    }

    [Fact]
    public void GrowthTitle_UsesDecimalComma()
    {
        Assert.Equal("Disk 12,4 GB büyüdü", NotificationText.GrowthTitle((long)(12.4 * Gb)));
    }

    [Fact]
    public void GrowthBody_WithAndWithoutRow()
    {
        Assert.Equal(@"En çok: C:\Users (+3,9 GB)", NotificationText.GrowthBody(new GrowthRow(@"C:\Users", (long)(3.9 * Gb))));
        Assert.Equal("Ayrıntılar Geçmiş'te", NotificationText.GrowthBody(null));
    }

    [Fact]
    public void LowSpaceAndUnusedAndTestTexts()
    {
        Assert.Equal("Boş alan 47,0 GB'a düştü", NotificationText.LowSpaceTitle(47 * Gb));
        Assert.Equal("C: sürücüsünde eşik 50 GB", NotificationText.LowSpaceBody(50));
        Assert.Equal("3 program uzun süredir açılmadı", NotificationText.UnusedTitle(3));
        Assert.Equal("Bildirimler çalışıyor", NotificationText.TestTitle);
        Assert.Equal("PC Cleaner bildirimleri bu bilgisayarda açık.", NotificationText.TestBody);
    }
}
