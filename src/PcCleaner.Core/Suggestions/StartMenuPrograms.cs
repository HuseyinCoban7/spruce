namespace PcCleaner.Core.Suggestions;

/// <summary>
/// Programs known from Start-menu shortcuts (.lnk / .url) and Start-menu folders. Catches components that have no
/// Uninstall registry entry of their own (e.g. pgAdmin 4 inside PostgreSQL). Never throws.
/// </summary>
public sealed class StartMenuPrograms : IInstalledPrograms
{
    private static readonly string[] NoisePrefixes = ["Uninstall", "Readme", "Help", "Documentation", "Website", "Release Notes"];
    private readonly string[] _roots;

    public StartMenuPrograms() : this(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs)) { }

    internal StartMenuPrograms(params string[] roots) => _roots = roots;

    public IReadOnlyList<InstalledProgram> List()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<InstalledProgram>();
        foreach (var root in _roots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            try { Walk(root, isRoot: true, names, result); }
            catch (Exception) { /* skip */ }
        }
        return result;
    }

    private static void Walk(string dir, bool isRoot, HashSet<string> names, List<InstalledProgram> result)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                var ext = Path.GetExtension(file);
                if (!ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".url", StringComparison.OrdinalIgnoreCase)) continue;
                var name = Path.GetFileNameWithoutExtension(file).Trim();
                if (name.Length == 0 || IsNoise(name)) continue;
                Add(name, names, result);
            }
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                try
                {
                    var name = Path.GetFileName(sub);
                    if (isRoot && name.Equals("Startup", StringComparison.OrdinalIgnoreCase)) continue;
                    if (new DirectoryInfo(sub).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    Add(name, names, result);
                    Walk(sub, isRoot: false, names, result);
                }
                catch (Exception) { /* skip inaccessible subfolder */ }
            }
        }
        catch (Exception) { /* skip inaccessible folder */ }
    }

    /// <summary>
    /// A noise word followed by nothing or a non-alphanumeric character ("Help", "Help Center", "Uninstall Foo");
    /// "HelpNDoc" or "Uninstaller Pro" are program names.
    /// </summary>
    private static bool IsNoise(string name) =>
        NoisePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)
                               && (name.Length == p.Length || !char.IsLetterOrDigit(name[p.Length])));

    private static void Add(string name, HashSet<string> names, List<InstalledProgram> result)
    {
        if (names.Add(name)) result.Add(new InstalledProgram(name, null, null));
    }
}

/// <summary>
/// A required inventory (the registry) widened by extra ones (Start menu, Store packages). When the required source
/// throws or is empty the result is empty, whatever the extras say: leftover detection then fails closed (R17). An
/// extra source that throws is ignored. Never throws.
/// </summary>
public sealed class CompositeInstalledPrograms(IInstalledPrograms required, params IInstalledPrograms[] extras) : IInstalledPrograms
{
    public IReadOnlyList<InstalledProgram> List()
    {
        var all = new List<InstalledProgram>();
        try { all.AddRange(required.List()); }
        catch (Exception) { return []; }
        if (all.Count == 0) return [];

        foreach (var s in extras)
        {
            try { all.AddRange(s.List()); }
            catch (Exception) { /* other sources still count */ }
        }
        return all;
    }
}
