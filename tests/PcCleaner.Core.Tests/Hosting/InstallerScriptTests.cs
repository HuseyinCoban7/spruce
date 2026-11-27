using System.Text.RegularExpressions;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Notifications;

namespace PcCleaner.Core.Tests.Hosting;

/// <summary>Keeps installer\PCCleaner.iss in step with the constants the app uses to recognise its own install.</summary>
public class InstallerScriptTests
{
    private static string ReadScript()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "installer", "PCCleaner.iss");
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new FileNotFoundException(@"installer\PCCleaner.iss not found above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void AppId_MatchesSelfIdentityUninstallKey()
    {
        var match = Regex.Match(ReadScript(), @"^AppId=(.+?)\s*$", RegexOptions.Multiline);
        Assert.True(match.Success, "AppId= not found");

        var appId = match.Groups[1].Value.Replace("{{", "{"); // "{{" is Inno's escape for a literal brace
        const string suffix = "_is1";
        Assert.EndsWith(suffix, SelfIdentity.InnoUninstallKeyName);
        Assert.Equal(SelfIdentity.InnoUninstallKeyName[..^suffix.Length], appId);
    }

    [Fact]
    public void EveryShortcutAumid_MatchesNotificationRegistration()
    {
        var values = Regex.Matches(ReadScript(), @"AppUserModelID:\s*""([^""]*)""")
            .Select(m => m.Groups[1].Value).ToList();

        Assert.NotEmpty(values);
        Assert.All(values, v => Assert.Equal(NotificationRegistration.Aumid, v));
    }
}
