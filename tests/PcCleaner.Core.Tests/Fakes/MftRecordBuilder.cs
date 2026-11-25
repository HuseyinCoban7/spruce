using System.Buffers.Binary;
using System.Text;

namespace PcCleaner.Core.Tests.Fakes;

/// <summary>
/// Builds raw NTFS 3.1 FILE records with a valid update sequence array (fixups), so the
/// parser can be tested without a real volume. Sector-end bytes are moved into the USA
/// exactly like NTFS does on write.
/// </summary>
public sealed class MftRecordBuilder
{
    public const int UsaOffset = 0x30;
    private const ushort Usn = 0x0042;

    private readonly int _size;
    private readonly int _stride;
    private readonly List<byte[]> _attrs = new();
    private readonly List<byte[]> _afterEnd = new();
    private ushort _flags;
    private uint _recordNumber;
    private ulong _baseRef;
    private int? _corruptSector;

    public MftRecordBuilder(int recordSize = 1024, int sectorSize = 512)
    {
        _size = recordSize;
        _stride = sectorSize;
    }

    public MftRecordBuilder InUse() { _flags |= 0x01; return this; }
    public MftRecordBuilder Directory() { _flags |= 0x02; return this; }
    public MftRecordBuilder Number(uint recordNumber) { _recordNumber = recordNumber; return this; }

    /// <summary>Base file reference (sequence number in the high 16 bits must be masked by the parser).</summary>
    public MftRecordBuilder BaseRecord(ulong recordNumber, ushort sequence = 7)
    {
        _baseRef = recordNumber | ((ulong)sequence << 48);
        return this;
    }

    public MftRecordBuilder StandardInfo(FileAttributes attributes)
        => StandardInfo(attributes, DateTime.MinValue, DateTime.MinValue);

    /// <summary>$STANDARD_INFORMATION with modified (0x08) and accessed (0x18) times; MinValue writes FILETIME 0.</summary>
    public MftRecordBuilder StandardInfo(FileAttributes attributes, DateTime modifiedUtc, DateTime accessedUtc)
    {
        var v = new byte[0x48];
        var s = v.AsSpan();
        BinaryPrimitives.WriteInt64LittleEndian(s[0x00..], 0x01D0_0000_0000_0000);  // creation: must not be read
        BinaryPrimitives.WriteInt64LittleEndian(s[0x08..], ToFileTime(modifiedUtc));
        BinaryPrimitives.WriteInt64LittleEndian(s[0x10..], 0x01D1_0000_0000_0000);  // MFT change: must not be read
        BinaryPrimitives.WriteInt64LittleEndian(s[0x18..], ToFileTime(accessedUtc));
        BinaryPrimitives.WriteUInt32LittleEndian(s[0x20..], (uint)attributes);
        _attrs.Add(Resident(0x10, null, v));
        return this;
    }

    private static long ToFileTime(DateTime utc) => utc == DateTime.MinValue ? 0 : utc.ToFileTimeUtc();

    /// <param name="ns">0 POSIX, 1 Win32, 2 DOS, 3 Win32&amp;DOS.</param>
    public MftRecordBuilder FileName(ulong parent, string name, byte ns = 1)
    {
        _attrs.Add(Resident(0x30, null, FileNameValue(parent, name, ns)));
        return this;
    }

    /// <summary>A resident value of <paramref name="realSize"/> bytes, or a non-resident header with that real size.</summary>
    public MftRecordBuilder Data(bool resident, long realSize, string? streamName = null, byte[]? runs = null, long startVcn = 0)
    {
        if (resident)
        {
            var v = new byte[realSize];
            for (int i = 0; i < v.Length; i++) v[i] = (byte)(i * 7 + 3);
            _attrs.Add(Resident(0x80, streamName, v));
        }
        else
        {
            _attrs.Add(NonResident(0x80, streamName, realSize, runs ?? [0x11, 0x01, 0x10, 0x00], startVcn));
        }
        return this;
    }

    /// <summary>An attribute the parser does not care about, used to shift later attributes across sector ends.</summary>
    public MftRecordBuilder Padding(int valueBytes)
    {
        var v = new byte[valueBytes];
        for (int i = 0; i < v.Length; i++) v[i] = (byte)(0xA0 + i % 31);
        _attrs.Add(Resident(0x100, null, v));
        return this;
    }

    /// <summary>A $FILE_NAME placed after the 0xFFFFFFFF end marker (inside the used size) — must be ignored.</summary>
    public MftRecordBuilder FileNameAfterEndMarker(ulong parent, string name)
    {
        _afterEnd.Add(Resident(0x30, null, FileNameValue(parent, name, 1)));
        return this;
    }

    /// <summary>Breaks the update sequence number at the end of sector <paramref name="sector"/>.</summary>
    public MftRecordBuilder CorruptFixup(int sector) { _corruptSector = sector; return this; }

    /// <summary>Offset of the first attribute in the built record.</summary>
    public int FirstAttributeOffset => Align8(UsaOffset + (_size / _stride + 1) * 2);

    public byte[] Build()
    {
        var b = new byte[_size];
        var s = b.AsSpan();
        "FILE"u8.CopyTo(s);
        int usaCount = _size / _stride + 1;
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x04..], UsaOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x06..], (ushort)usaCount);
        BinaryPrimitives.WriteUInt64LittleEndian(s[0x08..], 0x1234_5678);
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x10..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x14..], (ushort)FirstAttributeOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x16..], _flags);
        BinaryPrimitives.WriteUInt64LittleEndian(s[0x20..], _baseRef);
        BinaryPrimitives.WriteUInt32LittleEndian(s[0x2C..], _recordNumber);

        int pos = FirstAttributeOffset;
        ushort id = 0;
        foreach (var a in _attrs)
        {
            if (pos + a.Length + 8 > _size) throw new InvalidOperationException("record too small for attributes");
            a.CopyTo(s[pos..]);
            BinaryPrimitives.WriteUInt16LittleEndian(s[(pos + 0x0E)..], id++);
            pos += a.Length;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(s[pos..], 0xFFFF_FFFF);
        pos += 8;
        foreach (var a in _afterEnd)
        {
            a.CopyTo(s[pos..]);
            pos += a.Length;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(s[0x18..], (uint)pos);
        BinaryPrimitives.WriteUInt32LittleEndian(s[0x1C..], (uint)_size);
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x28..], id);

        BinaryPrimitives.WriteUInt16LittleEndian(s[UsaOffset..], Usn);
        for (int i = 0; i < usaCount - 1; i++)
        {
            int end = (i + 1) * _stride - 2;
            s.Slice(end, 2).CopyTo(s[(UsaOffset + 2 + 2 * i)..]);
            BinaryPrimitives.WriteUInt16LittleEndian(s[end..], Usn);
        }
        if (_corruptSector is int c) b[(c + 1) * _stride - 2] ^= 0xFF;
        return b;
    }

    private static byte[] FileNameValue(ulong parent, string name, byte ns)
    {
        if (name.Length > 255) throw new ArgumentException("NTFS names are at most 255 UTF-16 units", nameof(name));
        var v = new byte[0x42 + name.Length * 2];
        BinaryPrimitives.WriteUInt64LittleEndian(v, parent | (1UL << 48)); // sequence 1 in the high 16 bits
        v[0x40] = (byte)name.Length;
        v[0x41] = ns;
        Encoding.Unicode.GetBytes(name).CopyTo(v, 0x42);
        return v;
    }

    private static byte[] Resident(uint type, string? name, byte[] value)
    {
        int nameLen = name?.Length ?? 0;
        int valueOffset = Align8(0x18 + nameLen * 2);
        var a = new byte[Align8(valueOffset + value.Length)];
        var s = a.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(s, type);
        BinaryPrimitives.WriteUInt32LittleEndian(s[0x04..], (uint)a.Length);
        s[0x08] = 0;
        s[0x09] = (byte)nameLen;
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x0A..], 0x18);
        BinaryPrimitives.WriteUInt32LittleEndian(s[0x10..], (uint)value.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x14..], (ushort)valueOffset);
        if (name is not null) Encoding.Unicode.GetBytes(name).CopyTo(a, 0x18);
        value.CopyTo(a, valueOffset);
        return a;
    }

    private static byte[] NonResident(uint type, string? name, long realSize, byte[] runs, long startVcn)
    {
        int nameLen = name?.Length ?? 0;
        int runsOffset = Align8(0x40 + nameLen * 2);
        var a = new byte[Align8(runsOffset + runs.Length)];
        var s = a.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(s, type);
        BinaryPrimitives.WriteUInt32LittleEndian(s[0x04..], (uint)a.Length);
        s[0x08] = 1;
        s[0x09] = (byte)nameLen;
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x0A..], 0x40);
        BinaryPrimitives.WriteInt64LittleEndian(s[0x10..], startVcn);
        BinaryPrimitives.WriteInt64LittleEndian(s[0x18..], startVcn);
        BinaryPrimitives.WriteUInt16LittleEndian(s[0x20..], (ushort)runsOffset);
        long allocated = (realSize + 4095) / 4096 * 4096;
        BinaryPrimitives.WriteInt64LittleEndian(s[0x28..], allocated);
        BinaryPrimitives.WriteInt64LittleEndian(s[0x30..], realSize);
        BinaryPrimitives.WriteInt64LittleEndian(s[0x38..], realSize);
        if (name is not null) Encoding.Unicode.GetBytes(name).CopyTo(a, 0x40);
        runs.CopyTo(a, runsOffset);
        return a;
    }

    private static int Align8(int v) => (v + 7) & ~7;
}
