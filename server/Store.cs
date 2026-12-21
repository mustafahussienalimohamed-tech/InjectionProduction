using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Injection;

public class ApiError : Exception
{
    public int Status { get; }
    public ApiError(string message, int status = 400) : base(message) => Status = status;
}

// Single-file JSON store: one process, atomic replace, daily backups, rollback on any failure.
public sealed class Store : IDisposable
{
    readonly object gate = new();
    readonly string file, backups;
    readonly FileStream processLock;
    Database db;
    string saved;

    public string AttachmentDir { get; }

    public Store(string dir)
    {
        Directory.CreateDirectory(dir);
        file = Path.Combine(dir, "database.json");
        backups = Path.Combine(dir, "backups");
        AttachmentDir = Path.Combine(dir, "attachments");
        Directory.CreateDirectory(backups);
        Directory.CreateDirectory(AttachmentDir);
        processLock = new FileStream(Path.Combine(dir, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        // A corrupt file must stop the server rather than silently start empty.
        saved = File.Exists(file) ? File.ReadAllText(file) : JsonSerializer.Serialize(new Database());
        db = JsonSerializer.Deserialize<Database>(saved) ?? throw new InvalidDataException("database.json is empty");
    }

    public T Read<T>(Func<Database, T> query) { lock (gate) return query(db); }

    public T Write<T>(Func<Database, T> change)
    {
        lock (gate)
        {
            try
            {
                var result = change(db);
                var json = JsonSerializer.Serialize(db);
                Persist(json);
                saved = json;
                return result;
            }
            catch
            {
                db = JsonSerializer.Deserialize<Database>(saved)!;
                throw;
            }
        }
    }

    void Persist(string json)
    {
        var backup = Path.Combine(backups, $"database-{DateTime.UtcNow:yyyy-MM-dd}.json");
        if (File.Exists(file) && !File.Exists(backup))
        {
            File.Copy(file, backup);
            foreach (var old in Directory.GetFiles(backups).OrderByDescending(f => f).Skip(30)) File.Delete(old);
        }
        var tmp = file + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        {
            stream.Write(Encoding.UTF8.GetBytes(json));
            stream.Flush(true);
        }
        File.Move(tmp, file, true);
    }

    static string Chain(string previous, AuditEvent e) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        JsonSerializer.Serialize(new[] { previous, e.Utc.ToString("O"), e.Actor, e.Action, e.EntryId ?? "", e.Detail }))));

    public static void Log(Database db, string actor, string action, string? entryId = null, string detail = "")
    {
        var e = new AuditEvent { Utc = DateTime.UtcNow, Actor = actor, Action = action, EntryId = entryId, Detail = detail };
        e.Hash = Chain(db.Audit.Count == 0 ? "" : db.Audit[^1].Hash, e);
        db.Audit.Add(e);
    }

    public static bool VerifyAudit(Database db)
    {
        var previous = "";
        foreach (var e in db.Audit)
        {
            if (Chain(previous, e) != e.Hash) return false;
            previous = e.Hash;
        }
        return true;
    }

    public void Dispose() => processLock.Dispose();
}
