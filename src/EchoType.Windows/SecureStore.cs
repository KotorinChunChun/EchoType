using EchoType.Core;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace EchoType.Windows;

/// <summary>本文をDPAPIで保護し検索時だけ復号する。平文の全文索引を作らない。</summary>
public sealed partial class SecureStore : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly object _sync = new();
    public AgentPaths Paths { get; }
    public SecureStore(AgentPaths paths)
    {
        Paths = paths;
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(paths.Root, "data", "echo.sqlite"), Pooling = false }.ToString());
        _db.Open();
        using var command = _db.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA secure_delete=ON; PRAGMA busy_timeout=5000; " +
            "CREATE TABLE IF NOT EXISTS entries(kind TEXT NOT NULL,id TEXT NOT NULL,created INTEGER NOT NULL,expires INTEGER,payload BLOB NOT NULL,PRIMARY KEY(kind,id)); " +
            "CREATE INDEX IF NOT EXISTS ix_entries_date ON entries(kind,created DESC);";
        command.ExecuteNonQuery();

    }
    public static byte[] Protect(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
    public static byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
    private void Put<T>(string kind, string id, T value, DateTimeOffset created) =>
        PutEntry(kind, id, value, created);

    private bool PutEntry<T>(string kind, string id, T value, DateTimeOffset created, bool insertOnly = false, SqliteTransaction? transaction = null)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(value, JsonFormat.Options);
        byte[] payload;
        try { payload = Protect(plain); } finally { Array.Clear(plain); }
        lock (_sync)
        {
            using var cmd = _db.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = "INSERT INTO entries(kind,id,created,expires,payload) VALUES($k,$i,$c,NULL,$p) " +
                (insertOnly ? "ON CONFLICT(kind,id) DO NOTHING" : "ON CONFLICT(kind,id) DO UPDATE SET created=$c,expires=NULL,payload=$p");
            cmd.Parameters.AddWithValue("$k", kind); cmd.Parameters.AddWithValue("$i", id);
            cmd.Parameters.AddWithValue("$c", created.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$p", payload);
            return cmd.ExecuteNonQuery() == 1;
        }
    }
    private IReadOnlyList<T> Read<T>(string kind, int limit)
    {
        var payloads = ReadPayloads(kind, limit);
        // DBのロックを解放してから復号する。例外時も平文を残さない。
        var values = new List<T>(payloads.Count);
        foreach (var payload in payloads)
        {
            var plain = Unprotect(payload);
            try { values.Add(JsonSerializer.Deserialize<T>(plain, JsonFormat.Options)!); }
            finally { Array.Clear(plain); }
        }
        return values;
    }

    private List<byte[]> ReadPayloads(string kind, int limit)
    {
        lock (_sync)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT payload FROM entries
                WHERE kind=$k AND (expires IS NULL OR expires>$now)
                ORDER BY created DESC LIMIT $limit
                """;
            cmd.Parameters.AddWithValue("$k", kind);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$limit", limit);
            using var reader = cmd.ExecuteReader();
            var payloads = new List<byte[]>();
            while (reader.Read()) payloads.Add((byte[])reader[0]);
            return payloads;
        }
    }

    private void Delete(string kind, string id)
    {
        lock (_sync)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "DELETE FROM entries WHERE kind=$k AND id=$i";
            cmd.Parameters.AddWithValue("$k", kind); cmd.Parameters.AddWithValue("$i", id); cmd.ExecuteNonQuery();
        }
    }
    public AppSettings LoadSettings() => AsrEngines.MigrateSelections(Read<AppSettings>("settings", 1).FirstOrDefault() ?? new());
    public void SaveSettings(AppSettings settings) => Put("settings", "current", AsrEngines.MigrateSelections(settings), DateTimeOffset.UtcNow);
    public static void AtomicWrite(string path, byte[] contents)
    {
        var staging = path + ".tmp"; File.WriteAllBytes(staging, contents); File.Move(staging, path, true);
    }
    public void Dispose() { lock (_sync) _db.Dispose(); }
}
