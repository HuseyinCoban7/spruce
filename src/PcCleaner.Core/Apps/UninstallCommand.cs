namespace PcCleaner.Core.Apps;

public sealed record UninstallCommand(string ExePath, string Arguments);

public static class UninstallCommandParser
{
    /// <summary>
    /// MSI entries always run <c>msiexec /X{code}</c> (whatever switch the registered command carries); others run the
    /// registered command line. Null when there is no command or its executable is not an existing absolute .exe.
    /// </summary>
    public static UninstallCommand? Parse(UninstallEntry e, string windowsDir, Func<string, bool> fileExists)
    {
        if (e.IsMsi && !string.IsNullOrWhiteSpace(e.MsiProductCode))
        {
            var code = e.MsiProductCode.Trim().Trim('{', '}');
            return new UninstallCommand(Path.Combine(windowsDir, "System32", "msiexec.exe"), "/X{" + code + "}");
        }
        return Split(e.UninstallString, fileExists) is { } s ? new UninstallCommand(s.Exe, s.Arguments) : null;
    }

    /// <summary>The existing absolute .exe a command line starts with (Run values, DisplayIcon with its ",index"), or null.</summary>
    public static string? ExePathOf(string? commandLine, Func<string, bool> fileExists) => Split(commandLine, fileExists)?.Exe;

    private static (string Exe, string Arguments)? Split(string? line, Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        line = line.Trim();

        if (line[0] == '"')
        {
            var close = line.IndexOf('"', 1);
            if (close < 0) return null;
            return Accept(line[1..close], line[(close + 1)..], fileExists);
        }

        // Unquoted: the exe may contain spaces. Try each space boundary (shortest first), then the whole line.
        for (var i = 0; i <= line.Length; i++)
        {
            if (i < line.Length && line[i] != ' ') continue;
            if (Accept(line[..i], line[i..], fileExists) is { } hit) return hit;
        }
        return null;
    }

    private static (string Exe, string Arguments)? Accept(string candidate, string rest, Func<string, bool> fileExists)
    {
        candidate = StripIconIndex(candidate.Trim());
        if (!candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (!Path.IsPathFullyQualified(candidate) || !fileExists(candidate)) return null;
        return (candidate, rest.Trim());
    }

    private static string StripIconIndex(string s)
    {
        var comma = s.LastIndexOf(',');
        return comma > 0 && int.TryParse(s[(comma + 1)..], out _) ? s[..comma] : s;
    }
}
