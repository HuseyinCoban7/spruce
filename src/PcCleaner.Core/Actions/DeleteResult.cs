namespace PcCleaner.Core.Actions;

/// <summary><see cref="Changed"/>: the item is no longer where the scan saw it (moved, or reached through a link now; spec §2.5 F2).</summary>
public enum DeleteOutcome { Recycled, RefusedProtected, NeedsPersonalConfirmation, TooLargeForRecycleBin, NotFound, Failed, BinFull, Changed }

/// <param name="MeasuredBytes">The size the item was judged by (the larger of the caller's and the re-measured size); 0 when not measured.</param>
public sealed record DeleteResult(DeleteOutcome Outcome, string? Detail, long MeasuredBytes = 0);
