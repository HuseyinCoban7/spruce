using System.Xml.Linq;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace PcCleaner.Core.Notifications;

public interface INotifier
{
    /// <summary>True when the toast was handed to Windows.</summary>
    bool Show(ToastMessage m);
}

/// <summary>Shows toasts through WinRT. Not unit-tested: tests must never show a real notification.</summary>
public sealed class WindowsToastNotifier(string aumid) : INotifier
{
    public bool Show(ToastMessage m)
    {
        try
        {
            var toast = new XElement("toast",
                new XAttribute("activationType", "protocol"),
                new XAttribute("launch", $"{NotificationRegistration.Scheme}:{m.Screen}"),
                new XElement("visual",
                    new XElement("binding", new XAttribute("template", "ToastGeneric"),
                        new XElement("text", m.Title),
                        new XElement("text", m.Body))));
            var xml = new XmlDocument();
            xml.LoadXml(toast.ToString(SaveOptions.DisableFormatting));
            ToastNotificationManager.CreateToastNotifier(aumid).Show(new ToastNotification(xml));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
