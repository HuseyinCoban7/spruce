using System.Collections.Frozen;

namespace PcCleaner.Core.Scanning;

public enum FileCategory { Video, Audio, Image, Document, Archive, Application, Developer, System, Other }

public static class FileCategories
{
    public const int Count = 9;

    private static readonly FrozenDictionary<string, FileCategory> Table = Build();

    private static FrozenDictionary<string, FileCategory> Build()
    {
        var d = new Dictionary<string, FileCategory>(StringComparer.OrdinalIgnoreCase);
        void Add(FileCategory c, string exts)
        {
            foreach (var e in exts.Split(' ', StringSplitOptions.RemoveEmptyEntries)) d[e] = c;
        }
        Add(FileCategory.Video, "mp4 mkv avi mov wmv webm m4v flv mpg mpeg 3gp");
        Add(FileCategory.Audio, "mp3 wav flac aac ogg m4a wma opus");
        Add(FileCategory.Image, "jpg jpeg png gif bmp webp heic tif tiff svg psd raw cr2 nef ico");
        Add(FileCategory.Document, "pdf doc docx xls xlsx ppt pptx txt rtf odt ods odp md csv epub pst ost");
        Add(FileCategory.Archive, "zip rar 7z tar gz tgz bz2 xz iso img msi msix appx cab vhd vhdx vmdk vdi qcow2 wim esd");
        Add(FileCategory.Application, "exe dll ocx pak asar uasset umap ucas utoc vpk bundle");
        Add(FileCategory.Developer, "java class jar kt js mjs ts tsx jsx py pyc cs cpp c h hpp go rs json xml yml yaml gradle lock map pdb obj lib o a so apk aab aar dex");
        Add(FileCategory.System, "sys drv cat mui etl evtx");
        return d.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Son noktadan sonrasını uzantı sayar; uzantısız / bilinmeyen → Other.</summary>
    public static FileCategory Classify(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        if (dot <= 0 || dot == fileName.Length - 1) return FileCategory.Other; // uzantısız, ".gitignore", "x."
        return Table.TryGetValue(fileName[(dot + 1)..], out var c) ? c : FileCategory.Other;
    }
}
