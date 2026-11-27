using PcCleaner.Core.Scheduling;

namespace PcCleaner.Core.Tests.Fakes;

public sealed class FakeTaskScheduler : ITaskScheduler
{
    public TaskState State { get; set; } = new(TaskPresence.Absent, null);
    public Exception? QueryFails { get; set; }
    public Exception? RegisterFails { get; set; }
    public Exception? DeleteFails { get; set; }
    public List<string> Calls { get; } = [];

    public TaskState Query()
    {
        Calls.Add("Query");
        if (QueryFails is not null) throw QueryFails;
        return State;
    }

    public void Register(string xml)
    {
        Calls.Add("Register");
        if (RegisterFails is not null) throw RegisterFails;
        State = new TaskState(TaskPresence.Registered, xml);
    }

    public void Delete()
    {
        Calls.Add("Delete");
        if (DeleteFails is not null) throw DeleteFails;
        State = new TaskState(TaskPresence.Absent, null);
    }
}
