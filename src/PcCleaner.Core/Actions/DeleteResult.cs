namespace PcCleaner.Core.Actions;

public enum DeleteOutcome { Recycled, RefusedProtected, NeedsPersonalConfirmation, TooLargeForRecycleBin, NotFound, Failed }

public sealed record DeleteResult(DeleteOutcome Outcome, string? Detail);
