using System.Reflection;
using System.Runtime.InteropServices;

namespace PcCleaner.Core.Scheduling;

public enum ScheduleFrequency { Daily, Weekly, Monthly, Off }

public enum TaskPresence { Registered, Absent, Unknown }

public record TaskState(TaskPresence Presence, string? Xml);

public static class ScheduledTask
{
    public const string Name = "PC Cleaner zamanlanmış tarama";
}

public sealed class OtherAccountException() : Exception("Opened as another administrator account");

public sealed class ScheduleFailedException(string message) : Exception(message);

public interface ITaskScheduler
{
    TaskState Query();

    /// <summary>Creates the task or updates it. Throws <see cref="ScheduleFailedException"/>.</summary>
    void Register(string xml);

    /// <summary>Silent when the task does not exist. Throws <see cref="ScheduleFailedException"/>.</summary>
    void Delete();
}

/// <summary>Task Scheduler 2.0 through late-bound COM. Not unit-tested: tests must never touch real tasks.</summary>
public sealed class WindowsTaskScheduler : ITaskScheduler
{
    private const int FileNotFound = unchecked((int)0x80070002);
    private readonly string _name;

    public WindowsTaskScheduler() : this(ScheduledTask.Name) { }

    /// <summary>Other task name: lets tests probe a name that cannot exist.</summary>
    internal WindowsTaskScheduler(string taskName) => _name = taskName;

    /// <summary>Late-bound COM reports a missing task as COMException or FileNotFoundException, sometimes wrapped.</summary>
    internal static bool IsNotFound(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
            if (e.HResult == FileNotFound || e is FileNotFoundException) return true;
        return false;
    }
    private const int CreateOrUpdate = 6;
    private const int LogonInteractiveToken = 3;

    public TaskState Query()
    {
        object? service = null, folder = null, task = null;
        try
        {
            (service, folder) = Open();
            task = ((dynamic)folder).GetTask(_name);
            return new TaskState(TaskPresence.Registered, (string)((dynamic)task).Xml);
        }
        catch (Exception e) when (IsNotFound(e))
        {
            return new TaskState(TaskPresence.Absent, null);
        }
        catch (Exception)
        {
            return new TaskState(TaskPresence.Unknown, null);
        }
        finally { Release(task, folder, service); }
    }

    public void Register(string xml)
    {
        object? service = null, folder = null, task = null;
        try
        {
            (service, folder) = Open();
            task = ((dynamic)folder).RegisterTask(_name, xml, CreateOrUpdate, null, null, LogonInteractiveToken);
        }
        catch (Exception e) { throw new ScheduleFailedException(e.Message); }
        finally { Release(task, folder, service); }
    }

    public void Delete()
    {
        object? service = null, folder = null;
        try
        {
            (service, folder) = Open();
            ((dynamic)folder).DeleteTask(_name, 0);
        }
        catch (Exception e) when (IsNotFound(e)) { /* already gone */ }
        catch (Exception e) { throw new ScheduleFailedException(e.Message); }
        finally { Release(folder, service); }
    }

    private static (object Service, object Folder) Open()
    {
        var service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        try
        {
            ((dynamic)service).Connect();
            var folder = ((dynamic)service).GetFolder("\\");
            return (service, folder);
        }
        catch
        {
            Release(service);
            throw;
        }
    }

    private static void Release(params object?[] coms)
    {
        foreach (var c in coms)
        {
            if (c is not null && Marshal.IsComObject(c)) Marshal.ReleaseComObject(c);
        }
    }
}
