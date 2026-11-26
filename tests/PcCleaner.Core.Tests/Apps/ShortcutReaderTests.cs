using PcCleaner.Core.Apps;

namespace PcCleaner.Core.Tests.Apps;

public sealed class ShortcutReaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-lnk-" + Guid.NewGuid().ToString("N"));

    public ShortcutReaderTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ShellLinkReader_ReadsTarget()
    {
        var target = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var lnk = Path.Combine(_dir, "t.lnk");
        var shellType = Type.GetTypeFromProgID("WScript.Shell")!;
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic link = shell.CreateShortcut(lnk);
        link.TargetPath = target;
        link.Save();

        var reader = new ShellLinkReader();
        Assert.Equal(target, reader.TargetOf(lnk), ignoreCase: true);

        var bad = Path.Combine(_dir, "bad.lnk");
        File.WriteAllText(bad, "not a shortcut");
        Assert.Null(reader.TargetOf(bad));
        Assert.Null(reader.TargetOf(Path.Combine(_dir, "missing.lnk")));
    }
}
