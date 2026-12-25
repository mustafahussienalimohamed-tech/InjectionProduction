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
        // Safety copy of the data exactly as it was before this run (so installing a newer version can never lose it).
        if (File.Exists(file))
        {
            var last = Directory.GetFiles(backups, "before-start-*.json").OrderByDescending(f => f).FirstOrDefault();
            if (last is null || File.ReadAllText(last) != saved)
            {
                File.Copy(file, Path.Combine(backups, $"before-start-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json"), true);
                foreach (var old in Directory.GetFiles(backups, "before-start-*.json").OrderByDescending(f => f).Skip(15)) File.Delete(old);
            }
        }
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

    // Whole-system backup: the database plus every attachment, as one zip.
    public byte[] BackupZip()
    {
        lock (gate)
        {
            using var ms = new MemoryStream();
            using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
            {
                using (var w = new StreamWriter(zip.CreateEntry("database.json").Open(), new UTF8Encoding(false))) w.Write(saved);
                foreach (var f in Directory.GetFiles(AttachmentDir))
                {
                    using var src = File.OpenRead(f); using var dst = zip.CreateEntry("attachments/" + Path.GetFileName(f)).Open(); src.CopyTo(dst);
                }
            }
            return ms.ToArray();
        }
    }

    // Replaces all data with a backup made by BackupZip. The current data is copied aside first.
    public int Restore(byte[] zipBytes, string actor)
    {
        lock (gate)
        {
            Database restored; string json; var files = new List<(string Name, byte[] Data)>();
            try
            {
                using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(zipBytes), System.IO.Compression.ZipArchiveMode.Read);
                var entry = zip.GetEntry("database.json") ?? throw new InvalidDataException();
                if (entry.Length > 200_000_000) throw new InvalidDataException();
                using (var r = new StreamReader(entry.Open(), Encoding.UTF8)) json = r.ReadToEnd();
                restored = JsonSerializer.Deserialize<Database>(json) ?? throw new InvalidDataException();
                foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("attachments/") && e.Length > 0))
                {
                    var name = Path.GetFileName(e.FullName);
                    if (name != e.FullName["attachments/".Length..] || name.Length > 64 || !name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')) continue;
                    using var ms = new MemoryStream(); using (var s = e.Open()) s.CopyTo(ms);
                    files.Add((name, ms.ToArray()));
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException)
            {
                throw new ApiError("الملف ليس نسخة احتياطية صالحة من البرنامج");
            }
            if (!restored.Users.Any(u => u.Role == Roles.Admin && !u.Disabled)) throw new ApiError("النسخة لا تحتوي على حساب مدير فعّال");
            if (!VerifyAudit(restored)) throw new ApiError("سجل المراجعة في النسخة تالف");
            if (File.Exists(file)) File.Copy(file, Path.Combine(backups, $"before-restore-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json"), true);
            foreach (var (name, data) in files) File.WriteAllBytes(Path.Combine(AttachmentDir, name), data);
            Log(restored, actor, "restored", null, $"استرجاع نسخة احتياطية ({restored.Entries.Count} كشف)");
            var final = JsonSerializer.Serialize(restored);
            Persist(final);
            saved = final; db = restored;
            return restored.Entries.Count;
        }
    }

    void Persist(string json)
    {
        var backup = Path.Combine(backups, $"database-{DateTime.UtcNow:yyyy-MM-dd}.json");
        if (File.Exists(file) && !File.Exists(backup))
        {
            File.Copy(file, backup);
            foreach (var old in Directory.GetFiles(backups, "database-*.json").OrderByDescending(f => f).Skip(30)) File.Delete(old);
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
