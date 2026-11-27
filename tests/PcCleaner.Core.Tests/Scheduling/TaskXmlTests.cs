using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml.Linq;
using PcCleaner.Core.Scheduling;

namespace PcCleaner.Core.Tests.Scheduling;

public class TaskXmlTests
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private const string Sid = "S-1-5-21-1-2-3-1001";
    private const string Exe = @"C:\Program Files\PC Cleaner\PcCleaner.exe";
    private static readonly DateTime Today = new(2026, 11, 27, 15, 42, 7);

    private static XElement Root(string xml) => XDocument.Parse(xml).Root!;
    private static string Val(XElement root, params string[] path)
    {
        var e = root;
        foreach (var n in path) e = e.Element(Ns + n)!;
        return e.Value;
    }

    [Fact]
    public void Build_Weekly_HasMondayTenAndLeastPrivilege()
    {
        var r = Root(TaskXml.Build(ScheduleFrequency.Weekly, Exe, Sid, Today));

        Assert.Equal("1.2", (string?)r.Attribute("version"));
        var trigger = r.Element(Ns + "Triggers")!.Element(Ns + "CalendarTrigger")!;
        Assert.Equal("2026-11-27T10:00:00", Val(trigger, "StartBoundary"));
        Assert.NotNull(trigger.Element(Ns + "ScheduleByWeek")!.Element(Ns + "DaysOfWeek")!.Element(Ns + "Monday"));
        Assert.Equal("1", Val(trigger, "ScheduleByWeek", "WeeksInterval"));
        Assert.Equal("LeastPrivilege", Val(r, "Principals", "Principal", "RunLevel"));
        Assert.Equal("InteractiveToken", Val(r, "Principals", "Principal", "LogonType"));
        Assert.Equal(Sid, Val(r, "Principals", "Principal", "UserId"));
        Assert.Equal("true", Val(r, "Settings", "StartWhenAvailable"));
        Assert.Equal("false", Val(r, "Settings", "DisallowStartIfOnBatteries"));
        Assert.Equal("false", Val(r, "Settings", "StopIfGoingOnBatteries"));
        Assert.Equal("7", Val(r, "Settings", "Priority"));
        Assert.Equal("IgnoreNew", Val(r, "Settings", "MultipleInstancesPolicy"));
        Assert.Equal("PT2H", Val(r, "Settings", "ExecutionTimeLimit"));
        Assert.Equal("true", Val(r, "Settings", "Enabled"));
        Assert.Equal("--scan-headless", Val(r, "Actions", "Exec", "Arguments"));
        Assert.Equal(Exe, Val(r, "Actions", "Exec", "Command"));
        Assert.Equal("PC Cleaner sessiz disk taraması. Ayarlar'dan kapatılabilir.", Val(r, "RegistrationInfo", "Description"));
    }

    [Fact]
    public void Build_Daily_And_Monthly_Triggers()
    {
        var daily = Root(TaskXml.Build(ScheduleFrequency.Daily, Exe, Sid, Today)).Element(Ns + "Triggers")!.Element(Ns + "CalendarTrigger")!;
        Assert.Equal("1", Val(daily, "ScheduleByDay", "DaysInterval"));

        var monthly = Root(TaskXml.Build(ScheduleFrequency.Monthly, Exe, Sid, Today)).Element(Ns + "Triggers")!.Element(Ns + "CalendarTrigger")!;
        var by = monthly.Element(Ns + "ScheduleByMonth")!;
        Assert.Equal("1", Val(by, "DaysOfMonth", "Day"));
        Assert.Equal(12, by.Element(Ns + "Months")!.Elements().Count());
    }

    [Fact]
    public void Build_Off_Throws() =>
        Assert.Throws<ArgumentException>(() => TaskXml.Build(ScheduleFrequency.Off, Exe, Sid, Today));

    [Fact]
    public void Build_PathWithAmpersandAndQuote_RoundTrips()
    {
        var odd = @"C:\A&B ""x""\<app>.exe";
        var xml = TaskXml.Build(ScheduleFrequency.Daily, odd, Sid, Today);

        Assert.Equal(odd, Val(Root(xml), "Actions", "Exec", "Command"));
        Assert.Equal(odd, TaskXml.Parse(xml)!.Value.ExePath);
    }

    [Theory]
    [InlineData(ScheduleFrequency.Daily)]
    [InlineData(ScheduleFrequency.Weekly)]
    [InlineData(ScheduleFrequency.Monthly)]
    public void Parse_RoundTripsAllFrequencies(ScheduleFrequency f)
    {
        var parsed = TaskXml.Parse(TaskXml.Build(f, Exe, Sid, Today));

        Assert.Equal((f, Exe), parsed);
    }

    [Fact]
    public void Parse_Garbage_Null()
    {
        Assert.Null(TaskXml.Parse("not xml <<"));
        Assert.Null(TaskXml.Parse("<Other/>"));
    }

    [Fact]
    public void Parse_UnknownTrigger_Null()
    {
        var xml = TaskXml.Build(ScheduleFrequency.Daily, Exe, Sid, Today).Replace("CalendarTrigger", "LogonTrigger");
        Assert.Null(TaskXml.Parse(xml));
    }

    /// <summary>Parses in memory only (NewTask + XmlText): nothing is ever registered or deleted.</summary>
    [Theory]
    [InlineData(ScheduleFrequency.Daily)]
    [InlineData(ScheduleFrequency.Weekly)]
    [InlineData(ScheduleFrequency.Monthly)]
    public void Build_AllFrequencies_AcceptedByTaskSchedulerParser(ScheduleFrequency f)
    {
        var xml = TaskXml.Build(f, @"C:\Program Files\PC Cleaner\PcCleaner.exe", WindowsIdentity.GetCurrent().User!.Value, Today);
        object? svc = null, def = null;
        try
        {
            svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
            ((dynamic)svc).Connect();
            def = ((dynamic)svc).NewTask(0);
            ((dynamic)def).XmlText = xml;

            Assert.Equal(0, (int)((dynamic)def).Principal.RunLevel);
            Assert.True((bool)((dynamic)def).Settings.StartWhenAvailable);
            Assert.Equal(1, (int)((dynamic)def).Triggers.Count);
        }
        finally
        {
            if (def is not null) Marshal.ReleaseComObject(def);
            if (svc is not null) Marshal.ReleaseComObject(svc);
        }
    }
}
