namespace PcCleaner.Core.Scanning;

public sealed class DirNode
{
    public const long LargeFileThresholdBytes = 1_048_576; // >= 1 MB dosyalar tek tek tutulur
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public DirNode? Parent { get; set; }
    public long SizeBytes { get; set; }        // alt ağaç dahil toplam
    public long FileCount { get; set; }        // alt ağaç dahil
    public List<DirNode> Children { get; } = new();
    public List<FileEntry> LargeFiles { get; } = new();
    public long SmallFilesBytes { get; set; }  // bu klasördeki < 1 MB dosyaların toplamı
    public int SmallFilesCount { get; set; }
}
