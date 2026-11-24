using System.Buffers.Binary;

namespace PcCleaner.Core.Scanning.Mft;

/// <summary>
/// Walks the attribute chain of a FILE record (fixups already applied). Every offset and length read
/// from the record is validated against the used size before use; a broken chain sets
/// <see cref="Corrupt"/> and stops the walk.
/// </summary>
internal ref struct MftAttributeReader
{
    public const uint StandardInformation = 0x10;
    public const uint FileName = 0x30;
    public const uint Data = 0x80;
    private const uint EndMarker = 0xFFFF_FFFF;
    private const int CommonHeaderSize = 0x10;
    private const int ResidentHeaderSize = 0x18;
    private const int NonResidentHeaderSize = 0x40;

    private readonly ReadOnlySpan<byte> _record;
    private readonly int _end;
    private int _pos;

    public MftAttributeReader(ReadOnlySpan<byte> record, int firstAttributeOffset, int usedSize)
    {
        _record = record;
        _end = usedSize;
        _pos = firstAttributeOffset;
    }

    public bool Corrupt { get; private set; }
    public uint Type { get; private set; }
    /// <summary>The whole current attribute, header included.</summary>
    public ReadOnlySpan<byte> Current { get; private set; }

    public readonly bool IsNonResident => Current[0x08] != 0;
    public readonly int NameLength => Current[0x09];

    public bool MoveNext()
    {
        if (Corrupt) return false;
        if (_end - _pos < 4) return Fail(); // chain ran out before the end marker
        uint type = BinaryPrimitives.ReadUInt32LittleEndian(_record[_pos..]);
        if (type == EndMarker) return false;
        if (_end - _pos < CommonHeaderSize) return Fail();

        uint length = BinaryPrimitives.ReadUInt32LittleEndian(_record[(_pos + 4)..]);
        if (length < CommonHeaderSize || length > (uint)(_end - _pos)) return Fail();
        var attr = _record.Slice(_pos, (int)length);

        int nameLength = attr[0x09];
        int nameOffset = BinaryPrimitives.ReadUInt16LittleEndian(attr[0x0A..]);
        if (nameLength > 0 && nameOffset + nameLength * 2 > attr.Length) return Fail();
        int minHeader = attr[0x08] != 0 ? NonResidentHeaderSize : ResidentHeaderSize;
        if (attr.Length < minHeader) return Fail();

        Type = type;
        Current = attr;
        _pos += (int)length;
        return true;
    }

    /// <summary>The value of a resident attribute; false when it is non-resident or its bounds are invalid.</summary>
    public readonly bool TryGetResidentValue(out ReadOnlySpan<byte> value)
    {
        value = default;
        if (IsNonResident) return false;
        uint valueLength = BinaryPrimitives.ReadUInt32LittleEndian(Current[0x10..]);
        int valueOffset = BinaryPrimitives.ReadUInt16LittleEndian(Current[0x14..]);
        if (valueOffset > Current.Length || valueLength > (uint)(Current.Length - valueOffset)) return false;
        value = Current.Slice(valueOffset, (int)valueLength);
        return true;
    }

    public readonly long StartVcn => BinaryPrimitives.ReadInt64LittleEndian(Current[0x10..]);
    public readonly ulong RealSize => BinaryPrimitives.ReadUInt64LittleEndian(Current[0x30..]);

    /// <summary>The mapping-pairs bytes of a non-resident attribute; false when the offset is out of bounds.</summary>
    public readonly bool TryGetDataRuns(out ReadOnlySpan<byte> runs)
    {
        runs = default;
        int offset = BinaryPrimitives.ReadUInt16LittleEndian(Current[0x20..]);
        if (offset < NonResidentHeaderSize || offset > Current.Length) return false;
        runs = Current[offset..];
        return true;
    }

    private bool Fail()
    {
        Corrupt = true;
        return false;
    }
}
