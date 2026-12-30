using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace NFA.Api.Services;

/// <summary>A column of an <see cref="XlsxSheet"/>. Width in characters.</summary>
public sealed record XlsxColumn(string Title, double Width, bool Wrap = false);
/// <param name="Title">Shown in the first row, with <paramref name="Note"/> below it.</param>
public sealed record XlsxSheet(string Name, string Title, string Note, IReadOnlyList<XlsxColumn> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, bool Total = false);

/// <summary>
/// Formatted Excel workbook (Office Open XML) without an additional library: title, dark header row that stays visible, filter, borders, column widths,
/// line wrap and print settings. Texts are written as text cells, so a value such as "=1+1" is never calculated.
/// </summary>
public static partial class XlsxWriter
{
    // Cell formats, in the order of cellXfs below.
    private const int Text = 1, Wrapped = 2, Number = 3, Header = 4, Title = 5, Note = 6, TotalText = 7, TotalNumber = 8, TextAlt = 9, WrappedAlt = 10, NumberAlt = 11;

    public static byte[] Write(IReadOnlyList<XlsxSheet> sheets, DateTime created)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/><Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>" +
                string.Concat(sheets.Select((_, i) => $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) + "</Types>");
            Add(zip, "_rels/.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/></Relationships>");
            Add(zip, "docProps/core.xml", "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
                $"<dc:title>{Xml(sheets[0].Title)}</dc:title><dc:creator>NFA</dc:creator><dcterms:created xsi:type=\"dcterms:W3CDTF\">{created.ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ}</dcterms:created></cp:coreProperties>");
            var names = Names(sheets);
            // Excel needs the filter range as a hidden defined name as well; the header row is repeated on every printed page.
            var defined = string.Concat(sheets.Select((s, i) => $"<definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"{i}\" hidden=\"1\">'{Xml(names[i])}'!$A$4:${Column(s.Columns.Count)}${Last(s)}</definedName>")) +
                string.Concat(sheets.Select((_, i) => $"<definedName name=\"_xlnm.Print_Titles\" localSheetId=\"{i}\">'{Xml(names[i])}'!$4:$4</definedName>"));
            Add(zip, "xl/workbook.xml", "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>" +
                string.Concat(names.Select((n, i) => $"<sheet name=\"{Xml(n)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + $"</sheets><definedNames>{defined}</definedNames></workbook>");
            Add(zip, "xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                string.Concat(sheets.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>")) +
                $"<Relationship Id=\"rId{sheets.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
            Add(zip, "xl/styles.xml", Styles);
            for (var i = 0; i < sheets.Count; i++) Add(zip, $"xl/worksheets/sheet{i + 1}.xml", Sheet(sheets[i], i == 0));
        }
        return stream.ToArray();
    }

    private static string Sheet(XlsxSheet s, bool selected)
    {
        var x = new StringBuilder("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetPr><pageSetUpPr fitToPage=\"1\"/></sheetPr>");
        x.Append($"<sheetViews><sheetView showGridLines=\"0\"{(selected ? " tabSelected=\"1\"" : "")} workbookViewId=\"0\"><pane ySplit=\"4\" topLeftCell=\"A5\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\" activeCell=\"A5\" sqref=\"A5\"/></sheetView></sheetViews>");
        x.Append("<sheetFormatPr defaultRowHeight=\"15\"/><cols>");
        for (var c = 0; c < s.Columns.Count; c++) x.Append(CultureInfo.InvariantCulture, $"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{s.Columns[c].Width}\" customWidth=\"1\"/>");
        x.Append("</cols><sheetData>");
        x.Append("<row r=\"1\" ht=\"24\" customHeight=\"1\">").Append(Cell("A1", s.Title, Title)).Append("</row>");
        x.Append("<row r=\"2\">").Append(Cell("A2", s.Note, Note)).Append("</row>");
        x.Append("<row r=\"4\" ht=\"30\" customHeight=\"1\">");
        for (var c = 0; c < s.Columns.Count; c++) x.Append(Cell(Column(c + 1) + "4", s.Columns[c].Title, Header));
        x.Append("</row>");
        for (var r = 0; r < s.Rows.Count; r++)
        {
            var total = s.Total && r == s.Rows.Count - 1;
            var alt = r % 2 == 1;
            // Excel does not fit the row height by itself when a file is opened; estimate the lines of the wrapped columns.
            var lines = Math.Min(12, s.Columns.Select((c, i) => !c.Wrap ? 1 : (int)Math.Ceiling((s.Rows[r][i]?.ToString()?.Length ?? 0) * 1.1 / c.Width)).DefaultIfEmpty(1).Max());
            x.Append(CultureInfo.InvariantCulture, $"<row r=\"{r + 5}\"{(lines > 1 ? $" ht=\"{lines * 15}\" customHeight=\"1\"" : "")}>");
            for (var c = 0; c < s.Columns.Count; c++)
            {
                var v = s.Rows[r][c];
                var number = v is int or long or decimal or double;
                var style = total ? number ? TotalNumber : TotalText : number ? alt ? NumberAlt : Number : s.Columns[c].Wrap ? alt ? WrappedAlt : Wrapped : alt ? TextAlt : Text;
                x.Append(Cell(Column(c + 1) + (r + 5), v, style));
            }
            x.Append("</row>");
        }
        x.Append($"</sheetData><autoFilter ref=\"A4:{Column(s.Columns.Count)}{Last(s)}\"/>");
        x.Append("<pageMargins left=\"0.4\" right=\"0.4\" top=\"0.5\" bottom=\"0.6\" header=\"0.3\" footer=\"0.3\"/><pageSetup paperSize=\"9\" orientation=\"landscape\" fitToWidth=\"1\" fitToHeight=\"0\"/>");
        return x.Append("<headerFooter><oddFooter>&amp;LNote For Approval&amp;RPage &amp;P of &amp;N</oddFooter></headerFooter></worksheet>").ToString();
    }

    private static string Cell(string at, object? value, int style) => value switch
    {
        null or "" => $"<c r=\"{at}\" s=\"{style}\"/>",
        int or long or decimal or double => $"<c r=\"{at}\" s=\"{style}\"><v>{Convert.ToString(value, CultureInfo.InvariantCulture)}</v></c>",
        _ => $"<c r=\"{at}\" s=\"{style}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Xml(value.ToString())}</t></is></c>",
    };

    /// <summary>Last row of the filter; the total row stays below it.</summary>
    private static int Last(XlsxSheet s) => Math.Max(4 + s.Rows.Count - (s.Total ? 1 : 0), 5);

    private static string Column(int n) => n <= 26 ? ((char)('A' + n - 1)).ToString() : Column((n - 1) / 26) + Column((n - 1) % 26 + 1);

    /// <summary>Valid, unique sheet names: at most 31 characters, none of []:*?/\ and no apostrophe.</summary>
    private static List<string> Names(IReadOnlyList<XlsxSheet> sheets)
    {
        var used = new List<string>();
        foreach (var s in sheets)
        {
            var name = NotInSheetName().Replace(s.Name, " ").Trim();
            name = name.Length == 0 ? "Sheet" : name[..Math.Min(name.Length, 28)];
            var unique = name;
            for (var i = 2; used.Contains(unique, StringComparer.OrdinalIgnoreCase); i++) unique = $"{name} {i}";
            used.Add(unique);
        }
        return used;
    }

    [GeneratedRegex(@"[\[\]:*?/\\'\p{Cc}]")] private static partial Regex NotInSheetName();
    [GeneratedRegex(@"[\x00-\x08\x0B\x0C\x0E-\x1F\uFFFE\uFFFF]|[\uD800-\uDBFF](?![\uDC00-\uDFFF])|(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]")] private static partial Regex NotInXml();
    private static string Xml(string? s) => SecurityElement.Escape(NotInXml().Replace(s ?? string.Empty, " "));

    private static void Add(ZipArchive zip, string name, string xml)
    {
        using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
        w.Write(xml);
    }

    private static readonly string Styles = "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
        "<fonts count=\"5\"><font><sz val=\"10\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"16\"/><color rgb=\"FF1F3864\"/><name val=\"Calibri\"/></font>" +
        "<font><sz val=\"10\"/><color rgb=\"FF595959\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"10\"/><name val=\"Calibri\"/></font></fonts>" +
        "<fills count=\"5\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF1F3864\"/></patternFill></fill>" +
        "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF2F6FC\"/></patternFill></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFD9E2F3\"/></patternFill></fill></fills>" +
        "<borders count=\"2\"><border><left/><right/><top/><bottom/><diagonal/></border><border><left style=\"thin\"><color rgb=\"FFBFC9DA\"/></left><right style=\"thin\"><color rgb=\"FFBFC9DA\"/></right><top style=\"thin\"><color rgb=\"FFBFC9DA\"/></top><bottom style=\"thin\"><color rgb=\"FFBFC9DA\"/></bottom><diagonal/></border></borders>" +
        "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"12\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
        Xf(0, 0, "vertical=\"top\"") + Xf(0, 0, "vertical=\"top\" wrapText=\"1\"") + Xf(0, 0, "vertical=\"top\" horizontal=\"right\"", 3) + Xf(1, 2, "vertical=\"center\" wrapText=\"1\"") +
        "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/><xf numFmtId=\"0\" fontId=\"3\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
        Xf(4, 4, "vertical=\"top\"") + Xf(4, 4, "vertical=\"top\" horizontal=\"right\"", 3) + Xf(0, 3, "vertical=\"top\"") + Xf(0, 3, "vertical=\"top\" wrapText=\"1\"") + Xf(0, 3, "vertical=\"top\" horizontal=\"right\"", 3) +
        "</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";

    private static string Xf(int font, int fill, string align, int format = 0) =>
        $"<xf numFmtId=\"{format}\" fontId=\"{font}\" fillId=\"{fill}\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment {align}/></xf>";
}
