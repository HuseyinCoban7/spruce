namespace PcCleaner.Core.Safety;

/// <summary>Decides whether an installed program's DisplayName is a dev tool. Whole-token match, case-insensitive.</summary>
public static class DevToolMatcher
{
    private static readonly string[] Phrases =
    [
        "JDK", "Java(TM)", "OpenJDK", "Temurin", "Node.js", "Python", "Git", "Docker Desktop",
        "IntelliJ", "JetBrains", "Visual Studio Code", "Android Studio", "Microsoft Visual Studio", "Eclipse IDE", "Cursor (User)",
        "PostgreSQL", "pgAdmin", "MySQL", "MariaDB", "MongoDB", "MongoDBCompass", "Redis", "Microsoft SQL Server",
        "SQL Server Management Studio", "DBeaver", "Postman", "XAMPP", ".NET SDK", "Apache Maven", "Gradle", "CMake",
        // With the version digit: "Rust" alone is a game.
        "Rust 1", "Rustup", "Go Programming Language", "Flutter", "Windows Subsystem for Linux", "PowerShell 7", "Inno Setup",
    ];

    /// <summary>A phrase matches only when both neighbours are string edges or non-letter-or-digit characters.</summary>
    public static bool IsDevTool(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName)) return false;
        foreach (var phrase in Phrases)
        {
            var from = 0;
            while (from <= displayName.Length - phrase.Length)
            {
                var i = displayName.IndexOf(phrase, from, StringComparison.OrdinalIgnoreCase);
                if (i < 0) break;
                var end = i + phrase.Length;
                if ((i == 0 || !char.IsLetterOrDigit(displayName[i - 1])) &&
                    (end == displayName.Length || !char.IsLetterOrDigit(displayName[end])))
                    return true;
                from = i + 1;
            }
        }
        return false;
    }
}
