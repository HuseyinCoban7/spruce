using Microsoft.Win32;
using PcCleaner.Core.Notifications;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Notifications;

public class NotificationRegistrationTests
{
    private const string Exe = @"C:\Apps\PcCleaner\PcCleaner.exe";
    private const string Icon = @"C:\Apps\PcCleaner\icon.png";

    [Fact]
    public void Register_WritesAumidAndProtocol()
    {
        using var t = new TestRegistryKey();
        new NotificationRegistration(t.Key, Exe, Icon).Register();

        using var aumid = t.Key.OpenSubKey(@"AppUserModelId\PcCleaner.App");
        Assert.NotNull(aumid);
        Assert.Equal("PC Cleaner", aumid!.GetValue("DisplayName"));
        Assert.Equal(Icon, aumid.GetValue("IconUri"));

        using var proto = t.Key.OpenSubKey("pccleaner");
        Assert.NotNull(proto);
        Assert.Equal("URL:PC Cleaner", proto!.GetValue(""));
        Assert.Equal("", proto.GetValue("URL Protocol"));
        using var icon = proto.OpenSubKey("DefaultIcon");
        Assert.Equal($"\"{Exe}\",0", icon!.GetValue(""));
        using var cmd = proto.OpenSubKey(@"shell\open\command");
        Assert.Equal($"\"{Exe}\" \"%1\"", cmd!.GetValue(""));
    }

    [Fact]
    public void IsCurrent_FalseWhenExeDiffers_TrueWhenSameIgnoringCase()
    {
        using var t = new TestRegistryKey();
        Assert.False(new NotificationRegistration(t.Key, Exe, Icon).IsCurrent());
        new NotificationRegistration(t.Key, Exe, Icon).Register();
        Assert.True(new NotificationRegistration(t.Key, Exe, Icon).IsCurrent());
        Assert.True(new NotificationRegistration(t.Key, Exe.ToUpperInvariant(), Icon).IsCurrent());
        Assert.False(new NotificationRegistration(t.Key, @"D:\Other\PcCleaner.exe", Icon).IsCurrent());
    }

    [Fact]
    public void Unregister_RemovesBoth_AndIsIdempotent()
    {
        using var t = new TestRegistryKey();
        var reg = new NotificationRegistration(t.Key, Exe, Icon);
        reg.Register();
        reg.Unregister();
        Assert.Null(t.Key.OpenSubKey(@"AppUserModelId\PcCleaner.App"));
        Assert.Null(t.Key.OpenSubKey("pccleaner"));
        reg.Unregister();
        Assert.False(reg.IsCurrent());
    }
}
