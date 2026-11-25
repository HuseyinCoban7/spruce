namespace PcCleaner.Core.Scanning;

public static class NodeStats
{
    /// <summary>Klasörün kendi kategori/yaş sayaçlarına ekler. SizeBytes/FileCount'a dokunmaz.</summary>
    public static void AddFile(DirNode dir, string fileName, long sizeBytes, DateTime lastWriteUtc, DateTime lastAccessUtc, DateTime nowUtc)
    {
        dir.CategoryBytes[(int)FileCategories.Classify(fileName)] += sizeBytes;
        dir.AgeBytes[AgeBuckets.Bucket(AgeBuckets.LastUsed(lastWriteUtc, lastAccessUtc), nowUtc)] += sizeBytes;
        if (AgeBuckets.IsValid(lastWriteUtc) && lastWriteUtc > dir.NewestWriteUtc) dir.NewestWriteUtc = lastWriteUtc;
    }

    /// <summary>Çocuğun dizilerini ebeveyne ekler, NewestWriteUtc = max. HasProjectMarker'a dokunmaz.</summary>
    public static void MergeChild(DirNode parent, DirNode child)
    {
        for (var i = 0; i < FileCategories.Count; i++) parent.CategoryBytes[i] += child.CategoryBytes[i];
        for (var i = 0; i < AgeBuckets.Count; i++) parent.AgeBytes[i] += child.AgeBytes[i];
        if (child.NewestWriteUtc > parent.NewestWriteUtc) parent.NewestWriteUtc = child.NewestWriteUtc;
    }
}
