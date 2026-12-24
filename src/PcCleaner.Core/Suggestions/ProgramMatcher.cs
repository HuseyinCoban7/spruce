using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Suggestions;

/// <summary>
/// Decides whether an AppData folder belongs to a still-installed program. Biased toward "installed":
/// a false "installed" only hides a suggestion, a false "not installed" could suggest live app data for deletion.
/// </summary>
public static class ProgramMatcher
{
    private const int MinSubstringLength = 4;

    private static readonly HashSet<string> Stopwords = new(StringComparer.Ordinal)
    {
        "inc", "corp", "corporation", "ltd", "llc", "gmbh", "co", "software", "technologies", "technology",
        "the", "and", "for", "x64", "x86", "bit", "version", "update", "edition", "app", "apps",
    };

    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Data", "Logs", "Cache", "Config", "Local", "Roaming", "Settings", "Backup", "Temp2",
    };

    /// <summary>
    /// Data folders whose name says nothing about the program they belong to, with their publisher (both compact):
    /// the "EA app" keeps its data in Link2EA, EA Desktop and Origin.
    /// </summary>
    private static readonly Dictionary<string, string> PublisherOfFolder = new(StringComparer.Ordinal)
    {
        ["link2ea"] = "electronicarts",
        ["eadesktop"] = "electronicarts",
        ["origin"] = "electronicarts",
    };

    /// <summary>Names too generic to say anything about which program a folder belongs to.</summary>
    internal static bool IsGenericName(string name) => GenericNames.Contains(name);

    public static IReadOnlyList<string> Tokens(string text)
    {
        text = Fold(text);
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isWord = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (isWord) { if (start < 0) start = i; continue; }
            if (start < 0) continue;
            var token = text[start..i].ToLowerInvariant();
            start = -1;
            if (token.Length >= 3 && !Stopwords.Contains(token) && seen.Add(token)) result.Add(token);
        }
        return result;
    }

    public static bool IsInstalled(string folderName, string folderPath, IReadOnlyList<InstalledProgram> programs)
    {
        var compact = Compact(folderName);
        var tokens = Tokens(folderName);
        var publisher = PublisherOfFolder.GetValueOrDefault(compact);
        foreach (var p in programs)
        {
            if (SharesLocation(folderPath, p.InstallLocation)) return true;
            foreach (var field in new[] { p.DisplayName, p.Publisher })
            {
                if (string.IsNullOrWhiteSpace(field)) continue;
                if (SubstringMatch(compact, Compact(field))) return true;
                if (publisher is not null && Compact(field).Contains(publisher, StringComparison.Ordinal)) return true;
                var fieldTokens = Tokens(field);
                foreach (var t in tokens) if (fieldTokens.Contains(t)) return true;
            }
        }
        return false;
    }

    internal static bool SubstringMatch(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return false;
        var (shorter, longer) = a.Length <= b.Length ? (a, b) : (b, a);
        return shorter.Length >= MinSubstringLength && longer.Contains(shorter, StringComparison.Ordinal);
    }

    internal static string Compact(string text) =>
        string.Concat(Fold(text).Where(char.IsLetterOrDigit));

    /// <summary><see cref="Compact"/> of the text without its stopwords ("Discord Inc." becomes "discord").</summary>
    internal static string CompactWithoutStopwords(string text)
    {
        var sb = new System.Text.StringBuilder();
        var word = new System.Text.StringBuilder();
        foreach (var ch in Fold(text) + " ")
        {
            if (char.IsLetterOrDigit(ch)) { word.Append(ch); continue; }
            if (word.Length > 0 && !Stopwords.Contains(word.ToString())) sb.Append(word);
            word.Clear();
        }
        return sb.ToString();
    }

    /// <summary>
    /// Lower-case, accent-free form, so "Türkçe Programı" and a folder "TurkceProgrami" compare equal: canonical
    /// decomposition, combining marks dropped, dotless ı / dotted İ mapped to i, then invariant lower case.
    /// </summary>
    private static string Fold(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark)
                continue;
            sb.Append(ch is 'ı' or 'İ' ? 'i' : ch);
        }
        return sb.ToString().Normalize(System.Text.NormalizationForm.FormC).ToLowerInvariant();
    }

    private static bool SharesLocation(string folderPath, string? installLocation)
    {
        if (string.IsNullOrWhiteSpace(installLocation)) return false;
        try
        {
            return PathUtil.IsSameOrUnder(folderPath, installLocation) || PathUtil.IsSameOrUnder(installLocation, folderPath);
        }
        catch (ArgumentException) { return false; } // not an absolute path: cannot compare
    }
}
