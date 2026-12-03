using System.Diagnostics;
using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Apps;

public interface IRegExporter
{
    /// <summary>Exports the key (and its subkeys) to <paramref name="file"/>. True only when the export exited 0 and the file is non-empty.</summary>
    bool ExportKey(RegistryHive hive, RegistryView view, string keyPath, string file);
}

/// <summary><c>&lt;windowsDir&gt;\System32\reg.exe export "&lt;HKLM|HKCU&gt;\&lt;path&gt;" "&lt;file&gt;" /y /reg:64|/reg:32</c>; never searched on PATH.</summary>
public sealed class RegExeExporter(string windowsDir) : IRegExporter
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public bool ExportKey(RegistryHive hive, RegistryView view, string keyPath, string file)
    {
        var root = hive switch { RegistryHive.LocalMachine => "HKLM", RegistryHive.CurrentUser => "HKCU", _ => null };
        var flag = view switch { RegistryView.Registry64 => "/reg:64", RegistryView.Registry32 => "/reg:32", _ => null };
        if (root is null || flag is null || string.IsNullOrWhiteSpace(keyPath) || keyPath.Contains('"')) return false;

        try
        {
            var psi = new ProcessStartInfo(Path.Combine(windowsDir, "System32", "reg.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in new[] { "export", root + "\\" + keyPath, file, "/y", flag }) psi.ArgumentList.Add(a);

            using var p = Process.Start(psi);
            if (p is null) return false;
            // Drain both pipes so a chatty reg.exe can never block on a full buffer.
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(Timeout))
            {
                try { p.Kill(entireProcessTree: true); } catch (Exception) { /* already gone */ }
                return false;
            }
            p.WaitForExit();
            Task.WaitAll(stdout, stderr);
            return p.ExitCode == 0 && File.Exists(file) && new FileInfo(file).Length > 0;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"reg export {keyPath} failed: {e.Message}");
            return false;
        }
    }
}

public sealed record BackupManifestEntry(string Kind, string Source, string File);

/// <summary>
/// One uninstall's backups: <c>&lt;backupsRoot&gt;\&lt;yyyyMMdd-HHmmss&gt;-&lt;safe name&gt;\</c> with numbered <c>.reg</c> / <c>.xml</c>
/// files and a <c>manifest.json</c>. Every file name comes from a counter and a fixed kind, so nothing is ever written
/// outside the folder whatever the source names are. Backups are never deleted by the app.
/// </summary>
public sealed class BackupFolder : IDisposable
{
    private const int MaxNameLength = 60;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly string _programName;
    private readonly List<BackupManifestEntry> _entries = [];
    private readonly SafeFileHandle? _pin;
    private readonly FileStream? _sentinel;
    private int _counter;

    private BackupFolder(string path, string programName, SafeFileHandle? pin = null, FileStream? sentinel = null)
    {
        Path = path;
        _programName = programName;
        _pin = pin;
        _sentinel = sentinel;
    }

    public string Path { get; }

    /// <summary>The normal copy's run folder: a plain new folder in <paramref name="backupsRoot"/> (same user, nothing to gain).</summary>
    public static BackupFolder Create(string backupsRoot, string programName, DateTime nowLocal)
    {
        var root = System.IO.Path.GetFullPath(backupsRoot);
        var name = RunName(programName, nowLocal);
        var path = System.IO.Path.Combine(root, name);
        for (var i = 2; Directory.Exists(path) || File.Exists(path); i++) path = System.IO.Path.Combine(root, name + "-" + i);
        Directory.CreateDirectory(path);
        return new BackupFolder(path, programName ?? "");
    }

    /// <summary>
    /// The elevated copy's run folder (R18, R22), held until disposed. The root must be a plain folder (not a link). The
    /// folder is created exclusively with <paramref name="security"/> given to <c>CreateDirectory</c> (a name already taken,
    /// by a folder, file or link, is never reused: the next one is tried), so nothing can be planted in it, not even a file
    /// link or hard link. It is then opened without following links and pinned (no rename, no delete), its final path
    /// checked to lie directly in the root's, and kept non-empty by a <see cref="FolderSentinel"/>, so it cannot become a
    /// link while backups (reg.exe export included) are written into it by path. <see cref="IOException"/> when the root is
    /// a link or the folder cannot be made or secured; nothing is left behind then.
    /// </summary>
    public static BackupFolder CreateElevated(string backupsRoot, string programName, DateTime nowLocal, DirectorySecurity security)
    {
        var root = System.IO.Path.GetFullPath(backupsRoot);
        Directory.CreateDirectory(root);
        string rootFinal;
        using (var r = NoFollowFs.OpenProbe(root, out _))
        {
            if (r.IsInvalid || NoFollowFs.Attributes(r) is not { } a
                || (a & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory
                || NoFollowFs.FinalPath(r) is not { } f)
                throw new IOException("The backups folder is not a plain folder");
            rootFinal = f;
        }

        var name = RunName(programName, nowLocal);
        string? path = null;
        for (var i = 1; i <= 1000 && path is null; i++)
        {
            var candidate = System.IO.Path.Combine(root, i == 1 ? name : name + "-" + i);
            var error = NoFollowFs.CreateDirectoryExclusive(candidate, security);
            if (error == 0) path = candidate;
            else if (error != NoFollowFs.ErrorAlreadyExists) throw new IOException($"The backup folder could not be created (error {error})", error);
        }
        if (path is null) throw new IOException("No free backup folder name");

        var pin = NoFollowFs.OpenPinnedDirectory(path, out _);
        if (!pin.IsInvalid && NoFollowFs.FinalPath(pin) is { } final
            && string.Equals(System.IO.Path.GetDirectoryName(final), rootFinal, StringComparison.OrdinalIgnoreCase)
            && FolderSentinel.Plant(pin, path) is { } sentinel)
            return new BackupFolder(path, programName ?? "", pin, sentinel);

        pin.Dispose();
        try { Directory.Delete(path, recursive: false); } catch (Exception) { /* not ours to clean up further */ }
        throw new IOException("The backup folder could not be secured");
    }

    /// <summary>
    /// The elevated copy's run-folder DACL (R22): protected (nothing inherited from the user-writable root), owner
    /// BUILTIN\Administrators, Administrators and SYSTEM full control, <paramref name="user"/> (the account whose data
    /// folder it is) read and execute only, all inherited by the files inside. The normal copy can still list and open the
    /// backups (Explorer, <c>reg import</c>), but cannot add, link, change or delete anything there.
    /// </summary>
    public static DirectorySecurity ElevatedSecurity(SecurityIdentifier user)
    {
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var sec = new DirectorySecurity();
        sec.SetOwner(admins);
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        sec.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl,
            all, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
        return sec;
    }

    private static string RunName(string programName, DateTime nowLocal) =>
        nowLocal.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + SafeName(programName);

    /// <summary>Releases the folder (the elevated copy's pin and sentinel). The backups stay.</summary>
    public void Dispose()
    {
        _sentinel?.Dispose();
        _pin?.Dispose();
    }

    /// <summary>Exports the key with <paramref name="exporter"/>; the file path, or null when the export failed (nothing left behind).</summary>
    public string? ExportKey(IRegExporter exporter, RegKeyTarget key, string kind = "key")
    {
        var file = NextFile(kind, ".reg");
        try
        {
            if (exporter.ExportKey(key.Hive, key.View, key.KeyPath, file) && new FileInfo(file).Length > 0) return file;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Backup of {key.KeyPath} failed: {e.Message}");
        }
        try { File.Delete(file); } catch (Exception) { /* best effort */ }
        return null;
    }

    /// <summary>
    /// A <c>.reg</c> file (REGEDIT5, UTF-16 LE with BOM) that restores just this one value. A value name holding CR, LF or
    /// NUL cannot be written to (or imported from) a <c>.reg</c> file: <see cref="ArgumentException"/>, nothing written.
    /// </summary>
    public string WriteValue(StartupValueRef value, RegistryValueKind kind, object data)
    {
        if (value.ValueName is null || value.ValueName.IndexOfAny(['\r', '\n', '\0']) >= 0)
            throw new ArgumentException("The value name cannot be restored from a .reg file", nameof(value));
        var sb = new StringBuilder();
        sb.Append("Windows Registry Editor Version 5.00\r\n\r\n");
        sb.Append('[').Append(KeyName(value.Hive, value.View, value.KeyPath)).Append("]\r\n");
        sb.Append('"').Append(Escape(value.ValueName)).Append("\"=").Append(Data(kind, data)).Append("\r\n\r\n");
        var file = NextFile("value", ".reg");
        File.WriteAllText(file, sb.ToString(), new UnicodeEncoding(bigEndian: false, byteOrderMark: true));
        return file;
    }

    public string WriteTaskXml(string taskPath, string xml)
    {
        var file = NextFile("task", ".xml");
        // Task Scheduler XML declares UTF-16.
        File.WriteAllText(file, xml, new UnicodeEncoding(bigEndian: false, byteOrderMark: true));
        return file;
    }

    /// <summary>Records what was backed up; <c>manifest.json</c> is rewritten on every call.</summary>
    public void Add(BackupManifestEntry e)
    {
        _entries.Add(e);
        var manifest = new { Program = _programName, Entries = _entries };
        var target = System.IO.Path.Combine(Path, "manifest.json");
        // A fresh random temp name that must be new: nothing planted in advance is ever written through.
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(JsonSerializer.Serialize(manifest, Json));
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private string NextFile(string kind, string extension) =>
        System.IO.Path.Combine(Path, $"{++_counter:D3}-{SafeName(kind)}{extension}");

    /// <summary>Letters, digits, space, '.', '-', '_' kept; anything else (separators, ':', '*', control chars) becomes '_'.</summary>
    private static string SafeName(string? name)
    {
        var sb = new StringBuilder();
        foreach (var c in (name ?? "").Trim())
        {
            if (sb.Length == MaxNameLength) break;
            sb.Append(char.IsLetterOrDigit(c) || c is ' ' or '.' or '-' or '_' ? c : '_');
        }
        var safe = sb.ToString().TrimEnd(' ', '.');
        return safe.Length == 0 ? "app" : safe;
    }

    private static string KeyName(RegistryHive hive, RegistryView view, string keyPath)
    {
        var root = hive switch
        {
            RegistryHive.CurrentUser => "HKEY_CURRENT_USER",
            RegistryHive.LocalMachine => "HKEY_LOCAL_MACHINE",
            _ => throw new ArgumentException($"Unsupported hive {hive}", nameof(hive)),
        };
        // regedit imports into the 64-bit view: a 32-bit HKLM\Software key lives under WOW6432Node there.
        const string software = "Software\\";
        if (hive == RegistryHive.LocalMachine && view == RegistryView.Registry32
            && keyPath.StartsWith(software, StringComparison.OrdinalIgnoreCase)
            && !keyPath.StartsWith(software + "WOW6432Node", StringComparison.OrdinalIgnoreCase))
            keyPath = keyPath[..software.Length] + "WOW6432Node\\" + keyPath[software.Length..];
        return root + "\\" + keyPath;
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string Data(RegistryValueKind kind, object data) => kind switch
    {
        RegistryValueKind.String when data is string s && s.IndexOfAny(['\r', '\n', '\0']) < 0 => "\"" + Escape(s) + "\"",
        RegistryValueKind.DWord when data is int i => "dword:" + unchecked((uint)i).ToString("x8", CultureInfo.InvariantCulture),
        _ => $"hex({Math.Max(0, (int)kind).ToString("x", CultureInfo.InvariantCulture)}):" + string.Join(",", Bytes(data).Select(b => b.ToString("x2", CultureInfo.InvariantCulture))),
    };

    private static byte[] Bytes(object data) => data switch
    {
        byte[] b => b,
        string s => Encoding.Unicode.GetBytes(s + "\0"),
        string[] m => Encoding.Unicode.GetBytes(string.Concat(m.Select(x => x + "\0")) + "\0"),
        int i => BitConverter.GetBytes(i),
        long l => BitConverter.GetBytes(l),
        _ => Encoding.Unicode.GetBytes(Convert.ToString(data, CultureInfo.InvariantCulture) + "\0"),
    };
}
