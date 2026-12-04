namespace PcCleaner.Core.Bridge;

/// <summary>What the elevated copy asks the user to confirm in its own window (design note 2026-12-04, option A).</summary>
public enum AdminActionKind { Uninstall, CleanLeftovers, CleanSuggestions, EmptyRecycleBin }

/// <summary>One row of the confirmation: taken from the host's own results, never from text the page sent.</summary>
/// <param name="Kind">What the row is (a <c>LeftoverKind</c> or <c>SuggestionCategory</c> name).</param>
public sealed record AdminConsentItem(string Name, string Location, long? SizeBytes, string Kind, bool IsPersonal, bool RequiresAdmin);

/// <summary>
/// An action the elevated copy is about to run. <see cref="AsksPersonal"/>: personal rows are part of the request and
/// the window asks for them separately (unticked by default). <see cref="ProtectedReason"/>: the program is protected
/// and the window must have that acknowledged before it can confirm.
/// </summary>
/// <param name="Subject">The program's name (uninstall, leftovers); null otherwise.</param>
/// <param name="Detail">Publisher and version (uninstall only).</param>
/// <param name="TotalBytes">The total the action concerns; null when unknown.</param>
/// <param name="TotalCount">How many items (emptying the Recycle Bin: its item count).</param>
/// <param name="Command">The uninstall command the registry names, run as administrator (uninstall only).</param>
public sealed record AdminConsentRequest(
    AdminActionKind Kind, string? Subject, string? Detail, IReadOnlyList<AdminConsentItem> Items, long? TotalBytes, long TotalCount,
    bool AsksPersonal, string? ProtectedReason, string? Command = null);

/// <summary>The user's yes, with the two extra answers the window may ask for.</summary>
public sealed record AdminConsentAnswer(bool PersonalConfirmed, bool ProtectedAcknowledged);
