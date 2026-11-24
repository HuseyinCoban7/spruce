using PcCleaner.Core.Scanning.Mft;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Scanning;

public class MftRecordStreamTests
{
    private const int Sector = 512;
    private const int RecordSize = 1024;

    /// <summary>In-memory volume that rejects reads which are not sector-aligned, like a raw volume handle does.</summary>
    private sealed class FakeVolume(byte[] image) : IVolumeReader
    {
        public int Reads;
        public void Read(long offset, Span<byte> destination)
        {
            if (offset % Sector != 0 || destination.Length % Sector != 0)
                throw new IOException($"unaligned read {offset}+{destination.Length}");
            image.AsSpan((int)offset, destination.Length).CopyTo(destination);
            Reads++;
        }
    }

    /// <summary>Lays the MFT bytes out on a fake volume following the given runs (lcn -1 = sparse).</summary>
    private static byte[] LayOut(int clusterSize, (long Lcn, int Count)[] runs, byte[] mft, int volumeClusters = 64)
    {
        var image = new byte[volumeClusters * clusterSize];
        long logical = 0;
        foreach (var (lcn, count) in runs)
        {
            for (int c = 0; c < count; c++, logical += clusterSize)
            {
                if (lcn < 0 || logical >= mft.Length) continue;
                int n = (int)Math.Min(clusterSize, mft.Length - logical);
                Array.Copy(mft, logical, image, (lcn + c) * clusterSize, n);
            }
        }
        return image;
    }

    private static byte[] Mft(long dataSize, byte[] runs, int count, params int[] corrupt)
    {
        var mft = new byte[count * RecordSize];
        new MftRecordBuilder().InUse().Number(0).FileName(5, "$MFT").Data(false, dataSize, runs: runs).Build().CopyTo(mft, 0);
        for (uint i = 1; i < count; i++)
        {
            var b = new MftRecordBuilder().InUse().Number(i).FileName(5, $"r{i}").Data(true, i * 10);
            if (corrupt.Contains((int)i)) b.CorruptFixup(1);
            b.Build().CopyTo(mft, i * RecordSize);
        }
        return mft;
    }

    private static NtfsGeometry Geo(int cluster, long startLcn, long validLength) => new(Sector, cluster, RecordSize, startLcn, validLength);

    [Fact] public void Enumerate_FollowsFragmentedRuns_WithRecordsSplitAcrossRunsAndChunks()
    {
        // 512-byte clusters, 1024-byte records: record 1 straddles run 1 and run 2.
        (long, int)[] runs = [(10, 3), (30, 5), (2, 4)];
        byte[] encoded = [0x11, 0x03, 0x0A, 0x11, 0x05, 0x14, 0x11, 0x04, 0xE4, 0x00];
        var vol = new FakeVolume(LayOut(512, runs, Mft(6 * RecordSize, encoded, 6, corrupt: 3)));

        var recs = MftRecordStream.Enumerate(vol, Geo(512, 10, 6 * RecordSize), chunkBytes: 1024, default).ToList();

        Assert.Equal([0UL, 1, 2, 4, 5], recs.Select(r => r.RecordNumber));
        Assert.Equal(["$MFT", "r1", "r2", "r4", "r5"], recs.Select(r => r.Name));
        Assert.Equal(50, recs[^1].Size);
    }

    [Fact] public void Enumerate_PacksSeveralRecordsPerCluster_WithLargeChunks()
    {
        (long, int)[] runs = [(3, 1), (1, 1)];
        byte[] encoded = [0x11, 0x01, 0x03, 0x11, 0x01, 0xFE, 0x00];
        var vol = new FakeVolume(LayOut(4096, runs, Mft(8 * RecordSize, encoded, 8), volumeClusters: 8));

        var recs = MftRecordStream.Enumerate(vol, Geo(4096, 3, 8 * RecordSize), chunkBytes: 4 * 1024 * 1024, default).ToList();

        Assert.Equal(Enumerable.Range(0, 8).Select(i => (ulong)i), recs.Select(r => r.RecordNumber));
        Assert.Equal(3, vol.Reads); // record 0 + one read per run
    }

    [Fact] public void Enumerate_SkipsSparseRuns()
    {
        (long, int)[] runs = [(10, 2), (-1, 2), (20, 2)];
        byte[] encoded = [0x11, 0x02, 0x0A, 0x01, 0x02, 0x11, 0x02, 0x0A, 0x00];
        var vol = new FakeVolume(LayOut(1024, runs, Mft(6 * RecordSize, encoded, 6)));

        var recs = MftRecordStream.Enumerate(vol, Geo(1024, 10, 6 * RecordSize), 2048, default).ToList();

        Assert.Equal([0UL, 1, 4, 5], recs.Select(r => r.RecordNumber));
    }

    [Fact] public void Enumerate_StopsAtValidDataLength()
    {
        (long, int)[] runs = [(10, 6)];
        byte[] encoded = [0x11, 0x06, 0x0A, 0x00];
        var vol = new FakeVolume(LayOut(1024, runs, Mft(6 * RecordSize, encoded, 6)));

        var recs = MftRecordStream.Enumerate(vol, Geo(1024, 10, 4 * RecordSize), 1024, default).ToList();

        Assert.Equal([0UL, 1, 2, 3], recs.Select(r => r.RecordNumber));
    }

    [Fact] public void Enumerate_Throws_WhenRunsDoNotCoverTheMft()
    {
        (long, int)[] runs = [(10, 4)];
        byte[] encoded = [0x11, 0x04, 0x0A, 0x00]; // 4 clusters but $DATA claims 6 records (attribute list case)
        var vol = new FakeVolume(LayOut(1024, runs, Mft(6 * RecordSize, encoded, 6)));

        Assert.Throws<NotSupportedException>(() => MftRecordStream.Enumerate(vol, Geo(1024, 10, 6 * RecordSize), 1024, default).ToList());
    }

    [Fact] public void Enumerate_Throws_WhenRecordZeroIsNotAnMftRecord()
    {
        var vol = new FakeVolume(new byte[64 * 1024]);
        Assert.Throws<InvalidDataException>(() => MftRecordStream.Enumerate(vol, Geo(1024, 10, 6 * RecordSize), 1024, default).ToList());
    }

    [Fact] public void Enumerate_HonoursCancellation()
    {
        (long, int)[] runs = [(10, 6)];
        byte[] encoded = [0x11, 0x06, 0x0A, 0x00];
        var vol = new FakeVolume(LayOut(1024, runs, Mft(6 * RecordSize, encoded, 6)));
        using var cts = new CancellationTokenSource();

        Assert.Throws<OperationCanceledException>(() =>
        {
            foreach (var r in MftRecordStream.Enumerate(vol, Geo(1024, 10, 6 * RecordSize), 1024, cts.Token))
                if (r.RecordNumber == 1) cts.Cancel();
        });
    }
}
