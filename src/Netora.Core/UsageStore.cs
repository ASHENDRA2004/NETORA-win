using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Netora.Core;

/// <summary>Local SQLite history. Every method is thread-safe; the sampler writes from a background thread while
/// the UI reads.</summary>
public sealed class UsageStore : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly object _gate = new();
    public string Path { get; }

    private const string Schema = """
        PRAGMA journal_mode=WAL;
        PRAGMA synchronous=NORMAL;
        CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT);
        CREATE TABLE IF NOT EXISTS networks(
            key TEXT PRIMARY KEY, name TEXT NOT NULL, kind TEXT NOT NULL, custom_name TEXT,
            first_seen INTEGER NOT NULL, last_seen INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS usage(
            bucket INTEGER NOT NULL, network TEXT NOT NULL, rx INTEGER NOT NULL DEFAULT 0, tx INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY(bucket, network)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS apps(key TEXT PRIMARY KEY, name TEXT NOT NULL, path TEXT);
        CREATE TABLE IF NOT EXISTS app_usage(
            bucket INTEGER NOT NULL, app TEXT NOT NULL, network TEXT NOT NULL,
            rx INTEGER NOT NULL DEFAULT 0, tx INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY(bucket, app, network)) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS app_usage_bucket ON app_usage(bucket);
        CREATE TABLE IF NOT EXISTS plans(id TEXT PRIMARY KEY, json TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS sent_alerts(key TEXT PRIMARY KEY, sent_at INTEGER NOT NULL);
        """;

    public UsageStore(string path)
    {
        Path = path;
        if (path != ":memory:")
        {
            var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _db.Open();
        Exec(Schema);
        if (GetMeta("schema_version") is null) SetMeta("schema_version", "1");
    }

    public void Dispose()
    {
        lock (_gate) { _db.Dispose(); }
    }

    // ---- low-level helpers -----------------------------------------------------------------------

    private void Exec(string sql, params (string, object?)[] args)
    {
        lock (_gate)
        {
            using var cmd = Command(sql, args);
            cmd.ExecuteNonQuery();
        }
    }

    private SqliteCommand Command(string sql, (string Name, object? Value)[] args)
    {
        var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string, object?)[] args)
    {
        lock (_gate)
        {
            using var cmd = Command(sql, args);
            using var r = cmd.ExecuteReader();
            var list = new List<T>();
            while (r.Read()) list.Add(map(r));
            return list;
        }
    }

    private static (string, object?)[] RangeArgs(DateRange r) => new (string, object?)[] { ("$s", r.StartUnix), ("$e", r.EndUnix) };

    private static string NetworkFilter(IReadOnlyCollection<string>? networks, List<(string, object?)> args, string column = "network")
    {
        if (networks is null || networks.Count == 0) return "";
        var names = new List<string>();
        int i = 0;
        foreach (var n in networks) { var p = "$n" + i++; names.Add(p); args.Add((p, n)); }
        return $" AND {column} IN ({string.Join(",", names)})";
    }

    // ---- meta ----------------------------------------------------------------------------------

    public string? GetMeta(string key) =>
        Query("SELECT value FROM meta WHERE key=$k", r => r.IsDBNull(0) ? null : r.GetString(0), ("$k", key)).FirstOrDefault();

    public void SetMeta(string key, string? value) =>
        Exec("INSERT INTO meta(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$k", key), ("$v", value));

    // ---- writes --------------------------------------------------------------------------------

    public sealed record NetworkDelta(long Bucket, string Network, Traffic Traffic);
    public sealed record AppDelta(long Bucket, string App, string Network, Traffic Traffic);

    /// <summary>Adds deltas to their buckets in one transaction (accumulating, never overwriting).</summary>
    public void Accumulate(IReadOnlyCollection<NetworkDelta> network, IReadOnlyCollection<AppDelta> apps)
    {
        if (network.Count == 0 && apps.Count == 0) return;
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            using (var cmd = _db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO usage(bucket,network,rx,tx) VALUES($b,$n,$rx,$tx) " +
                                  "ON CONFLICT(bucket,network) DO UPDATE SET rx=rx+excluded.rx, tx=tx+excluded.tx";
                var b = cmd.Parameters.Add("$b", SqliteType.Integer);
                var n = cmd.Parameters.Add("$n", SqliteType.Text);
                var rx = cmd.Parameters.Add("$rx", SqliteType.Integer);
                var txp = cmd.Parameters.Add("$tx", SqliteType.Integer);
                foreach (var d in network)
                {
                    if (d.Traffic.IsZero) continue;
                    b.Value = d.Bucket; n.Value = d.Network; rx.Value = d.Traffic.Received; txp.Value = d.Traffic.Sent;
                    cmd.ExecuteNonQuery();
                }
            }
            using (var cmd = _db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO app_usage(bucket,app,network,rx,tx) VALUES($b,$a,$n,$rx,$tx) " +
                                  "ON CONFLICT(bucket,app,network) DO UPDATE SET rx=rx+excluded.rx, tx=tx+excluded.tx";
                var b = cmd.Parameters.Add("$b", SqliteType.Integer);
                var a = cmd.Parameters.Add("$a", SqliteType.Text);
                var n = cmd.Parameters.Add("$n", SqliteType.Text);
                var rx = cmd.Parameters.Add("$rx", SqliteType.Integer);
                var txp = cmd.Parameters.Add("$tx", SqliteType.Integer);
                foreach (var d in apps)
                {
                    if (d.Traffic.IsZero) continue;
                    b.Value = d.Bucket; a.Value = d.App; n.Value = d.Network; rx.Value = d.Traffic.Received; txp.Value = d.Traffic.Sent;
                    cmd.ExecuteNonQuery();
                }
            }
            tx.Commit();
        }
    }

    public void UpsertNetwork(NetworkInfo net, DateTimeOffset seen) =>
        Exec("INSERT INTO networks(key,name,kind,first_seen,last_seen) VALUES($k,$n,$kind,$t,$t) " +
             "ON CONFLICT(key) DO UPDATE SET name=excluded.name, kind=excluded.kind, last_seen=MAX(last_seen, excluded.last_seen)",
             ("$k", net.Key), ("$n", net.Name), ("$kind", net.Kind.ToString()), ("$t", seen.ToUnixTimeSeconds()));

    public void RenameNetwork(string key, string? customName) =>
        Exec("UPDATE networks SET custom_name=$c WHERE key=$k", ("$k", key), ("$c", string.IsNullOrWhiteSpace(customName) ? null : customName.Trim()));

    /// <summary>Removes a network profile and all of its history.</summary>
    public void DeleteNetwork(string key)
    {
        Exec("DELETE FROM usage WHERE network=$k", ("$k", key));
        Exec("DELETE FROM app_usage WHERE network=$k", ("$k", key));
        Exec("DELETE FROM networks WHERE key=$k", ("$k", key));
    }

    public void UpsertApp(AppIdentity app) =>
        Exec("INSERT INTO apps(key,name,path) VALUES($k,$n,$p) ON CONFLICT(key) DO UPDATE SET name=excluded.name, path=COALESCE(excluded.path, path)",
             ("$k", app.Key), ("$n", app.Name), ("$p", app.Path));

    // ---- reads ---------------------------------------------------------------------------------

    public Traffic Total(DateRange range, IReadOnlyCollection<string>? networks = null)
    {
        var args = RangeArgs(range).ToList();
        string filter = NetworkFilter(networks, args);
        return Query($"SELECT COALESCE(SUM(rx),0), COALESCE(SUM(tx),0) FROM usage WHERE bucket>=$s AND bucket<$e{filter}",
                     r => new Traffic(r.GetInt64(0), r.GetInt64(1)), args.ToArray()).First();
    }

    /// <summary>Per-bucket totals across networks, ascending.</summary>
    public IReadOnlyList<(long Bucket, Traffic Traffic)> BucketTotals(DateRange range, IReadOnlyCollection<string>? networks = null)
    {
        var args = RangeArgs(range).ToList();
        string filter = NetworkFilter(networks, args);
        return Query($"SELECT bucket, SUM(rx), SUM(tx) FROM usage WHERE bucket>=$s AND bucket<$e{filter} GROUP BY bucket ORDER BY bucket",
                     r => (r.GetInt64(0), new Traffic(r.GetInt64(1), r.GetInt64(2))), args.ToArray());
    }

    public IReadOnlyList<AppTotal> AppTotals(DateRange range, IReadOnlyCollection<string>? networks = null)
    {
        var args = RangeArgs(range).ToList();
        string filter = NetworkFilter(networks, args, "u.network");
        return Query("SELECT u.app, COALESCE(a.name, u.app), SUM(u.rx), SUM(u.tx) FROM app_usage u LEFT JOIN apps a ON a.key=u.app " +
                     $"WHERE u.bucket>=$s AND u.bucket<$e{filter} GROUP BY u.app ORDER BY SUM(u.rx)+SUM(u.tx) DESC",
                     r => new AppTotal(r.GetString(0), r.GetString(1), new Traffic(r.GetInt64(2), r.GetInt64(3))), args.ToArray());
    }

    public IReadOnlyList<(long Bucket, Traffic Traffic)> AppBuckets(string appKey, DateRange range)
    {
        var args = RangeArgs(range).Append(("$a", (object?)appKey)).ToArray();
        return Query("SELECT bucket, SUM(rx), SUM(tx) FROM app_usage WHERE app=$a AND bucket>=$s AND bucket<$e GROUP BY bucket ORDER BY bucket",
                     r => (r.GetInt64(0), new Traffic(r.GetInt64(1), r.GetInt64(2))), args);
    }

    public IReadOnlyList<NetworkRecord> Networks() =>
        Query("SELECT key,name,custom_name,kind,first_seen,last_seen FROM networks ORDER BY last_seen DESC",
              r => new NetworkRecord(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                                     Enum.TryParse<ConnectionKind>(r.GetString(3), out var k) ? k : ConnectionKind.Other,
                                     DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(4)), DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(5))));

    public IReadOnlyList<NetworkTotal> NetworkTotals(DateRange range)
    {
        var args = RangeArgs(range);
        return Query("SELECT u.network, COALESCE(n.custom_name, n.name, u.network), COALESCE(n.kind,'Other'), SUM(u.rx), SUM(u.tx), COALESCE(n.last_seen,0) " +
                     "FROM usage u LEFT JOIN networks n ON n.key=u.network WHERE u.bucket>=$s AND u.bucket<$e " +
                     "GROUP BY u.network ORDER BY SUM(u.rx)+SUM(u.tx) DESC",
                     r => new NetworkTotal(r.GetString(0), r.GetString(1),
                                           Enum.TryParse<ConnectionKind>(r.GetString(2), out var k) ? k : ConnectionKind.Other,
                                           new Traffic(r.GetInt64(3), r.GetInt64(4)), DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(5))),
                     args);
    }

    public DateTimeOffset? FirstRecord()
    {
        var v = Query("SELECT MIN(bucket) FROM usage", r => r.IsDBNull(0) ? (long?)null : r.GetInt64(0)).FirstOrDefault();
        return v is null ? null : DateTimeOffset.FromUnixTimeSeconds(v.Value);
    }

    // ---- plans ---------------------------------------------------------------------------------

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public IReadOnlyList<DataPlan> Plans() =>
        Query("SELECT json FROM plans", r => JsonSerializer.Deserialize<DataPlan>(r.GetString(0), Json))
            .Where(p => p is not null).Select(p => p!).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public void SavePlan(DataPlan plan) =>
        Exec("INSERT INTO plans(id,json) VALUES($i,$j) ON CONFLICT(id) DO UPDATE SET json=excluded.json",
             ("$i", plan.Id.ToString()), ("$j", JsonSerializer.Serialize(plan, Json)));

    public void DeletePlan(Guid id) => Exec("DELETE FROM plans WHERE id=$i", ("$i", id.ToString()));

    // ---- alerts --------------------------------------------------------------------------------

    /// <summary>Records that an alert was sent. Returns false if it had been sent before (so it is never repeated).</summary>
    public bool TryMarkSent(string key, DateTimeOffset now)
    {
        lock (_gate)
        {
            using var cmd = Command("INSERT OR IGNORE INTO sent_alerts(key,sent_at) VALUES($k,$t)", new (string, object?)[] { ("$k", key), ("$t", now.ToUnixTimeSeconds()) });
            return cmd.ExecuteNonQuery() == 1;
        }
    }

    public bool WasSent(string key) => Query("SELECT 1 FROM sent_alerts WHERE key=$k", r => true, ("$k", key)).Count > 0;

    // ---- maintenance ---------------------------------------------------------------------------

    /// <summary>Deletes usage older than <paramref name="before"/>. Returns the number of buckets removed.</summary>
    public int Prune(DateTimeOffset before)
    {
        lock (_gate)
        {
            long b = before.ToUnixTimeSeconds();
            using var c1 = Command("DELETE FROM usage WHERE bucket<$b", new (string, object?)[] { ("$b", b) });
            int n = c1.ExecuteNonQuery();
            using var c2 = Command("DELETE FROM app_usage WHERE bucket<$b", new (string, object?)[] { ("$b", b) });
            c2.ExecuteNonQuery();
            using var c3 = Command("DELETE FROM sent_alerts WHERE sent_at<$b", new (string, object?)[] { ("$b", b) });
            c3.ExecuteNonQuery();
            return n;
        }
    }

    public void DeleteAll()
    {
        Exec("DELETE FROM usage; DELETE FROM app_usage; DELETE FROM apps; DELETE FROM networks; DELETE FROM sent_alerts;");
        Exec("VACUUM;");
    }
}
