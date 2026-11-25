using System.Buffers.Binary;
using PcCleaner.Core.Scanning.Mft;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Scanning;

public class MftRecordParserTests
{
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    [Fact] public void Parse_AppliesFixups_AndReadsWin32Name() { var rec = new MftRecordBuilder(1024, 512).InUse().FileName(parent: 5, "rapor.pdf", ns: 1).Data(resident: false, realSize: 123456).Build(); var r = MftRecordParser.Parse(rec, 512)!; Assert.Equal("rapor.pdf", r.Name); Assert.Equal(5UL, r.ParentRecordNumber); Assert.Equal(123456, r.Size); }

    [Fact] public void Parse_PrefersWin32NameOverDosName()
    {
        var rec = new MftRecordBuilder().InUse().FileName(5, "RAPOR~1.PDF", ns: 2).FileName(5, "rapor.pdf", ns: 1).Build();
        Assert.Equal("rapor.pdf", MftRecordParser.Parse(rec, 512)!.Name);
    }

    [Fact] public void Parse_AcceptsWin32AndDosNamespace()
    {
        var rec = new MftRecordBuilder().InUse().FileName(7, "SHORT.TXT", ns: 3).Build();
        var r = MftRecordParser.Parse(rec, 512)!;
        Assert.Equal("SHORT.TXT", r.Name); Assert.Equal(7UL, r.ParentRecordNumber);
    }

    [Fact] public void Parse_UsesPosixName_WhenNoWin32Name()
    {
        var rec = new MftRecordBuilder().InUse().FileName(5, "ABC~1", ns: 2).FileName(9, "CaseSensitive", ns: 0).Build();
        var r = MftRecordParser.Parse(rec, 512)!;
        Assert.Equal("CaseSensitive", r.Name); Assert.Equal(9UL, r.ParentRecordNumber);
    }

    [Fact] public void Parse_PrefersWin32NameOverPosixName()
    {
        var rec = new MftRecordBuilder().InUse().FileName(9, "posix", ns: 0).FileName(5, "win32", ns: 1).Build();
        var r = MftRecordParser.Parse(rec, 512)!;
        Assert.Equal("win32", r.Name); Assert.Equal(5UL, r.ParentRecordNumber);
    }

    [Fact] public void Parse_HardLinks_TakesFirstWin32Name()
    {
        var rec = new MftRecordBuilder().InUse().FileName(100, "a.dll").FileName(200, "b.dll").Data(false, 4096).Build();
        var r = MftRecordParser.Parse(rec, 512)!;
        Assert.Equal("a.dll", r.Name); Assert.Equal(100UL, r.ParentRecordNumber); Assert.Equal(4096, r.Size);
    }

    [Fact] public void Parse_ReturnsEmptyName_WhenOnlyDosName()
    {
        var rec = new MftRecordBuilder().InUse().FileName(5, "ONLY~1.TXT", ns: 2).Build();
        Assert.Equal("", MftRecordParser.Parse(rec, 512)!.Name);
    }

    [Fact] public void Parse_ReturnsInUseFalse_ForDeletedRecord()
    {
        var rec = new MftRecordBuilder().FileName(5, "deleted.txt").Data(false, 999).Build(); // flags 0
        var r = MftRecordParser.Parse(rec, 512)!;
        Assert.False(r.InUse); Assert.Equal("", r.Name); Assert.Equal(0, r.Size);
    }

    [Fact] public void Parse_ReturnsNull_WhenFixupMismatch()
    {
        var rec = new MftRecordBuilder().InUse().FileName(5, "x.txt").CorruptFixup(sector: 1).Build();
        Assert.Null(MftRecordParser.Parse(rec, 512));
    }

    [Fact] public void Parse_ReturnsNull_WhenFixupMismatchInLastSectorOfLargeRecord()
    {
        var rec = new MftRecordBuilder(4096, 512).InUse().FileName(5, "x.txt").CorruptFixup(sector: 7).Build();
        Assert.Null(MftRecordParser.Parse(rec, 512));
    }

    [Fact] public void Parse_ReturnsNull_WhenUsaCountDoesNotMatchSectorSize()
    {
        var rec = new MftRecordBuilder(1024, 512).InUse().FileName(5, "x.txt").Build();
        Assert.Null(MftRecordParser.Parse(rec, 1024));
    }

    [Theory]
    [InlineData(1022)]
    [InlineData(1534)]
    [InlineData(2046)]
    [InlineData(2558)]
    [InlineData(3070)]
    [InlineData(3582)]
    public void Parse_RestoresSectorEndBytes_InEverySectorOfLargeRecord(int sectorEnd)
    {
        // 4096-byte record, 8 fixup sectors; padding shifts a 250-char name so it spans the given sector end.
        var name = string.Concat(Enumerable.Range(0, 250).Select(i => (char)('a' + i % 26)));
        var rec = new MftRecordBuilder(4096, 512).InUse().Padding(sectorEnd - 386).FileName(5, name).Build();
        Assert.Equal(name, MftRecordParser.Parse(rec, 512)!.Name);
    }

    [Fact] public void Parse_RestoresSectorEndBytes_InFirstSector()
    {
        var name = new string('n', 250); // value spans offset 510
        var rec = new MftRecordBuilder(1024, 512).InUse().Padding(100).FileName(5, name).Build();
        Assert.Equal(name, MftRecordParser.Parse(rec, 512)!.Name);
    }

    [Fact] public void Parse_ReadsResidentDataLength()
    {
        var rec = new MftRecordBuilder().InUse().FileName(5, "small.txt").Data(resident: true, realSize: 37).Build();
        Assert.Equal(37, MftRecordParser.Parse(rec, 512)!.Size);
    }

    [Fact] public void Parse_IgnoresNamedDataStreams()
    {
        var rec = new MftRecordBuilder().InUse().FileName(5, "dl.exe")
            .Data(true, 26, streamName: "Zone.Identifier").Data(false, 5000).Data(false, 777_777, streamName: "big").Build();
        Assert.Equal(5000, MftRecordParser.Parse(rec, 512)!.Size);
    }

    [Fact] public void Parse_SizeIsZero_WhenOnlyNamedStreamExists()
    {
        var rec = new MftRecordBuilder().InUse().FileName(5, "f").Data(true, 26, streamName: "ads").Build();
        Assert.Equal(0, MftRecordParser.Parse(rec, 512)!.Size);
    }

    [Fact] public void Parse_IgnoresNonResidentExtent_WithNonZeroStartVcn()
    {
        // Only the extent starting at VCN 0 carries a valid real size.
        var rec = new MftRecordBuilder().InUse().BaseRecord(40).Data(false, 9_999_999, startVcn: 300).Build();
        Assert.Equal(0, MftRecordParser.Parse(rec, 512)!.Size);
    }

    [Fact] public void Parse_ReadsDirectoryFlag()
    {
        var dir = MftRecordParser.Parse(new MftRecordBuilder().InUse().Directory().FileName(5, "Windows").Build(), 512)!;
        var file = MftRecordParser.Parse(new MftRecordBuilder().InUse().FileName(5, "a.txt").Build(), 512)!;
        Assert.True(dir.IsDirectory); Assert.False(file.IsDirectory); Assert.True(dir.InUse);
    }

    [Fact] public void Parse_ReadsStandardInformationAttributes()
    {
        var attrs = FileAttributes.Offline | RecallOnDataAccess | FileAttributes.ReparsePoint | FileAttributes.Hidden;
        var rec = new MftRecordBuilder().InUse().StandardInfo(attrs).FileName(5, "cloud.bin").Build();
        Assert.Equal(attrs, MftRecordParser.Parse(rec, 512)!.Attributes);
    }

    [Fact] public void Parse_ReadsStandardInformationTimes() { var w = new DateTime(2024,5,1,0,0,0,DateTimeKind.Utc); var a = new DateTime(2025,6,1,0,0,0,DateTimeKind.Utc);
        var rec = new MftRecordBuilder(1024, 512).InUse().StandardInfo(0, w, a).FileName(parent: 5, "x.pdf", ns: 1).Data(resident: false, realSize: 100).Build();
        var r = MftRecordParser.Parse(rec, 512)!; Assert.Equal(w.ToFileTimeUtc(), r.LastWriteFileTime); Assert.Equal(a.ToFileTimeUtc(), r.LastAccessFileTime); }

    [Fact] public void Parse_TimesAreZero_WithoutStandardInformation_OrForDeletedRecord()
    {
        var noSi = MftRecordParser.Parse(new MftRecordBuilder().InUse().FileName(5, "a.txt").Data(true, 3).Build(), 512)!;
        Assert.Equal(0, noSi.LastWriteFileTime); Assert.Equal(0, noSi.LastAccessFileTime);

        var t = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var deleted = MftRecordParser.Parse(new MftRecordBuilder().StandardInfo(0, t, t).FileName(5, "d.txt").Build(), 512)!;
        Assert.False(deleted.InUse); Assert.Equal(0, deleted.LastWriteFileTime); Assert.Equal(0, deleted.LastAccessFileTime);
    }

    [Fact] public void Parse_IgnoresTimes_WhenStandardInformationTooShort()
    {
        var t = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var b = new MftRecordBuilder().InUse().StandardInfo(FileAttributes.Hidden, t, t).FileName(5, "a.txt");
        var rec = b.Build();
        int header = b.FirstAttributeOffset;
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(header + 0x10), 0x20); // value length 0x20 < 0x24
        var r = MftRecordParser.Parse(rec, 512)!;
        Assert.Equal(0, r.LastWriteFileTime); Assert.Equal(0, r.LastAccessFileTime); Assert.Equal((FileAttributes)0, r.Attributes);
    }

    [Fact] public void Parse_ReadsBaseRecordReference_WithoutSequenceNumber()
    {
        var rec = new MftRecordBuilder().InUse().BaseRecord(1234, sequence: 7).Data(false, 50).Build();
        var r = MftRecordParser.Parse(rec, 512)!;
        Assert.Equal(1234UL, r.BaseRecordNumber); Assert.Equal(50, r.Size);
    }

    [Fact] public void Parse_ReadsRecordNumberFromHeader()
    {
        var rec = new MftRecordBuilder().InUse().Number(424242).FileName(5, "a").Build();
        Assert.Equal(424242UL, MftRecordParser.Parse(rec, 512)!.RecordNumber);
    }

    [Fact] public void Parse_StopsAtEndMarker()
    {
        var rec = new MftRecordBuilder().InUse().FileName(5, "real").FileNameAfterEndMarker(6, "garbage").Build();
        var r = MftRecordParser.Parse(rec, 512)!;
        Assert.Equal("real", r.Name); Assert.Equal(5UL, r.ParentRecordNumber);
    }

    [Fact] public void Parse_ReturnsNull_WhenSignatureIsNotFile()
    {
        var rec = new MftRecordBuilder().InUse().FileName(5, "a").Build();
        "BAAD"u8.CopyTo(rec);
        Assert.Null(MftRecordParser.Parse(rec, 512));
    }

    [Theory]
    [InlineData(0u)]          // zero-length attribute would loop forever
    [InlineData(8u)]          // shorter than an attribute header
    [InlineData(0x10000u)]    // runs past the used size
    public void Parse_ReturnsNull_WhenAttributeLengthIsCorrupt(uint length)
    {
        var b = new MftRecordBuilder().InUse().FileName(5, "a");
        var rec = b.Build();
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(b.FirstAttributeOffset + 4), length);
        Assert.Null(MftRecordParser.Parse(rec, 512));
    }

    [Fact] public void Parse_ReturnsNull_WhenEndMarkerMissing()
    {
        var b = new MftRecordBuilder().InUse().FileName(5, "a");
        var rec = b.Build();
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(0x18), (uint)b.FirstAttributeOffset + 0x10); // used size cuts the chain
        Assert.Null(MftRecordParser.Parse(rec, 512));
    }

    [Fact] public void Parse_ReturnsNull_WhenFileNameLengthExceedsValue()
    {
        var b = new MftRecordBuilder().InUse().FileName(5, "abc");
        var rec = b.Build();
        int value = b.FirstAttributeOffset + 0x18;
        rec[value + 0x40] = 200; // claims 200 chars
        Assert.Null(MftRecordParser.Parse(rec, 512));
    }

    [Fact] public void Parse_ReturnsNull_ForTooSmallOrEmptyInput()
    {
        Assert.Null(MftRecordParser.Parse(Span<byte>.Empty, 512));
        Assert.Null(MftRecordParser.Parse(new byte[16], 512));
        Assert.Null(MftRecordParser.Parse(new byte[1024], 512));
        Assert.Null(MftRecordParser.Parse(new MftRecordBuilder().InUse().Build(), 0));
    }

    [Fact] public void Parse_NeverThrows_OnTruncatedRecords()
    {
        var full = new MftRecordBuilder().InUse().StandardInfo(FileAttributes.Archive).FileName(5, "trunc.bin").Data(false, 1).Build();
        for (int len = 0; len <= full.Length; len++)
        {
            var copy = full[..len];
            var ex = Record.Exception(() => MftRecordParser.Parse(copy, 512));
            Assert.Null(ex);
        }
    }

    [Fact] public void Parse_NeverThrows_OnRandomCorruption()
    {
        var template = new MftRecordBuilder().InUse().StandardInfo(FileAttributes.Archive)
            .FileName(5, "RAPOR~1.PDF", 2).FileName(5, "rapor.pdf").Data(true, 20, "ads").Data(false, 123).Build();
        var rng = new Random(12345);
        for (int i = 0; i < 20_000; i++)
        {
            var rec = (byte[])template.Clone();
            int flips = rng.Next(1, 6);
            for (int f = 0; f < flips; f++)
            {
                int pos = rng.Next(0, rec.Length);
                if (pos % 512 >= 510) continue; // keep fixups valid so corruption reaches the attribute walk
                rec[pos] = (byte)rng.Next(256);
            }
            var ex = Record.Exception(() => MftRecordParser.Parse(rec, 512));
            Assert.Null(ex);
        }
        for (int i = 0; i < 2_000; i++)
        {
            var garbage = new byte[1024];
            rng.NextBytes(garbage);
            if (i % 2 == 0) "FILE"u8.CopyTo(garbage);
            Assert.Null(Record.Exception(() => MftRecordParser.Parse(garbage, 512)));
        }
    }

    [Fact] public void TryGetUnnamedDataRuns_ReturnsRunsAndRealSize()
    {
        byte[] runs = [0x21, 0x18, 0x34, 0x56, 0x00];
        var rec = new MftRecordBuilder().InUse().Data(true, 10, "named").Data(false, 6144, runs: runs).Build();
        Assert.True(MftRecordParser.TryGetUnnamedDataRuns(rec, 512, out var size, out var got));
        Assert.Equal(6144, size);
        Assert.Equal(runs, got.Take(runs.Length));
    }

    [Fact] public void TryGetUnnamedDataRuns_False_WhenDataIsResidentOrRecordCorrupt()
    {
        Assert.False(MftRecordParser.TryGetUnnamedDataRuns(new MftRecordBuilder().InUse().Data(true, 10).Build(), 512, out _, out _));
        Assert.False(MftRecordParser.TryGetUnnamedDataRuns(new MftRecordBuilder().InUse().Data(false, 10).CorruptFixup(0).Build(), 512, out _, out _));
    }

    [Fact] public void GetFixupStride_DerivesSectorStrideFromHeader()
    {
        Assert.Equal(512, MftRecordParser.GetFixupStride(new MftRecordBuilder(1024, 512).Build()));
        Assert.Equal(512, MftRecordParser.GetFixupStride(new MftRecordBuilder(4096, 512).Build()));
        Assert.Equal(1024, MftRecordParser.GetFixupStride(new MftRecordBuilder(4096, 1024).Build()));
        Assert.Equal(0, MftRecordParser.GetFixupStride(new byte[1024]));
    }
}
