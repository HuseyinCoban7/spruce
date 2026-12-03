using System.Text.RegularExpressions;
using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Apps;

/// <summary>
/// Another registration of a program, merged into its row: a classic uninstall <see cref="Key"/> or a Store
/// <see cref="PackageFamily"/>.
/// </summary>
public sealed record SiblingInfo(string Name, AppKind Kind, UninstallKeyRef? Key, string? PackageFamily);

/// <summary>
/// Merges the registrations of one program into one row (spec §2.2).
/// <para>Rule A: classic entries with the same install folder, when that folder is not a broad location.</para>
/// <para>Rule B: a Developer-signed Store package (the identity package a classic program registers, e.g. for its context
/// menu) joins the classic entry of the same publisher whose name equals it, or starts with it when the package lies in the
/// program's folder.</para>
/// <para>Never merged: different folders, a different version or bitness, PC Cleaner itself. The row is the keeper's (name,
/// uninstaller, blocked reason, protection; a sibling's protection when the keeper has none); the others are listed in
/// <see cref="AppRecord.AlsoRegisteredAs"/>. Sizes are never added up.</para>
/// </summary>
public static partial class AppMerger
{
    /// <summary>Company-form words dropped from the end of a publisher ("Notepad++ Team", "win.rar GmbH").</summary>
    private static readonly HashSet<string> CompanySuffixes = new(StringComparer.Ordinal)
    {
        "team", "inc", "incorporated", "corp", "corporation", "co", "company", "ltd", "limited", "llc", "gmbh", "ag", "sa", "bv", "srl",
    };

    public static IReadOnlyList<AppRecord> Merge(IReadOnlyList<AppRecord> records, Func<string, bool> isBroadFolder)
    {
        var groups = new List<List<int>>();
        var groupOf = new int[records.Count];

        // Rule A: one group per folder, split where versions or bitness differ.
        var byFolder = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < records.Count; i++)
        {
            var target = -1;
            var folder = FolderKey(records[i], isBroadFolder);
            if (folder is not null && byFolder.TryGetValue(folder, out var candidates))
                target = candidates.FirstOrDefault(g => groups[g].All(m => Compatible(records[m], records[i])), -1);
            if (target < 0)
            {
                groups.Add([]);
                target = groups.Count - 1;
                if (folder is not null)
                {
                    if (!byFolder.TryGetValue(folder, out var list)) byFolder[folder] = list = [];
                    list.Add(target);
                }
            }
            groups[target].Add(i);
            groupOf[i] = target;
        }

        // Rule B: a Developer-signed package moves into the group of its classic program.
        for (var i = 0; i < records.Count; i++)
        {
            if (records[i] is not { Kind: AppKind.Store, Package.IsDeveloperSigned: true } || groups[groupOf[i]].Count != 1) continue;
            if (ClassicOf(records, i, isBroadFolder) is not { } classic) continue;
            groups[groupOf[i]].Clear();
            groupOf[i] = groupOf[classic];
            groups[groupOf[i]].Add(i);
        }

        return groups.Where(g => g.Count > 0)
            .OrderBy(g => g.Min())
            .Select(g => g.Count == 1 ? records[g[0]] : Merged(records, g))
            .ToList();
    }

    /// <summary>
    /// The keeper with the others as siblings, its own size (or a classic sibling's), its own protection (or the first
    /// sibling's: merging never drops one) and the newest last use.
    /// </summary>
    private static AppRecord Merged(IReadOnlyList<AppRecord> records, List<int> members)
    {
        var keeper = members.OrderBy(m => Rank(records[m])).ThenBy(m => m).First();
        var others = members.Where(m => m != keeper).OrderBy(m => m).Select(m => records[m]).ToList();
        var k = records[keeper];

        var (size, source) = (k.SizeBytes, k.SizeSource);
        if (size is null)
        {
            // Only a classic sibling shares the keeper's folder; an identity package's few kilobytes are not the program's size.
            var sized = others.Where(o => o.Kind == AppKind.Classic && o.SizeBytes is not null).ToList();
            if ((sized.FirstOrDefault(o => o.SizeSource == SizeSource.Measured) ?? sized.FirstOrDefault()) is { } s)
                (size, source) = (s.SizeBytes, s.SizeSource);
        }

        return k with
        {
            SizeBytes = size,
            SizeSource = source,
            Protection = k.Protection ?? others.Select(o => o.Protection).FirstOrDefault(p => p is not null),
            LastUsedUtc = members.Select(m => records[m].LastUsedUtc).Max(),
            AlsoRegisteredAs = others.Select(o => new SiblingInfo(o.Name, o.Kind, o.Entry?.Key, o.Package?.FamilyName)).ToList(),
        };
    }

    /// <summary>Keeper order: has an uninstaller, then a Steam key, then MSI; Store packages last.</summary>
    private static (bool, bool, bool, bool) Rank(AppRecord r)
    {
        var e = r.Entry;
        return (e is null,
            e is null || string.IsNullOrWhiteSpace(e.UninstallString) || e.NoRemove,
            e is null || SteamLibrary.SteamAppIdOf(e.Key) is null,
            e is null || !e.IsMsi);
    }

    /// <summary>The normalized install folder of a classic entry that may share it, or null.</summary>
    private static string? FolderKey(AppRecord r, Func<string, bool> isBroadFolder)
    {
        if (r.Kind != AppKind.Classic || r.Entry is null || r.Blocked == BlockedReason.Self || string.IsNullOrWhiteSpace(r.InstallFolder))
            return null;
        try { return isBroadFolder(r.InstallFolder) ? null : PathUtil.Normalize(r.InstallFolder); }
        catch (Exception) { return null; } // cannot be judged: not merged
    }

    /// <summary>False when both state a version and they differ, or <see cref="SameNamedEdition"/> is false.</summary>
    private static bool Compatible(AppRecord a, AppRecord b) =>
        !Differ(a.Version?.Trim(), b.Version?.Trim()) && SameNamedEdition(a, b);

    /// <summary>
    /// False when both names state a bitness or a dotted version and they differ: VC++ x86 / x64, Python 3.12 / 3.13. Rule B uses
    /// only this: an identity package's own version (1.0.0.0) says nothing about the program's.
    /// </summary>
    private static bool SameNamedEdition(AppRecord a, AppRecord b) =>
        !Differ(Bitness(a.Name), Bitness(b.Name)) && !Differ(NameVersion(a.Name), NameVersion(b.Name));

    private static bool Differ(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && !a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static string? Bitness(string name) =>
        Arm64().IsMatch(name) ? "arm64" : Bit64().IsMatch(name) ? "64" : Bit32().IsMatch(name) ? "32" : null;

    private static string? NameVersion(string name) => DottedVersion().Match(name) is { Success: true } m ? m.Value : null;

    /// <summary>
    /// The first classic entry of the package's publisher and edition whose name equals the package's, else whose name starts
    /// with it and whose folder holds the package (<see cref="InFolderOf"/>). Never the reverse: a longer package name
    /// ("Microsoft Edge Game Assist", "Python Install Manager") is another product of the same publisher. A prefix alone is
    /// not enough either: "Microsoft Teams" is not the "Microsoft Teams Meeting Add-in for Microsoft Office".
    /// </summary>
    private static int? ClassicOf(IReadOnlyList<AppRecord> records, int store, Func<string, bool> isBroadFolder)
    {
        var s = records[store];
        var publisher = Publisher(s.Publisher);
        if (publisher.Length == 0) return null;
        var storeNames = Names(s.Name, publisher);

        int? prefix = null;
        for (var i = 0; i < records.Count; i++)
        {
            var c = records[i];
            if (c.Kind != AppKind.Classic || c.Entry is null || c.Blocked == BlockedReason.Self || Publisher(c.Publisher) != publisher
                || !SameNamedEdition(c, s)) continue;
            var classicNames = Names(c.Name, publisher);
            if (classicNames.Any(n => storeNames.Contains(n))) return i;
            if (prefix is null && classicNames.Any(n => storeNames.Any(m => n.StartsWith(m + " ", StringComparison.Ordinal)))
                && InFolderOf(s.Package, c.InstallFolder, isBroadFolder))
                prefix = i;
        }
        return prefix;
    }

    /// <summary>
    /// True when the package's install folder or (sparse package) external folder is the program's folder or inside it. An
    /// unknown or broad program folder links nothing.
    /// </summary>
    private static bool InFolderOf(StorePackageInfo? package, string? folder, Func<string, bool> isBroadFolder)
    {
        if (package is null || string.IsNullOrWhiteSpace(folder)) return false;
        try
        {
            if (isBroadFolder(folder)) return false;
            return new[] { package.InstalledLocation, package.ExternalLocation }
                .Any(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p) && PathUtil.IsSameOrUnder(p, folder));
        }
        catch (Exception) { return false; } // cannot be judged: no link
    }

    /// <summary>The normalized name, and that name without a leading publisher ("Microsoft Visual Studio Code" → "visual studio code").</summary>
    private static List<string> Names(string name, string publisher)
    {
        var n = NormalizeName(name);
        var names = new List<string>();
        if (n.Length > 0) names.Add(n);
        if (n.StartsWith(publisher + " ", StringComparison.Ordinal)) names.Add(n[(publisher.Length + 1)..]);
        return names;
    }

    /// <summary>Lower case without ™®©, "(User)" / "(x64)" / "(64-bit)"-style brackets and trailing version numbers.</summary>
    internal static string NormalizeName(string name)
    {
        var s = Trademarks().Replace(name.ToLowerInvariant(), " ");
        s = MarkerBrackets().Replace(s, " ");
        s = Spaces().Replace(s, " ").Trim();
        string before;
        do
        {
            before = s;
            s = TrailingVersion().Replace(s, "").Trim();
        } while (s != before);
        return s;
    }

    /// <summary>Lower case without dots and commas and without a trailing company form ("Inc.", "GmbH", "Team").</summary>
    private static string Publisher(string? publisher)
    {
        if (string.IsNullOrWhiteSpace(publisher)) return "";
        var words = Spaces().Replace(publisher.ToLowerInvariant().Replace(".", "").Replace(",", " "), " ").Trim().Split(' ').ToList();
        while (words.Count > 1 && CompanySuffixes.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        return string.Join(' ', words);
    }

    [GeneratedRegex(@"[™®©]|\((?:tm|r|c)\)", RegexOptions.CultureInvariant)]
    private static partial Regex Trademarks();

    [GeneratedRegex(@"\(\s*(?:user|x64|x86|amd64|arm64|(?:32|64)[- ]?bit)(?:[\s,]+(?:user|x64|x86|amd64|arm64|(?:32|64)[- ]?bit))*\s*\)",
        RegexOptions.CultureInvariant)]
    private static partial Regex MarkerBrackets();

    [GeneratedRegex(@"(?:^|[\s\-–]+)v?\d+(?:\.\d+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingVersion();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\barm64\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Arm64();

    [GeneratedRegex(@"\b(?:x64|amd64|64[- ]?bit)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bit64();

    [GeneratedRegex(@"\b(?:x86|32[- ]?bit)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bit32();

    [GeneratedRegex(@"(?<![\w.])\d+(?:\.\d+)+(?![\w.])", RegexOptions.CultureInvariant)]
    private static partial Regex DottedVersion();
}
