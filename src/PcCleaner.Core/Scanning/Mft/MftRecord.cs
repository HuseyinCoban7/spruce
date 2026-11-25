namespace PcCleaner.Core.Scanning.Mft;

/// <summary>
/// The parts of one NTFS FILE record the disk map needs. <see cref="Size"/> is the real size of the
/// unnamed $DATA stream (0 for directories and named-stream-only files). <see cref="Name"/> is the
/// preferred (Win32, else POSIX) $FILE_NAME, or "" when the record carries none.
/// <see cref="LastWriteFileTime"/> and <see cref="LastAccessFileTime"/> are the raw FILETIME values
/// (100 ns since 1601, UTC) from $STANDARD_INFORMATION, or 0 when the record has none.
/// </summary>
public sealed record MftRecord(ulong RecordNumber, ulong ParentRecordNumber, string Name, bool IsDirectory,
                               long Size, bool InUse, ulong BaseRecordNumber, FileAttributes Attributes,
                               long LastWriteFileTime, long LastAccessFileTime);
