namespace PcCleaner.Core.Scanning.Mft;

/// <summary>Raw, read-only access to a volume. Offsets and lengths are sector-aligned.</summary>
internal interface IVolumeReader
{
    /// <summary>Fills <paramref name="destination"/> completely from byte <paramref name="offset"/> of the volume.</summary>
    void Read(long offset, Span<byte> destination);
}

/// <summary>Volume layout facts from FSCTL_GET_NTFS_VOLUME_DATA.</summary>
internal readonly record struct NtfsGeometry(int BytesPerSector, int BytesPerCluster, int BytesPerRecord,
                                             long MftStartLcn, long MftValidDataLength);
