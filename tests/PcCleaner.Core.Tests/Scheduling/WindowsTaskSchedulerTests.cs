using System.Reflection;
using System.Runtime.InteropServices;
using PcCleaner.Core.Scheduling;

namespace PcCleaner.Core.Tests.Scheduling;

public class WindowsTaskSchedulerTests
{
    private const int NotFound = unchecked((int)0x80070002);

    [Fact]
    public void IsNotFound_ComException_WithHResult() =>
        Assert.True(WindowsTaskScheduler.IsNotFound(new COMException("x", NotFound)));

    [Fact]
    public void IsNotFound_FileNotFoundException() =>
        Assert.True(WindowsTaskScheduler.IsNotFound(new FileNotFoundException("x")));

    [Fact]
    public void IsNotFound_Wrapped() =>
        Assert.True(WindowsTaskScheduler.IsNotFound(new TargetInvocationException(new COMException("x", NotFound))));

    [Fact]
    public void IsNotFound_UnrelatedComException_False() =>
        Assert.False(WindowsTaskScheduler.IsNotFound(new COMException("x", unchecked((int)0x80070005))));

    /// <summary>Read-only: asks the real Task Scheduler for a name that cannot exist. Registers and deletes nothing.</summary>
    [Fact]
    public void Query_MissingTask_IsAbsent()
    {
        var state = new WindowsTaskScheduler("PcCleanerTests-" + Guid.NewGuid()).Query();

        Assert.Equal(TaskPresence.Absent, state.Presence);
        Assert.Null(state.Xml);
    }
}
