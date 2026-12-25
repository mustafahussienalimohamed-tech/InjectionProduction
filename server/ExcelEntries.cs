using System.Globalization;

namespace Injection;

// Excel template and parser for bulk entry of production sheets (one row per sheet; up to five workers per row).
public static class ExcelEntries
{
    public const int MaxWorkers = 5;
    public static readonly string[] Head = new[] { "التاريخ", "القسم (اختياري)", "الماكينة", "أسطى الماكينة", "الارتكل", "النوع", "المرحلة", "درجة أولى", "درجة ثانية", "تسليخ", "تصليح", "ساعات العمل",
        "سعر الدرجة الأولى (اختياري)", "سعر الدرجة الثانية (اختياري)", "تسليخ غير مسموح به (خصم)", "خصومات أخرى", "بيان الخصومات الأخرى" }
        .Concat(Enumerable.Range(1, MaxWorkers).SelectMany(i => new[] { $"عامل {i}", $"نسبة {i} %", $"تأمينات {i}" })).Append("ملاحظات").ToArray();
    public static readonly string[] Required = { "التاريخ", "الماكينة", "أسطى الماكينة", "الارتكل", "النوع", "المرحلة", "درجة أولى", "ساعات العمل" };

    public static byte[] Template(Database db)
    {
        var widths = Head.Select(h => Math.Max(11, h.Length * 1.3 + 2)).ToArray();
        var styles = new int[Head.Length]; styles[0] = 1;
        var entries = new Xlsx.Sheet("الكشوف", new List<object?[]> { Head.Cast<object?>().ToArray() }, widths, styles, true);
        var help = new[]
        {
            "طريقة التعبئة (اقرأ قبل الرفع)",
            "1) املأ ورقة «الكشوف»: كل صف = كشف إنتاج واحد (ماكينة + يوم + أسطى + ارتكل + نوع + مرحلة). لا تغيّر أسماء الأعمدة ولا تحذف أي عمود.",
            "2) التاريخ: اكتبه كتاريخ عادي في Excel (مثل 2026/12/20) أو نصاً بصيغة يوم/شهر/سنة.",
            "3) الماكينة والمرحلة: اكتب الاسم تماماً كما هو في ورقة «القوائم». لو اسم الماكينة مكرر في أكثر من قسم اكتب القسم في العمود الثاني.",
            "4) درجة أولى / درجة ثانية / تسليخ / تصليح: أعداد صحيحة. ساعات العمل: رقم بين 0.5 و24.",
            "5) سعر الدرجة الأولى والثانية اختياريان: لو تركتهما فارغين يُحسب الكشف بسعر المرحلة الحالي، ولو كتبتهما يُستخدما لهذا الصف فقط (مفيد للبيانات القديمة بأسعار مختلفة).",
            "6) الخصومات بالجنيه (خانتان عشريتان كحد أقصى): تسليخ غير مسموح به، خصومات أخرى، وتأمينات لكل عامل مؤمن عليه.",
            "7) العاملون: حتى 5 عمال في الصف (الاسم + النسبة % + التأمينات). مجموع النسب لازم 100. لو تركت العاملين فارغين تُسجَّل نسبة 100% باسم الأسطى.",
            "8) عند الرفع، لو في أي صف خطأ لا يُستورد أي شيء ويظهر لك رقم الصف والخطأ، فصححه وأعد رفع الملف.",
            "9) الصفوف الفارغة تماماً تُتجاهل. لا تضف صفوفاً فوق صف العناوين.",
        };
        var guide = new Xlsx.Sheet("تعليمات", help.Select(t => (object?[])new object?[] { t }).ToList(), new[] { 130.0 }, new[] { 3 });
        var lists = new List<object?[]> { new object?[] { "القسم", "الماكينة", null, "القسم", "المرحلة", "سعر الدرجة الأولى", "سعر الدرجة الثانية" } };
        var machines = db.Machines.Where(m => m.Active).Select(m => (object?[])new object?[] { db.Departments.FirstOrDefault(d => d.Id == m.Department)?.Name, m.Name }).ToList();
        var stages = db.Stages.Where(s => s.Active).Select(s => new object?[] { db.Departments.FirstOrDefault(d => d.Id == s.Department)?.Name, s.Name, s.Price1, s.Price2 }).ToList();
        for (var i = 0; i < Math.Max(machines.Count, stages.Count); i++)
        {
            var m = i < machines.Count ? machines[i] : new object?[2]; var s = i < stages.Count ? stages[i] : new object?[4];
            lists.Add(new[] { m[0], m[1], null, s[0], s[1], s[2], s[3] });
        }
        return Xlsx.Write(new[] { entries, guide, new Xlsx.Sheet("القوائم", lists, new[] { 18.0, 22, 4, 18, 22, 18, 18 }, null, true) });
    }

    // Returns the data rows keyed by header text; `row` is the spreadsheet row number.
    public static List<(int Row, Dictionary<string, Xlsx.Cell> Cells)> Read(byte[] file)
    {
        var rows = Xlsx.Read(file, "الكشوف");
        var headerAt = rows.FindIndex(r => r.Values.Any(c => c.Text == "التاريخ") && r.Values.Any(c => c.Text == "الماكينة"));
        if (headerAt < 0) throw new ApiError("لم أجد صف العناوين (التاريخ، الماكينة، ...). استخدم القالب المنزَّل من البرنامج.");
        var header = rows[headerAt].ToDictionary(kv => kv.Key, kv => kv.Value.Text);
        var missing = Required.Where(h => !header.ContainsValue(h)).ToList();
        if (missing.Count > 0) throw new ApiError("أعمدة ناقصة في الملف: " + string.Join("، ", missing));
        var result = new List<(int, Dictionary<string, Xlsx.Cell>)>();
        for (var i = headerAt + 1; i < rows.Count; i++)
        {
            var cells = rows[i].Where(kv => header.ContainsKey(kv.Key)).ToDictionary(kv => header[kv.Key], kv => kv.Value);
            if (cells.Count > 0) result.Add((i + 1, cells));
        }
        if (result.Count == 0) throw new ApiError("الملف لا يحتوي على أي صفوف بيانات");
        if (result.Count > 3000) throw new ApiError("الحد الأقصى 3000 صف في الملف الواحد");
        return result;
    }

    public static string Digits(string s) => new string(s.Select(ch => ch is >= '\u0660' and <= '\u0669' ? (char)('0' + ch - '\u0660') : ch is >= '\u06F0' and <= '\u06F9' ? (char)('0' + ch - '\u06F0') : ch == '\u066B' ? '.' : ch).ToArray());

    public static decimal? Number(Dictionary<string, Xlsx.Cell> x, string header)
    {
        if (!x.TryGetValue(header, out var c)) return null;
        var t = Digits(c.Text).Replace(",", "").Replace("\u066C", "").Replace("%", "").Trim();
        if (decimal.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return v;
        throw new ApiError($"القيمة «{c.Text}» في عمود «{header}» ليست رقماً");
    }

    public static DateOnly Date(Dictionary<string, Xlsx.Cell> x)
    {
        if (!x.TryGetValue("التاريخ", out var c)) throw new ApiError("التاريخ مطلوب");
        var t = Digits(c.Text);
        if (c.Numeric && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 20000 and < 80000) return DateOnly.FromDateTime(DateTime.FromOADate(serial));
        if (DateOnly.TryParseExact(t.Replace('.', '/').Replace('-', '/'), new[] { "yyyy/M/d", "d/M/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        throw new ApiError($"التاريخ «{c.Text}» غير مفهوم. اكتبه يوم/شهر/سنة أو كتاريخ عادي في Excel");
    }
}
