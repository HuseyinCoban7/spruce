using System.Text.RegularExpressions;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Apps;

/// <param name="ExeNames">Executable names without extension.</param>
public sealed record OwnershipIdentity(string ProductName, string? Publisher, IReadOnlyList<string> ExeNames);

public enum OwnershipMatch { None, Partial, Exact }

/// <summary>Decides whether a folder or key name belongs to an installed program. Short and generic names never match.</summary>
public static partial class OwnershipMatcher
{
    private const int MinLength = 4;

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Parentheses();

    [GeneratedRegex(@"^(\d+(\.\d+)*|x64|x86|amd64|arm64|64-bit|32-bit)$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionOrArchitecture();

    /// <summary>The display name without parenthesised groups and trailing version / architecture parts.</summary>
    public static string ProductName(string displayName)
    {
        var parts = Parentheses().Replace(displayName, " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        while (parts.Count > 0 && VersionOrArchitecture().IsMatch(parts[^1])) parts.RemoveAt(parts.Count - 1);
        return parts.Count == 0 ? displayName : string.Join(' ', parts);
    }

    public static OwnershipMatch Match(string name, OwnershipIdentity id)
    {
        var compact = ProgramMatcher.Compact(name);
        if (compact.Length < MinLength || ProgramMatcher.IsGenericName(name.Trim())) return OwnershipMatch.None;

        var product = ProgramMatcher.Compact(id.ProductName);
        if (compact == product || id.ExeNames.Any(e => compact == ProgramMatcher.Compact(e))) return OwnershipMatch.Exact;

        if (ProgramMatcher.SubstringMatch(compact, product)) return OwnershipMatch.Partial;
        var productTokens = ProgramMatcher.Tokens(id.ProductName);
        return ProgramMatcher.Tokens(name).Any(productTokens.Contains) ? OwnershipMatch.Partial : OwnershipMatch.None;
    }

    /// <summary>True when the name is the publisher's name (corporate suffixes ignored).</summary>
    public static bool IsPublisher(string name, OwnershipIdentity id)
    {
        if (string.IsNullOrWhiteSpace(id.Publisher)) return false;
        var publisher = ProgramMatcher.CompactWithoutStopwords(id.Publisher);
        return publisher.Length > 0 && ProgramMatcher.CompactWithoutStopwords(name) == publisher;
    }
}
