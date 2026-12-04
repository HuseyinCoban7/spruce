using System.Xml.Linq;

namespace PcCleaner.Core.Scheduling;

/// <summary>Builds and reads the Task Scheduler 1.2 definition of the scheduled scan.</summary>
public static class TaskXml
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private static readonly string[] MonthNames =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    /// <param name="nowLocal">Local time of registration; StartBoundary is the first run strictly after it.</param>
    public static string Build(ScheduleFrequency f, string exePath, string userSid, DateTime nowLocal)
    {
        if (f == ScheduleFrequency.Off) throw new ArgumentException("Off has no task definition", nameof(f));

        XElement Q(string name, params object[] content) => new(Ns + name, content);

        var schedule = f switch
        {
            ScheduleFrequency.Daily => Q("ScheduleByDay", Q("DaysInterval", 1)),
            ScheduleFrequency.Weekly => Q("ScheduleByWeek", Q("WeeksInterval", 1), Q("DaysOfWeek", Q("Monday"))),
            _ => Q("ScheduleByMonth", Q("DaysOfMonth", Q("Day", 1)), Q("Months", MonthNames.Select(m => Q(m)))),
        };

        var doc = new XDocument(new XDeclaration("1.0", "UTF-16", null),
            new XElement(Ns + "Task", new XAttribute("version", "1.2"),
                Q("RegistrationInfo", Q("Description", Product.Name + " sessiz disk taraması. Ayarlar'dan kapatılabilir.")),
                Q("Triggers", Q("CalendarTrigger",
                    Q("StartBoundary", NextRun(f, nowLocal).ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)),
                    Q("Enabled", "true"),
                    schedule)),
                Q("Principals", Q("Principal", new XAttribute("id", "Author"),
                    Q("UserId", userSid), Q("LogonType", "InteractiveToken"), Q("RunLevel", "LeastPrivilege"))),
                Q("Settings",
                    Q("MultipleInstancesPolicy", "IgnoreNew"),
                    Q("DisallowStartIfOnBatteries", "false"),
                    Q("StopIfGoingOnBatteries", "false"),
                    Q("StartWhenAvailable", "true"),
                    Q("Enabled", "true"),
                    Q("ExecutionTimeLimit", "PT2H"),
                    Q("Priority", 7)),
                Q("Actions", new XAttribute("Context", "Author"),
                    Q("Exec", Q("Command", exePath), Q("Arguments", "--scan-headless")))));

        return doc.Declaration + Environment.NewLine + doc.Root;
    }

    /// <summary>
    /// The first 10:00 strictly after <paramref name="nowLocal"/> that the trigger matches. A boundary in
    /// the past would make StartWhenAvailable run a scan the moment the task is registered.
    /// </summary>
    private static DateTime NextRun(ScheduleFrequency f, DateTime nowLocal)
    {
        var candidate = nowLocal.Date.AddHours(10);
        bool Matches(DateTime d) => f switch
        {
            ScheduleFrequency.Weekly => d.DayOfWeek == DayOfWeek.Monday,
            ScheduleFrequency.Monthly => d.Day == 1,
            _ => true,
        };
        while (candidate <= nowLocal || !Matches(candidate)) candidate = candidate.AddDays(1);
        return candidate;
    }

    /// <summary>Null for malformed XML or a trigger this app did not write.</summary>
    public static (ScheduleFrequency Frequency, string? ExePath)? Parse(string xml)
    {
        try
        {
            var root = XDocument.Parse(xml).Root;
            if (root is null || root.Name != Ns + "Task") return null;

            var triggers = root.Element(Ns + "Triggers")?.Elements().ToList();
            if (triggers is not { Count: 1 } || triggers[0].Name != Ns + "CalendarTrigger") return null;

            var t = triggers[0];
            ScheduleFrequency? freq =
                t.Element(Ns + "ScheduleByDay") is not null ? ScheduleFrequency.Daily
                : t.Element(Ns + "ScheduleByWeek") is not null ? ScheduleFrequency.Weekly
                : t.Element(Ns + "ScheduleByMonth") is not null ? ScheduleFrequency.Monthly
                : null;
            if (freq is null) return null;

            var exe = root.Element(Ns + "Actions")?.Element(Ns + "Exec")?.Element(Ns + "Command")?.Value.Trim().Trim('"');
            return (freq.Value, exe);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }
}
