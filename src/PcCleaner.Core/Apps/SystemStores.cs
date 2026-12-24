using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PcCleaner.Core.Apps;

public interface IRegistryAccess
{
    /// <summary>Missing or unreadable key gives an empty list.</summary>
    IReadOnlyList<string> SubKeyNames(RegistryHive hive, RegistryView view, string keyPath);

    /// <summary>On error returns true (counts as present: the safe direction).</summary>
    bool KeyExists(RegistryHive hive, RegistryView view, string keyPath);

    /// <summary>On error returns (int.MaxValue, int.MaxValue) so the key never looks empty.</summary>
    (int SubKeys, int Values) Counts(RegistryHive hive, RegistryView view, string keyPath);

    /// <summary>The value with its kind (environment variables not expanded), or null when missing or unreadable.</summary>
    (object? Value, RegistryValueKind Kind)? ReadValue(RegistryHive hive, RegistryView view, string keyPath, string name);

    void DeleteKeyTree(RegistryHive hive, RegistryView view, string keyPath);
    void DeleteValue(RegistryHive hive, RegistryView view, string keyPath, string name);
}

/// <summary>Opens each call with <see cref="RegistryKey.OpenBaseKey"/>; paths are relative to the hive root.</summary>
public sealed class WindowsRegistryAccess : IRegistryAccess
{
    public IReadOnlyList<string> SubKeyNames(RegistryHive hive, RegistryView view, string keyPath)
    {
        try
        {
            using var b = RegistryKey.OpenBaseKey(hive, view);
            using var k = b.OpenSubKey(keyPath);
            return k?.GetSubKeyNames() ?? [];
        }
        catch (Exception) { return []; }
    }

    public bool KeyExists(RegistryHive hive, RegistryView view, string keyPath)
    {
        try
        {
            using var b = RegistryKey.OpenBaseKey(hive, view);
            using var k = b.OpenSubKey(keyPath);
            return k is not null;
        }
        catch (Exception) { return true; }
    }

    public (int SubKeys, int Values) Counts(RegistryHive hive, RegistryView view, string keyPath)
    {
        try
        {
            using var b = RegistryKey.OpenBaseKey(hive, view);
            using var k = b.OpenSubKey(keyPath);
            return k is null ? (int.MaxValue, int.MaxValue) : (k.SubKeyCount, k.ValueCount);
        }
        catch (Exception) { return (int.MaxValue, int.MaxValue); }
    }

    public (object? Value, RegistryValueKind Kind)? ReadValue(RegistryHive hive, RegistryView view, string keyPath, string name)
    {
        try
        {
            using var b = RegistryKey.OpenBaseKey(hive, view);
            using var k = b.OpenSubKey(keyPath);
            if (k is null || !k.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase)) return null;
            var kind = k.GetValueKind(name);
            return (k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), kind);
        }
        catch (Exception) { return null; }
    }

    public void DeleteKeyTree(RegistryHive hive, RegistryView view, string keyPath)
    {
        using var b = RegistryKey.OpenBaseKey(hive, view);
        b.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
    }

    public void DeleteValue(RegistryHive hive, RegistryView view, string keyPath, string name)
    {
        using var b = RegistryKey.OpenBaseKey(hive, view);
        using var k = b.OpenSubKey(keyPath, writable: true);
        k?.DeleteValue(name, throwOnMissingValue: false);
    }
}

public sealed record StartupValueRef(RegistryHive Hive, RegistryView View, string KeyPath, string ValueName, string Command, string? ExePath);

public interface IStartupEntries
{
    /// <summary>HKCU/HKLM x 64/32 x Run/RunOnce string values.</summary>
    IReadOnlyList<StartupValueRef> List();
}

public sealed class RegistryStartupEntries : IStartupEntries
{
    private static readonly string[] Bases = [@"Software\Microsoft\Windows\CurrentVersion\Run", @"Software\Microsoft\Windows\CurrentVersion\RunOnce"];

    private readonly IRegistryAccess _registry;
    private readonly IReadOnlyList<(RegistryHive Hive, RegistryView View, string KeyPath)> _sources;

    /// <summary>The keys read by default. HKCU's are the same key in both registry views; only HKLM's are split.</summary>
    internal static IReadOnlyList<(RegistryHive Hive, RegistryView View, string KeyPath)> DefaultSources { get; } =
        [.. from source in new[]
            {
                (Hive: RegistryHive.CurrentUser, View: RegistryView.Registry64),
                (Hive: RegistryHive.LocalMachine, View: RegistryView.Registry64),
                (Hive: RegistryHive.LocalMachine, View: RegistryView.Registry32),
            }
            from path in Bases
            select (source.Hive, source.View, path)];

    public RegistryStartupEntries(IRegistryAccess registry) : this(registry, DefaultSources) { }

    /// <param name="sources">The keys to read. Test seam: tests point it at scratch keys under HKCU.</param>
    internal RegistryStartupEntries(IRegistryAccess registry, IReadOnlyList<(RegistryHive Hive, RegistryView View, string KeyPath)> sources)
    {
        _registry = registry;
        _sources = sources;
    }

    public IReadOnlyList<StartupValueRef> List()
    {
        var result = new List<StartupValueRef>();
        foreach (var (hive, view, keyPath) in _sources)
        {
            try
            {
                using var b = RegistryKey.OpenBaseKey(hive, view);
                using var k = b.OpenSubKey(keyPath);
                if (k is null) continue;
                foreach (var name in k.GetValueNames())
                {
                    try
                    {
                        if (_registry.ReadValue(hive, view, keyPath, name) is not { Value: string command } v
                            || v.Kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString)) continue;
                        var expanded = Environment.ExpandEnvironmentVariables(command);
                        result.Add(new StartupValueRef(hive, view, keyPath, name, command, UninstallCommandParser.ExePathOf(expanded, File.Exists)));
                    }
                    catch (Exception) { /* unreadable value: skip */ }
                }
            }
            catch (Exception) { /* unreadable key: skip */ }
        }
        return result;
    }
}

public sealed record ServiceRef(string Name, string ImagePath, string? ExePath);

public interface IServiceStore
{
    /// <summary>Win32 services only (drivers excluded: Type &amp; 0x30 != 0). ImagePath has its environment variables expanded.</summary>
    IReadOnlyList<ServiceRef> ListWin32();

    /// <summary>On error returns true (counts as present: the safe direction).</summary>
    bool Exists(string name);

    /// <summary>On error returns false.</summary>
    bool IsStopped(string name);

    /// <summary>OpenService(DELETE) + DeleteService.</summary>
    void Delete(string name);
}

public sealed class WindowsServiceStore : IServiceStore
{
    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services";
    private const uint ScManagerConnect = 0x1;
    private const uint ServiceQueryStatus = 0x4;
    private const uint ServiceDelete = 0x10000;
    private const uint ServiceStopped = 1;
    private const int ErrorServiceDoesNotExist = 1060;
    private const int ErrorServiceMarkedForDelete = 1072;

    public IReadOnlyList<ServiceRef> ListWin32()
    {
        var result = new List<ServiceRef>();
        try
        {
            using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var root = b.OpenSubKey(ServicesKey);
            if (root is null) return result;
            foreach (var name in root.GetSubKeyNames())
            {
                try
                {
                    using var k = root.OpenSubKey(name);
                    if (k is null || k.GetValue("Type") is not int type || (type & 0x30) == 0) continue;
                    if (k.GetValue("ImagePath") is not string raw || string.IsNullOrWhiteSpace(raw)) continue;
                    var image = Environment.ExpandEnvironmentVariables(raw);
                    result.Add(new ServiceRef(name, image, UninstallCommandParser.ExePathOf(image, File.Exists)));
                }
                catch (Exception) { /* unreadable service: skip */ }
            }
        }
        catch (Exception) { /* unreadable list: return what we have */ }
        return result;
    }

    public bool Exists(string name)
    {
        try
        {
            using var scm = OpenManager(ScManagerConnect);
            var svc = OpenService(scm.DangerousGetHandle(), name, ServiceQueryStatus);
            if (svc != IntPtr.Zero) { CloseServiceHandle(svc); return true; }
            return Marshal.GetLastWin32Error() != ErrorServiceDoesNotExist;
        }
        catch (Exception) { return true; }
    }

    public bool IsStopped(string name)
    {
        try
        {
            using var scm = OpenManager(ScManagerConnect);
            var svc = OpenService(scm.DangerousGetHandle(), name, ServiceQueryStatus);
            if (svc == IntPtr.Zero) return false;
            try
            {
                var status = new ServiceStatus();
                return QueryServiceStatus(svc, ref status) && status.CurrentState == ServiceStopped;
            }
            finally { CloseServiceHandle(svc); }
        }
        catch (Exception) { return false; }
    }

    public void Delete(string name)
    {
        using var scm = OpenManager(ScManagerConnect);
        var svc = OpenService(scm.DangerousGetHandle(), name, ServiceDelete);
        if (svc == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorServiceMarkedForDelete) return;
            throw new Win32Exception(error);
        }
        try
        {
            // Already marked for deletion counts as success: it goes when its last handle closes.
            if (!DeleteService(svc) && Marshal.GetLastWin32Error() is var e && e != ErrorServiceMarkedForDelete) throw new Win32Exception(e);
        }
        finally { CloseServiceHandle(svc); }
    }

    private static ScHandle OpenManager(uint access)
    {
        var h = OpenSCManager(null, null, access);
        if (h == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        return new ScHandle(h);
    }

    private sealed class ScHandle(IntPtr handle) : IDisposable
    {
        public IntPtr DangerousGetHandle() => handle;
        public void Dispose() => CloseServiceHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenService(IntPtr scManager, string serviceName, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(IntPtr service, ref ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteService(IntPtr service);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);
}

public sealed record TaskRef(string Path, string ExePath);

public interface ITaskStore
{
    /// <summary>Tasks outside \Microsoft\ with at least one Exec action whose program exists; one entry per such action.</summary>
    IReadOnlyList<TaskRef> List();

    /// <summary>On error returns true (counts as present: the safe direction).</summary>
    bool Exists(string taskPath);

    string ExportXml(string taskPath);
    void Delete(string taskPath);
}

/// <summary>Task Scheduler 2.0 through COM ("Schedule.Service", late bound).</summary>
public sealed class WindowsTaskStore : ITaskStore
{
    private const int ExecAction = 0;
    private const int EnumHidden = 1;

    public IReadOnlyList<TaskRef> List()
    {
        var result = new List<TaskRef>();
        object? service = null;
        try
        {
            service = Connect();
            Walk(((dynamic)service).GetFolder("\\"), result);
        }
        catch (Exception) { /* scheduler unavailable: return what we have */ }
        finally { Release(service); }
        return result.Distinct().ToList();
    }

    public bool Exists(string taskPath)
    {
        object? service = null;
        try
        {
            service = Connect();
            GetTask((dynamic)service, taskPath);
            return true;
        }
        catch (Exception e) when (IsNotFound(e)) { return false; }
        catch (Exception) { return true; }
        finally { Release(service); }
    }

    public string ExportXml(string taskPath)
    {
        object? service = null;
        try { return (string)GetTask((dynamic)(service = Connect()), taskPath).Xml; }
        finally { Release(service); }
    }

    public void Delete(string taskPath)
    {
        object? service = null;
        try
        {
            service = Connect();
            var (folder, name) = Split(taskPath);
            ((dynamic)service).GetFolder(folder).DeleteTask(name, 0);
        }
        finally { Release(service); }
    }

    private static object Connect()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("Task Scheduler is unavailable");
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        return service;
    }

    private static void Release(object? com)
    {
        if (com is not null && Marshal.IsComObject(com)) Marshal.ReleaseComObject(com);
    }

    private static (string Folder, string Name) Split(string taskPath)
    {
        var i = taskPath.LastIndexOf('\\');
        return i <= 0 ? ("\\", taskPath.TrimStart('\\')) : (taskPath[..i], taskPath[(i + 1)..]);
    }

    private static dynamic GetTask(dynamic service, string taskPath)
    {
        var (folder, name) = Split(taskPath);
        return service.GetFolder(folder).GetTask(name);
    }

    private static bool IsNotFound(Exception e) =>
        e is FileNotFoundException or DirectoryNotFoundException
        || e is COMException c && (uint)c.HResult is 0x80070002 or 0x80070003;

    private static void Walk(dynamic folder, List<TaskRef> result)
    {
        foreach (var task in folder.GetTasks(EnumHidden))
        {
            try
            {
                string path = task.Path;
                if (path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var action in task.Definition.Actions)
                {
                    if ((int)action.Type != ExecAction) continue;
                    string program = Environment.ExpandEnvironmentVariables((string)action.Path ?? "");
                    if (UninstallCommandParser.ExePathOf(program, File.Exists) is { } exe) result.Add(new TaskRef(path, exe));
                }
            }
            catch (Exception) { /* unreadable task: skip */ }
        }
        foreach (var sub in folder.GetFolders(0))
        {
            try
            {
                string path = sub.Path;
                if (path.Equals(@"\Microsoft", StringComparison.OrdinalIgnoreCase)) continue;
                Walk(sub, result);
            }
            catch (Exception) { /* unreadable folder: skip */ }
        }
    }
}
