using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PcCleaner.Core.Tests.Fakes;

/// <summary>
/// Turns an existing, empty directory into a junction (mount point) in place, the way an attacker could while another
/// process holds the directory open without FILE_SHARE_DELETE (it can then be neither renamed nor deleted).
/// </summary>
public static class MountPoint
{
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_ALL = 0x7;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    private const uint FSCTL_SET_REPARSE_POINT = 0x000900A4;
    private const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sa, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] inBuf, int inSize, IntPtr outBuf, int outSize,
        out int returned, IntPtr overlapped);

    public static void Set(string emptyDir, string target)
    {
        var sub = Encoding.Unicode.GetBytes(@"\??\" + Path.GetFullPath(target));
        var print = Encoding.Unicode.GetBytes(Path.GetFullPath(target));
        var pathBuffer = sub.Length + 2 + print.Length + 2;
        var dataLength = 8 + pathBuffer;
        var buf = new byte[8 + dataLength];
        using (var w = new BinaryWriter(new MemoryStream(buf)))
        {
            w.Write(IO_REPARSE_TAG_MOUNT_POINT);
            w.Write((ushort)dataLength);
            w.Write((ushort)0);
            w.Write((ushort)0);                    // SubstituteNameOffset
            w.Write((ushort)sub.Length);
            w.Write((ushort)(sub.Length + 2));     // PrintNameOffset
            w.Write((ushort)print.Length);
            w.Write(sub);
            w.Write((ushort)0);
            w.Write(print);
            w.Write((ushort)0);
        }

        using var h = CreateFileW(emptyDir, GENERIC_WRITE, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "open " + emptyDir);
        if (!DeviceIoControl(h, FSCTL_SET_REPARSE_POINT, buf, buf.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "FSCTL_SET_REPARSE_POINT " + emptyDir);
    }
}
