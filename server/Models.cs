namespace Injection;

// Roles. An entry's Stage is the role whose approval it is waiting for.
public static class Roles
{
    public const int Admin = 0, Recorder = 1, Master = 2, Engineer = 3, Costing = 4, Payroll = 5, Hr = 6, Audit = 7;
    public const int Final = 8; // stage value of a fully approved entry
    public static readonly string[] Names = { "مدير النظام", "مشرف التسجيل", "أسطى الماكينة", "مهندس الإنتاج", "التكاليف", "رئيس المرتبات", "مدير الموارد البشرية", "المراجعة الداخلية" };
    public static string StageName(int stage) => stage >= Final ? "معتمد نهائياً" : "بانتظار " + Names[stage];
}

public static class PayStatus { public const string None = "", Paid = "paid", Distributed = "distributed"; }

public record Worker(string Name, decimal Percent, decimal Insurance = 0); // Insurance: تأمينات deducted from this worker's share (EGP)

public class User
{
    public string Name { get; set; } = "";
    public string Hash { get; set; } = "";
    public int Role { get; set; }
    public bool Disabled { get; set; }
    public List<int> Machines { get; set; } = new(); // empty = all machines
    public string Stamp { get; set; } = Guid.NewGuid().ToString("N"); // changes revoke sessions
    public bool Sees(int machine) => Machines.Count == 0 || Machines.Contains(machine);
}

public class Change
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Actor { get; set; } = "";
    public DateTime Utc { get; set; }
    public decimal OldProduced { get; set; }
    public decimal OldRejected { get; set; }
    public decimal NewProduced { get; set; }
    public decimal NewRejected { get; set; }
    public decimal OldGrade1 { get; set; }
    public decimal OldGrade2 { get; set; }
    public decimal NewGrade1 { get; set; }
    public decimal NewGrade2 { get; set; }
    public string Reason { get; set; } = "";
    public string? AttachmentId { get; set; }
    public string Status { get; set; } = "pending"; // pending | accepted | rejected | cancelled
    public string? Decider { get; set; }
    public DateTime? DecisionUtc { get; set; }
    public string? DecisionReason { get; set; }
}

public class Entry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int Machine { get; set; }
    public DateOnly Date { get; set; }
    public string Product { get; set; } = ""; // the model name
    public string Kind { get; set; } = "";    // the model's type
    public string Shift { get; set; } = "";
    public decimal Produced { get; set; } // pairs (جوز)
    public decimal Rejected { get; set; }
    public decimal Price { get; set; }    // legacy (version 0/1): price per pair, frozen when the entry is created
    // Version 2 entries are paid by grade: first x Price1 + second x Price2 (prices of the production stage, frozen at creation).
    // Third grade is waste and is not entered. Produced = Grade1 + Grade2 and Rejected = 0, so totals of accepted output keep working.
    public int Version { get; set; }
    public string Master { get; set; } = "";
    public int StageId { get; set; }
    public decimal Grade1 { get; set; }
    public decimal Grade2 { get; set; }
    public decimal Price1 { get; set; }
    public decimal Price2 { get; set; }
    public decimal Peeling { get; set; }  // تسليخ: recorded only
    public decimal Repair { get; set; }   // تصليح: recorded only
    public decimal Hours { get; set; }
    public decimal PeelingDeduction { get; set; } // تسليخ غير مسموح به: amount (EGP) deducted from the total
    public decimal OtherDeduction { get; set; }   // خصومات أخرى (EGP)
    public string OtherNote { get; set; } = "";
    public List<Worker> Workers { get; set; } = new();
    public string Notes { get; set; } = "";
    public int Stage { get; set; } = 1;
    public bool Void { get; set; }
    public bool AdminApproved { get; set; }      // final approval given directly by the administrator, skipping the remaining stages
    public string AdminApprovedBy { get; set; } = "";
    public DateTime? AdminApprovedUtc { get; set; }
    public string AdminSkipped { get; set; } = ""; // names of the stages that were skipped
    public string AdminReason { get; set; } = "";
    public bool AdminEdited { get; set; }          // edited by the administrator after the entry had left the recording stage
    public string AdminEditedBy { get; set; } = "";
    public DateTime? AdminEditedUtc { get; set; }
    public string AdminEditReason { get; set; } = "";
    public string StageText => Void ? "ملغى" : AdminApproved && Stage >= Roles.Final ? "معتمد نهائياً من مدير النظام" : Roles.StageName(Stage);
    public bool Emergency { get; set; } // entered by the administrator while the normal flow was unavailable
    public string Payout { get; set; } = PayStatus.None;
    public string? ProofId { get; set; }
    public List<Change> Changes { get; set; } = new();
    public Change? Pending() => Changes.FirstOrDefault(c => c.Status == "pending");
    public decimal Value => Math.Round(Version >= 2 ? Grade1 * Price1 + Grade2 * Price2 : (Produced - Rejected) * Price, 2, MidpointRounding.AwayFromZero);

    public decimal Deductions => PeelingDeduction + OtherDeduction;
    public decimal Insurance => Workers.Sum(w => w.Insurance);
    // What the machine master actually receives: gross value minus all deductions.
    public decimal Net => Value - Deductions - Insurance;

    // Largest-remainder split in piasters of (Value - deductions) by percent, then each worker's insurance is taken from his own share,
    // so worker amounts always add up to Net exactly.
    public List<Share> Shares()
    {
        var total = (long)Math.Round((Value - Deductions) * 100);
        var raw = Workers.Select((w, i) => (w, i, exact: total * w.Percent / 100m)).ToList();
        var cents = raw.Select(r => (long)Math.Floor(r.exact)).ToArray();
        var left = total - cents.Sum();
        foreach (var r in raw.OrderByDescending(r => r.exact - Math.Floor(r.exact)).ThenBy(r => r.i))
        {
            if (left-- <= 0) break;
            cents[r.i]++;
        }
        return Workers.Select((w, i) => new Share(w.Name, w.Percent, cents[i] / 100m - w.Insurance, w.Insurance)).ToList();
    }
}

public record Share(string Name, decimal Percent, decimal Amount, decimal Insurance = 0);

public class Attachment
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string EntryId { get; set; } = "";
}

public class AuditEvent
{
    public DateTime Utc { get; set; }
    public string Actor { get; set; } = "";
    public string Action { get; set; } = "";
    public string? EntryId { get; set; }
    public string Detail { get; set; } = "";
    public string Hash { get; set; } = ""; // chained over the previous event
}

public class Department
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "جوز"; // what the department's output is counted in
    public bool Active { get; set; } = true;
}

// A production stage (e.g. men / women) carries the prices of its department's grades.
public class ProductionStage
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Department { get; set; }
    public decimal Price1 { get; set; }
    public decimal Price2 { get; set; }
    public bool Active { get; set; } = true;
}

public class Machine
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Department { get; set; }
    public decimal Price { get; set; } // current price per unit; each entry freezes its own copy
    public bool Active { get; set; } = true;
}

public class Database
{
    public List<Department> Departments { get; set; } = new();
    public List<Machine> Machines { get; set; } = new();
    public List<ProductionStage> Stages { get; set; } = new();
    public List<User> Users { get; set; } = new();
    public decimal[] Prices { get; set; } = new decimal[5]; // legacy: migrated into Machines on first start
    public List<Entry> Entries { get; set; } = new();
    public List<Attachment> Attachments { get; set; } = new();
    public List<AuditEvent> Audit { get; set; } = new();
}
