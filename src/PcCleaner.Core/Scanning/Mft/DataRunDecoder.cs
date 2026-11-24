using System.Buffers.Binary;

namespace PcCleaner.Core.Scanning.Mft;

/// <summary>One extent of a non-resident attribute. <see cref="Lcn"/> is -1 for a sparse run.</summary>
internal readonly record struct DataRun(long Lcn, long ClusterCount)
{
    public bool IsSparse => Lcn < 0;
}

/// <summary>Decodes an NTFS mapping-pairs (data run) list.</summary>
internal static class DataRunDecoder
{
    /// <returns>The runs, or null when the list is malformed.</returns>
    public static IReadOnlyList<DataRun>? Decode(ReadOnlySpan<byte> runs)
    {
        var result = new List<DataRun>();
        long lcn = 0;
        int pos = 0;
        while (pos < runs.Length && runs[pos] != 0)
        {
            int lengthSize = runs[pos] & 0x0F;
            int offsetSize = runs[pos] >> 4;
            pos++;
            if (lengthSize is 0 or > 8 || offsetSize > 8 || runs.Length - pos < lengthSize + offsetSize) return null;

            long count = ReadSigned(runs.Slice(pos, lengthSize));
            pos += lengthSize;
            if (count <= 0) return null;

            if (offsetSize == 0)
            {
                result.Add(new DataRun(-1, count)); // sparse: the base LCN does not move
                continue;
            }
            long delta = ReadSigned(runs.Slice(pos, offsetSize));
            pos += offsetSize;
            long next = unchecked(lcn + delta);
            if (next < 0 || (delta > 0 && next < lcn)) return null;
            lcn = next;
            result.Add(new DataRun(lcn, count));
        }
        return result;
    }

    /// <summary>Little-endian, sign-extended from the top bit of the last byte.</summary>
    private static long ReadSigned(ReadOnlySpan<byte> bytes)
    {
        Span<byte> buf = stackalloc byte[8];
        byte fill = (bytes[^1] & 0x80) != 0 ? (byte)0xFF : (byte)0x00;
        buf.Fill(fill);
        bytes.CopyTo(buf);
        return BinaryPrimitives.ReadInt64LittleEndian(buf);
    }
}
