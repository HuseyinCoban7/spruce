using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PcCleaner.Core.Apps;

namespace PcCleaner.App;

/// <summary>
/// Reads icons as data only: images are decoded, and exe / dll icon resources are read by <c>PrivateExtractIcons</c>, which maps
/// the file as a data file. No program is ever started (spec §6.4).
/// </summary>
internal sealed class WindowsIconExtractor : IIconExtractor
{
    public byte[]? ExtractPng(IconSource source, int size)
    {
        try
        {
            var bitmap = source.IsPackageImage ? FirstFrame(source.Path)
                : Path.GetExtension(source.Path).Equals(".ico", StringComparison.OrdinalIgnoreCase) ? ClosestFrame(source.Path, size)
                : null;
            if (bitmap is not null) return Encode(Fit(bitmap, size));
            return FromResource(source, size);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Icon not read from '{source.Path}': {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Opens <paramref name="path"/> with the one built-in decoder named by the caller: no codec sniffing, so a third-party WIC
    /// codec is never loaded for a file whose content claims another format (a wrong format just fails to decode).
    /// </summary>
    private static BitmapDecoder Decode(string path, Func<Stream, BitmapDecoder> create)
    {
        // OnLoad (set by the caller): the pixels are read now and the file is closed when the stream is.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return create(stream);
    }

    private static BitmapSource FirstFrame(string path) =>
        Decode(path, s => new PngBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad)).Frames[0];

    /// <summary>The frame whose width is nearest <paramref name="size"/>; on a tie the larger one (scaled down, not up), then the deeper one.</summary>
    private static BitmapSource ClosestFrame(string path, int size) =>
        Decode(path, s => new IconBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad)).Frames
            .OrderBy(f => Math.Abs(f.PixelWidth - size))
            .ThenByDescending(f => f.PixelWidth)
            .ThenByDescending(f => f.Format.BitsPerPixel)
            .First();

    private static byte[]? FromResource(IconSource source, int size)
    {
        var count = NativeMethods.PrivateExtractIcons(source.Path, source.Index, size, size, out var hIcon, out _, 1, 0);
        if (count == 0 || count == uint.MaxValue || hIcon == IntPtr.Zero) return null;
        try
        {
            var bitmap = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            return Encode(Fit(bitmap, size));
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    /// <summary>Scales <paramref name="bitmap"/> to fit a transparent <paramref name="size"/>×<paramref name="size"/> square, centred.</summary>
    private static BitmapSource Fit(BitmapSource bitmap, int size)
    {
        if (bitmap.PixelWidth == size && bitmap.PixelHeight == size) return bitmap;
        var scale = (double)size / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
        var width = bitmap.PixelWidth * scale;
        var height = bitmap.PixelHeight * scale;

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
            dc.DrawImage(bitmap, new Rect((size - width) / 2, (size - height) / 2, width, height));
        var target = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return target;
    }

    private static byte[] Encode(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
