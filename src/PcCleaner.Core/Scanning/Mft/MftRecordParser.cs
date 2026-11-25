using System.Buffers.Binary;
using System.Text;

namespace PcCleaner.Core.Scanning.Mft;

/// <summary>
/// Parses one raw NTFS FILE record. Fixups (update sequence array) are applied in place.
/// Any structural corruption returns null; the parser never reads outside the given span.
/// </summary>
public static class MftRecordParser
{
    private const int HeaderSize = 0x30;        // NTFS 3.1 header incl. the record number at 0x2C
    private const ushort FlagInUse = 0x01;
    private const ushort FlagDirectory = 0x02;
    private const ulong ReferenceMask = 0x0000_FFFF_FFFF_FFFF; // low 48 bits = record number, high 16 = sequence
    private const int FileNameMinValue = 0x42;
    private const int StandardInfoLastWrite = 0x08;   // FILETIME, "modified"
    private const int StandardInfoLastAccess = 0x18;  // FILETIME
    private const int StandardInfoAttributesEnd = 0x24;

    private const byte NsPosix = 0, NsWin32 = 1, NsWin32AndDos = 3;

    public static MftRecord? Parse(Span<byte> record, int bytesPerSector) => Parse(record, bytesPerSector, null);

    /// <param name="recordNumber">The record's index in $MFT when known (used instead of the header field).</param>
    internal static MftRecord? Parse(Span<byte> record, int bytesPerSector, ulong? recordNumber)
    {
        if (!ApplyFixups(record, bytesPerSector)) return null;
        ReadOnlySpan<byte> r = record;

        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(r[0x16..]);
        ulong baseRecord = BinaryPrimitives.ReadUInt64LittleEndian(r[0x20..]) & ReferenceMask;
        ulong number = recordNumber ?? BinaryPrimitives.ReadUInt32LittleEndian(r[0x2C..]);
        bool isDirectory = (flags & FlagDirectory) != 0;
        if ((flags & FlagInUse) == 0)
            return new MftRecord(number, 0, "", isDirectory, 0, false, baseRecord, 0, 0, 0);

        if (!TryCreateReader(r, out var attrs)) return null;

        uint attributes = 0;
        long lastWrite = 0, lastAccess = 0;
        long size = 0;
        bool haveSize = false;
        int bestRank = 0;
        ulong parent = 0;
        ReadOnlySpan<byte> bestName = default;

        while (attrs.MoveNext())
        {
            switch (attrs.Type)
            {
                case MftAttributeReader.StandardInformation:
                    if (attrs.TryGetResidentValue(out var si) && si.Length >= StandardInfoAttributesEnd)
                    {
                        lastWrite = BinaryPrimitives.ReadInt64LittleEndian(si[StandardInfoLastWrite..]);
                        lastAccess = BinaryPrimitives.ReadInt64LittleEndian(si[StandardInfoLastAccess..]);
                        attributes = BinaryPrimitives.ReadUInt32LittleEndian(si[0x20..]);
                    }
                    break;

                case MftAttributeReader.FileName:
                    if (!attrs.TryGetResidentValue(out var fn) || fn.Length < FileNameMinValue) return null;
                    int nameChars = fn[0x40];
                    if (FileNameMinValue + nameChars * 2 > fn.Length) return null;
                    int rank = fn[0x41] switch { NsWin32 or NsWin32AndDos => 2, NsPosix => 1, _ => 0 }; // DOS-only names are ignored
                    if (rank > bestRank)
                    {
                        bestRank = rank;
                        parent = BinaryPrimitives.ReadUInt64LittleEndian(fn) & ReferenceMask;
                        bestName = fn.Slice(FileNameMinValue, nameChars * 2);
                    }
                    break;

                case MftAttributeReader.Data when attrs.NameLength == 0 && !haveSize: // named streams (ADS) do not count
                    if (!attrs.IsNonResident)
                    {
                        if (!attrs.TryGetResidentValue(out var value)) return null;
                        size = value.Length;
                        haveSize = true;
                    }
                    else if (attrs.StartVcn == 0) // later extents (in extension records) carry no valid size
                    {
                        if (attrs.RealSize > long.MaxValue) return null;
                        size = (long)attrs.RealSize;
                        haveSize = true;
                    }
                    break;
            }
        }
        if (attrs.Corrupt) return null;

        string name = bestRank == 0 ? "" : Encoding.Unicode.GetString(bestName);
        return new MftRecord(number, parent, name, isDirectory, size, true, baseRecord, (FileAttributes)attributes, lastWrite, lastAccess);
    }

    /// <summary>Extracts the mapping pairs of the unnamed, non-resident $DATA extent starting at VCN 0 (used for $MFT itself).</summary>
    internal static bool TryGetUnnamedDataRuns(Span<byte> record, int bytesPerSector, out long realSize, out byte[] runs)
    {
        realSize = 0;
        runs = [];
        if (!ApplyFixups(record, bytesPerSector) || !TryCreateReader(record, out var attrs)) return false;
        while (attrs.MoveNext())
        {
            if (attrs.Type != MftAttributeReader.Data || attrs.NameLength != 0) continue;
            if (!attrs.IsNonResident || attrs.StartVcn != 0 || attrs.RealSize > long.MaxValue) return false;
            if (!attrs.TryGetDataRuns(out var r)) return false;
            realSize = (long)attrs.RealSize;
            runs = r.ToArray();
            return true;
        }
        return false;
    }

    /// <summary>The fixup stride the record header implies (record length / sectors), or 0 when the header is not usable.</summary>
    internal static int GetFixupStride(ReadOnlySpan<byte> record)
    {
        if (record.Length < HeaderSize || !record.StartsWith("FILE"u8)) return 0;
        int sectors = BinaryPrimitives.ReadUInt16LittleEndian(record[0x06..]) - 1;
        if (sectors <= 0 || record.Length % sectors != 0) return 0;
        return record.Length / sectors;
    }

    private static bool TryCreateReader(ReadOnlySpan<byte> r, out MftAttributeReader reader)
    {
        reader = default;
        int first = BinaryPrimitives.ReadUInt16LittleEndian(r[0x14..]);
        uint used = BinaryPrimitives.ReadUInt32LittleEndian(r[0x18..]);
        if (used > (uint)r.Length || first < HeaderSize || first > used) return false;
        reader = new MftAttributeReader(r, first, (int)used);
        return true;
    }

    /// <summary>Verifies the update sequence number at the end of every sector and restores the original bytes.</summary>
    private static bool ApplyFixups(Span<byte> record, int stride)
    {
        if (stride < 2 || record.Length < HeaderSize || !record.StartsWith("FILE"u8)) return false;
        int usaOffset = BinaryPrimitives.ReadUInt16LittleEndian(record[0x04..]);
        int usaCount = BinaryPrimitives.ReadUInt16LittleEndian(record[0x06..]);
        int sectors = usaCount - 1;
        if (sectors <= 0 || (long)sectors * stride != record.Length) return false;
        if ((usaOffset & 1) != 0 || usaOffset < 0x28 || usaOffset + usaCount * 2 > record.Length) return false;

        ushort usn = BinaryPrimitives.ReadUInt16LittleEndian(record[usaOffset..]);
        for (int i = 0; i < sectors; i++)
            if (BinaryPrimitives.ReadUInt16LittleEndian(record[((i + 1) * stride - 2)..]) != usn) return false;

        for (int i = 0; i < sectors; i++)
            record.Slice(usaOffset + 2 + 2 * i, 2).CopyTo(record[((i + 1) * stride - 2)..]);
        return true;
    }
}
