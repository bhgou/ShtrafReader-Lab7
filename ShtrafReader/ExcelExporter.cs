using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace ShtrafReader;

/// <summary>Минимальная книга Office Open XML. Excel на компьютере не требуется.</summary>
public static class ExcelExporter
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
    public static void Export(string path, IReadOnlyList<FineEntry> entries)
    {
	if (string.IsNullOrWhiteSpace(path))
        throw new ArgumentException("Укажите путь к Excel-файлу.", nameof(path));
	
	if (entries == null)
        throw new ArgumentNullException(nameof(entries), "Не передан список штрафов.");
	
	if (!Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException("Укажите файл с расширением .xlsx.", nameof(path));

        if (entries.Count == 0) throw new ArgumentException("Нет штрафов для выгрузки.");
        
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".{Guid.NewGuid():N}.xlsx");
        try
        {
            using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                XNamespace c = "http://schemas.openxmlformats.org/package/2006/content-types";
                Write(archive, "[Content_Types].xml", new XElement(c + "Types",
                    new XElement(c + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                    new XElement(c + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                    Content("/xl/workbook.xml", "sheet.main"), Content("/xl/worksheets/sheet1.xml", "worksheet"), Content("/xl/styles.xml", "styles")));
                XElement Content(string part, string kind) => new(c + "Override", new XAttribute("PartName", part),
                    new XAttribute("ContentType", $"application/vnd.openxmlformats-officedocument.spreadsheetml.{kind}+xml"));
                Write(archive, "_rels/.rels", new XElement(P + "Relationships", Rel("rId1", "officeDocument", "xl/workbook.xml")));
                Write(archive, "xl/_rels/workbook.xml.rels", new XElement(P + "Relationships",
                    Rel("rId1", "worksheet", "worksheets/sheet1.xml"), Rel("rId2", "styles", "styles.xml")));
                Write(archive, "xl/workbook.xml", new XElement(S + "workbook", new XAttribute(XNamespace.Xmlns + "r", R),
                    new XElement(S + "sheets", new XElement(S + "sheet", new XAttribute("name", "Штрафы"), new XAttribute("sheetId", 1), new XAttribute(R + "id", "rId1")))));
                Write(archive, "xl/styles.xml", XElement.Parse("""
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <numFmts count="2"><numFmt numFmtId="164" formatCode="dd.mm.yyyy"/><numFmt numFmtId="165" formatCode="#,##0.00"/></numFmts>
                  <fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Calibri"/></font></fonts>
                  <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FF18344D"/><bgColor indexed="64"/></patternFill></fill></fills>
                  <borders count="1"><border/></borders>
                  <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                  <cellXfs count="4">
                    <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
                    <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"><alignment vertical="center"/></xf>
                    <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
                    <xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
                  </cellXfs>
                  <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
                </styleSheet>
                """));
                string[] headers = ["№", "Постановление", "Госномер", "ФИО", "Дата нарушения", "Сумма, руб.", "Файл PDF", "Страница", "Оплачено"];
                var data = new XElement(S + "sheetData");
                data.Add(new XElement(S + "row", new XAttribute("r", 1), new XAttribute("ht", 28), new XAttribute("customHeight", 1),
                    headers.Select((h, i) => TextCell($"{(char)('A' + i)}1", h, 1))));
                decimal total = 0;
                for (var i = 0; i < entries.Count; i++)
                {
                    var e = entries[i]; var n = i + 2;
                    total += e.Amount ?? 0;
                    data.Add(new XElement(S + "row", new XAttribute("r", n),
                        NumberCell($"A{n}", i + 1), TextCell($"B{n}", e.FineNumber), TextCell($"C{n}", e.VehicleNumber), TextCell($"D{n}", e.Owner),
                        e.Date is { } date ? NumberCell($"E{n}", (decimal)date.ToOADate(), 2) : TextCell($"E{n}", ""),
                        e.Amount is { } amount ? NumberCell($"F{n}", amount, 3) : TextCell($"F{n}", ""), TextCell($"G{n}", e.FileName), NumberCell($"H{n}", e.PageNumber), TextCell($"I{n}", e.IsPaid ? "Да" : "Нет")));
                }
                var totalRow = entries.Count + 3;
                data.Add(new XElement(S + "row", new XAttribute("r", totalRow), TextCell($"E{totalRow}", "Итого"),
                    new XElement(S + "c", new XAttribute("r", $"F{totalRow}"), new XAttribute("s", 3),
                        new XElement(S + "f", $"SUM(F2:F{entries.Count + 1})"),
                        new XElement(S + "v", total.ToString(CultureInfo.InvariantCulture)))));
                double[] widths = [7, 28, 15, 38, 24, 19, 28, 12, 15];
                Write(archive, "xl/worksheets/sheet1.xml", new XElement(S + "worksheet",
                    new XElement(S + "sheetViews", new XElement(S + "sheetView", new XAttribute("workbookViewId", 0),
                        new XElement(S + "pane", new XAttribute("ySplit", 1), new XAttribute("topLeftCell", "A2"), new XAttribute("activePane", "bottomLeft"), new XAttribute("state", "frozen")))),
                    new XElement(S + "cols", widths.Select((w, i) => new XElement(S + "col", new XAttribute("min", i + 1), new XAttribute("max", i + 1), new XAttribute("width", w), new XAttribute("customWidth", 1)))),
                    data, new XElement(S + "autoFilter", new XAttribute("ref", $"A1:I{entries.Count + 1}"))));
            }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private static XElement Rel(string id, string type, string target) => new(P + "Relationship", new XAttribute("Id", id), new XAttribute("Type", R.NamespaceName + "/" + type), new XAttribute("Target", target));
    private static XElement TextCell(string cell, string value, int style = 0) => new(S + "c", new XAttribute("r", cell), new XAttribute("t", "inlineStr"), new XAttribute("s", style), new XElement(S + "is", new XElement(S + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), value)));
    private static XElement NumberCell(string cell, decimal value, int style = 0) => new(S + "c", new XAttribute("r", cell), new XAttribute("s", style), new XElement(S + "v", value.ToString(CultureInfo.InvariantCulture)));
    private static void Write(ZipArchive zip, string name, XElement content)
    {
        using var stream = zip.CreateEntry(name).Open();
        new XDocument(new XDeclaration("1.0", "utf-8", "yes"), content).Save(stream);
    }
}



