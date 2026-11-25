namespace PcCleaner.Core.Suggestions;

/// <summary>
/// Microsoft Store / MSIX apps, known from the package folders under <c>%LOCALAPPDATA%\Packages</c> (R21). For
/// <c>Microsoft.WindowsTerminal_8wekyb3d8bbwe</c> it yields the family name <c>Microsoft.WindowsTerminal</c> and its
/// dot-separated parts of 4+ characters that are not generic (<c>WindowsTerminal</c>; not <c>Microsoft</c> or
/// <c>Windows</c> alone). Only folder names are read; nothing is entered, so reparse points are never followed. Never throws.
/// </summary>
public sealed class StorePackagePrograms : IInstalledPrograms
{
    private const int MinPartLength = 4;

    private static readonly HashSet<string> GenericParts = new(StringComparer.OrdinalIgnoreCase) { "Microsoft", "Windows" };

    private static readonly EnumerationOptions TopLevel = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    private readonly string _packagesDir;

    /// <param name="packagesDir">The package folder, normally <c>%LOCALAPPDATA%\Packages</c>; must be absolute.</param>
    public StorePackagePrograms(string packagesDir) => _packagesDir = packagesDir;

    public IReadOnlyList<InstalledProgram> List()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<InstalledProgram>();
        try
        {
            if (string.IsNullOrWhiteSpace(_packagesDir) || !Path.IsPathFullyQualified(_packagesDir)) return result;
            if (!Directory.Exists(_packagesDir)) return result;
            foreach (var dir in Directory.EnumerateDirectories(_packagesDir, "*", TopLevel))
            {
                var folder = Path.GetFileName(dir);
                var underscore = folder.IndexOf('_');
                var family = (underscore >= 0 ? folder[..underscore] : folder).Trim();
                if (family.Length == 0) continue;
                Add(family);
                foreach (var part in family.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (part.Length >= MinPartLength && !GenericParts.Contains(part)) Add(part);
            }
        }
        catch (Exception) { /* unreadable: whatever was read still counts */ }
        return result;

        void Add(string name)
        {
            if (names.Add(name)) result.Add(new InstalledProgram(name, null, null));
        }
    }
}
