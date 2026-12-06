using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// Converts a table part ([MS-XLSB] 2.1.7.51, content type <c>application/vnd.ms-excel.table</c>)
/// between SpreadsheetML (<c>&lt;table&gt;</c>) and BIFF12: BrtBeginList, the table's AutoFilter,
/// BrtBeginListCols with one BrtBeginListCol per column (calculated-column and custom total-row
/// formulas as BrtListCCFmla / BrtListTrFmla), BrtTableStyleClient and BrtEndList.
/// </summary>
internal static class XlsbTablePart
{
    public const string ContentType = "application/vnd.ms-excel.table";
    public const string XmlContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml";

    /// <summary>ListTotalRowFunction ([MS-XLSB] 2.5.88) values 0..9 as SpreadsheetML names them.</summary>
    private static readonly string[] TotalFunctions =
        ["none", "average", "count", "countNums", "max", "min", "sum", "stdDev", "var", "custom"];

    private const int FlagShownTotalRow = 0x01;
    private const int FlagInsertRow = 0x04;
    private const int FlagInsertRowShift = 0x08;
    private const int FlagPublished = 0x10;

    /// <summary>Reads the geometry and id of a SpreadsheetML table, for formulas to refer to.</summary>
    public static XlsbTableInfo? Describe(XElement table, int sheetIndex)
    {
        if (!XlsbCellRange.TryParse(table.Attr("ref"), out var range))
            return null;
        var columns = table.Element(M("tableColumns"))?.Elements(M("tableColumn")).Select(c => c.Attr("name") ?? string.Empty).ToList() ?? [];
        return new XlsbTableInfo(
            table.Attr("displayName") ?? table.Attr("name") ?? string.Empty,
            sheetIndex,
            range,
            table.Attribute("headerRowCount") is null ? 1 : table.IntAttr("headerRowCount"),
            table.IntAttr("totalsRowCount"),
            columns)
        {
            Id = table.IntAttr("id"),
        };
    }

    public static byte[] Write(XElement table, XlsbTableInfo info, XlsbFormulaWorkbook formulas, XlsbWarnings warnings)
    {
        using var stream = new MemoryStream();
        var writer = new XlsbRecordWriter(stream);
        var headerRows = info.HeaderRowCount > 0 ? 1 : 0;
        var totalsRows = info.TotalsRowCount > 0 ? 1 : 0;
        var flags = (table.BoolAttr("totalsRowShown", true) ? FlagShownTotalRow : 0)
                    | (table.BoolAttr("insertRow") ? FlagInsertRow : 0)
                    | (table.BoolAttr("insertRowShift") ? FlagInsertRowShift : 0)
                    | (table.BoolAttr("published") ? FlagPublished : 0);
        var listType = table.Attr("tableType") switch
        {
            "xml" => 1,
            "queryTable" => 3,
            _ => 0,
        };

        writer.Write(XlsbRecordType.BeginList, new XlsbRecordBuilder()
            .Range(info.Range)
            .I32(listType)
            .I32(info.Id)
            .I32(headerRows)
            .I32(totalsRows)
            .I32(flags)
            .I32(DxfId(table, "headerRowDxfId"))
            .I32(DxfId(table, "dataDxfId"))
            .I32(DxfId(table, "totalsRowDxfId"))
            .I32(DxfId(table, "tableBorderDxfId"))
            .I32(DxfId(table, "headerRowBorderDxfId"))
            .I32(DxfId(table, "totalsRowBorderDxfId"))
            .I32(listType == 0 ? 0 : table.IntAttr("connectionId"))
            .NullableWideString(table.Attr("name"))
            .NullableWideString(table.Attr("displayName") ?? table.Attr("name"))
            .NullableWideString(table.Attr("comment"))
            .NullableWideString(table.Attr("headerRowCellStyle"))
            .NullableWideString(table.Attr("dataCellStyle"))
            .NullableWideString(table.Attr("totalsRowCellStyle")));

        if (table.Element(M("autoFilter")) is { } autoFilter)
            XlsbAutoFilterCodec.Write(writer, autoFilter, warnings);
        if (table.Element(M("sortState")) is not null)
            warnings.Add("[xlsb]: Table sort state is not written to .xlsb files yet.");

        var columns = table.Element(M("tableColumns"))?.Elements(M("tableColumn")).ToList() ?? [];
        writer.Write(XlsbRecordType.BeginListCols, new XlsbRecordBuilder().I32(columns.Count));
        var usedIds = new HashSet<int>();
        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var id = column.IntAttr("id", i + 1);
            if (id < 1 || !usedIds.Add(id))
            {
                id = Enumerable.Range(1, columns.Count + usedIds.Count + 1).First(n => !usedIds.Contains(n));
                usedIds.Add(id);
            }
            var function = Math.Max(0, Array.IndexOf(TotalFunctions, column.Attr("totalsRowFunction") ?? "none"));
            writer.Write(XlsbRecordType.BeginListCol, new XlsbRecordBuilder()
                .I32(id)
                .I32(function)
                .I32(DxfId(column, "headerRowDxfId"))
                .I32(DxfId(column, "dataDxfId"))
                .I32(DxfId(column, "totalsRowDxfId"))
                .I32(listType == 3 ? column.IntAttr("queryTableFieldId") : 0)
                .NullableWideString(column.Attr("uniqueName"))
                .NullableWideString(column.Attr("name") ?? string.Empty)
                .NullableWideString(function == 9 ? null : column.Attr("totalsRowLabel"))
                .NullableWideString(column.Attr("headerRowCellStyle"))
                .NullableWideString(column.Attr("dataCellStyle"))
                .NullableWideString(column.Attr("totalsRowCellStyle")));

            if (column.Element(M("calculatedColumnFormula")) is { } calculated)
                WriteColumnFormula(writer, XlsbRecordType.ListCCFmla, calculated, info, info.Range.FirstRow + info.HeaderRowCount, info.Range.FirstColumn + i, formulas, warnings);
            if (function == 9 && column.Element(M("totalsRowFormula")) is { } total)
                WriteColumnFormula(writer, XlsbRecordType.ListTrFmla, total, info, info.Range.LastRow, info.Range.FirstColumn + i, formulas, warnings);
            writer.Write(XlsbRecordType.EndListCol);
        }
        writer.Write(XlsbRecordType.EndListCols);

        if (table.Element(M("tableStyleInfo")) is { } style)
        {
            var styleFlags = (style.BoolAttr("showFirstColumn") ? 0x01 : 0)
                             | (style.BoolAttr("showLastColumn") ? 0x02 : 0)
                             | (style.BoolAttr("showRowStripes") ? 0x04 : 0)
                             | (style.BoolAttr("showColumnStripes") ? 0x08 : 0);
            writer.Write(XlsbRecordType.TableStyleClient, new XlsbRecordBuilder().U16(styleFlags).NullableWideString(style.Attr("name")));
        }
        writer.Write(XlsbRecordType.EndList);
        return stream.ToArray();
    }

    private static void WriteColumnFormula(
        XlsbRecordWriter writer,
        int recordType,
        XElement formula,
        XlsbTableInfo table,
        int row,
        int column,
        XlsbFormulaWorkbook formulas,
        XlsbWarnings warnings)
    {
        var text = formula.Value.Trim();
        if (text.Length == 0)
            return;
        try
        {
            var array = formula.BoolAttr("array");
            var compiled = XlsbFormulaCompiler.Compile(text.StartsWith('=') ? text[1..] : text, formulas,
                array ? XlsbFormulaKind.Array : XlsbFormulaKind.Cell, table.SheetIndex, row, column);
            writer.Write(recordType, new XlsbRecordBuilder()
                .U8(array ? 0x02 : 0)
                .I32(compiled.Tokens.Length)
                .Bytes(compiled.Tokens)
                .I32(compiled.ExtraData.Length)
                .Bytes(compiled.ExtraData));
        }
        catch (XlsbFormulaException ex)
        {
            warnings.Add($"[xlsb]: A formula of the table \"{table.Name}\" could not be stored in .xlsb; the cells keep their formulas ({ex.Message}).");
        }
    }

    private static int DxfId(XElement element, string name) => element.Attribute(name) is null ? -1 : element.IntAttr(name);

    /// <summary>Reads the BrtBeginList record's geometry, before the part's formulas can be decoded.</summary>
    public static XlsbTableInfo? Describe(byte[] bytes, int sheetIndex)
    {
        var records = XlsbRecordReader.ReadAll(bytes).ToList();
        var begin = records.FindIndex(r => r.Type == XlsbRecordType.BeginList);
        if (begin < 0)
            return null;
        var r = new XlsbPayloadReader(records[begin].Data);
        var range = r.Range();
        r.Skip(4);
        var id = r.I32();
        var headerRows = r.I32();
        var totalsRows = r.I32();
        r.Skip(4 + 6 * 4 + 4);
        var name = r.NullableWideString();
        var displayName = r.NullableWideString() ?? name ?? string.Empty;
        var columns = new List<string>();
        foreach (var record in records.Where(x => x.Type == XlsbRecordType.BeginListCol))
        {
            var c = new XlsbPayloadReader(record.Data);
            c.Skip(24);
            c.NullableWideString();
            columns.Add(c.NullableWideString() ?? string.Empty);
        }
        return new XlsbTableInfo(displayName, sheetIndex, range, headerRows != 0 ? 1 : 0, totalsRows != 0 ? 1 : 0, columns) { Id = id };
    }

    public static XDocument Read(byte[] bytes, XlsbTableInfo info, IXlsbFormulaWorkbook formulas, XlsbWarnings warnings)
    {
        var records = XlsbRecordReader.ReadAll(bytes).ToList();
        var table = new XElement(M("table"));
        XElement? columns = null, column = null;
        var columnIndex = -1;
        for (var i = 0; i < records.Count; i++)
        {
            var r = new XlsbPayloadReader(records[i].Data);
            switch (records[i].Type)
            {
                case XlsbRecordType.BeginList:
                {
                    var range = r.Range();
                    var listType = r.I32();
                    var id = r.I32();
                    var headerRows = r.I32();
                    var totalsRows = r.I32();
                    var flags = r.I32();
                    var dxfs = new[] { r.I32(), r.I32(), r.I32(), r.I32(), r.I32(), r.I32() };
                    var connection = r.I32();
                    var name = r.NullableWideString();
                    var displayName = r.NullableWideString();
                    var comment = r.NullableWideString();
                    var styles = new[] { r.NullableWideString(), r.NullableWideString(), r.NullableWideString() };

                    table.SetAttributeValue("id", id);
                    table.SetAttributeValue("name", name ?? displayName);
                    table.SetAttributeValue("displayName", displayName ?? name);
                    table.SetAttributeValue("ref", range.ToString());
                    if (listType == 1) table.SetAttributeValue("tableType", "xml");
                    if (listType == 3) table.SetAttributeValue("tableType", "queryTable");
                    if (headerRows == 0) table.SetAttributeValue("headerRowCount", 0);
                    if (totalsRows != 0) table.SetAttributeValue("totalsRowCount", 1);
                    table.SetAttributeValue("totalsRowShown", (flags & FlagShownTotalRow) != 0 ? "1" : "0");
                    if ((flags & FlagInsertRow) != 0) table.SetAttributeValue("insertRow", "1");
                    if ((flags & FlagInsertRowShift) != 0) table.SetAttributeValue("insertRowShift", "1");
                    if ((flags & FlagPublished) != 0) table.SetAttributeValue("published", "1");
                    var dxfNames = new[] { "headerRowDxfId", "dataDxfId", "totalsRowDxfId", "tableBorderDxfId", "headerRowBorderDxfId", "totalsRowBorderDxfId" };
                    for (var d = 0; d < dxfs.Length; d++)
                    {
                        if (dxfs[d] >= 0)
                            table.SetAttributeValue(dxfNames[d], dxfs[d]);
                    }
                    if (connection != 0) table.SetAttributeValue("connectionId", connection);
                    if (!string.IsNullOrEmpty(comment)) table.SetAttributeValue("comment", comment);
                    if (styles[0] is not null) table.SetAttributeValue("headerRowCellStyle", styles[0]);
                    if (styles[1] is not null) table.SetAttributeValue("dataCellStyle", styles[1]);
                    if (styles[2] is not null) table.SetAttributeValue("totalsRowCellStyle", styles[2]);
                    break;
                }
                case XlsbRecordType.BeginAFilter:
                    table.Add(XlsbAutoFilterCodec.Read(records, ref i));
                    break;
                case XlsbRecordType.BeginListCols:
                    columns = new XElement(M("tableColumns"), new XAttribute("count", r.I32()));
                    table.Add(columns);
                    break;
                case XlsbRecordType.BeginListCol:
                {
                    columnIndex++;
                    var id = r.I32();
                    var function = r.I32();
                    var dxfs = new[] { r.I32(), r.I32(), r.I32() };
                    var queryField = r.I32();
                    var uniqueName = r.NullableWideString();
                    var caption = r.NullableWideString();
                    var total = r.NullableWideString();
                    var styles = new[] { r.NullableWideString(), r.NullableWideString(), r.NullableWideString() };
                    column = new XElement(M("tableColumn"), new XAttribute("id", id));
                    if (uniqueName is not null) column.SetAttributeValue("uniqueName", uniqueName);
                    column.SetAttributeValue("name", caption ?? string.Empty);
                    if (function is > 0 and < 10) column.SetAttributeValue("totalsRowFunction", TotalFunctions[function]);
                    if (total is not null) column.SetAttributeValue("totalsRowLabel", total);
                    if (queryField != 0) column.SetAttributeValue("queryTableFieldId", queryField);
                    var dxfNames = new[] { "headerRowDxfId", "dataDxfId", "totalsRowDxfId" };
                    for (var d = 0; d < dxfs.Length; d++)
                    {
                        if (dxfs[d] >= 0)
                            column.SetAttributeValue(dxfNames[d], dxfs[d]);
                    }
                    var styleNames = new[] { "headerRowCellStyle", "dataCellStyle", "totalsRowCellStyle" };
                    for (var s = 0; s < styles.Length; s++)
                    {
                        if (styles[s] is not null)
                            column.SetAttributeValue(styleNames[s], styles[s]);
                    }
                    columns?.Add(column);
                    break;
                }
                case XlsbRecordType.ListCCFmla or XlsbRecordType.ListTrFmla:
                {
                    if (column is null)
                        break;
                    var calculated = records[i].Type == XlsbRecordType.ListCCFmla;
                    var array = (r.U8() & 0x02) != 0;
                    var row = calculated ? info.Range.FirstRow + info.HeaderRowCount : info.Range.LastRow;
                    try
                    {
                        var text = XlsbFormulaDecompiler.Decompile(r, formulas, array ? XlsbFormulaKind.Array : XlsbFormulaKind.Cell,
                            row, info.Range.FirstColumn + columnIndex);
                        var element = new XElement(M(calculated ? "calculatedColumnFormula" : "totalsRowFormula"), text);
                        if (array)
                            element.SetAttributeValue("array", "1");
                        // calculatedColumnFormula comes before totalsRowFormula.
                        if (calculated)
                            column.AddFirst(element);
                        else
                            column.Add(element);
                    }
                    catch (Exception ex) when (ex is XlsbFormulaException or InvalidDataException or ArgumentException
                                                   or IndexOutOfRangeException or XlsbFormulaDecompiler.SharedFormulaReference)
                    {
                        warnings.Add($"[xlsb]: A formula of the table \"{info.Name}\" could not be read from the .xlsb file ({ex.Message}).");
                    }
                    break;
                }
                case XlsbRecordType.TableStyleClient:
                {
                    var flags = r.U16();
                    var style = new XElement(M("tableStyleInfo"));
                    if (r.NullableWideString() is { } name)
                        style.SetAttributeValue("name", name);
                    style.SetAttributeValue("showFirstColumn", (flags & 0x01) != 0 ? "1" : "0");
                    style.SetAttributeValue("showLastColumn", (flags & 0x02) != 0 ? "1" : "0");
                    style.SetAttributeValue("showRowStripes", (flags & 0x04) != 0 ? "1" : "0");
                    style.SetAttributeValue("showColumnStripes", (flags & 0x08) != 0 ? "1" : "0");
                    table.Add(style);
                    break;
                }
            }
        }
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), table);
    }
}
