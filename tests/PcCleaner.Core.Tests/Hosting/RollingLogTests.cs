using System.Text;
using System.Text.RegularExpressions;
using PcCleaner.Core.Hosting;

namespace PcCleaner.Core.Tests.Hosting;

public class RollingLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-log-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void Append_CreatesFolder_AndStampsLocalTime()
    {
        var path = Path.Combine(_dir, "Kayitlar", "sessiz-tarama.log");

        new RollingLog(path).Append("hello");

        var lines = File.ReadAllLines(path);
        Assert.Single(lines);
        Assert.Matches(new Regex(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} hello$"), lines[0]);
    }

    [Fact]
    public void Append_TrimsToHalfWhenOverMax()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "log.txt");
        var old = new StringBuilder();
        for (var i = 0; i < 30; i++) old.Append($"old-{i:D2}\r\n");   // 30 * 8 = 240 bytes
        File.WriteAllText(path, old.ToString());

        new RollingLog(path, maxBytes: 200).Append("new");

        var text = File.ReadAllText(path);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("old-", lines[0]);                       // cut at a line boundary
        Assert.DoesNotContain("old-00", text);                     // the older half is gone
        Assert.Contains("old-29", text);                           // the newer half stays
        Assert.EndsWith(" new", lines[^1]);
        Assert.True(new FileInfo(path).Length < 200, $"length {new FileInfo(path).Length}");
    }

    [Fact]
    public void Append_AtOrUnderMax_KeepsEverything()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "log.txt");
        File.WriteAllText(path, "old-00\r\n");

        new RollingLog(path, maxBytes: 200).Append("new");

        var lines = File.ReadAllLines(path);
        Assert.Equal(2, lines.Length);
        Assert.Equal("old-00", lines[0]);
    }

    [Fact]
    public void Append_NoPath_WritesNothing()
    {
        // R35: the elevated copy's choice when the log file is a link.
        var log = new RollingLog(null);
        log.Append("line");
        Assert.False(Directory.Exists(_dir));
    }

    [Fact]
    public void Append_IoError_Swallowed()
    {
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "a-file");
        File.WriteAllText(file, "x");

        var log = new RollingLog(Path.Combine(file, "sub", "log.txt"));   // a folder under a file cannot exist

        var ex = Record.Exception(() => log.Append("line"));
        Assert.Null(ex);
    }
}
