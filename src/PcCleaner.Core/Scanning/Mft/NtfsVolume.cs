using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PcCleaner.Core.Scanning.Mft;

/// <summary>
/// A read-only handle to a raw NTFS volume (\\.\C:). Opened with GENERIC_READ and FILE_SHARE_READ|WRITE;
/// nothing is ever written. Opening needs administrator rights.
/// </summary>
internal sealed class NtfsVolume : IVolumeReader, IDisposable
{
    private const uint FsctlGetNtfsVolumeData = 0x0009_0064;

    private readonly SafeFileHandle _handle;
    private readonly string _device;

    private NtfsVolume(SafeFileHandle handle, string device, NtfsGeometry geometry)
    {
        _handle = handle;
        _device = device;
        Geometry = geometry;
    }

    public NtfsGeometry Geometry { get; }

    /// <param name="volumeRoot">A drive root such as <c>C:\</c>.</param>
    public static NtfsVolume Open(string volumeRoot)
    {
        var device = @"\\.\" + volumeRoot.TrimEnd('\\');
        SafeFileHandle handle;
        try
        {
            handle = File.OpenHandle(device, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }
        catch (UnauthorizedAccessException e)
        {
            throw new UnauthorizedAccessException(
                $"Cannot open volume {device} for MFT scanning: access denied (administrator rights required).", e);
        }
        catch (IOException e)
        {
            throw new IOException($"Cannot open volume {device} for MFT scanning: {e.Message}", e);
        }

        try
        {
            return new NtfsVolume(handle, device, QueryGeometry(handle, device));
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public void Read(long offset, Span<byte> destination)
    {
        int total = 0;
        while (total < destination.Length)
        {
            int n = RandomAccess.Read(_handle, destination[total..], offset + total);
            if (n <= 0) throw new EndOfStreamException($"Unexpected end of volume {_device} at byte {offset + total}.");
            total += n;
        }
    }

    public void Dispose() => _handle.Dispose();

    private static NtfsGeometry QueryGeometry(SafeFileHandle handle, string device)
    {
        if (!DeviceIoControl(handle, FsctlGetNtfsVolumeData, IntPtr.Zero, 0, out var data,
                Marshal.SizeOf<NtfsVolumeDataBuffer>(), out _, IntPtr.Zero))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            throw new IOException($"Volume {device} is not NTFS or cannot be queried: {error.Message}", error);
        }
        return new NtfsGeometry(data.BytesPerSector, data.BytesPerCluster, data.BytesPerFileRecordSegment,
            data.MftStartLcn, data.MftValidDataLength);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NtfsVolumeDataBuffer
    {
        public long VolumeSerialNumber;
        public long NumberSectors;
        public long TotalClusters;
        public long FreeClusters;
        public long TotalReserved;
        public int BytesPerSector;
        public int BytesPerCluster;
        public int BytesPerFileRecordSegment;
        public int ClustersPerFileRecordSegment;
        public long MftValidDataLength;
        public long MftStartLcn;
        public long Mft2StartLcn;
        public long MftZoneStart;
        public long MftZoneEnd;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint ioControlCode, IntPtr inBuffer, int inBufferSize,
        out NtfsVolumeDataBuffer outBuffer, int outBufferSize, out int bytesReturned, IntPtr overlapped);
}
