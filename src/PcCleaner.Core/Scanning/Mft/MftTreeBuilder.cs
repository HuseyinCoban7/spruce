namespace PcCleaner.Core.Scanning.Mft;

/// <summary>
/// Turns a stream of parsed MFT records into the same <see cref="DirNode"/> model the folder walk
/// produces. Records are stored in compact parallel arrays indexed by record number; only the
/// requested subtree is materialised as DirNodes.
/// Semantics (matching <see cref="FolderWalkScanner"/> unless noted):
/// - root is record 5; NTFS metafiles (records 0–15 except the root, incl. $Extend and its subtree) are excluded;
/// - reparse-point directories are neither listed nor entered;
/// - Offline / RecallOnDataAccess files count 0 bytes but still count as files;
/// - a hard-linked file is counted once (size and stats), under the parent of the name the parser chose (differs from the folder walk);
/// - extension records add their $DATA size (and, if the base has none, their name) to the base record; times come only
///   from the base record's $STANDARD_INFORMATION;
/// - every counted, non-cloud file feeds <see cref="NodeStats.AddFile"/>; directories merge children with
///   <see cref="NodeStats.MergeChild"/>, so CategoryBytes and AgeBytes each sum to SizeBytes on every node;
/// - <see cref="DirNode.HasProjectMarker"/> looks at the preferred name of every direct child (files of any size,
///   cloud files and included directories; reparse-point directories are not children);
/// - records whose parent chain does not reach the root (orphans, cycles) are ignored.
/// </summary>
internal static class MftTreeBuilder
{
    private const int RootRecord = 5;
    private const int FirstUserRecord = 16;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;
    private const FileAttributes ZeroSizeAttributes = FileAttributes.Offline | RecallOnDataAccess;

    private const byte Unknown = 0, Included = 1, Excluded = 2, Visiting = 3;

    /// <summary>Largest FILETIME that still fits in <see cref="DateTime"/>.</summary>
    private static readonly long MaxFileTime = DateTime.MaxValue.ToFileTimeUtc();

    public static DirNode Build(IEnumerable<MftRecord> records, string volumeRoot, string rootPath, int capacityHint, DateTime nowUtc)
    {
        var table = new RecordTable(Math.Max(capacityHint, RootRecord + 1));
        var extensions = new List<MftRecord>();
        foreach (var r in records)
        {
            if (!r.InUse || r.RecordNumber >= int.MaxValue) continue;
            if (r.BaseRecordNumber != 0 && r.BaseRecordNumber != r.RecordNumber) extensions.Add(r);
            else table.Set(r);
        }
        foreach (var e in extensions) table.Merge(e);

        if (!table.IsDirectory(RootRecord)) throw new InvalidDataException("MFT root directory record (5) is missing or invalid.");

        var state = ResolveDirectories(table);
        var (head, next) = LinkDirectories(table, state);
        int subtree = FindSubtree(table, head, next, volumeRoot, rootPath, out var subtreePath);
        return Materialise(table, head, next, subtree, subtreePath, volumeRoot, nowUtc);
    }

    /// <summary>Raw FILETIME to UTC; 0, negative or out-of-range values (garbage) become <see cref="DateTime.MinValue"/>.</summary>
    internal static DateTime FromFileTime(long fileTime)
        => fileTime <= 0 || fileTime > MaxFileTime ? DateTime.MinValue : DateTime.FromFileTimeUtc(fileTime);

    /// <summary>Marks every directory Included (reachable from the root through normal directories) or Excluded.</summary>
    private static byte[] ResolveDirectories(RecordTable t)
    {
        var state = new byte[t.Count];
        state[RootRecord] = Included;
        var path = new List<int>();
        for (int i = 0; i < t.Count; i++)
        {
            if (!t.IsDirectory(i) || state[i] != Unknown) continue;
            path.Clear();
            int cur = i;
            byte result;
            while (true)
            {
                if (!t.IsDirectory(cur)) { result = Excluded; break; }
                byte s = state[cur];
                if (s is Included or Excluded) { result = s; break; }
                if (s == Visiting) { result = Excluded; break; } // parent cycle
                if (cur < FirstUserRecord || string.IsNullOrEmpty(t.Names[cur]) || (t.Attributes[cur] & FileAttributes.ReparsePoint) != 0)
                {
                    result = Excluded;
                    break;
                }
                state[cur] = Visiting;
                path.Add(cur);
                cur = t.Parents[cur];
            }
            foreach (var p in path) state[p] = result;
        }
        return state;
    }

    /// <summary>Child lists (first child / next sibling) for included directories.</summary>
    private static (int[] Head, int[] Next) LinkDirectories(RecordTable t, byte[] state)
    {
        var head = new int[t.Count];
        var next = new int[t.Count];
        Array.Fill(head, -1);
        for (int i = 0; i < t.Count; i++)
        {
            if (i == RootRecord || state[i] != Included) continue;
            int p = t.Parents[i];
            next[i] = head[p];
            head[p] = i;
        }
        return (head, next);
    }

    private static int FindSubtree(RecordTable t, int[] head, int[] next, string volumeRoot, string rootPath, out string fullPath)
    {
        var full = Path.GetFullPath(rootPath);
        fullPath = volumeRoot;
        if (!full.StartsWith(volumeRoot, StringComparison.OrdinalIgnoreCase)) throw new DirectoryNotFoundException(full);

        int cur = RootRecord;
        foreach (var part in full[volumeRoot.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            int found = -1;
            for (int c = head[cur]; c != -1; c = next[c])
            {
                if (string.Equals(t.Names[c], part, StringComparison.OrdinalIgnoreCase)) { found = c; break; }
            }
            if (found == -1) throw new DirectoryNotFoundException(full);
            cur = found;
            fullPath = Path.Join(fullPath, t.Names[cur]);
        }
        return cur;
    }

    private static DirNode Materialise(RecordTable t, int[] head, int[] next, int subtree, string subtreePath, string volumeRoot,
                                       DateTime nowUtc)
    {
        var nodes = new DirNode?[t.Count];
        var root = new DirNode { Name = subtree == RootRecord ? volumeRoot : t.Names[subtree]!, FullPath = subtreePath };
        nodes[subtree] = root;
        var order = new List<int> { subtree };
        var stack = new Stack<int>();
        stack.Push(subtree);
        while (stack.Count > 0)
        {
            int d = stack.Pop();
            var parent = nodes[d]!;
            for (int c = head[d]; c != -1; c = next[c])
            {
                var name = t.Names[c]!;
                if (ProjectMarkers.IsMarker(name, isDirectory: true)) parent.HasProjectMarker = true;
                var node = new DirNode { Name = name, FullPath = Path.Join(parent.FullPath, name), Parent = parent };
                parent.Children.Add(node);
                nodes[c] = node;
                order.Add(c);
                stack.Push(c);
            }
        }

        for (int i = FirstUserRecord; i < t.Count; i++)
        {
            if (!t.IsFile(i) || t.Names[i] is not { Length: > 0 } name) continue;
            int p = t.Parents[i];
            if (p < 0 || p >= t.Count || nodes[p] is not { } dir) continue;
            if (ProjectMarkers.IsMarker(name, isDirectory: false)) dir.HasProjectMarker = true;

            bool isCloud = (t.Attributes[i] & ZeroSizeAttributes) != 0;
            long size = isCloud ? 0 : t.Sizes[i];
            var lastWrite = FromFileTime(t.WriteTimes[i]);
            var lastAccess = FromFileTime(t.AccessTimes[i]);
            if (!isCloud) NodeStats.AddFile(dir, name, size, lastWrite, lastAccess, nowUtc);

            if (size >= DirNode.LargeFileThresholdBytes)
                dir.LargeFiles.Add(new FileEntry(name, Path.Join(dir.FullPath, name), size)
                {
                    LastUsedUtc = AgeBuckets.LastUsed(lastWrite, lastAccess),
                });
            else
            {
                dir.SmallFilesBytes += size;
                dir.SmallFilesCount++;
            }
            dir.SizeBytes += size;
            dir.FileCount++;
        }

        // Discovery order lists every directory before its descendants; reversed, children come first.
        for (int k = order.Count - 1; k > 0; k--)
        {
            var node = nodes[order[k]]!;
            node.Parent!.SizeBytes += node.SizeBytes;
            node.Parent.FileCount += node.FileCount;
            NodeStats.MergeChild(node.Parent, node);
        }
        return root;
    }
}
