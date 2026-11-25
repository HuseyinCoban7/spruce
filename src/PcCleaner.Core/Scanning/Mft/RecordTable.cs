namespace PcCleaner.Core.Scanning.Mft;

/// <summary>
/// Compact per-record storage indexed by MFT record number (parallel arrays instead of one object per
/// record, so a 2–3 million record volume stays around 150 MB).
/// </summary>
internal sealed class RecordTable
{
    private const byte FlagPresent = 0x01, FlagDirectory = 0x02;

    private byte[] _flags;
    public string?[] Names;
    public int[] Parents;
    public long[] Sizes;
    public FileAttributes[] Attributes;
    public long[] WriteTimes;   // raw FILETIME from the base record's $STANDARD_INFORMATION
    public long[] AccessTimes;  // raw FILETIME from the base record's $STANDARD_INFORMATION

    public RecordTable(int capacity)
    {
        _flags = new byte[capacity];
        Names = new string?[capacity];
        Parents = new int[capacity];
        Sizes = new long[capacity];
        Attributes = new FileAttributes[capacity];
        WriteTimes = new long[capacity];
        AccessTimes = new long[capacity];
    }

    /// <summary>One past the highest record number stored.</summary>
    public int Count { get; private set; }

    public bool IsDirectory(int i) => (uint)i < (uint)Count && _flags[i] == (FlagPresent | FlagDirectory);
    public bool IsFile(int i) => (uint)i < (uint)Count && _flags[i] == FlagPresent;

    /// <summary>Stores an in-use base record.</summary>
    public void Set(MftRecord r)
    {
        int i = (int)r.RecordNumber;
        EnsureCapacity(i + 1);
        _flags[i] = (byte)(FlagPresent | (r.IsDirectory ? FlagDirectory : 0));
        Names[i] = r.Name.Length == 0 ? null : r.Name;
        Parents[i] = ToIndex(r.ParentRecordNumber);
        Sizes[i] = r.Size;
        Attributes[i] = r.Attributes;
        WriteTimes[i] = r.LastWriteFileTime;
        AccessTimes[i] = r.LastAccessFileTime;
        if (i >= Count) Count = i + 1;
    }

    /// <summary>
    /// Adds an extension record's $DATA size (and name, if the base has none) to its base record.
    /// Times always stay those of the base record's $STANDARD_INFORMATION.
    /// </summary>
    public void Merge(MftRecord extension)
    {
        if (extension.BaseRecordNumber >= int.MaxValue) return;
        int b = (int)extension.BaseRecordNumber;
        if (b >= Count || (_flags[b] & FlagPresent) == 0) return;
        Sizes[b] += extension.Size;
        if (Names[b] is null && extension.Name.Length > 0)
        {
            Names[b] = extension.Name;
            Parents[b] = ToIndex(extension.ParentRecordNumber);
        }
    }

    private static int ToIndex(ulong recordNumber) => recordNumber < int.MaxValue ? (int)recordNumber : -1;

    private void EnsureCapacity(int needed)
    {
        if (needed <= _flags.Length) return;
        int size = Math.Max(needed, _flags.Length * 2);
        Array.Resize(ref _flags, size);
        Array.Resize(ref Names, size);
        Array.Resize(ref Parents, size);
        Array.Resize(ref Sizes, size);
        Array.Resize(ref Attributes, size);
        Array.Resize(ref WriteTimes, size);
        Array.Resize(ref AccessTimes, size);
    }
}
