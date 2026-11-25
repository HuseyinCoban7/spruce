namespace PcCleaner.Core.Scanning;

public static class AgeBuckets
{
    public const int Count = 5;
    private static readonly DateTime Epoch1980 = new(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly int[] Thresholds = { 30, 90, 180, 365 }; // gün; bucket i = ilk eşik > gün

    /// <summary>Alt sınır kontrolü; gelecek zamanlar <see cref="Bucket"/> içinde "çok yeni" sayılır.</summary>
    public static bool IsValid(DateTime utc) => utc != DateTime.MinValue && utc > Epoch1980;

    public static DateTime LastUsed(DateTime lastWriteUtc, DateTime lastAccessUtc)
    {
        var w = IsValid(lastWriteUtc);
        var a = IsValid(lastAccessUtc);
        if (w && a) return lastWriteUtc >= lastAccessUtc ? lastWriteUtc : lastAccessUtc;
        if (w) return lastWriteUtc;
        return a ? lastAccessUtc : DateTime.MinValue;
    }

    public static int Bucket(DateTime lastUsedUtc, DateTime nowUtc)
    {
        if (!IsValid(lastUsedUtc)) return 0;
        var days = (int)Math.Floor((nowUtc - lastUsedUtc).TotalDays);
        if (days < 0) return 0;
        for (var i = 0; i < Thresholds.Length; i++)
            if (days < Thresholds[i]) return i;
        return Count - 1;
    }
}
