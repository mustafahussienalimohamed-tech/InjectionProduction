using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Injection;

// Minimal .xlsx reader/writer built on System.IO.Compression (no third-party packages).
public static class Xlsx
{
    static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public record Cell(string Text, bool Numeric);

    // ---------- writer ----------
    // Cell values: string, decimal/int/double (number), null (empty). Style ids: 0 normal, 1 date, 2 header, 3 wrapped text.
    public record Sheet(string Name, List<object?[]> Rows, double[]? Widths = null, int[]? ColumnStyles = null, bool HeaderRow = false);

    public static byte[] Write(IEnumerable<Sheet> sheets)
    {
        var list = sheets.ToList();
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Add(string name, string xml) { using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)); w.Write(xml); }
            Add("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>"
                + string.Concat(list.Select((_, i) => $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) + "</Types>");
            Add("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Add("xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"" + Main + "\" xmlns:r=\"" + Rel + "\"><sheets>"
                + string.Concat(list.Select((s, i) => $"<sheet name=\"{Esc(s.Name)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>");
            Add("xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + string.Concat(list.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>"))
                + $"<Relationship Id=\"rId{list.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
            Add("xl/styles.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"" + Main + "\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font></fonts>"
                + "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF1D3557\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>"
                + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
                + "<cellXfs count=\"4\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"14\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>"
                + "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\" wrapText=\"1\"/></xf>"
                + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf></cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");
            for (var i = 0; i < list.Count; i++)
            {
                var s = list[i];
                var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"" + Main + "\"><sheetViews><sheetView rightToLeft=\"1\" workbookViewId=\"0\"" + (i == 0 ? " tabSelected=\"1\"" : "") + ">"
                    + (s.HeaderRow ? "<pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/>" : "") + "</sheetView></sheetViews><sheetFormatPr defaultRowHeight=\"15\"/>");
                if (s.Widths is not null)
                {
                    sb.Append("<cols>");
                    for (var c = 0; c < s.Widths.Length; c++)
                        sb.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{s.Widths[c].ToString(System.Globalization.CultureInfo.InvariantCulture)}\" customWidth=\"1\"" + (s.ColumnStyles is not null && s.ColumnStyles[c] > 0 ? $" style=\"{s.ColumnStyles[c]}\"" : "") + "/>");
                    sb.Append("</cols>");
                }
                sb.Append("<sheetData>");
                for (var r = 0; r < s.Rows.Count; r++)
                {
                    sb.Append($"<row r=\"{r + 1}\"" + (s.HeaderRow && r == 0 ? " ht=\"32\" customHeight=\"1\"" : "") + ">");
                    for (var c = 0; c < s.Rows[r].Length; c++)
                    {
                        var v = s.Rows[r][c]; if (v is null) continue;
                        var at = $"{Col(c)}{r + 1}";
                        var style = s.HeaderRow && r == 0 ? 2 : s.ColumnStyles is not null && c < s.ColumnStyles.Length ? s.ColumnStyles[c] : 0;
                        var st = style > 0 ? $" s=\"{style}\"" : "";
                        if (v is string str) sb.Append($"<c r=\"{at}\"{st} t=\"inlineStr\"><is><t xml:space=\"preserve\">{Esc(str)}</t></is></c>");
                        else sb.Append($"<c r=\"{at}\"{st}><v>{Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)}</v></c>");
                    }
                    sb.Append("</row>");
                }
                sb.Append("</sheetData></worksheet>");
                Add($"xl/worksheets/sheet{i + 1}.xml", sb.ToString());
            }
        }
        return ms.ToArray();
    }

    static string Esc(string s) => new string(s.Where(ch => ch == '\t' || ch == '\n' || ch == '\r' || ch >= ' ').ToArray()).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
    static string Col(int i) { var s = ""; for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s; return s; }
    static int ColIndex(string reference) { var n = 0; foreach (var ch in reference.TakeWhile(char.IsLetter)) n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1); return n - 1; }

    // ---------- reader ----------
    // Reads the sheet called `preferred` (or the first sheet). Row 0 is the first spreadsheet row.
    public static List<Dictionary<int, Cell>> Read(byte[] file, string preferred)
    {
        using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        XDocument Load(string name)
        {
            var entry = zip.GetEntry(name) ?? throw new InvalidDataException("ملف Excel غير صالح");
            if (entry.Length > 40_000_000) throw new InvalidDataException("ملف Excel كبير جداً");
            using var s = entry.Open(); return XDocument.Load(s);
        }
        var book = Load("xl/workbook.xml");
        var rels = Load("xl/_rels/workbook.xml.rels").Root!.Elements().ToDictionary(e => (string)e.Attribute("Id")!, e => (string)e.Attribute("Target")!);
        var sheets = book.Root!.Element(Main + "sheets")!.Elements(Main + "sheet").ToList();
        var chosen = sheets.FirstOrDefault(s => (string?)s.Attribute("name") == preferred) ?? sheets.First();
        var target = rels[(string)chosen.Attribute(Rel + "id")!].TrimStart('/');
        var path = target.StartsWith("xl/") ? target : "xl/" + target;
        var strings = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is not null)
            strings = Load("xl/sharedStrings.xml").Root!.Elements(Main + "si").Select(si => string.Concat(si.Descendants(Main + "t").Select(t => t.Value))).ToList();
        var rows = new List<Dictionary<int, Cell>>();
        foreach (var row in Load(path).Root!.Element(Main + "sheetData")!.Elements(Main + "row"))
        {
            var index = (int?)row.Attribute("r") ?? rows.Count + 1;
            while (rows.Count < index - 1) rows.Add(new());
            var cells = new Dictionary<int, Cell>(); var auto = 0;
            foreach (var c in row.Elements(Main + "c"))
            {
                var col = c.Attribute("r") is { } r ? ColIndex(r.Value) : auto; auto = col + 1;
                var type = (string?)c.Attribute("t");
                var v = c.Element(Main + "v")?.Value;
                string? text = type switch
                {
                    "s" => v is not null && int.TryParse(v, out var si) && si < strings.Count ? strings[si] : null,
                    "inlineStr" => string.Concat(c.Descendants(Main + "t").Select(t => t.Value)),
                    "b" => v == "1" ? "TRUE" : "FALSE",
                    _ => v,
                };
                if (!string.IsNullOrWhiteSpace(text)) cells[col] = new Cell(text.Trim(), type is null or "n");
            }
            rows.Add(cells);
        }
        return rows;
    }
}
