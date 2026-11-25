namespace PcCleaner.Core.Suggestions;

public enum SuggestionCategory { Leftovers, Caches, StaleFiles }

public enum Confidence { Certain, Suspicious }

public enum ReasonCode
{
    NotInstalled, TempOld, NpmCache, PipCache, GradleDistUnused, GradleCacheUnused, MavenUnused, WindowsTemp, StaleFile
}

/// <param name="SizeUnknown">
/// The size could not be measured (Windows Temp without elevation, R23): <see cref="SizeBytes"/> is 0 and must not be
/// shown or counted in any total.
/// </param>
public sealed record SuggestionItem(
    string Id, SuggestionCategory Category, string Name, string FullPath, long SizeBytes,
    DateTime? LastUsedUtc, ReasonCode Reason, Confidence Confidence, bool DefaultSelected, bool IsPersonal,
    bool TooLargeForRecycleBin, bool RequiresAdmin, bool SizeUnknown = false);

/// <summary>A detector finding, not yet given an id (the engine assigns it).</summary>
/// <param name="SizeUnknown">See <see cref="SuggestionItem.SizeUnknown"/>.</param>
public sealed record Candidate(SuggestionCategory Category, string Name, string FullPath, long SizeBytes, DateTime? LastUsedUtc,
    ReasonCode Reason, Confidence Confidence, bool DefaultSelected, bool IsPersonal, bool RequiresAdmin, bool SizeUnknown = false);

/// <param name="RecycleBudgetBytes">
/// Room left in the Recycle Bin (capacity − current contents, never negative), or null when either is unknown (R19).
/// </param>
public sealed record SuggestionSet(int Generation, IReadOnlyList<SuggestionItem> Items, long RecycleBinBytes, long RecycleBinCount,
    long? RecycleBudgetBytes = null);

/// <summary>Reason: "changed" | "in_use" | "protected" | "too_large" | "bin_full" | "not_found" | "failed" | "admin" | "personal".</summary>
public sealed record CleanSkip(string Name, string Reason);

public sealed record CleanResult(long FreedBytes, int Cleaned, IReadOnlyList<CleanSkip> Skipped);
