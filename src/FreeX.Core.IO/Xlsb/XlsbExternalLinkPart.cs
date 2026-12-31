using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>A defined name of a linked workbook, as its BrtSupNameStart and BrtSupNameBits give it.</summary>
internal sealed record XlsbExternalName(string Name, int SheetIndex);

/// <summary>
/// A workbook an .xlsb links to: its externalLink part ([MS-XLSB] 2.1.7.24 SUPBOOK), read into the
/// SpreadsheetML externalLink the .xlsx loader reads, and the sheet and name lists its formulas use.
/// </summary>
internal sealed class XlsbExternalBook
{
    public const string XmlContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.externalLink+xml";

    /// <summary>The 1-based number formulas write the book as ([1]Sheet1!A1).</summary>
    public int Number { get; set; }

    /// <summary>The id of the workbook's relationship to the link's part.</summary>
    public string? RelId { get; set; }

    public List<string> SheetNames { get; } = [];

    public List<XlsbExternalName> Names { get; } = [];

    public required XDocument Xml { get; init; }

    public string SheetName(int index) =>
        index >= 0 && index < SheetNames.Count ? SheetNames[index] : "#REF";
}

internal static class XlsbExternalLinkPart
{
    // What a linked workbook's name refers to, as the .xlsx externalLink writes it: a cell or range
    // of one of its sheets (='Data2'!$A$1), or #REF! for anything else, such as a name holding a
    // calculation, which Excel does not cache either. The tokens are laid out as in .xls: the
    // sheet span as two 16-bit indexes, then 16-bit rows and columns.
    private static string? NameDefinition(ReadOnlySpan<byte> tokens, List<string> sheets)
    {
        // A function of an add-in or a workbook has no definition.
        if (tokens.Length == 0)
            return null;

        var kind = tokens[0] & 0x1F;
        if (kind is not (0x1A or 0x1B) || tokens.Length < (kind == 0x1A ? 9 : 13))
            return "#REF!";

        var sheet = BitConverter.ToUInt16(tokens[1..]);
        if (sheet >= sheets.Count)
            return "#REF!";

        var prefix = "'" + sheets[sheet].Replace("'", "''", StringComparison.Ordinal) + "'!";
        string Cell(int row, int column) => "$" + XlsbCellRange.ColumnName(column & 0x3FFF) + "$" + (row + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (kind == 0x1A)
            return "=" + prefix + Cell(BitConverter.ToUInt16(tokens[5..]), BitConverter.ToUInt16(tokens[7..]));

        var first = Cell(BitConverter.ToUInt16(tokens[5..]), BitConverter.ToUInt16(tokens[9..]));
        var last = Cell(BitConverter.ToUInt16(tokens[7..]), BitConverter.ToUInt16(tokens[11..]));
        return "=" + prefix + first + (first == last ? string.Empty : ":" + last);
    }

    private const int BeginSupBook = 0x0168;
    private const int SupTabs = 0x0167;
    private const int ExternTableStart = 0x016B;
    private const int ExternTableEnd = 0x016C;
    private const int ExternRowHdr = 0x016E;
    private const int ExternCellBlank = 0x016F;
    private const int ExternCellReal = 0x0170;
    private const int ExternCellBool = 0x0171;
    private const int ExternCellError = 0x0172;
    private const int ExternCellString = 0x0173;
    private const int SupNameStart = 0x0241;
    private const int SupNameFmla = 0x0249;
    private const int AlternateUrls = 0x13F4;
    private static readonly XNamespace Xxl21 = "http://schemas.microsoft.com/office/spreadsheetml/2021/extlinks2021";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private const int SupNameBits = 0x024A;

    /// <summary>
    /// Reads a link to another workbook. Returns null for a DDE or OLE link, which is not a
    /// workbook and has no SpreadsheetML externalBook.
    /// </summary>
    public static XlsbExternalBook? Read(byte[] bytes)
    {
        XElement? book = null;
        var sheetNames = new XElement(M("sheetNames"));
        var definedNames = new XElement(M("definedNames"));
        var sheetDataSet = new XElement(M("sheetDataSet"));
        var names = new List<XlsbExternalName>();
        var tabs = new List<string>();
        XElement? sheetData = null;
        XElement? row = null;
        var rowIndex = 0;
        string? pendingName = null;
        string? pendingRefersTo = "#REF!";
        string? absoluteUrlId = null;

        foreach (var record in XlsbRecordReader.ReadAll(bytes))
        {
            var r = new XlsbPayloadReader(record.Data);
            switch (record.Type)
            {
                case BeginSupBook:
                {
                    // sbt: 0 another workbook, 1 DDE, 2 OLE.
                    if (r.U16() != 0)
                        return null;
                    var relId = r.WideString();
                    book = new XElement(M("externalBook"), new XAttribute(XNamespace.Xmlns + "r", Rel.NamespaceName));
                    if (relId.Length > 0)
                        book.SetAttributeValue(Rel + "id", relId);
                    break;
                }
                case SupTabs:
                {
                    var count = r.I32();
                    for (var i = 0; i < count && r.Remaining >= 4; i++)
                    {
                        var name = r.WideString();
                        tabs.Add(name);
                        sheetNames.Add(new XElement(M("sheetName"), new XAttribute("val", name)));
                    }
                    break;
                }
                case AlternateUrls when r.Remaining >= 12:
                {
                    // Excel 2021 keeps the linked workbook's address a second time, by another
                    // relationship: two 32-bit fields, then that relationship's id.
                    r.I32();
                    r.I32();
                    var id = r.WideString();
                    if (id.Length > 0)
                        absoluteUrlId = id;
                    break;
                }
                case SupNameStart:
                    pendingName = r.WideString();
                    pendingRefersTo = "#REF!";
                    break;
                case SupNameFmla when pendingName is not null:
                {
                    var length = r.I32();
                    pendingRefersTo = NameDefinition(record.Data.Span.Slice(4, Math.Min(length, record.Data.Length - 4)), tabs);
                    break;
                }
                case SupNameBits when pendingName is not null:
                {
                    // Flags, then the sheet the name is local to, plus one (0: the whole workbook).
                    r.U16();
                    var sheet = r.Remaining >= 4 ? r.I32() - 1 : -1;
                    var element = new XElement(M("definedName"), new XAttribute("name", pendingName));
                    if (pendingRefersTo is not null)
                        element.SetAttributeValue("refersTo", pendingRefersTo);
                    if (sheet >= 0)
                        element.SetAttributeValue("sheetId", sheet);
                    definedNames.Add(element);
                    names.Add(new XlsbExternalName(pendingName, sheet));
                    pendingName = null;
                    break;
                }
                case ExternTableStart:
                {
                    var tab = r.I32();
                    var flags = r.Remaining > 0 ? r.U8() : 0;
                    sheetData = new XElement(M("sheetData"), new XAttribute("sheetId", tab));
                    if ((flags & 0x01) != 0)
                        sheetData.SetAttributeValue("refreshError", "1");
                    sheetDataSet.Add(sheetData);
                    row = null;
                    break;
                }
                case ExternTableEnd:
                    sheetData = null;
                    row = null;
                    break;
                case ExternRowHdr when sheetData is not null:
                    rowIndex = r.I32();
                    row = new XElement(M("row"), new XAttribute("r", rowIndex + 1));
                    sheetData.Add(row);
                    break;
                case ExternCellBlank or ExternCellReal or ExternCellBool or ExternCellError or ExternCellString when row is not null:
                {
                    var cell = new XElement(M("cell"), new XAttribute("r", XlsbCellRange.CellName(rowIndex, r.I32())));
                    switch (record.Type)
                    {
                        case ExternCellReal:
                            cell.Add(new XElement(M("v"), Num(r.F64())));
                            break;
                        case ExternCellBool:
                            cell.SetAttributeValue("t", "b");
                            cell.Add(new XElement(M("v"), r.U8() != 0 ? "1" : "0"));
                            break;
                        case ExternCellError:
                            cell.SetAttributeValue("t", "e");
                            cell.Add(new XElement(M("v"), XlsbPivotCachePart.ErrorText(r.U8())));
                            break;
                        case ExternCellString:
                            cell.SetAttributeValue("t", "str");
                            cell.Add(new XElement(M("v"), r.WideString()));
                            break;
                    }
                    row.Add(cell);
                    break;
                }
            }
        }

        if (book is null)
            return null;
        if (absoluteUrlId is not null)
            book.Add(new XElement(Xxl21 + "alternateUrls", new XElement(Xxl21 + "absoluteUrl", new XAttribute(Rel + "id", absoluteUrlId))));
        if (sheetNames.HasElements)
            book.Add(sheetNames);
        if (definedNames.HasElements)
            book.Add(definedNames);
        if (sheetDataSet.HasElements)
            book.Add(sheetDataSet);
        var result = new XlsbExternalBook
        {
            Xml = new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), absoluteUrlId is null
                ? new XElement(M("externalLink"), book)
                : new XElement(M("externalLink"),
                    new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "xxl21", Xxl21.NamespaceName),
                    new XAttribute(Mc + "Ignorable", "xxl21"),
                    book)),
        };
        result.SheetNames.AddRange(tabs);
        result.Names.AddRange(names);
        return result;
    }

    public const string ContentType = "application/vnd.ms-excel.externalLink";
    private const int FrtBegin = 0x0025;
    private const int FrtEnd = 0x0026;
    private const int SupNameEnd = 0x024B;
    private const int EndSupBook = 0x024C;

    /// <summary>
    /// The linked workbook a SpreadsheetML externalLink part describes, as formulas use it: its
    /// sheets and the names it defines, in file order. Null for a DDE or OLE link.
    /// </summary>
    public static XlsbExternalBook? Describe(XDocument xml)
    {
        if (xml.Root?.Element(M("externalBook")) is not { } book)
            return null;
        var result = new XlsbExternalBook { Xml = xml };
        foreach (var sheet in book.Element(M("sheetNames"))?.Elements(M("sheetName")) ?? [])
            result.SheetNames.Add(sheet.Attr("val") ?? string.Empty);
        foreach (var name in book.Element(M("definedNames"))?.Elements(M("definedName")) ?? [])
            result.Names.Add(new XlsbExternalName(name.Attr("name") ?? string.Empty, name.Attribute("sheetId") is null ? -1 : name.IntAttr("sheetId")));
        return result;
    }

    /// <summary>Writes a link to another workbook as the BIFF12 externalLink part Excel writes.</summary>
    public static byte[] Write(XlsbExternalBook book)
    {
        var element = book.Xml.Root!.Element(M("externalBook"))!;
        using var stream = new MemoryStream();
        var writer = new XlsbRecordWriter(stream);
        var b = new XlsbRecordBuilder();

        writer.Write(BeginSupBook, b.Clear().U16(0).WideString(element.Attribute(Rel + "id")?.Value ?? string.Empty).I32(-1));
        if (element.Element(Xxl21 + "alternateUrls")?.Element(Xxl21 + "absoluteUrl")?.Attribute(Rel + "id")?.Value is { Length: > 0 } absoluteUrl)
        {
            // Excel 2021's second address of the workbook, in a future record.
            writer.Write(FrtBegin, b.Clear().Bytes([0x01, 0x00, 0x06, 0x11, 0x00, 0x80]));
            writer.Write(AlternateUrls, b.Clear().I32(0).I32(0).WideString(absoluteUrl).I32(0));
            writer.Write(FrtEnd);
        }

        b.Clear().I32(book.SheetNames.Count);
        foreach (var sheet in book.SheetNames)
            b.WideString(sheet);
        writer.Write(SupTabs, b);

        foreach (var name in element.Element(M("definedNames"))?.Elements(M("definedName")) ?? [])
        {
            writer.Write(SupNameStart, b.Clear().WideString(name.Attr("name") ?? string.Empty));
            var tokens = NameTokens(name.Attr("refersTo"), book.SheetNames);
            writer.Write(SupNameFmla, b.Clear().I32(tokens.Length).Bytes(tokens));
            var sheet = name.Attribute("sheetId") is null ? 0 : name.IntAttr("sheetId") + 1;
            writer.Write(SupNameBits, b.Clear().U16(0x0040).I32(sheet).U8(0));
            writer.Write(SupNameEnd);
        }

        foreach (var sheetData in element.Element(M("sheetDataSet"))?.Elements(M("sheetData")) ?? [])
        {
            writer.Write(ExternTableStart, b.Clear().I32(sheetData.IntAttr("sheetId")).U8(sheetData.BoolAttr("refreshError") ? 1 : 0));
            foreach (var row in sheetData.Elements(M("row")))
            {
                var rowIndex = row.IntAttr("r") - 1;
                if (rowIndex < 0)
                    continue;
                writer.Write(ExternRowHdr, b.Clear().I32(rowIndex));
                foreach (var cell in row.Elements(M("cell")))
                {
                    if (!XlsbCellRange.TryParse(cell.Attr("r"), out var at))
                        continue;
                    var value = cell.Element(M("v"))?.Value;
                    b.Clear().I32(at.FirstColumn);
                    switch (cell.Attr("t"))
                    {
                        case "b":
                            writer.Write(ExternCellBool, b.U8(value is "1" or "true" ? 1 : 0));
                            break;
                        case "e":
                            writer.Write(ExternCellError, b.U8(value is not null && XlsbErrorCodes.TryGetCode(value.Trim(), out var code) ? code : 0x2A));
                            break;
                        case "str" or "s" or "inlineStr":
                            writer.Write(ExternCellString, b.WideString(value ?? string.Empty));
                            break;
                        default:
                            if (value is not null && double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number))
                                writer.Write(ExternCellReal, b.F64(number));
                            else
                                writer.Write(ExternCellBlank, b);
                            break;
                    }
                }
            }

            writer.Write(ExternTableEnd);
        }

        writer.Write(EndSupBook);
        return stream.ToArray();
    }

    // A linked name's definition, in the layout NameDefinition reads: a cell or range of one of the
    // linked sheets, nothing for a function, or #REF! for anything else.
    private static byte[] NameTokens(string? refersTo, List<string> sheets)
    {        // A function of an add-in or a workbook has no definition in the link.
        if (string.IsNullOrEmpty(refersTo))
            return [];

        byte[] reference = [0x1C, 0x17];
        var match = refersTo is null ? null : System.Text.RegularExpressions.Regex.Match(refersTo,
            @"^=?(?:'((?:[^']|'')+)'|([^'!]+))!\$?([A-Za-z]{1,3})\$?(\d+)(?::\$?([A-Za-z]{1,3})\$?(\d+))?$");
        if (match is null || !match.Success)
            return reference;
        var sheetName = match.Groups[1].Success ? match.Groups[1].Value.Replace("''", "'", StringComparison.Ordinal) : match.Groups[2].Value;
        var sheet = sheets.FindIndex(name => string.Equals(name, sheetName, StringComparison.OrdinalIgnoreCase));
        if (sheet < 0 || !XlsbCellRange.TryParse(match.Groups[3].Value + match.Groups[4].Value, out var first))
            return reference;
        var last = first;
        if (match.Groups[5].Success && !XlsbCellRange.TryParse(match.Groups[5].Value + match.Groups[6].Value, out last))
            return reference;
        if (first.FirstRow > 0xFFFF || last.FirstRow > 0xFFFF)
            return reference;

        var b = new XlsbRecordBuilder();
        if (!match.Groups[5].Success)
            return b.U8(0x3A).U16(sheet).U16(sheet).U16(first.FirstRow).U16(first.FirstColumn).ToArray();
        return b.U8(0x3B).U16(sheet).U16(sheet).U16(first.FirstRow).U16(last.FirstRow).U16(first.FirstColumn).U16(last.FirstColumn).ToArray();
    }
}
