using Microsoft.Data.Sqlite;

namespace PcCleaner.Core.History;

/// <summary>
/// SQLite-backed snapshot history. The constructor never touches disk: the schema is created
/// (and a corrupt file set aside) lazily on the first operation, exactly once. Every operation
/// opens its own connection, so the store is safe to share between threads and processes.
/// </summary>
public sealed class HistoryStore(string dbPath)
{
    private const int SchemaVersion = 1;
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADb = 26;

    private readonly object _initLock = new();
    private bool _initialized;
    private bool _resetFromCorrupt;

    /// <summary>True when the first-use init moved a non-SQLite file to <c>&lt;db&gt;.bad</c>.</summary>
    public bool ResetFromCorrupt
    {
        get { EnsureInitialized(); return _resetFromCorrupt; }
    }

    public long Add(Snapshot s)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction(deferred: false);

        long id;
        using (var cmd = Command(conn, tx,
            """
            INSERT INTO snapshots(taken_utc, volume, used_bytes, total_bytes, scanned_bytes, scanner_name, kind, elevated, programs_known)
            VALUES($taken, $volume, $used, $total, $scanned, $scanner, $kind, $elevated, $known);
            SELECT last_insert_rowid();
            """))
        {
            cmd.Parameters.AddWithValue("$taken", s.TakenUtc.ToUniversalTime().Ticks);
            cmd.Parameters.AddWithValue("$volume", s.Volume);
            cmd.Parameters.AddWithValue("$used", s.UsedBytes);
            cmd.Parameters.AddWithValue("$total", s.TotalBytes);
            cmd.Parameters.AddWithValue("$scanned", s.ScannedBytes);
            cmd.Parameters.AddWithValue("$scanner", s.ScannerName);
            cmd.Parameters.AddWithValue("$kind", (int)s.Kind);
            cmd.Parameters.AddWithValue("$elevated", s.Elevated ? 1 : 0);
            cmd.Parameters.AddWithValue("$known", s.Programs != null ? 1 : 0);
            id = (long)cmd.ExecuteScalar()!;
        }

        var pathIds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        long PathId(string path)
        {
            if (pathIds.TryGetValue(path, out var known)) return known;
            using var ins = Command(conn, tx, "INSERT OR IGNORE INTO paths(path) VALUES($p)");
            ins.Parameters.AddWithValue("$p", path);
            ins.ExecuteNonQuery();
            using var sel = Command(conn, tx, "SELECT id FROM paths WHERE path = $p");
            sel.Parameters.AddWithValue("$p", path);
            return pathIds[path] = (long)sel.ExecuteScalar()!;
        }

        foreach (var f in s.Folders)
        {
            using var cmd = Command(conn, tx,
                "INSERT OR REPLACE INTO folders(snapshot_id, path_id, bytes) VALUES($s, $p, $b)");
            cmd.Parameters.AddWithValue("$s", id);
            cmd.Parameters.AddWithValue("$p", PathId(f.Path));
            cmd.Parameters.AddWithValue("$b", f.Bytes);
            cmd.ExecuteNonQuery();
        }

        foreach (var path in s.SkippedPaths)
        {
            using var cmd = Command(conn, tx,
                "INSERT OR IGNORE INTO skipped(snapshot_id, path_id) VALUES($s, $p)");
            cmd.Parameters.AddWithValue("$s", id);
            cmd.Parameters.AddWithValue("$p", PathId(path));
            cmd.ExecuteNonQuery();
        }

        if (s.Programs != null)
        {
            foreach (var p in s.Programs)
            {
                using var cmd = Command(conn, tx,
                    "INSERT OR REPLACE INTO programs(snapshot_id, key, name, last_used_utc) VALUES($s, $k, $n, $l)");
                cmd.Parameters.AddWithValue("$s", id);
                cmd.Parameters.AddWithValue("$k", p.Key);
                cmd.Parameters.AddWithValue("$n", p.Name);
                cmd.Parameters.AddWithValue("$l", p.LastUsedUtc is { } l ? l.ToUniversalTime().Ticks : DBNull.Value);
                cmd.ExecuteNonQuery();
            }
        }

        tx.Commit();
        return id;
    }

    public IReadOnlyList<SnapshotHeader> Headers(DateTime? sinceUtc = null)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT id, taken_utc, used_bytes, total_bytes, scanner_name, kind, elevated
            FROM snapshots WHERE taken_utc >= $since ORDER BY taken_utc, id
            """;
        cmd.Parameters.AddWithValue("$since", sinceUtc?.ToUniversalTime().Ticks ?? long.MinValue);
        var list = new List<SnapshotHeader>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new SnapshotHeader(r.GetInt64(0), Utc(r.GetInt64(1)), r.GetInt64(2), r.GetInt64(3),
                r.GetString(4), (SnapshotKind)r.GetInt32(5), r.GetInt32(6) != 0));
        return list;
    }

    public SnapshotData Data(long id)
    {
        using var conn = Open();
        var folders = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                "SELECT p.path, f.bytes FROM folders f JOIN paths p ON p.id = f.path_id WHERE f.snapshot_id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            while (r.Read()) folders[r.GetString(0)] = r.GetInt64(1);
        }

        var skipped = new List<string>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                "SELECT p.path FROM skipped k JOIN paths p ON p.id = k.path_id WHERE k.snapshot_id = $id ORDER BY p.path";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            while (r.Read()) skipped.Add(r.GetString(0));
        }

        return new SnapshotData(folders, skipped);
    }

    /// <summary>Null when the snapshot's program list was unknown (or the snapshot does not exist).</summary>
    public IReadOnlyList<ProgramUsage>? Programs(long id)
    {
        using var conn = Open();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT programs_known FROM snapshots WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            if (cmd.ExecuteScalar() is not long known || known == 0) return null;
        }

        var list = new List<ProgramUsage>();
        using var read = conn.CreateCommand();
        read.CommandText = "SELECT key, name, last_used_utc FROM programs WHERE snapshot_id = $id ORDER BY key";
        read.Parameters.AddWithValue("$id", id);
        using var r = read.ExecuteReader();
        while (r.Read())
            list.Add(new ProgramUsage(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : Utc(r.GetInt64(2))));
        return list;
    }

    public void Delete(IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0) return;
        using var conn = Open();
        using var tx = conn.BeginTransaction(deferred: false);
        foreach (var id in ids)
        {
            // folders/skipped/programs rows go with the snapshot via ON DELETE CASCADE
            using var cmd = Command(conn, tx, "DELETE FROM snapshots WHERE id = $id");
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        using (var orphans = Command(conn, tx,
            """
            DELETE FROM paths WHERE id NOT IN (SELECT path_id FROM folders UNION SELECT path_id FROM skipped)
            """))
            orphans.ExecuteNonQuery();
        tx.Commit();
    }

    public string? GetState(string key)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM state WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    public void SetState(string key, string? value)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        if (value == null)
            cmd.CommandText = "DELETE FROM state WHERE key = $k";
        else
        {
            cmd.CommandText = "INSERT OR REPLACE INTO state(key, value) VALUES($k, $v)";
            cmd.Parameters.AddWithValue("$v", value);
        }
        cmd.Parameters.AddWithValue("$k", key);
        cmd.ExecuteNonQuery();
    }

    internal int PathCount()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM paths";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private static DateTime Utc(long ticks) => new(ticks, DateTimeKind.Utc);

    private static SqliteCommand Command(SqliteConnection conn, SqliteTransaction tx, string sql)
    {
        var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return cmd;
    }

    private SqliteConnection Open()
    {
        EnsureInitialized();
        return OpenRaw();
    }

    private SqliteConnection OpenRaw()
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Pooling = false,
        }.ToString());
        try
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA busy_timeout=5000; PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
            cmd.ExecuteNonQuery();
            return conn;
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    private void EnsureInitialized()
    {
        if (_initialized) return;
        lock (_initLock)
        {
            if (_initialized) return;
            var dir = Path.GetDirectoryName(Path.GetFullPath(dbPath));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            try
            {
                InitSchema();
            }
            catch (SqliteException e) when (e.SqliteErrorCode is SqliteNotADb or SqliteCorrupt)
            {
                MoveAsideCorrupt();
                InitSchema();
                _resetFromCorrupt = true;
            }
            _initialized = true;
        }
    }

    private static int UserVersion(SqliteConnection conn, SqliteTransaction? tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "PRAGMA user_version";
        var version = Convert.ToInt32(cmd.ExecuteScalar());
        if (version > SchemaVersion)
            throw new NotSupportedException(
                $"History database schema version {version} is newer than supported version {SchemaVersion}.");
        return version;
    }

    private void InitSchema()
    {
        using var conn = OpenRaw();
        // An existing schema is only read: no write lock, so a running snapshot write never delays first use.
        if (UserVersion(conn, null) == SchemaVersion) return;

        using var tx = conn.BeginTransaction(deferred: false);
        // Re-read under the write lock: another process may have created the schema meanwhile.
        if (UserVersion(conn, tx) == 0)
        {
            using var cmd = Command(conn, tx,
                $"""
                CREATE TABLE IF NOT EXISTS snapshots(
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    taken_utc INTEGER NOT NULL,
                    volume TEXT NOT NULL,
                    used_bytes INTEGER NOT NULL,
                    total_bytes INTEGER NOT NULL,
                    scanned_bytes INTEGER NOT NULL,
                    scanner_name TEXT NOT NULL,
                    kind INTEGER NOT NULL,
                    elevated INTEGER NOT NULL,
                    programs_known INTEGER NOT NULL);
                CREATE INDEX IF NOT EXISTS ix_snapshots_taken ON snapshots(taken_utc);
                CREATE TABLE IF NOT EXISTS paths(
                    id INTEGER PRIMARY KEY,
                    path TEXT NOT NULL UNIQUE COLLATE NOCASE);
                CREATE TABLE IF NOT EXISTS folders(
                    snapshot_id INTEGER NOT NULL REFERENCES snapshots(id) ON DELETE CASCADE,
                    path_id INTEGER NOT NULL REFERENCES paths(id),
                    bytes INTEGER NOT NULL,
                    PRIMARY KEY(snapshot_id, path_id)) WITHOUT ROWID;
                CREATE INDEX IF NOT EXISTS ix_folders_path ON folders(path_id);
                CREATE TABLE IF NOT EXISTS skipped(
                    snapshot_id INTEGER NOT NULL REFERENCES snapshots(id) ON DELETE CASCADE,
                    path_id INTEGER NOT NULL REFERENCES paths(id),
                    PRIMARY KEY(snapshot_id, path_id)) WITHOUT ROWID;
                CREATE INDEX IF NOT EXISTS ix_skipped_path ON skipped(path_id);
                CREATE TABLE IF NOT EXISTS programs(
                    snapshot_id INTEGER NOT NULL REFERENCES snapshots(id) ON DELETE CASCADE,
                    key TEXT NOT NULL,
                    name TEXT NOT NULL,
                    last_used_utc INTEGER,
                    PRIMARY KEY(snapshot_id, key)) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS state(
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL) WITHOUT ROWID;
                PRAGMA user_version={SchemaVersion};
                """);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private void MoveAsideCorrupt()
    {
        File.Move(dbPath, dbPath + ".bad", overwrite: true);
        foreach (var suffix in new[] { "-wal", "-shm" })
            if (File.Exists(dbPath + suffix)) File.Delete(dbPath + suffix);
    }
}
