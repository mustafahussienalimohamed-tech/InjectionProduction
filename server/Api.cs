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
public record EntryInput(int Machine, DateOnly Date, string? Product, string? Shift, decimal Produced, decimal Rejected, List<Worker>? Workers, string? Notes, string? Kind = null,
    string? Master = null, int StageId = 0, decimal Grade1 = 0, decimal Grade2 = 0, decimal Peeling = 0, decimal Repair = 0, decimal Hours = 0,
    decimal PeelingDeduction = 0, decimal OtherDeduction = 0, string? OtherNote = null, string? EditReason = null);
public record StageInput(int? Id, string? Name, int Department, decimal Price1, decimal Price2, bool Active);
public record Note(string? Reason);
public record FileInput(string? Name, string? Data); // Data is base64
public record Proposal(decimal Produced, decimal Rejected, string? Reason, FileInput? Attachment, decimal? Grade1 = null, decimal? Grade2 = null);
public record Decision(bool Accept, string? Reason);
public record DepartmentInput(int? Id, string? Name, string? Unit, bool Active);
public record MachineInput(int? Id, string? Name, int Department, decimal Price, bool Active);
public record PayInput(int Machine, DateOnly WeekStart);

public static class Api
{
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
            e.Id, e.Machine, e.Date, e.Product, e.Kind, e.Version, e.Master, e.StageId, e.Grade1, e.Grade2, e.Price1, e.Price2, e.Peeling, e.Repair, e.Hours, e.PeelingDeduction, e.OtherDeduction, e.OtherNote, e.Deductions, e.Insurance, e.Net, e.Shift, e.Produced, e.Rejected, e.Price, e.Value, e.Notes, e.Stage, e.Void, e.Emergency, e.Payout, e.ProofId, e.Changes,
            Pending = e.Pending(),
            StageName = e.StageText,
            e.AdminApproved, e.AdminApprovedBy, e.AdminApprovedUtc, e.AdminSkipped, e.AdminReason, e.AdminEdited, e.AdminEditedBy, e.AdminEditedUtc, e.AdminEditReason,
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
        // Arabic, human-readable snapshot of an entry used to log exactly what an edit changed.
        Dictionary<string, string> Snap(Database db, Entry e)
        {
            string N(decimal v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            return new()
            {
                ["الماكينة"] = db.Machines.FirstOrDefault(m => m.Id == e.Machine)?.Name ?? e.Machine.ToString(),
                ["التاريخ"] = e.Date.ToString("yyyy-MM-dd"), ["اسم أسطى الماكينة"] = e.Master, ["الارتكل"] = e.Product, ["النوع"] = e.Kind,
                ["المرحلة"] = db.Stages.FirstOrDefault(s => s.Id == e.StageId)?.Name ?? "",
                ["درجة أولى"] = N(e.Grade1), ["درجة ثانية"] = N(e.Grade2), ["تسليخ"] = N(e.Peeling), ["تصليح"] = N(e.Repair), ["ساعات العمل"] = N(e.Hours),
                ["تسليخ غير مسموح به (خصم)"] = N(e.PeelingDeduction), ["خصومات أخرى"] = N(e.OtherDeduction), ["بيان الخصومات الأخرى"] = e.OtherNote, ["ملاحظات"] = e.Notes,
                ["العاملون"] = string.Join("، ", e.Workers.Select(w => $"{w.Name} {N(w.Percent)}%" + (w.Insurance > 0 ? $" (تأمينات {N(w.Insurance)})" : ""))),
            };
        }
        static string Diff(Dictionary<string, string> before, Dictionary<string, string> after)
        {
            var lines = after.Where(kv => before[kv.Key] != kv.Value).Select(kv => $"{kv.Key}: {(before[kv.Key] is { Length: > 0 } b ? b : "فارغ")} ← {(kv.Value.Length > 0 ? kv.Value : "فارغ")}").ToList();
            return lines.Count == 0 ? "حُفظ بدون أي تغيير في البيانات" : string.Join("\n", lines);
        }
        void Fill(Database db, Entry e, EntryInput n)
        {
            if (Catalog.Usable(db, n.Machine) is null) throw new ApiError("الماكينة غير موجودة أو موقوفة");
            if (n.Date == default || n.Date > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))) throw new ApiError("راجع التاريخ");
            var master = Text(n.Master, 100, "اسم أسطى الماكينة");
            var product = Text(n.Product, 100, "الارتكل");
            var kind = Text(n.Kind, 100, "النوع");
            var machine = db.Machines.First(m => m.Id == n.Machine);
            var stage = db.Stages.FirstOrDefault(s => s.Id == n.StageId && s.Active && s.Department == machine.Department)
                ?? throw new ApiError("اختر مرحلة صحيحة تابعة لقسم الماكينة");
            if (stage.Price1 <= 0) throw new ApiError("لم يحدد سعر الدرجة الأولى لهذه المرحلة");
            foreach (var q in new[] { n.Grade1, n.Grade2, n.Peeling, n.Repair })
                if (q < 0 || q > 1_000_000 || q != decimal.Truncate(q)) throw new ApiError("راجع الكميات: أعداد صحيحة لا تقل عن صفر");
            if (n.Grade1 + n.Grade2 == 0) throw new ApiError("أدخل كمية الدرجة الأولى أو الثانية");
            if (n.Hours <= 0 || n.Hours > 24) throw new ApiError("ساعات العمل بين صفر و24");
            var workers = (n.Workers ?? new()).Select(w => new Worker(Text(w?.Name, 100, "اسم العامل"), w!.Percent, w.Insurance)).ToList();
            if (workers.Count is 0 or > 50 || workers.Any(w => w.Percent <= 0 || w.Percent > 100) || workers.Sum(w => w.Percent) != 100)
                throw new ApiError("مجموع نسب العاملين يجب أن يساوي 100%");
            foreach (var d in new[] { n.PeelingDeduction, n.OtherDeduction }.Concat(workers.Select(w => w.Insurance)))
                if (d < 0 || d > 10_000_000 || d != decimal.Round(d, 2)) throw new ApiError("راجع الخصومات: مبلغ لا يقل عن صفر وبحد أقصى خانتين عشريتين");
            if (workers.Select(w => w.Name).Distinct().Count() != workers.Count) throw new ApiError("اسم عامل مكرر");
            if (db.Entries.Any(x => x.Id != e.Id && !x.Void && x.Machine == n.Machine && x.Date == n.Date && x.Master == master && x.StageId == n.StageId && x.Product == product && x.Kind == kind))
                throw new ApiError("يوجد كشف لنفس الماكينة والتاريخ والأسطى والارتكل والنوع والمرحلة", 409);
            e.Machine = n.Machine; e.Date = n.Date; e.Shift = ""; e.Product = product; e.Kind = kind;
            e.Version = 2; e.Master = master; e.StageId = stage.Id; e.Price1 = stage.Price1; e.Price2 = stage.Price2;
            e.Grade1 = n.Grade1; e.Grade2 = n.Grade2; e.Peeling = n.Peeling; e.Repair = n.Repair; e.Hours = n.Hours;
            e.Produced = n.Grade1 + n.Grade2; e.Rejected = 0; e.Price = 0; e.Workers = workers;
            e.PeelingDeduction = n.PeelingDeduction; e.OtherDeduction = n.OtherDeduction; e.OtherNote = Text(n.OtherNote, 200, "بيان خصومات أخرى", false);
            e.Notes = Text(n.Notes, 1000, "الملاحظات", false);
            CheckNet(e);
        }
        static void CheckNet(Entry e)
        {
            if (e.Value - e.Deductions < 0 || e.Shares().Any(s => s.Amount < 0))
                throw new ApiError("الخصومات أكبر من قيمة الكشف أو من مستحق أحد العاملين");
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
            if (machines.Any(m => db.Machines.All(x => x.Id != m))) throw new ApiError("رقم ماكينة غير صحيح");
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

        api.MapGet("/catalog", () => store.Read(db => Results.Ok(new
        {
            departments = db.Departments.Select(d => new { d.Id, d.Name, d.Unit, d.Active }),
            machines = db.Machines.Select(m => new { m.Id, m.Name, m.Department, m.Price, m.Active }),
            stages = db.Stages.Select(s => new { s.Id, s.Name, s.Department, s.Price1, s.Price2, s.Active })
        })));
        // Creates a department (no Id) or updates one. Departments are never deleted, only stopped.
        api.MapPost("/departments", (DepartmentInput n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Admin);
            var name = Text(n.Name, 50, "اسم القسم");
            var unit = Text(n.Unit, 20, "وحدة القياس");
            var d = n.Id is null ? null : db.Departments.FirstOrDefault(x => x.Id == n.Id) ?? throw new ApiError("القسم غير موجود", 404);
            if (db.Departments.Any(x => x != d && x.Name == name)) throw new ApiError("اسم القسم مستخدم", 409);
            if (d is null) db.Departments.Add(d = new Department { Id = db.Departments.Max(x => x.Id) + 1 });
            d.Name = name; d.Unit = unit; d.Active = n.Active;
            Store.Log(db, me.Name, "department-saved", null, $"{d.Id} {name} unit={unit} active={d.Active}");
            return Results.Ok(new { d.Id });
        }));
        api.MapPost("/stages", (StageInput n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Admin);
            var name = Text(n.Name, 50, "اسم المرحلة");
            if (db.Departments.All(x => x.Id != n.Department)) throw new ApiError("القسم غير موجود");
            if (n.Price1 <= 0 || n.Price1 > 100_000 || n.Price2 < 0 || n.Price2 > 100_000) throw new ApiError("راجع الأسعار: الدرجة الأولى أكبر من صفر");
            var s = n.Id is null ? null : db.Stages.FirstOrDefault(x => x.Id == n.Id) ?? throw new ApiError("المرحلة غير موجودة", 404);
            if (db.Stages.Any(x => x != s && x.Department == n.Department && x.Name == name)) throw new ApiError("اسم المرحلة مستخدم في هذا القسم", 409);
            if (s is null) db.Stages.Add(s = new ProductionStage { Id = db.Stages.Count == 0 ? 1 : db.Stages.Max(x => x.Id) + 1 });
            var before = $"{s.Name} dept={s.Department} p1={s.Price1} p2={s.Price2} active={s.Active}";
            s.Name = name; s.Department = n.Department; s.Price1 = n.Price1; s.Price2 = n.Price2; s.Active = n.Active;
            Store.Log(db, me.Name, "stage-saved", null, $"{s.Id}: {before} => {s.Name} dept={s.Department} p1={s.Price1} p2={s.Price2} active={s.Active}");
            return Results.Ok(new { s.Id });
        }));
        api.MapPost("/machines", (MachineInput n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Admin);
            var name = Text(n.Name, 50, "اسم الماكينة");
            if (db.Departments.All(x => x.Id != n.Department)) throw new ApiError("القسم غير موجود");
            if (n.Price < 0 || n.Price > 100_000) throw new ApiError("راجع السعر");
            var m = n.Id is null ? null : db.Machines.FirstOrDefault(x => x.Id == n.Id) ?? throw new ApiError("الماكينة غير موجودة", 404);
            if (db.Machines.Any(x => x != m && x.Department == n.Department && x.Name == name)) throw new ApiError("اسم الماكينة مستخدم في هذا القسم", 409);
            if (m is null) db.Machines.Add(m = new Machine { Id = db.Machines.Max(x => x.Id) + 1 });
            var before = $"{m.Name} dept={m.Department} price={m.Price} active={m.Active}";
            m.Name = name; m.Department = n.Department; m.Active = n.Active; // legacy Price is kept untouched (old entries only)
            Store.Log(db, me.Name, "machine-saved", null, $"{m.Id}: {before} => {m.Name} dept={m.Department} price={m.Price} active={m.Active}");
            return Results.Ok(new { m.Id });
        }));

        api.MapGet("/entries", (HttpContext c) => store.Read(db =>
        {
            var me = Me(db, c);
            return Results.Json(db.Entries.Where(e => me.Sees(e.Machine)).OrderByDescending(e => e.Date).Select(e => View(db, e)).ToList());
        }));
        api.MapPost("/entries", (EntryInput n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Recorder, Roles.Admin);
            if (!me.Sees(n.Machine)) throw new ApiError("الماكينة غير مخصصة لك", 403);
            var e = new Entry { Emergency = me.Role == Roles.Admin };
            Fill(db, e, n);
            db.Entries.Add(e);
            Store.Log(db, me.Name, "created", e.Id, (e.Emergency ? "إدخال طارئ بواسطة المدير\n" : "") + string.Join(" | ", Snap(db, e).Where(kv => kv.Value.Length > 0 && kv.Key is "الماكينة" or "الارتكل" or "المرحلة" or "درجة أولى" or "درجة ثانية").Select(kv => $"{kv.Key}: {kv.Value}")) + $" | صافي الكشف: {e.Net:N2}");
            return Results.Ok(new { e.Id });
        }));
        // A draft can be edited by the recorder or the administrator. The administrator can also edit an entry after approval (even after payout);
        // that is recorded with a reason, the pending change request (if any) is cancelled, and the stage is kept.
        api.MapPost("/entries/{id}/edit", (string id, EntryInput n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Recorder, Roles.Admin);
            var e = Active(db, me, id);
            var late = e.Stage != Roles.Recorder;
            if (late && me.Role != Roles.Admin) throw new ApiError("لا يمكن تعديل كشف بعد اعتماد التسجيل", 409);
            if (!me.Sees(n.Machine)) throw new ApiError("الماكينة غير مخصصة لك", 403);
            var reason = late ? Text(n.EditReason, 500, "سبب التعديل بعد الاعتماد") : "";
            var before = Snap(db, e);
            var stageBefore = e.StageText; var paid = e.Payout != PayStatus.None;
            Fill(db, e, n);
            var note = "";
            if (late)
            {
                if (e.Pending() is { } p) { p.Status = "cancelled"; p.Decider = me.Name; p.DecisionUtc = DateTime.UtcNow; p.DecisionReason = "أُلغي بتعديل مدير النظام"; note += "\nأُلغي طلب تعديل كان معلقاً"; }
                e.AdminEdited = true; e.AdminEditedBy = me.Name; e.AdminEditedUtc = DateTime.UtcNow; e.AdminEditReason = reason;
                note = $"\nتعديل من مدير النظام بعد الاعتماد (حالة الكشف: {stageBefore}){(paid ? " — الكشف كان مصروفاً، راجع المبالغ المصروفة" : "")}{note}\nالسبب: {reason}";
            }
            Store.Log(db, me.Name, "edited", e.Id, Diff(before, Snap(db, e)) + note);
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
        // Emergency override: the administrator gives the final approval and skips every remaining stage. Recorded in the entry and the audit log.
        api.MapPost("/entries/{id}/admin-approve", (string id, Note n, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Admin);
            var e = Active(db, me, id);
            if (e.Stage >= Roles.Final) throw new ApiError("الكشف معتمد نهائياً بالفعل", 409);
            var reason = Text(n.Reason, 500, "سبب الاعتماد", false);
            var skipped = string.Join("، ", Enumerable.Range(e.Stage, Roles.Final - e.Stage).Select(s => Roles.Names[s]));
            var cancelled = false;
            if (e.Pending() is { } p) { p.Status = "cancelled"; p.Decider = me.Name; p.DecisionUtc = DateTime.UtcNow; p.DecisionReason = "أُلغي باعتماد مدير النظام"; cancelled = true; }
            e.AdminApproved = true; e.AdminApprovedBy = me.Name; e.AdminApprovedUtc = DateTime.UtcNow; e.AdminSkipped = skipped; e.AdminReason = reason;
            var from = Roles.StageName(e.Stage);
            e.Stage = Roles.Final;
            Store.Log(db, me.Name, "admin-approved", e.Id, $"اعتماد نهائي من مدير النظام ({me.Name}) وتخطي الاعتمادات: {skipped}\nكان الكشف: {from}" + (cancelled ? "\nأُلغي طلب تعديل كان معلقاً" : "") + (reason.Length > 0 ? "\nالسبب: " + reason : ""));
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
            var change = new Change
            {
                Actor = me.Name, Utc = DateTime.UtcNow, OldProduced = e.Produced, OldRejected = e.Rejected,
                OldGrade1 = e.Grade1, OldGrade2 = e.Grade2, Reason = Text(n.Reason, 1000, "سبب التعديل")
            };
            if (e.Version >= 2)
            {
                var g1 = n.Grade1 ?? throw new ApiError("أدخل الدرجة الأولى والثانية");
                var g2 = n.Grade2 ?? throw new ApiError("أدخل الدرجة الأولى والثانية");
                if (g1 < 0 || g2 < 0 || g1 + g2 > 1_000_000 || g1 != decimal.Truncate(g1) || g2 != decimal.Truncate(g2) || g1 + g2 == 0)
                    throw new ApiError("راجع الكميات: أعداد صحيحة لا تقل عن صفر");
                change.NewGrade1 = g1; change.NewGrade2 = g2; change.NewProduced = g1 + g2; change.NewRejected = 0;
            }
            else
            {
                Quantities(n.Produced, n.Rejected);
                change.NewProduced = n.Produced; change.NewRejected = n.Rejected;
            }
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
            if (n.Accept) { e.Produced = p.NewProduced; e.Rejected = p.NewRejected; if (e.Version >= 2) { e.Grade1 = p.NewGrade1; e.Grade2 = p.NewGrade2; } CheckNet(e); }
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
                Store.Log(db, me.Name, "paid", e.Id, $"{e.Net:N2}");
            }
            return Results.Ok(new { count = due.Count, total = due.Sum(e => e.Net) });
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
            Row("القسم", "الماكينة", "التاريخ", "الأسطى", "الارتكل", "النوع", "المرحلة", "درجة أولى", "درجة ثانية", "تسليخ", "تصليح", "ساعات العمل", "العامل", "النسبة", "تأمينات العامل", "المستحق بعد الخصم", "قيمة الكشف", "تسليخ غير مسموح به", "خصومات أخرى", "صافي الكشف", "المرحلة", "الصرف");
            foreach (var e in db.Entries.Where(e => !e.Void && me.Sees(e.Machine) && e.Date >= from && e.Date <= to && (machine is null or 0 || e.Machine == machine)).OrderBy(e => e.Date))
                foreach (var s in e.Shares())
                    Row(db.Departments.FirstOrDefault(d => d.Id == db.Machines.FirstOrDefault(m => m.Id == e.Machine)?.Department)?.Name, db.Machines.FirstOrDefault(m => m.Id == e.Machine)?.Name, e.Date.ToString("yyyy-MM-dd"), e.Master, e.Product, e.Kind, db.Stages.FirstOrDefault(x => x.Id == e.StageId)?.Name, e.Version >= 2 ? e.Grade1 : e.Produced - e.Rejected, e.Version >= 2 ? e.Grade2 : "", e.Version >= 2 ? e.Peeling : "", e.Version >= 2 ? e.Repair : "", e.Version >= 2 ? e.Hours : "", s.Name, s.Percent, s.Insurance, s.Amount, e.Value, e.PeelingDeduction, e.OtherDeduction, e.Net, e.StageText,
                        e.Payout == PayStatus.Paid ? "صرف للأسطى" : e.Payout == PayStatus.Distributed ? "تم التوزيع" : "");
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
            return Results.File(bytes, "text/csv; charset=utf-8", $"report-{from:yyyy-MM-dd}-{to:yyyy-MM-dd}.csv");
        }));

        // ---- backup / restore / Excel bulk entry (administrator only)
        api.MapGet("/backup", (HttpContext c) =>
        {
            store.Write(db => { Store.Log(db, Require(db, c, Roles.Admin).Name, "backup", null, "تنزيل نسخة احتياطية"); return 0; });
            return Results.File(store.BackupZip(), "application/zip", $"injection-backup-{DateTime.Now:yyyyMMdd-HHmm}.zip");
        });
        api.MapPost("/restore", async (HttpContext c) =>
        {
            var me = store.Read(db => Require(db, c, Roles.Admin).Name);
            if (c.Request.ContentLength is null or 0 or > 150_000_000) throw new ApiError("حجم الملف غير مقبول");
            c.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = 150_000_000;
            using var ms = new MemoryStream(); await c.Request.Body.CopyToAsync(ms);
            var count = store.Restore(ms.ToArray(), me);
            return Results.Ok(new { count });
        });
        api.MapGet("/entries/template.xlsx", (HttpContext c) => store.Read(db =>
        {
            Require(db, c, Roles.Admin);
            return Results.File(ExcelEntries.Template(db), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "production-entry-template.xlsx");
        }));
        api.MapPost("/import/excel", async (string? mode, HttpContext c) =>
        {
            store.Read(db => Require(db, c, Roles.Admin));
            if (c.Request.ContentLength is null or 0 or > 10_000_000) throw new ApiError("حجم ملف Excel غير مقبول (حتى 10 ميجابايت)");
            using var ms = new MemoryStream(); await c.Request.Body.CopyToAsync(ms);
            var bytes = ms.ToArray();
            if (!bytes.AsSpan().StartsWith("PK"u8)) throw new ApiError("الملف ليس بصيغة Excel الحديثة (.xlsx)");
            mode ??= "approved_paid";
            if (mode is not ("draft" or "approved_paid" or "approved_unpaid")) throw new ApiError("حالة الاستيراد غير معروفة");
            List<(int Row, Dictionary<string, Xlsx.Cell> Cells)> rows;
            try { rows = ExcelEntries.Read(bytes); }
            catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException or KeyNotFoundException or InvalidOperationException) { throw new ApiError("تعذر قراءة ملف Excel. احفظه بصيغة .xlsx من القالب وأعد المحاولة"); }
            return store.Write(db =>
            {
                var me = Require(db, c, Roles.Admin);
                var errors = new List<string>(); var added = 0;
                foreach (var (row, x) in rows)
                {
                    try
                    {
                        string S(string h) => x.TryGetValue(h, out var cell) ? cell.Text : "";
                        decimal N(string h) => ExcelEntries.Number(x, h) ?? 0;
                        var machineName = S("الماكينة"); var dept = S("القسم (اختياري)");
                        var found = db.Machines.Where(m => m.Name == machineName && (dept == "" || db.Departments.FirstOrDefault(d => d.Id == m.Department)?.Name == dept)).ToList();
                        if (found.Count == 0) throw new ApiError($"الماكينة «{machineName}» غير موجودة (راجع ورقة القوائم)");
                        if (found.Count > 1) throw new ApiError($"اسم الماكينة «{machineName}» مكرر في أكثر من قسم، اكتب القسم");
                        var machine = found[0];
                        var stage = db.Stages.FirstOrDefault(st => st.Department == machine.Department && st.Name == S("المرحلة") && st.Active)
                            ?? throw new ApiError($"المرحلة «{S("المرحلة")}» غير موجودة في قسم هذه الماكينة");
                        var pct = new List<(string Name, decimal Percent, decimal Ins)>();
                        for (var i = 1; i <= ExcelEntries.MaxWorkers; i++)
                        {
                            var name = S($"عامل {i}");
                            var p = ExcelEntries.Number(x, $"نسبة {i} %"); var ins = N($"تأمينات {i}");
                            if (name == "" && p is null && ins == 0) continue;
                            if (name == "") throw new ApiError($"اكتب اسم العامل {i}");
                            pct.Add((name, p ?? 0, ins));
                        }
                        if (pct.Count == 1 && pct[0].Percent == 0) pct[0] = (pct[0].Name, 100, pct[0].Ins);
                        if (pct.Count > 0 && pct.Sum(w => w.Percent) is > 0 and <= 1.0001m) pct = pct.Select(w => (w.Name, w.Percent * 100, w.Ins)).ToList(); // cells formatted as percentages hold 0.4 for 40%
                        var master = S("أسطى الماكينة");
                        var workers = pct.Count == 0 ? new List<Worker> { new(master, 100) } : pct.Select(w => new Worker(w.Name, w.Percent, w.Ins)).ToList();
                        var input = new EntryInput(machine.Id, ExcelEntries.Date(x), S("الارتكل"), null, 0, 0, workers, S("ملاحظات"), S("النوع"), master, stage.Id,
                            N("درجة أولى"), N("درجة ثانية"), N("تسليخ"), N("تصليح"), N("ساعات العمل"), N("تسليخ غير مسموح به (خصم)"), N("خصومات أخرى"), S("بيان الخصومات الأخرى"));
                        var e = new Entry();
                        Fill(db, e, input);
                        var p1 = ExcelEntries.Number(x, "سعر الدرجة الأولى (اختياري)"); var p2 = ExcelEntries.Number(x, "سعر الدرجة الثانية (اختياري)");
                        if (p1 is not null && (p1 <= 0 || p1 > 100_000) || p2 is not null && (p2 < 0 || p2 > 100_000)) throw new ApiError("راجع سعر الدرجة (الأولى أكبر من صفر)");
                        if (p1 is not null) e.Price1 = p1.Value;
                        if (p2 is not null) e.Price2 = p2.Value;
                        CheckNet(e);
                        if (mode != "draft")
                        {
                            e.Stage = Roles.Final; e.AdminApproved = true; e.AdminApprovedBy = me.Name; e.AdminApprovedUtc = DateTime.UtcNow;
                            e.AdminSkipped = "كل مراحل الاعتماد (كشف مستورد من Excel)"; e.AdminReason = "استيراد من ملف Excel";
                            if (mode == "approved_paid") e.Payout = PayStatus.Distributed;
                        }
                        db.Entries.Add(e); added++;
                        Store.Log(db, me.Name, "created", e.Id, $"استيراد من ملف Excel (الصف {row}) — " + (mode == "draft" ? "مسودة" : mode == "approved_paid" ? "معتمد ومصروف" : "معتمد بانتظار الصرف") + $" | صافي الكشف: {e.Net:N2}");
                    }
                    catch (ApiError ex) { errors.Add($"الصف {row}: {ex.Message}"); }
                }
                if (errors.Count > 0)
                    throw new ApiError("لم يُستورد أي شيء. صحح الأخطاء التالية ثم أعد رفع الملف:\n" + string.Join("\n", errors.Take(30)) + (errors.Count > 30 ? $"\n... و{errors.Count - 30} خطأ آخر" : ""));
                Store.Log(db, me.Name, "excel-imported", null, $"{added} كشف من ملف Excel");
                return Results.Ok(new { added });
            });
        });

        // One-time migration of the old Windows program's data.json.
        api.MapPost("/import/windows", (JsonElement old, HttpContext c) => store.Write(db =>
        {
            var me = Require(db, c, Roles.Admin);
            int added = 0, skipped = 0;
            try
            {
                var prices = old.GetProperty("Prices").EnumerateArray().Select(x => x.GetDecimal()).ToArray();
                for (var i = 0; i < Math.Min(5, prices.Length); i++)
                    if (db.Machines.FirstOrDefault(m => m.Id == i + 1) is { Price: 0 } mp && prices[i] > 0) mp.Price = prices[i];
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
                    if (db.Machines.All(m => m.Id != e.Machine)) throw new ApiError("رقم ماكينة غير صحيح في الملف");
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
