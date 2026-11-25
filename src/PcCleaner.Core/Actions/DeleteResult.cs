namespace PcCleaner.Core.Actions;

public enum DeleteOutcome { Recycled, RefusedProtected, NeedsPersonalConfirmation, TooLargeForRecycleBin, NotFound, Failed, BinFull }

/// <param name="MeasuredBytes">The size the item was judged by (the larger of the caller's and the re-measured size); 0 when not measured.</param>
public sealed record DeleteResult(DeleteOutcome Outcome, string? Detail, long MeasuredBytes = 0);
