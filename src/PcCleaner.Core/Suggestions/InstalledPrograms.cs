using Microsoft.Win32;

namespace PcCleaner.Core.Suggestions;

public sealed record InstalledProgram(string DisplayName, string? Publisher, string? InstallLocation);

public interface IInstalledPrograms
{
    IReadOnlyList<InstalledProgram> List();
}

/// <summary>The inventory could not be read completely, so nothing can be proven uninstalled (R17).</summary>
public sealed class InstalledProgramsUnavailableException(string message) : Exception(message);

/// <summary>
/// Reads HKLM, HKLM\WOW6432Node and HKCU Uninstall keys (SystemComponent entries included). A missing key is simply
/// empty; a key or entry that throws while being read makes <see cref="List"/> throw
/// <see cref="InstalledProgramsUnavailableException"/>: a partial list could make an installed program look gone.
/// </summary>
public sealed class RegistryInstalledPrograms : IInstalledPrograms
{
    private readonly IReadOnlyList<Func<RegistryKey?>> _hives;

    public RegistryInstalledPrograms() : this(UninstallRegistry.DefaultHives) { }

    /// <param name="hives">Openers of the Uninstall keys to read; null = missing key. Test seam.</param>
    internal RegistryInstalledPrograms(IReadOnlyList<Func<RegistryKey?>> hives) => _hives = hives;

    public IReadOnlyList<InstalledProgram> List()
    {
        var list = UninstallRegistry.ReadAll(_hives, out var complete);
        return complete ? list : throw new InstalledProgramsUnavailableException("An Uninstall registry key could not be read");
    }
}

internal static class UninstallRegistry
{
    private const string Native = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Wow64 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    internal static readonly IReadOnlyList<Func<RegistryKey?>> DefaultHives =
    [
        () => Registry.LocalMachine.OpenSubKey(Native),
        () => Registry.LocalMachine.OpenSubKey(Wow64),
        () => Registry.CurrentUser.OpenSubKey(Native),
    ];

    /// <summary>Best effort: whatever could be read (dev-tool install folders only widen protection).</summary>
    public static List<InstalledProgram> ReadAll() => ReadAll(DefaultHives, out _);

    /// <param name="complete">False when any key or entry threw while being read (a missing key is not a failure).</param>
    public static List<InstalledProgram> ReadAll(IReadOnlyList<Func<RegistryKey?>> hives, out bool complete)
    {
        var result = new List<InstalledProgram>();
        complete = true;
        foreach (var open in hives)
            if (!Scan(open, result)) complete = false;
        return result;
    }

    private static bool Scan(Func<RegistryKey?> open, List<InstalledProgram> into)
    {
        var ok = true;
        try
        {
            using var key = open();
            if (key is null) return true;
            foreach (var name in key.GetSubKeyNames())
            {
                try
                {
                    using var sub = key.OpenSubKey(name);
                    if (sub is null) continue; // deleted meanwhile: uninstalled
                    // Per-value GetValue + as-string: odd value kinds yield null, not an exception.
                    var display = (sub.GetValue("DisplayName") as string)?.Trim();
                    if (string.IsNullOrEmpty(display)) continue;
                    var publisher = (sub.GetValue("Publisher") as string)?.Trim();
                    var location = (sub.GetValue("InstallLocation") as string)?.Trim().Trim('"').Trim();
                    into.Add(new InstalledProgram(
                        display,
                        string.IsNullOrEmpty(publisher) ? null : publisher,
                        string.IsNullOrEmpty(location) ? null : location));
                }
                catch (Exception) { ok = false; /* unreadable entry: its program is unknown, keep reading the rest */ }
            }
        }
        catch (Exception) { ok = false; /* unreadable key */ }
        return ok;
    }
}
