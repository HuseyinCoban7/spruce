using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;

namespace PcCleaner.Core.Tests.Fakes;

public sealed class TempTree : IDisposable
{
    private readonly List<string> _junctions = new();
    private readonly List<(string Dir, FileSystemRights Rights)> _denied = new();

    public string Root { get; }

    public TempTree()
    {
        Root = Path.Combine(Path.GetTempPath(), "pccleaner-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string File(string relPath, long sizeBytes)
    {
        var full = Path.Combine(Root, relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        using var fs = new FileStream(full, FileMode.Create, FileAccess.Write);
        fs.SetLength(sizeBytes);
        return full;
    }

    public string File(string relPath, long sizeBytes, DateTime? lastWriteUtc, DateTime? lastAccessUtc = null)
    {
        var full = File(relPath, sizeBytes);
        if (lastWriteUtc is { } w) System.IO.File.SetLastWriteTimeUtc(full, w);
        if (lastAccessUtc is { } a) System.IO.File.SetLastAccessTimeUtc(full, a);
        return full;
    }

    public string Junction(string name, string targetRel)
    {
        var link = Path.Combine(Root, name);
        var target = Path.Combine(Root, targetRel);
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException("mklink failed: " + p.StandardError.ReadToEnd());
        _junctions.Add(link);
        return link;
    }

    public void DenyList(string relDir) => Deny(relDir, FileSystemRights.ListDirectory);

    /// <summary>Nothing can be created in the folder (a file planted there fails).</summary>
    public void DenyCreate(string relDir) => Deny(relDir, FileSystemRights.CreateFiles);

    private void Deny(string relDir, FileSystemRights rights)
    {
        var dir = Path.Combine(Root, relDir);
        var user = WindowsIdentity.GetCurrent().User!;
        var info = new DirectoryInfo(dir);
        var sec = info.GetAccessControl();
        sec.AddAccessRule(new FileSystemAccessRule(user, rights, AccessControlType.Deny));
        info.SetAccessControl(sec);
        _denied.Add((dir, rights));
    }

    public void Dispose()
    {
        var user = WindowsIdentity.GetCurrent().User!;
        foreach (var (dir, rights) in _denied)
        {
            var info = new DirectoryInfo(dir);
            var sec = info.GetAccessControl();
            sec.RemoveAccessRule(new FileSystemAccessRule(user, rights, AccessControlType.Deny));
            info.SetAccessControl(sec);
        }
        foreach (var link in _junctions)
            if (Directory.Exists(link)) Directory.Delete(link, false);

        foreach (var f in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            System.IO.File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(Root, true);
    }
}
