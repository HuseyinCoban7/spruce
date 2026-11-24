using PcCleaner.Core.Scanning.Mft;

namespace PcCleaner.Core.Tests.Scanning;

public class DataRunDecoderTests
{
    [Fact] public void Decode_SingleRun()
    {
        var runs = DataRunDecoder.Decode([0x21, 0x18, 0x34, 0x56, 0x00])!;
        Assert.Equal([new DataRun(0x5634, 0x18)], runs);
    }

    [Fact] public void Decode_AppliesSignedLcnDeltas()
    {
        // +0x60, then -0x10 (one byte 0xF0), then +0x1000 (two bytes), then -0x1000 (three bytes 0xFFF000)
        var runs = DataRunDecoder.Decode([0x11, 0x30, 0x60, 0x11, 0x10, 0xF0, 0x21, 0x05, 0x00, 0x10, 0x31, 0x07, 0x00, 0xF0, 0xFF, 0x00])!;
        Assert.Equal([new DataRun(0x60, 0x30), new DataRun(0x50, 0x10), new DataRun(0x1050, 0x05), new DataRun(0x50, 0x07)], runs);
    }

    [Fact] public void Decode_PositiveDeltaWithHighBitNeedsExtraByte()
    {
        // offset bytes 0x80 0x00 = +0x80 (not negative)
        var runs = DataRunDecoder.Decode([0x21, 0x02, 0x80, 0x00, 0x00])!;
        Assert.Equal([new DataRun(0x80, 2)], runs);
    }

    [Fact] public void Decode_SparseRun_HasNoLcn_AndDoesNotMoveBase()
    {
        var runs = DataRunDecoder.Decode([0x11, 0x04, 0x20, 0x01, 0x10, 0x11, 0x08, 0x10, 0x00])!;
        Assert.Equal(3, runs.Count);
        Assert.Equal(new DataRun(0x20, 4), runs[0]);
        Assert.True(runs[1].IsSparse); Assert.Equal(0x10, runs[1].ClusterCount);
        Assert.Equal(new DataRun(0x30, 8), runs[2]); // 0x20 + 0x10: the sparse run did not change the base LCN
    }

    [Fact] public void Decode_MultiByteLength()
    {
        var runs = DataRunDecoder.Decode([0x23, 0x00, 0x00, 0x01, 0x00, 0x10, 0x00])!;
        Assert.Equal([new DataRun(0x1000, 0x10000)], runs);
    }

    [Fact] public void Decode_StopsAtTerminator_AndAcceptsEmptyList()
    {
        Assert.Empty(DataRunDecoder.Decode([0x00, 0x11, 0x01, 0x01])!);
        Assert.Empty(DataRunDecoder.Decode([])!);
    }

    [Theory]
    [InlineData(new byte[] { 0x10, 0x05 })]                 // zero-byte length field
    [InlineData(new byte[] { 0x91, 0x01, 0x01 })]           // offset field longer than 8 bytes
    [InlineData(new byte[] { 0x19, 0x01 })]                 // length field longer than 8 bytes
    [InlineData(new byte[] { 0x21, 0x18, 0x34 })]           // truncated offset
    [InlineData(new byte[] { 0x11, 0x00, 0x05, 0x00 })]     // zero cluster count
    [InlineData(new byte[] { 0x11, 0x01, 0xF0, 0x00 })]     // first LCN negative
    [InlineData(new byte[] { 0x08, 0, 0, 0, 0, 0, 0, 0, 0x80, 0x00 })]           // length negative as a signed 64-bit value
    [InlineData(new byte[] { 0x81, 0x01, 0, 0, 0, 0, 0, 0, 0, 0x80, 0x00 })] // LCN delta overflows to a negative LCN
    public void Decode_ReturnsNull_WhenMalformed(byte[] bytes) => Assert.Null(DataRunDecoder.Decode(bytes));
}
