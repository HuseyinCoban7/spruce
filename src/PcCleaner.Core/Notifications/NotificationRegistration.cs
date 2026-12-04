using Microsoft.Win32;

namespace PcCleaner.Core.Notifications;

/// <summary>Registers the toast AUMID and the pccleaner: protocol under a classes root (HKCU\Software\Classes in production).</summary>
public sealed class NotificationRegistration(RegistryKey classesRoot, string exePath, string iconPath)
{
    public const string Aumid = "PcCleaner.App";
    public const string Scheme = "pccleaner";

    private static readonly string AumidPath = @"AppUserModelId\" + Aumid;

    public void Register()
    {
        using (var k = classesRoot.CreateSubKey(AumidPath))
        {
            k.SetValue("DisplayName", Product.Name);
            k.SetValue("IconUri", iconPath);
        }

        using var proto = classesRoot.CreateSubKey(Scheme);
        proto.SetValue("", "URL:" + Product.Name);
        proto.SetValue("URL Protocol", "");
        using (var icon = proto.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{exePath}\",0");
        using (var cmd = proto.CreateSubKey(@"shell\open\command")) cmd.SetValue("", $"\"{exePath}\" \"%1\"");
    }

    public void Unregister()
    {
        classesRoot.DeleteSubKeyTree(AumidPath, throwOnMissingSubKey: false);
        classesRoot.DeleteSubKeyTree(Scheme, throwOnMissingSubKey: false);
    }

    public bool IsCurrent()
    {
        using var aumid = classesRoot.OpenSubKey(AumidPath);
        using var cmd = classesRoot.OpenSubKey(Scheme + @"\shell\open\command");
        if (aumid is null || cmd is null) return false;
        var expected = $"\"{exePath}\" \"%1\"";
        return string.Equals(cmd.GetValue("") as string, expected, StringComparison.OrdinalIgnoreCase);
    }
}
