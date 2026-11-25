namespace PcCleaner.Core.Suggestions;

public enum SuggestionCategory { Leftovers, Caches, StaleFiles }

public enum Confidence { Certain, Suspicious }

public enum ReasonCode
{
    NotInstalled, TempOld, NpmCache, PipCache, GradleDistUnused, GradleCacheUnused, MavenUnused, WindowsTemp, StaleFile
}

public sealed record SuggestionItem(
    string Id, SuggestionCategory Category, string Name, string FullPath, long SizeBytes,
    DateTime? LastUsedUtc, ReasonCode Reason, Confidence Confidence, bool DefaultSelected, bool IsPersonal,
    bool TooLargeForRecycleBin, bool RequiresAdmin);

/// <summary>A detector finding, not yet given an id (the engine assigns it).</summary>
public sealed record Candidate(SuggestionCategory Category, string Name, string FullPath, long SizeBytes, DateTime? LastUsedUtc,
    ReasonCode Reason, Confidence Confidence, bool DefaultSelected, bool IsPersonal, bool RequiresAdmin);

public sealed record SuggestionSet(int Generation, IReadOnlyList<SuggestionItem> Items, long RecycleBinBytes, long RecycleBinCount);

/// <summary>Reason: "changed" | "in_use" | "protected" | "too_large" | "not_found" | "failed" | "admin" | "personal".</summary>
public sealed record CleanSkip(string Name, string Reason);

public sealed record CleanResult(long FreedBytes, int Cleaned, IReadOnlyList<CleanSkip> Skipped);
