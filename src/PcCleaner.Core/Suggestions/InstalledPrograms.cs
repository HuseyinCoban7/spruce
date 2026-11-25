using Microsoft.Win32;

namespace PcCleaner.Core.Suggestions;

public sealed record InstalledProgram(string DisplayName, string? Publisher, string? InstallLocation);

public interface IInstalledPrograms
{
    IReadOnlyList<InstalledProgram> List();
}

/// <summary>Reads HKLM, HKLM\WOW6432Node and HKCU Uninstall keys (SystemComponent entries included). Never throws.</summary>
public sealed class RegistryInstalledPrograms : IInstalledPrograms
{
    public IReadOnlyList<InstalledProgram> List() => UninstallRegistry.ReadAll();
}

internal static class UninstallRegistry
{
    private const string Native = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Wow64 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    public static List<InstalledProgram> ReadAll()
    {
        var result = new List<InstalledProgram>();
        Scan(Registry.LocalMachine, Native, result);
        Scan(Registry.LocalMachine, Wow64, result);
        Scan(Registry.CurrentUser, Native, result);
        return result;
    }

    private static void Scan(RegistryKey root, string subPath, List<InstalledProgram> into)
    {
        try
        {
            using var key = root.OpenSubKey(subPath);
            if (key is null) return;
            foreach (var name in key.GetSubKeyNames())
            {
                try
                {
                    using var sub = key.OpenSubKey(name);
                    if (sub is null) continue;
                    // Per-value GetValue + as-string: some subkeys hold odd value kinds; one bad entry must not break the list.
                    var display = (sub.GetValue("DisplayName") as string)?.Trim();
                    if (string.IsNullOrEmpty(display)) continue;
                    var publisher = (sub.GetValue("Publisher") as string)?.Trim();
                    var location = (sub.GetValue("InstallLocation") as string)?.Trim().Trim('"').Trim();
                    into.Add(new InstalledProgram(
                        display,
                        string.IsNullOrEmpty(publisher) ? null : publisher,
                        string.IsNullOrEmpty(location) ? null : location));
                }
                catch (Exception) { /* skip bad subkey */ }
            }
        }
        catch (Exception) { /* skip unreadable root */ }
    }
}
