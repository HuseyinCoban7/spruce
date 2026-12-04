using System.Runtime.InteropServices;
using System.Security.AccessControl;
using Microsoft.Win32.SafeHandles;

namespace PcCleaner.Core.Suggestions;

/// <summary>
/// Handle-based file-system primitives that never follow reparse points: every open uses
/// <c>FILE_FLAG_OPEN_REPARSE_POINT</c>, and deletion happens through the verified handle, not by path.
/// </summary>
internal static class NoFollowFs
{
    public const int ErrorFileNotFound = 2;
    public const int ErrorPathNotFound = 3;
    public const int ErrorAccessDenied = 5;
    public const int ErrorInvalidFunction = 1;
    public const int ErrorNotSupported = 50;
    public const int ErrorInvalidParameter = 87;
    public const int ErrorSharingViolation = 32;
    public const int ErrorLockViolation = 33;
    public const int ErrorDirNotEmpty = 145;
    public const int ErrorAlreadyExists = 183;

    private const uint FILE_LIST_DIRECTORY = 0x0001;
    private const uint FILE_READ_ATTRIBUTES = 0x0080;
    private const uint FILE_WRITE_ATTRIBUTES = 0x0100;
    private const uint DELETE = 0x00010000;
    private const uint READ_CONTROL = 0x00020000;
    private const uint SYNCHRONIZE = 0x00100000;

    private const uint FILE_SHARE_READ = 0x1;
    private const uint FILE_SHARE_WRITE = 0x2;
    private const uint FILE_SHARE_DELETE = 0x4;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;

    private const int FileBasicInfoClass = 0;
    private const int FileStandardInfoClass = 1;
    private const int FileDispositionInfoClass = 4;
    private const int FileAttributeTagInfoClass = 9;
    private const int FileDispositionInfoExClass = 21;

    private const uint FILE_DISPOSITION_FLAG_DELETE = 0x1;
    private const uint FILE_DISPOSITION_FLAG_POSIX_SEMANTICS = 0x2;
    private const uint FILE_DISPOSITION_FLAG_IGNORE_READONLY_ATTRIBUTE = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_ATTRIBUTE_TAG_INFO { public uint FileAttributes; public uint ReparseTag; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_STANDARD_INFO
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_BASIC_INFO
    {
        public long CreationTime, LastAccessTime, LastWriteTime, ChangeTime;
        public uint FileAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_DISPOSITION_INFO_EX { public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_DISPOSITION_INFO { public byte DeleteFile; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int infoClass, out FILE_ATTRIBUTE_TAG_INFO info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int infoClass, out FILE_STANDARD_INFO info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int infoClass, out FILE_BASIC_INFO info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle h, int infoClass, ref FILE_DISPOSITION_INFO_EX info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle h, int infoClass, ref FILE_DISPOSITION_INFO info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle h, int infoClass, ref FILE_BASIC_INFO info, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, [Out] char[] buffer, uint size, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathNameW(string shortPath, [Out] char[] buffer, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public int bInheritHandle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateDirectoryW(string lpPathName, ref SECURITY_ATTRIBUTES lpSecurityAttributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle ReOpenFile(SafeFileHandle hOriginalFile, uint dwDesiredAccess, uint dwShareMode, uint dwFlagsAndAttributes);

    /// <summary>
    /// A directory handle that pins the folder: no <c>FILE_SHARE_DELETE</c>, so it cannot be renamed, deleted or
    /// swapped for a link while the handle is open. <paramref name="readControl"/> adds <c>READ_CONTROL</c> (its owner
    /// and DACL can then be read through the handle); <paramref name="delete"/> adds <c>DELETE</c>, so the pinned folder can
    /// later be removed through this very handle (<see cref="DeleteByHandle"/>).
    /// </summary>
    public static SafeFileHandle OpenPinnedDirectory(string path, out int error, bool readControl = false, bool delete = false) =>
        Open(path, FILE_LIST_DIRECTORY | SYNCHRONIZE | FILE_READ_ATTRIBUTES | (readControl ? READ_CONTROL : 0) | (delete ? DELETE : 0),
            FILE_SHARE_READ | FILE_SHARE_WRITE, out error);

    /// <summary>
    /// Creates exactly one new folder with <paramref name="security"/> as its security descriptor, given to
    /// <c>CreateDirectory</c> itself (no window with other rights). Unlike <see cref="Directory.CreateDirectory(string)"/>
    /// it fails when anything (a folder, a file or a link) already has that name: <see cref="ErrorAlreadyExists"/>, and
    /// what is there is left alone. Returns 0 or a Win32 error.
    /// </summary>
    public static int CreateDirectoryExclusive(string path, DirectorySecurity security)
    {
        var sd = security.GetSecurityDescriptorBinaryForm();
        var pinned = GCHandle.Alloc(sd, GCHandleType.Pinned);
        try
        {
            var sa = new SECURITY_ATTRIBUTES
            {
                nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                lpSecurityDescriptor = pinned.AddrOfPinnedObject(),
                bInheritHandle = 0,
            };
            return CreateDirectoryW(ToExtended(Path.GetFullPath(path)), ref sa) ? 0 : Marshal.GetLastWin32Error();
        }
        finally
        {
            pinned.Free();
        }
    }

    /// <summary>Attribute probe only (no data access, so it never conflicts with another process's share mode).</summary>
    public static SafeFileHandle OpenProbe(string path, out int error) =>
        Open(path, FILE_READ_ATTRIBUTES | SYNCHRONIZE, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, out error);

    /// <summary>
    /// For deleting the object itself (a file, a link, or an empty folder). Only DELETE + READ_ATTRIBUTES; the rare
    /// classic-disposition fallback re-opens the same object with WRITE_ATTRIBUTES (see <see cref="DeleteByHandle"/>).
    /// </summary>
    public static SafeFileHandle OpenForDelete(string path, out int error) =>
        Open(path, DELETE | FILE_READ_ATTRIBUTES | SYNCHRONIZE, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, out error);

    private static SafeFileHandle Open(string path, uint access, uint share, out int error)
    {
        var h = CreateFileW(ToExtended(path), access, share, IntPtr.Zero, OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        error = h.IsInvalid ? Marshal.GetLastWin32Error() : 0;
        return h;
    }

    /// <summary>
    /// Extended-length form of a normalized absolute path (<c>\\?\C:\...</c>, or <c>\\?\UNC\server\share\...</c>), so
    /// paths longer than MAX_PATH open regardless of the process's long-path setting. This is also the form
    /// <see cref="FinalPath"/> returns.
    /// </summary>
    public static string ToExtended(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) return path;
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path[2..];
        return @"\\?\" + path;
    }

    /// <summary>
    /// True when <paramref name="normalizedPath"/> is a real directory reached without any link on the way: it is not
    /// a reparse point itself, and its final path equals the requested path (a junction or symlink in any ancestor
    /// would resolve elsewhere).
    /// </summary>
    public static bool IsExactDirectory(string normalizedPath)
    {
        using var h = OpenProbe(normalizedPath, out _);
        if (h.IsInvalid) return false;
        return Attributes(h) is { } a && (a & FileAttributes.Directory) != 0 && (a & FileAttributes.ReparsePoint) == 0
            && IsFinalPath(h, normalizedPath);
    }

    /// <summary>True when the handle's final path is exactly <paramref name="normalizedPath"/> (extended form, ignoring case).</summary>
    public static bool IsFinalPath(SafeFileHandle h, string normalizedPath) =>
        FinalPath(h) is { } f
        && f.TrimEnd('\\').Equals(ToExtended(normalizedPath).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public static FileAttributes? Attributes(SafeFileHandle h) =>
        GetFileInformationByHandleEx(h, FileAttributeTagInfoClass, out FILE_ATTRIBUTE_TAG_INFO i, (uint)Marshal.SizeOf<FILE_ATTRIBUTE_TAG_INFO>())
            ? (FileAttributes)i.FileAttributes : null;

    /// <summary>The object's last write time (UTC), read through the handle; null when it cannot be read.</summary>
    public static DateTime? LastWriteUtc(SafeFileHandle h) =>
        GetFileInformationByHandleEx(h, FileBasicInfoClass, out FILE_BASIC_INFO i, (uint)Marshal.SizeOf<FILE_BASIC_INFO>())
            ? DateTime.FromFileTimeUtc(i.LastWriteTime) : null;

    /// <summary>Bytes freed by deleting this name: its length, or 0 when other hard links keep the data alive.</summary>
    public static long? FreedLength(SafeFileHandle h) =>
        GetFileInformationByHandleEx(h, FileStandardInfoClass, out FILE_STANDARD_INFO i, (uint)Marshal.SizeOf<FILE_STANDARD_INFO>())
            ? (i.NumberOfLinks > 1 ? 0 : i.EndOfFile) : null;

    /// <summary>How many names (hard links) the object has; null when it cannot be read.</summary>
    public static uint? LinkCount(SafeFileHandle h) =>
        GetFileInformationByHandleEx(h, FileStandardInfoClass, out FILE_STANDARD_INFO i, (uint)Marshal.SizeOf<FILE_STANDARD_INFO>())
            ? i.NumberOfLinks : null;

    /// <summary>The object's final path (<c>\\?\C:\...</c> form, normalized), or null.</summary>
    public static string? FinalPath(SafeFileHandle h)
    {
        var buf = new char[512];
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var n = GetFinalPathNameByHandleW(h, buf, (uint)buf.Length, 0);
            if (n == 0) return null;
            if (n < buf.Length) return new string(buf, 0, (int)n);
            buf = new char[n + 1];
        }
        return null;
    }

    /// <summary>
    /// Marks the handle's object for deletion (POSIX semantics, read-only ignored); the name goes away when the handle
    /// closes. On file systems without the extended class (or with <paramref name="forceClassic"/>, a test seam) it
    /// re-opens the same object through the handle (<c>ReOpenFile</c>: no path, so nothing can be swapped in) with
    /// WRITE_ATTRIBUTES, clears ReadOnly and sets the classic disposition. Returns 0 or a Win32 error.
    /// </summary>
    public static int DeleteByHandle(SafeFileHandle h, bool forceClassic = false)
    {
        if (!forceClassic)
        {
            var ex = new FILE_DISPOSITION_INFO_EX
            {
                Flags = FILE_DISPOSITION_FLAG_DELETE | FILE_DISPOSITION_FLAG_POSIX_SEMANTICS | FILE_DISPOSITION_FLAG_IGNORE_READONLY_ATTRIBUTE,
            };
            if (SetFileInformationByHandle(h, FileDispositionInfoExClass, ref ex, (uint)Marshal.SizeOf<FILE_DISPOSITION_INFO_EX>())) return 0;
            var err = Marshal.GetLastWin32Error();
            if (err is not (ErrorInvalidParameter or ErrorNotSupported or ErrorInvalidFunction)) return err;
        }

        using var w = ReOpenFile(h, DELETE | FILE_READ_ATTRIBUTES | FILE_WRITE_ATTRIBUTES | SYNCHRONIZE,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT);
        if (w.IsInvalid) return Marshal.GetLastWin32Error();

        if (GetFileInformationByHandleEx(w, FileBasicInfoClass, out FILE_BASIC_INFO basic, (uint)Marshal.SizeOf<FILE_BASIC_INFO>())
            && (basic.FileAttributes & (uint)FileAttributes.ReadOnly) != 0)
        {
            var attrs = basic.FileAttributes & ~(uint)FileAttributes.ReadOnly;
            var set = new FILE_BASIC_INFO { FileAttributes = attrs == 0 ? (uint)FileAttributes.Normal : attrs }; // 0 times = unchanged
            if (!SetFileInformationByHandle(w, FileBasicInfoClass, ref set, (uint)Marshal.SizeOf<FILE_BASIC_INFO>()))
                return Marshal.GetLastWin32Error();
        }
        var classic = new FILE_DISPOSITION_INFO { DeleteFile = 1 };
        return SetFileInformationByHandle(w, FileDispositionInfoClass, ref classic, (uint)Marshal.SizeOf<FILE_DISPOSITION_INFO>())
            ? 0 : Marshal.GetLastWin32Error();
    }

    /// <summary>
    /// Where an existing path really lands, following every link on the way (8.3 names expanded too): its final path as
    /// a plain drive-letter path, or null when it cannot be opened or has no drive-letter form. Read-only (attributes
    /// access); used only to compare paths, never to delete.
    /// </summary>
    public static string? ResolvedPath(string normalizedPath)
    {
        var h = CreateFileW(ToExtended(normalizedPath), FILE_READ_ATTRIBUTES | SYNCHRONIZE,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        using (h)
        {
            if (h.IsInvalid) return null;
            var f = FinalPath(h);
            if (f is null || !f.StartsWith(@"\\?\", StringComparison.Ordinal)) return null;
            var plain = f[4..];
            return plain.Length >= 3 && char.IsAsciiLetter(plain[0]) && plain[1] == ':' && plain[2] == '\\' ? plain : null;
        }
    }

    /// <summary>Long form of an existing path (8.3 segments expanded), or null when it cannot be resolved.</summary>
    public static string? LongPath(string path)
    {
        var buf = new char[512];
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var n = GetLongPathNameW(path, buf, (uint)buf.Length);
            if (n == 0) return null;
            if (n < buf.Length) return new string(buf, 0, (int)n);
            buf = new char[n + 1];
        }
        return null;
    }

    public static bool IsLockError(int error) => error is ErrorSharingViolation or ErrorLockViolation;
    public static bool IsNotFound(int error) => error is ErrorFileNotFound or ErrorPathNotFound;
}
