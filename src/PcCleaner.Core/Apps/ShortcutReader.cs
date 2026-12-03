using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

namespace PcCleaner.Core.Apps;

public interface IShortcutReader
{
    /// <summary>The expanded target path of a .lnk file, or null when it cannot be read.</summary>
    string? TargetOf(string lnkPath);

    /// <summary>
    /// The shortcut's app user model id (System.AppUserModel.ID, e.g. "Chrome"), or null when it has none or cannot be read.
    /// Windows records runs started from such a shortcut under this id rather than under the exe's path.
    /// </summary>
    string? AppIdOf(string lnkPath);
}

/// <summary>
/// Reads .lnk files through IShellLinkW + IPersistFile (expanded path, not SLGP_RAWPATH) and IPropertyStore (app id). Read
/// only: the file is opened with STGM_READ and nothing is saved.
/// </summary>
public sealed class ShellLinkReader : IShortcutReader
{
    private const ushort VtLpwstr = 31;
    private const int MaxCachedAppIds = 4096;

    // PKEY_AppUserModel_ID
    private static readonly PropertyKey AppUserModelId = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    // Every Start menu and taskbar shortcut is opened on each list refresh (a few ms each): an unchanged file keeps its id.
    private readonly ConcurrentDictionary<string, (DateTime Written, long Length, string? Id)> _appIds = new(StringComparer.OrdinalIgnoreCase);

    public string? TargetOf(string lnkPath) => Read(lnkPath, link =>
    {
        var sb = new StringBuilder(1024);
        ((IShellLinkW)link).GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
        return sb.Length == 0 ? null : sb.ToString();
    });

    public string? AppIdOf(string lnkPath)
    {
        var stamp = Stamp(lnkPath);
        if (stamp is { } now && _appIds.TryGetValue(lnkPath, out var cached) && cached.Written == now.Written && cached.Length == now.Length)
            return cached.Id;
        var id = ReadAppId(lnkPath);
        if (stamp is { } seen)
        {
            if (_appIds.Count >= MaxCachedAppIds) _appIds.Clear();
            _appIds[lnkPath] = (seen.Written, seen.Length, id);
        }
        return id;
    }

    /// <summary>The file's last write time and length; null when it is missing or cannot be read (then nothing is cached).</summary>
    private static (DateTime Written, long Length)? Stamp(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? ReadAppId(string lnkPath) => Read(lnkPath, link =>
    {
        var key = AppUserModelId;
        ((IPropertyStore)link).GetValue(ref key, out var value);
        try
        {
            return value.VarType == VtLpwstr && value.Pointer != IntPtr.Zero && Marshal.PtrToStringUni(value.Pointer) is { Length: > 0 } id
                ? id
                : null;
        }
        finally { PropVariantClear(ref value); }
    });

    private static string? Read(string lnkPath, Func<object, string?> read)
    {
        object? obj = null;
        try
        {
            obj = new ShellLink();
            ((IPersistFile)obj).Load(lnkPath, 0);
            return read(obj);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidCastException or ArgumentException)
        {
            return null;
        }
        finally
        {
            if (obj is not null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct PropertyKey(Guid formatId, uint propertyId)
    {
        public readonly Guid FormatId = formatId;
        public readonly uint PropertyId = propertyId;
    }

    /// <summary>PROPVARIANT: the type, three reserved words, then a union two pointers wide (16 bytes on x86, 24 on x64).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort VarType;
        public ushort Reserved1, Reserved2, Reserved3;
        public IntPtr Pointer;
        public IntPtr Pointer2;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint cProps);
        void GetAt(uint iProp, out PropertyKey pkey);
        void GetValue(ref PropertyKey key, out PropVariant pv);
        void SetValue(ref PropertyKey key, ref PropVariant pv);
        void Commit();
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport, Guid("0000010B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
