using System.Collections.Frozen;

namespace PcCleaner.Core.Scanning;

public static class ProjectMarkers
{
    private static readonly FrozenSet<string> Names = new[]
    {
        "package.json", "build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts",
        "pom.xml", "pyproject.toml", "requirements.txt", "Cargo.toml", "go.mod",
        "pubspec.yaml", "composer.json", "CMakeLists.txt",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsMarker(string name, bool isDirectory)
    {
        if (name.Equals(".git", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals(".idea", StringComparison.OrdinalIgnoreCase)) return isDirectory;
        // Python environments (R18): a conda env holds a conda-meta folder, a venv a pyvenv.cfg file.
        if (name.Equals("conda-meta", StringComparison.OrdinalIgnoreCase)) return isDirectory;
        if (isDirectory) return false;
        if (name.Equals("pyvenv.cfg", StringComparison.OrdinalIgnoreCase)) return true;
        return Names.Contains(name)
            || Extensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] Extensions = [".sln", ".slnx", ".csproj", ".fsproj", ".vbproj", ".vcxproj"];
}
