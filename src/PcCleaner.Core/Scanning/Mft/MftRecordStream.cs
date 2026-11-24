namespace PcCleaner.Core.Scanning.Mft;

/// <summary>
/// Streams parsed records out of $MFT: reads record 0 to find the $MFT data runs, then reads the runs
/// in large cluster-aligned chunks into one reusable buffer and parses record by record.
/// Records that fail to parse (corrupt, unused space) are skipped.
/// </summary>
internal static class MftRecordStream
{
    public static IEnumerable<MftRecord> Enumerate(IVolumeReader volume, NtfsGeometry geo, int chunkBytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        int recordSize = geo.BytesPerRecord;
        long cluster = geo.BytesPerCluster;
        if (recordSize <= 0 || cluster <= 0 || geo.BytesPerSector <= 0 || cluster % geo.BytesPerSector != 0 || recordSize % geo.BytesPerSector != 0)
            throw new InvalidDataException($"Unsupported NTFS geometry: {geo}.");

        var (runs, mftBytes, stride) = ReadMftLayout(volume, geo);
        mftBytes = Math.Min(mftBytes, geo.MftValidDataLength);

        long chunk = Math.Max(cluster, chunkBytes / cluster * cluster);
        var buffer = new byte[chunk + recordSize];
        int filled = 0;          // bytes of a partial record carried over at the start of the buffer
        long logical = 0;        // $MFT bytes consumed into the buffer so far
        ulong recordNumber = 0;

        foreach (var run in runs)
        {
            long runBytes = checked(run.ClusterCount * cluster); // corrupt runs → OverflowException, not a bogus read
            for (long done = 0; done < runBytes && logical < mftBytes; )
            {
                ct.ThrowIfCancellationRequested();
                long wanted = (mftBytes - logical + cluster - 1) / cluster * cluster;
                int len = (int)Math.Min(Math.Min(chunk, runBytes - done), wanted);
                ReadChunk(volume, run, cluster, done, buffer, filled, len);
                done += len;
                logical += len;

                int available = filled + len;
                int pos = 0;
                long recordsLeft = (mftBytes - (long)recordNumber * recordSize) / recordSize;
                for (; available - pos >= recordSize && recordsLeft > 0; pos += recordSize, recordNumber++, recordsLeft--)
                {
                    var rec = MftRecordParser.Parse(buffer.AsSpan(pos, recordSize), stride, recordNumber);
                    if (rec is not null) yield return rec;
                }
                filled = available - pos;
                if (filled > 0) buffer.AsSpan(pos, filled).CopyTo(buffer);
            }
        }
        if (logical < mftBytes)
            throw new NotSupportedException("The $MFT is described by more than one record (attribute list); MFT scan is not supported on this volume.");
    }

    private static void ReadChunk(IVolumeReader volume, DataRun run, long cluster, long offsetInRun, byte[] buffer, int at, int length)
    {
        var target = buffer.AsSpan(at, length);
        if (run.IsSparse) target.Clear(); // never happens for a healthy $MFT; zeroes parse as "no record"
        else volume.Read(checked(run.Lcn * cluster + offsetInRun), target);
    }

    private static (IReadOnlyList<DataRun> Runs, long MftBytes, int Stride) ReadMftLayout(IVolumeReader volume, NtfsGeometry geo)
    {
        var record0 = new byte[geo.BytesPerRecord];
        volume.Read(checked(geo.MftStartLcn * geo.BytesPerCluster), record0);
        int stride = MftRecordParser.GetFixupStride(record0);
        if (stride == 0 || !MftRecordParser.TryGetUnnamedDataRuns(record0, stride, out var mftBytes, out var encoded))
            throw new InvalidDataException("MFT record 0 ($MFT) is not readable.");
        var runs = DataRunDecoder.Decode(encoded) ?? throw new InvalidDataException("$MFT data runs are corrupt.");
        return (runs, mftBytes, stride);
    }
}
