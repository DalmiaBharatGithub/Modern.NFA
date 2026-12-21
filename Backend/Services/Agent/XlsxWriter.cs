using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace NFA.Api.Services.Agent;

/// <summary>
/// Minimal Office Open XML (.xlsx) writer – one sheet, bold frozen header, auto filter, date and number formats.
/// Uses only System.IO.Compression (no third-party package). Text cells are inline strings; values that start with
/// = + - @ are written as text, so a spreadsheet formula can never be injected from NFA data.
/// </summary>
public static class XlsxWriter
{
    public static byte[] Write(string sheetName, IReadOnlyList<string> headers, IReadOnlyList<double> widths, IEnumerable<object?[]> rows, string? title = null)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Entry(zip, "[Content_Types].xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
                "</Types>");
            Entry(zip, "_rels/.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                "</Relationships>");
            Entry(zip, "xl/workbook.xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                $"<sheets><sheet name=\"{Esc(SheetName(sheetName))}\" sheetId=\"1\" r:id=\"rId1\"/></sheets>" +
                "<definedNames><definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"0\" hidden=\"1\">" +
                $"'{Esc(SheetName(sheetName))}'!$A${HeaderRow(title)}:${Col(headers.Count - 1)}${HeaderRow(title)}</definedName></definedNames>" +
                "</workbook>");
            Entry(zip, "xl/_rels/workbook.xml.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
                "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
                "</Relationships>");
            // Styles: 0 default, 1 header (bold, blue fill, white text, border), 2 date dd-mmm-yyyy, 3 number #,##0.00, 4 title (bold 13pt)
            Entry(zip, "xl/styles.xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                "<numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"dd\\-mmm\\-yyyy\"/></numFmts>" +
                "<fonts count=\"3\"><font><sz val=\"10\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"13\"/><color rgb=\"FF1E5D92\"/><name val=\"Calibri\"/></font></fonts>" +
                "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF1E5D92\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>" +
                "<borders count=\"2\"><border><left/><right/><top/><bottom/><diagonal/></border><border><left style=\"thin\"><color rgb=\"FFCBD4DD\"/></left><right style=\"thin\"><color rgb=\"FFCBD4DD\"/></right><top style=\"thin\"><color rgb=\"FFCBD4DD\"/></top><bottom style=\"thin\"><color rgb=\"FFCBD4DD\"/></bottom><diagonal/></border></borders>" +
                "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                "<cellXfs count=\"5\">" +
                "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
                "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"/>" +
                "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
                "<xf numFmtId=\"4\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
                "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
                "</cellXfs></styleSheet>");

            var sheet = zip.CreateEntry("xl/worksheets/sheet1.xml", CompressionLevel.Optimal);
            using var w = new StreamWriter(sheet.Open(), new UTF8Encoding(false));
            var headerRow = HeaderRow(title);
            w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            w.Write("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            w.Write($"<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"{headerRow}\" topLeftCell=\"A{headerRow + 1}\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
            w.Write("<cols>");
            for (var i = 0; i < headers.Count; i++)
                w.Write($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{(i < widths.Count ? widths[i] : 14).ToString(CultureInfo.InvariantCulture)}\" customWidth=\"1\"/>");
            w.Write("</cols><sheetData>");
            var rowNo = 0;
            if (title is not null)
            {
                rowNo++;
                w.Write($"<row r=\"{rowNo}\"><c r=\"A{rowNo}\" t=\"inlineStr\" s=\"4\"><is><t xml:space=\"preserve\">{Esc(Clean(title))}</t></is></c></row>");
                rowNo++;
            }
            rowNo++;
            w.Write($"<row r=\"{rowNo}\">");
            for (var i = 0; i < headers.Count; i++) w.Write(TextCell(i, rowNo, headers[i], 1));
            w.Write("</row>");
            var last = rowNo;
            foreach (var row in rows)
            {
                rowNo++; last = rowNo;
                w.Write($"<row r=\"{rowNo}\">");
                for (var i = 0; i < row.Length && i < headers.Count; i++)
                {
                    var ref_ = $"{Col(i)}{rowNo}";
                    switch (row[i])
                    {
                        case null: break;
                        case DateTime d:
                            w.Write($"<c r=\"{ref_}\" s=\"2\"><v>{d.ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>"); break;
                        case decimal m:
                            w.Write($"<c r=\"{ref_}\" s=\"3\"><v>{m.ToString(CultureInfo.InvariantCulture)}</v></c>"); break;
                        case int or long:
                            w.Write($"<c r=\"{ref_}\"><v>{Convert.ToString(row[i], CultureInfo.InvariantCulture)}</v></c>"); break;
                        default:
                            w.Write(TextCell(i, rowNo, Convert.ToString(row[i], CultureInfo.InvariantCulture) ?? string.Empty, 0)); break;
                    }
                }
                w.Write("</row>");
            }
            w.Write("</sheetData>");
            w.Write($"<autoFilter ref=\"A{headerRow}:{Col(headers.Count - 1)}{Math.Max(last, headerRow)}\"/>");
            w.Write("</worksheet>");
        }
        return ms.ToArray();
    }

    private static void Entry(ZipArchive zip, string name, string xml)
    {
        using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        w.Write(xml);
    }

    private static int HeaderRow(string? title) => title is null ? 1 : 3;

    private static string TextCell(int col, int row, string value, int style)
    {
        var v = Clean(value);
        if (v.Length > 0 && "=+-@".Contains(v[0])) v = "'" + v; // formula-injection guard
        if (v.Length > 32000) v = v[..32000];
        return $"<c r=\"{Col(col)}{row}\" t=\"inlineStr\"{(style > 0 ? $" s=\"{style}\"" : "")}><is><t xml:space=\"preserve\">{Esc(v)}</t></is></c>";
    }

    /// <summary>Removes characters that are illegal in XML 1.0.</summary>
    private static string Clean(string s) => new(s.Where(c => c == '\t' || c == '\n' || c == '\r' || (c >= 0x20 && c != 0xFFFE && c != 0xFFFF)).ToArray());

    private static string Esc(string s) => SecurityElement.Escape(s) ?? string.Empty;

    private static string SheetName(string s)
    {
        var n = new string(s.Where(c => !"[]:*?/\\".Contains(c)).ToArray()).Trim();
        return n.Length == 0 ? "Sheet1" : n.Length > 31 ? n[..31] : n;
    }

    public static string Col(int index)
    {
        var s = string.Empty;
        for (var n = index + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
        return s;
    }
}
