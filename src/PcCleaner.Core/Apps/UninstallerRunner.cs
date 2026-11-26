using System.ComponentModel;

namespace PcCleaner.Core.Apps;

public enum UninstallOutcome { Removed, StillInstalled, StoppedWaiting, NeedsAdmin, UninstallerMissing, Failed }

public sealed record UninstallRunResult(UninstallOutcome Outcome, bool RebootPending, string? Detail);

/// <summary>Runs a program's own uninstaller (or removes a Store package), waits for it, then verifies the program is really gone.</summary>
public sealed class UninstallerRunner(IProcessLauncher launcher, IUninstallInventory inventory, IStorePackages store,
    string windowsDir, Func<string, bool> fileExists, Func<TimeSpan, CancellationToken, Task> delay)
{
    private const int VerifyAttempts = 10;
    private static readonly TimeSpan VerifyInterval = TimeSpan.FromSeconds(1);

    public async Task<UninstallRunResult> RunAsync(UninstallSnapshot snap, UninstallEntry? entry, CancellationToken stopWaiting)
    {
        try
        {
            return snap.Kind == AppKind.Store ? await RunStoreAsync(snap, stopWaiting) : await RunClassicAsync(snap, entry, stopWaiting);
        }
        catch (OperationCanceledException) when (stopWaiting.IsCancellationRequested)
        {
            return new UninstallRunResult(UninstallOutcome.StoppedWaiting, false, null);
        }
        catch (Exception e)
        {
            return new UninstallRunResult(UninstallOutcome.Failed, false, e.Message);
        }
    }

    private async Task<UninstallRunResult> RunClassicAsync(UninstallSnapshot snap, UninstallEntry? entry, CancellationToken stopWaiting)
    {
        if (snap.Key is not { } key)
            return new UninstallRunResult(UninstallOutcome.Failed, false, "The uninstall registry key is unknown, so removal cannot be verified");
        var command = entry is null ? null : UninstallCommandParser.Parse(entry, windowsDir, fileExists);
        if (command is null) return new UninstallRunResult(UninstallOutcome.UninstallerMissing, false, null);

        IJobHandle job;
        try { job = launcher.Start(command.ExePath, command.Arguments); }
        catch (ElevationRequiredException) { return new UninstallRunResult(UninstallOutcome.NeedsAdmin, false, null); }
        catch (Exception e) when (e is not OperationCanceledException) { return new UninstallRunResult(UninstallOutcome.Failed, false, e.Message); }

        int? exitCode;
        using (job)
        {
            try { exitCode = await job.WaitForEmptyAsync(stopWaiting); }
            catch (Win32Exception e) { return new UninstallRunResult(UninstallOutcome.Failed, false, e.Message); }
        }

        var reboot = exitCode is 3010 or 1641;
        try { return await VerifyAsync(() => inventory.Exists(key), reboot, stopWaiting); }
        catch (OperationCanceledException) when (stopWaiting.IsCancellationRequested)
        {
            return new UninstallRunResult(UninstallOutcome.StoppedWaiting, reboot, null);
        }
    }

    private async Task<UninstallRunResult> RunStoreAsync(UninstallSnapshot snap, CancellationToken stopWaiting)
    {
        if (string.IsNullOrEmpty(snap.PackageFullName))
            return new UninstallRunResult(UninstallOutcome.Failed, false, "The package name is unknown");
        var fullName = snap.PackageFullName;
        var (ok, error) = await store.RemoveAsync(fullName, stopWaiting);
        if (!ok) return new UninstallRunResult(UninstallOutcome.Failed, false, error);
        return await VerifyAsync(() => store.IsInstalled(fullName), false, stopWaiting);
    }

    /// <summary>First check right away, a one-second pause after each check that still sees the program.</summary>
    private async Task<UninstallRunResult> VerifyAsync(Func<bool> stillThere, bool reboot, CancellationToken ct)
    {
        for (var i = 0; i < VerifyAttempts; i++)
        {
            if (!stillThere()) return new UninstallRunResult(UninstallOutcome.Removed, reboot, null);
            await delay(VerifyInterval, ct);
        }
        return new UninstallRunResult(UninstallOutcome.StillInstalled, reboot, null);
    }
}
