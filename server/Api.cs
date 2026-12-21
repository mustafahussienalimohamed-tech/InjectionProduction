using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace Injection;

public record Login(string? Name, string? Password);
public record PasswordChange(string? Current, string? Password);
public record UserInput(string? Name, string? Password, int Role, List<int>? Machines, bool Disabled);
public record EntryInput(int Machine, DateOnly Date, string? Product, string? Shift, decimal Produced, decimal Rejected, List<Worker>? Workers, string? Notes);
public record Note(string? Reason);
public record FileInput(string? Name, string? Data); // Data is base64
public record Proposal(decimal Produced, decimal Rejected, string? Reason, FileInput? Attachment);
public record Decision(bool Accept, string? Reason);
public record PayInput(int Machine, DateOnly WeekStart);

public static class Api
{
    static readonly string[] Shifts = { "الأولى", "الثانية", "الثالثة" };
    static readonly ConcurrentDictionary<string, (int Count, DateTime Until)> failures = new();

    public static void Map(WebApplication app, Store store, PasswordHasher<User> hasher)
    {
        var open = app.MapGroup("/api");
        var api = app.MapGroup("/api").RequireAuthorization();

        User Me(Database db, HttpContext c) => db.Users.First(u => u.Name == c.User.Identity!.Name);
        User Require(Database db, HttpContext c, params int[] roles)
        {
            var me = Me(db, c);
            if (!roles.Contains(me.Role)) throw new ApiError("ليست لديك صلاحية لهذه العملية", 403);
            return me;
        }
        Entry Find(Database db, User me, string id)
        {
            var e = db.Entries.FirstOrDefault(x => x.Id == id);
            if (e is null || !me.Sees(e.Machine)) throw new ApiError("الكشف غير موجود", 404);
            return e;
        }
        Entry Active(Database db, User me, string id)
        {
            var e = Find(db, me, id);
            if (e.Void) throw new ApiError("الكشف ملغى", 409);
            return e;
        }
        object View(Database db, Entry e) => new
        {
            e.Id, e.Machine, e.Date, e.Product, e.Shift, e.Produced, e.Rejected, e.Price, e.Value, e.Notes, e.Stage, e.Void, e.Payout, e.ProofId, e.Changes,
            Pending = e.Pending(),
            StageName = e.Void ? "ملغى" : Roles.StageName(e.Stage),
            Shares = e.Shares()
        };
        static string Text(string? s, int max, string what, bool required = true)
        {
            s = (s ?? "").Trim();
            if ((required && s.Length == 0) || s.Length > max || s.Any(ch => char.IsControl(ch) && ch != '\n')) throw new ApiError("راجع " + what);
            return s;
        }
        static void Quantities(decimal produced, decimal rejected)
        {
            if (produced < 0 || produced > 1_000_000 || rejected < 0 || rejected > produced
                || produced != decimal.Truncate(produced) || rejected != decimal.Truncate(rejected))
                throw new ApiError("راجع الكميات: أعداد صحيحة بالجوز والمرفوض لا يزيد عن المنتج");
        }
        void Fill(Database db, Entry e, EntryInput n)
        {
            if (n.Machine is < 1 or > 5) throw new ApiError("رقم الماكينة غير صحيح");
            if (n.Date == default || n.Date > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))) throw new ApiError("راجع التاريخ");
            if (!Shifts.Contains(n.Shift)) throw new ApiError("راجع الوردية");
            var product = Text(n.Product, 100, "المنتج");
            Quantities(n.Produced, n.Rejected);
            var workers = (n.Workers ?? new()).Select(w => new Worker(Text(w?.Name, 100, "اسم العامل"), w!.Percent)).ToList();
            if (workers.Count is 0 or > 50 || workers.Any(w => w.Percent <= 0 || w.Percent > 100) || workers.Sum(w => w.Percent) != 100)
                throw new ApiError("مجموع نسب العاملين يجب أن يساوي 100%");
            if (workers.Select(w => w.Name).Distinct().Count() != workers.Count) throw new ApiError("اسم عامل مكرر");
            if (db.Entries.Any(x => x.Id != e.Id && !x.Void && x.Machine == n.Machine && x.Date == n.Date && x.Shift == n.Shift && x.Product == product))
                throw new ApiError("يوجد كشف لنفس الماكينة والتاريخ والوردية والمنتج", 409);
            e.Machine = n.Machine; e.Date = n.Date; e.Shift = n.Shift!; e.Product = product;
            e.Produced = n.Produced; e.Rejected = n.Rejected; e.Workers = workers;
            e.Notes = Text(n.Notes, 1000, "الملاحظات", false);
        }
        // Returns metadata and bytes; the file is written only after all checks pass.
        static (Attachment, byte[]) Decode(FileInput? f, string entryId)
        {
            if (f?.Data is null || f.Data.Length > 7_000_000) throw new ApiError("المرفق مطلوب وبحد أقصى 5 ميجابايت");
            byte[] bytes;
            try { bytes = Convert.FromBase64String(f.Data); } catch (FormatException) { throw new ApiError("المرفق تالف"); }
            if (bytes.Length > 5 * 1024 * 1024) throw new ApiError("المرفق أكبر من 5 ميجابايت");
            var type = bytes.AsSpan().StartsWith("%PDF-"u8) ? "application/pdf"
                : bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }) ? "image/jpeg"
                : bytes.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47 }) ? "image/png"
                : throw new ApiError("المرفق يجب أن يكون PDF أو JPG أو PNG");
            var name = Text(Path.GetFileName(f.Name), 200, "اسم المرفق");
            return (new Attachment { Name = name, Type = type, EntryId = entryId }, bytes);
        }
        void Keep(Database db, (Attachment a, byte[] bytes) file)
        {
            File.WriteAllBytes(Path.Combine(store.AttachmentDir, file.a.Id), file.bytes);
            db.Attachments.Add(file.a);
        }

        open.MapPost("/login", async (Login l, HttpContext c) =>
        {
            var name = (l.Name ?? "").Trim();
            if (failures.TryGetValue(name, out var f) && f.Count >= 5 && f.Until > DateTime.UtcNow)
                throw new ApiError("محاولات كثيرة، انتظر 15 دقيقة", 429);
            var u = store.Read(db => db.Users.FirstOrDefault(x => x.Name == name && !x.Disabled));
            if (u is null || hasher.VerifyHashedPassword(u, u.Hash, l.Password ?? "") == PasswordVerificationResult.Failed)
            {
                if (u is not null) failures.AddOrUpdate(name, (1, DateTime.UtcNow.AddMinutes(15)),
                    (_, old) => (old.Until < DateTime.UtcNow ? 1 : old.Count + 1, DateTime.UtcNow.AddMinutes(15)));
                throw new ApiError("اسم المستخدم أو كلمة المرور غير صحيحة", 401);
            }
            failures.TryRemove(name, out _);
            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, u.Name), new Claim("stamp", u.Stamp) }, CookieAuthenticationDefaults.AuthenticationScheme);
            await c.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
            return Results.Ok(new { u.Name, u.Role, u.Machines });
        }).RequireRateLimiting("login");

        api.MapPost("/logout", async (HttpContext c) => { await c.SignOutAsync(); return Results.Ok(); });
        api.MapGet("/me", (HttpContext c) => store.Read(db => { var u = Me(db, c); return Results.Ok(new { u.Name, u.Role, u.Machines }); }));
        api.MapPost("/password", async (PasswordChange p, HttpContext c) =>
        {
            store.Write(db =>
            {
                var me = Me(db, c);
                if (hasher.VerifyHashedPassword(me, me.Hash, p.Current ?? "") == PasswordVerificationResult.Failed) throw new ApiError("كلمة المرور الحالية غير صحيحة");
                if (p.Password is null || p.Password.Length < 12) throw new ApiError("كلمة المرور 12 حرفاً على الأقل");
                me.Hash = hasher.HashPassword(me, p.Password);
                me.Stamp = Guid.NewGuid().ToString("N");
                Store.Log(db, me.Name, "password-changed");
                return true;
            });
            await c.SignOutAsync();
            return Results.Ok();
        });

        api.MapGet("/users", (HttpContext c) => store.Read(db =>
        {
            Require(db, c, Roles.Admin);
            return Results.Ok(db.Users.Select(u => new { u.Name, u.Role, u.Machines, u.Disabled }).ToList());
        }));
        // Creates a user, or updates the one with the same name (blank password keeps the old one).
        api.MapPost("/users", (UserInput n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Admin);
            var name = Text(n.Name, 50, "اسم المستخدم");
            if (n.Role is < 0 or > 7) throw new ApiError("الدور غير صحيح");
            var machines = (n.Machines ?? new()).Distinct().Order().ToList();
            if (machines.Any(m => m is < 1 or > 5)) throw new ApiError("رقم ماكينة غير صحيح");
            var u = db.Users.FirstOrDefault(x => x.Name == name);
            var password = n.Password ?? "";
            if ((u is null || password.Length > 0) && password.Length < 12) throw new ApiError("كلمة المرور 12 حرفاً على الأقل");
            if (u == me && (n.Disabled || n.Role != Roles.Admin)) throw new ApiError("لا يمكنك إيقاف حسابك أو تغيير دورك");
            if (u is null) db.Users.Add(u = new User { Name = name });
            u.Role = n.Role; u.Machines = machines; u.Disabled = n.Disabled;
            if (password.Length > 0) u.Hash = hasher.HashPassword(u, password);
            if (u != me) u.Stamp = Guid.NewGuid().ToString("N");
            failures.TryRemove(name, out _);
            Store.Log(db, me.Name, "user-saved", null, $"{name} role={u.Role} disabled={u.Disabled} machines={string.Join(',', machines)}");
            return Results.Ok();
        }));

        api.MapGet("/prices", () => store.Read(db => Results.Ok(db.Prices.ToArray())));
        api.MapPost("/prices", (decimal[] prices, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Admin);
            if (prices.Length != 5 || prices.Any(p => p <= 0 || p > 100_000)) throw new ApiError("أدخل خمسة أسعار أكبر من صفر");
            Store.Log(db, me.Name, "prices-changed", null, $"{string.Join(" | ", db.Prices)} => {string.Join(" | ", prices)}");
            db.Prices = prices;
            return Results.Ok();
        }));

        api.MapGet("/entries", (HttpContext c) => store.Read(db =>
        {
            var me = Me(db, c);
            return Results.Json(db.Entries.Where(e => me.Sees(e.Machine)).OrderByDescending(e => e.Date).Select(e => View(db, e)).ToList());
        }));
        api.MapPost("/entries", (EntryInput n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Recorder);
            if (!me.Sees(n.Machine)) throw new ApiError("الماكينة غير مخصصة لك", 403);
            var e = new Entry();
            Fill(db, e, n);
            e.Price = db.Prices[e.Machine - 1];
            if (e.Price <= 0) throw new ApiError("يجب أن يحدد مدير النظام سعر الماكينة أولاً");
            db.Entries.Add(e);
            Store.Log(db, me.Name, "created", e.Id);
            return Results.Ok(new { e.Id });
        }));
        // Only a draft (not yet approved by the recorder, or returned to them) can be edited.
        api.MapPost("/entries/{id}/edit", (string id, EntryInput n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Recorder);
            var e = Active(db, me, id);
            if (e.Stage != Roles.Recorder) throw new ApiError("لا يمكن تعديل كشف بعد اعتماد التسجيل", 409);
            if (!me.Sees(n.Machine)) throw new ApiError("الماكينة غير مخصصة لك", 403);
            var oldMachine = e.Machine;
            var before = JsonSerializer.Serialize(new { e.Machine, e.Date, e.Shift, e.Product, e.Produced, e.Rejected, e.Workers });
            Fill(db, e, n);
            if (e.Machine != oldMachine)
            {
                e.Price = db.Prices[e.Machine - 1];
                if (e.Price <= 0) throw new ApiError("لم يحدد سعر هذه الماكينة");
            }
            Store.Log(db, me.Name, "edited", e.Id, before);
            return Results.Ok();
        }));
        api.MapPost("/entries/{id}/void", (string id, Note n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Recorder, Roles.Admin);
            var e = Active(db, me, id);
            if (e.Stage != Roles.Recorder) throw new ApiError("لا يلغى إلا كشف في مرحلة التسجيل", 409);
            var reason = Text(n.Reason, 500, "سبب الإلغاء");
            e.Void = true;
            Store.Log(db, me.Name, "voided", e.Id, reason);
            return Results.Ok();
        }));
        api.MapPost("/entries/{id}/approve/{stage:int}", (string id, int stage, HttpContext c) => store.Write(db =>
        {
            var me = Me(db, c);
            var e = Active(db, me, id);
            // The stage in the URL stops a double click or stale screen approving something newer.
            if (e.Stage != stage) throw new ApiError("تغيرت حالة الكشف، حدّث الصفحة", 409);
            if (me.Role != e.Stage) throw new ApiError("ليست مرحلتك", 403);
            if (e.Stage == Roles.Costing && e.Pending() is not null) throw new ApiError("يجب البت في طلب التعديل المعلق أولاً", 409);
            Store.Log(db, me.Name, "approved", e.Id, Roles.Names[e.Stage]);
            e.Stage++;
            return Results.Ok();
        }));
        api.MapPost("/entries/{id}/return", (string id, Note n, HttpContext c) => store.Write(db =>
        {
            var me = Me(db, c);
            var e = Active(db, me, id);
            if (me.Role != e.Stage || e.Stage <= Roles.Recorder) throw new ApiError("ليست مرحلتك", 403);
            var reason = Text(n.Reason, 500, "سبب الإرجاع");
            if (e.Pending() is { } p)
            {
                p.Status = "cancelled"; p.Decider = me.Name; p.DecisionUtc = DateTime.UtcNow; p.DecisionReason = reason;
            }
            e.Stage = Roles.Recorder;
            Store.Log(db, me.Name, "returned", e.Id, reason);
            return Results.Ok();
        }));
        api.MapPost("/entries/{id}/proposal", (string id, Proposal n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Engineer, Roles.Costing);
            var e = Active(db, me, id);
            if (e.Stage != me.Role) throw new ApiError("طلب التعديل متاح في مرحلتك فقط", 403);
            if (e.Pending() is not null) throw new ApiError("يوجد طلب تعديل معلق", 409);
            Quantities(n.Produced, n.Rejected);
            var change = new Change
            {
                Actor = me.Name, Utc = DateTime.UtcNow, OldProduced = e.Produced, OldRejected = e.Rejected,
                NewProduced = n.Produced, NewRejected = n.Rejected, Reason = Text(n.Reason, 1000, "سبب التعديل")
            };
            if (n.Attachment is not null)
            {
                var file = Decode(n.Attachment, e.Id);
                Keep(db, file);
                change.AttachmentId = file.Item1.Id;
            }
            e.Changes.Add(change);
            Store.Log(db, me.Name, "proposed", e.Id, change.Reason);
            return Results.Ok();
        }));
        api.MapPost("/entries/{id}/proposal/{changeId}/decision", (string id, string changeId, Decision n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Costing);
            var e = Active(db, me, id);
            var p = e.Pending();
            if (e.Stage != Roles.Costing || p is null || p.Id != changeId) throw new ApiError("طلب التعديل غير متاح للبت", 409);
            var reason = Text(n.Reason, 1000, "سبب الرفض", !n.Accept);
            p.Decider = me.Name; p.DecisionUtc = DateTime.UtcNow; p.DecisionReason = reason;
            p.Status = n.Accept ? "accepted" : "rejected";
            if (n.Accept) { e.Produced = p.NewProduced; e.Rejected = p.NewRejected; }
            Store.Log(db, me.Name, "proposal-" + p.Status, e.Id, reason);
            return Results.Ok();
        }));

        // Weekly payment to the machine master: every fully approved, unpaid entry of that machine and week.
        api.MapPost("/payouts", (PayInput n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Payroll);
            if (n.WeekStart.DayOfWeek != DayOfWeek.Wednesday) throw new ApiError("الأسبوع يبدأ يوم الأربعاء");
            var due = db.Entries.Where(e => !e.Void && e.Machine == n.Machine && me.Sees(e.Machine) && e.Stage == Roles.Final
                && e.Payout == PayStatus.None && e.Date >= n.WeekStart && e.Date <= n.WeekStart.AddDays(6)).ToList();
            if (due.Count == 0) throw new ApiError("لا توجد كشوف معتمدة غير مصروفة", 409);
            foreach (var e in due)
            {
                e.Payout = PayStatus.Paid;
                Store.Log(db, me.Name, "paid", e.Id, $"{e.Value:N2}");
            }
            return Results.Ok(new { count = due.Count, total = due.Sum(e => e.Value) });
        }));
        api.MapPost("/entries/{id}/distribution", (string id, FileInput n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Payroll);
            var e = Active(db, me, id);
            if (e.Payout != PayStatus.Paid) throw new ApiError("يلزم تسجيل الصرف للأسطى أولاً", 409);
            var file = Decode(n, e.Id);
            Keep(db, file);
            e.ProofId = file.Item1.Id;
            e.Payout = PayStatus.Distributed;
            Store.Log(db, me.Name, "distributed", e.Id, file.Item1.Name);
            return Results.Ok();
        }));

        api.MapGet("/attachments/{id}", (string id, HttpContext c) => store.Read(db =>
        {
            var me = Me(db, c);
            var a = db.Attachments.FirstOrDefault(x => x.Id == id) ?? throw new ApiError("المرفق غير موجود", 404);
            Find(db, me, a.EntryId);
            return Results.File(Path.GetFullPath(Path.Combine(store.AttachmentDir, a.Id)), a.Type, a.Name);
        }));
        api.MapGet("/entries/{id}/history", (string id, HttpContext c) => store.Read(db =>
        {
            Find(db, Me(db, c), id);
            return Results.Ok(db.Audit.Where(a => a.EntryId == id).Select(a => new { a.Utc, a.Actor, a.Action, a.Detail }).ToList());
        }));
        api.MapGet("/audit", (HttpContext c) => store.Read(db =>
        {
            Require(db, c, Roles.Admin, Roles.Audit);
            return Results.Ok(new { intact = Store.VerifyAudit(db), events = db.Audit.TakeLast(500).Reverse().Select(a => new { a.Utc, a.Actor, a.Action, a.EntryId, a.Detail }).ToList() });
        }));

        api.MapGet("/report.csv", (DateOnly from, DateOnly to, int? machine, HttpContext c) => store.Read(db =>
        {
            var me = Me(db, c);
            // Quote every cell and neutralise spreadsheet formulas in user text.
            static string Cell(object? v)
            {
                var s = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "";
                if (v is string && s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            }
            var csv = new StringBuilder();
            void Row(params object?[] cells) => csv.AppendLine(string.Join(',', cells.Select(Cell)));
            Row("الماكينة", "التاريخ", "الوردية", "المنتج", "العامل", "النسبة", "المستحق", "قيمة الكشف", "المرحلة", "الصرف");
            foreach (var e in db.Entries.Where(e => !e.Void && me.Sees(e.Machine) && e.Date >= from && e.Date <= to && (machine is null or 0 || e.Machine == machine)).OrderBy(e => e.Date))
                foreach (var s in e.Shares())
                    Row(e.Machine, e.Date.ToString("yyyy-MM-dd"), e.Shift, e.Product, s.Name, s.Percent, s.Amount, e.Value, Roles.StageName(e.Stage),
                        e.Payout == PayStatus.Paid ? "صرف للأسطى" : e.Payout == PayStatus.Distributed ? "تم التوزيع" : "");
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
            return Results.File(bytes, "text/csv; charset=utf-8", $"report-{from:yyyy-MM-dd}-{to:yyyy-MM-dd}.csv");
        }));

        // One-time migration of the old Windows program's data.json.
        api.MapPost("/import/windows", (JsonElement old, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Admin);
            int added = 0, skipped = 0;
            try
            {
                if (db.Prices.All(p => p == 0))
                {
                    var prices = old.GetProperty("Prices").EnumerateArray().Select(x => x.GetDecimal()).ToArray();
                    if (prices.Length == 5 && prices.All(p => p >= 0)) db.Prices = prices;
                }
                foreach (var o in old.GetProperty("Entries").EnumerateArray())
                {
                    var id = "win-" + o.GetProperty("Id").GetString();
                    if (db.Entries.Any(e => e.Id == id)) { skipped++; continue; }
                    var payout = o.GetProperty("Payout").GetString() ?? "";
                    var e = new Entry
                    {
                        Id = id,
                        Machine = o.GetProperty("Machine").GetInt32(),
                        Date = DateOnly.FromDateTime(o.GetProperty("Date").GetDateTime()),
                        Product = o.GetProperty("Product").GetString() ?? "",
                        Shift = o.GetProperty("Shift").GetString() ?? "",
                        Produced = o.GetProperty("Produced").GetDecimal(),
                        Rejected = o.GetProperty("Rejected").GetDecimal(),
                        Price = o.GetProperty("Price").GetDecimal(),
                        Workers = o.GetProperty("Workers").EnumerateArray().Select(w => new Worker(w.GetProperty("Name").GetString() ?? "", w.GetProperty("Percent").GetDecimal())).ToList(),
                        Notes = o.GetProperty("Notes").GetString() ?? "",
                        // The old program counted completed approvals (0..7).
                        Stage = Math.Clamp(o.GetProperty("Stage").GetInt32() + 1, 1, Roles.Final),
                        Payout = payout.Length == 0 ? PayStatus.None : payout == "تم تأكيد التوزيع" ? PayStatus.Distributed : PayStatus.Paid
                    };
                    if (e.Machine is < 1 or > 5) throw new ApiError("رقم ماكينة غير صحيح في الملف");
                    db.Entries.Add(e);
                    Store.Log(db, me.Name, "imported", e.Id, "اعتمادات النسخة القديمة غير موثقة بهوية\n" + o.GetProperty("History").GetString());
                    added++;
                }
            }
            catch (Exception x) when (x is KeyNotFoundException or InvalidOperationException or FormatException)
            {
                throw new ApiError("الملف ليس data.json الخاص بالبرنامج القديم");
            }
            return Results.Ok(new { added, skipped });
        }));
    }
}
