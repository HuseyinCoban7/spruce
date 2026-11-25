using System.Collections.Frozen;

namespace PcCleaner.Core.Scanning;

public static class ProjectMarkers
{
    private static readonly FrozenSet<string> Names = new[]
    {
        "package.json", "build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts",
        "pom.xml", "pyproject.toml", "requirements.txt", "Cargo.toml", "go.mod",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsMarker(string name, bool isDirectory)
    {
        if (name.Equals(".git", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals(".idea", StringComparison.OrdinalIgnoreCase)) return isDirectory;
        if (isDirectory) return false;
        return Names.Contains(name)
            || name.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);
    }
}
