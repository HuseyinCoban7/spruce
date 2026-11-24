using System.Diagnostics;
using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Actions;

/// <summary>The only delete path: sends to the Recycle Bin, never deletes permanently, never touches protected items.</summary>
public sealed class DiskActions
{
    private readonly ProtectionService _protection;
    private readonly PersonalDataClassifier _personal;
    private readonly IRecycleBin _bin;
    private readonly Func<string, bool> _exists;

    public DiskActions(ProtectionService protection, PersonalDataClassifier personal, IRecycleBin bin)
        : this(protection, personal, bin, p => File.Exists(p) || Directory.Exists(p)) { }

    internal DiskActions(ProtectionService protection, PersonalDataClassifier personal, IRecycleBin bin, Func<string, bool> exists)
    {
        _protection = protection;
        _personal = personal;
        _bin = bin;
        _exists = exists;
    }

    public DeleteResult SendToRecycleBin(string path, long sizeBytes, bool personalConfirmed)
    {
        if (!_exists(path)) return new(DeleteOutcome.NotFound, null);

        var hit = _protection.Check(path) ?? _protection.FindProtectedWithin(path);
        if (hit is not null) return new(DeleteOutcome.RefusedProtected, $"{hit.Reason}: {hit.MatchedRule}");

        if (!personalConfirmed && (_personal.IsPersonal(path) || _personal.ContainsPersonal(path)))
            return new(DeleteOutcome.NeedsPersonalConfirmation, null);

        // Larger than the bin (or capacity unknown) would be deleted permanently by the shell: refuse.
        var capacity = _bin.GetMaxCapacityBytes(path);
        if (capacity is null || sizeBytes > capacity.Value)
            return new(DeleteOutcome.TooLargeForRecycleBin, capacity is null ? "Recycle Bin capacity unknown" : null);

        return _bin.TrySend(path, out var error)
            ? new(DeleteOutcome.Recycled, null)
            : new(DeleteOutcome.Failed, error);
    }

    public void OpenInExplorer(string path)
    {
        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        psi.ArgumentList.Add($"/select,{path}");
        Process.Start(psi)?.Dispose();
    }
}
