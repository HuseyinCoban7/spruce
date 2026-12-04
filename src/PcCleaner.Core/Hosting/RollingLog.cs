using System.Globalization;
using System.Text;

namespace PcCleaner.Core.Hosting;

/// <summary>
/// Append-only text log that keeps itself small: before an append, a file over <paramref name="maxBytes"/> is cut to
/// its newer half (from a line boundary). Every line starts with the local time. I/O errors are swallowed: logging
/// never fails the caller. A null <paramref name="path"/> logs nothing (the elevated copy's choice when the log file is a
/// link, R35).
/// </summary>
public sealed class RollingLog(string? path, long maxBytes = 1_048_576)
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public void Append(string line)
    {
        if (path is null) return;
        try
        {
            if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
            TrimIfOver();
            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            File.AppendAllText(path, $"{stamp} {line}{Environment.NewLine}", Utf8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Logging is best effort.
        }
    }

    private void TrimIfOver()
    {
        if (path is null) return;
        var info = new FileInfo(path);
        if (!info.Exists || info.Length <= maxBytes) return;

        var bytes = File.ReadAllBytes(path);
        var cut = Array.IndexOf(bytes, (byte)'\n', bytes.Length / 2);
        var keep = cut < 0 ? [] : bytes.AsSpan(cut + 1).ToArray();
        File.WriteAllBytes(path, keep);
    }
}
