using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PcCleaner.Core.Apps;

public sealed class ElevationRequiredException() : Exception("The uninstaller requires elevation");

public interface IJobHandle : IDisposable
{
    /// <summary>Waits until no process of the job is left; returns the first process's exit code. Cancel throws OperationCanceledException and leaves the processes running.</summary>
    Task<int?> WaitForEmptyAsync(CancellationToken ct);
}

public interface IProcessLauncher
{
    /// <summary>Starts the program inside a new job. Error 740 (needs elevation) throws ElevationRequiredException; other failures throw Win32Exception.</summary>
    IJobHandle Start(string exePath, string arguments);
}

/// <summary>
/// Runs a program inside a Windows Job Object so uninstallers that relaunch themselves from a temp copy and exit
/// are still tracked. The job neither kills its processes when closed nor allows breakaway.
/// </summary>
public sealed class JobProcessLauncher : IProcessLauncher
{
    private const uint CreateSuspended = 0x4;
    private const uint CreateUnicodeEnvironment = 0x400;
    private const int ErrorElevationRequired = 740;
    private const int JobObjectBasicAccountingInformation = 1;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    public IJobHandle Start(string exePath, string arguments)
    {
        var job = new SafeFileHandle(CreateJobObject(IntPtr.Zero, null), true);
        if (job.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());

        var startup = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
        var commandLine = new StringBuilder("\"" + exePath + "\"" + (string.IsNullOrWhiteSpace(arguments) ? "" : " " + arguments));
        if (!CreateProcess(exePath, commandLine, IntPtr.Zero, IntPtr.Zero, false, CreateSuspended | CreateUnicodeEnvironment,
                IntPtr.Zero, null, ref startup, out var info))
        {
            var error = Marshal.GetLastWin32Error();
            job.Dispose();
            if (error == ErrorElevationRequired) throw new ElevationRequiredException();
            throw new Win32Exception(error);
        }

        var process = new SafeFileHandle(info.hProcess, true);
        var thread = new SafeFileHandle(info.hThread, true);
        try
        {
            if (!AssignProcessToJobObject(job, process)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (ResumeThread(thread) == uint.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        catch
        {
            TerminateProcess(process, 1);
            job.Dispose(); process.Dispose();
            throw;
        }
        finally { thread.Dispose(); }
        return new JobHandle(job, process, (int)info.dwProcessId);
    }

    internal sealed class JobHandle(SafeFileHandle job, SafeFileHandle process, int processId) : IJobHandle
    {
        /// <summary>The first process of the job (for tests that must end only their own process).</summary>
        internal int ProcessId { get; } = processId;

        public async Task<int?> WaitForEmptyAsync(CancellationToken ct)
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (ActiveProcesses() == 0) return ExitCode();
                await Task.Delay(PollInterval, ct).ConfigureAwait(false);
            }
        }

        private uint ActiveProcesses()
        {
            if (!QueryInformationJobObject(job, JobObjectBasicAccountingInformation, out var info,
                    (uint)Marshal.SizeOf<BasicAccounting>(), IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return info.ActiveProcesses;
        }

        private int? ExitCode() => GetExitCodeProcess(process, out var code) ? unchecked((int)code) : null;

        public void Dispose()
        {
            job.Dispose();
            process.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess, hThread;
        public uint dwProcessId, dwThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicAccounting
    {
        public long TotalUserTime, TotalKernelTime, ThisPeriodTotalUserTime, ThisPeriodTotalKernelTime;
        public uint TotalPageFaultCount, TotalProcesses, ActiveProcesses, TotalTerminatedProcesses;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcess(string applicationName, StringBuilder commandLine, IntPtr processAttributes,
        IntPtr threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint creationFlags, IntPtr environment,
        string? currentDirectory, ref StartupInfo startupInfo, out ProcessInformation processInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeFileHandle process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(SafeFileHandle thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(SafeFileHandle process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(SafeFileHandle process, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryInformationJobObject(SafeFileHandle job, int infoClass, out BasicAccounting info,
        uint length, IntPtr returnLength);
}
