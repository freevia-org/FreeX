using System.Globalization;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>Converts one SpreadsheetML worksheet (sheetN.xml) into a BIFF12 worksheet part (sheetN.bin).</summary>
internal sealed class XlsbWorksheetWriter
{
    private readonly XElement _root;
    private readonly int _sheetIndex;
    private readonly string _sheetName;
    private readonly XlsbFormulaWorkbook _formulas;
    private readonly XlsbSharedStringTable _strings;
    private readonly XlsbStylesWriter _styles;
    private readonly XlsbWarnings _warnings;
    private readonly ISet<string> _droppedRelationshipIds;
    private readonly XlsbRecordWriter _writer;
    private readonly MemoryStream _stream = new();
    private readonly XlsbRecordBuilder _b = new();

    public XlsbWorksheetWriter(
        XDocument sheet,
        int sheetIndex,
        string sheetName,
        XlsbFormulaWorkbook formulas,
        XlsbSharedStringTable strings,
        XlsbStylesWriter styles,
        XlsbWarnings warnings,
        ISet<string> droppedRelationshipIds)
    {
        _root = sheet.Root ?? throw new InvalidDataException("Worksheet part has no root element.");
        _sheetIndex = sheetIndex;
        _sheetName = sheetName;
        _formulas = formulas;
        _strings = strings;
        _styles = styles;
        _warnings = warnings;
        _droppedRelationshipIds = droppedRelationshipIds;
        _writer = new XlsbRecordWriter(_stream);
    }

    private XlsbRecordBuilder B => _b.Clear();

    /// <summary>The cell metadata indexes (cm) of the workbook's dynamic-array formulas, written to
    /// the .xlsb's metadata part as its one cell metadata record.</summary>
    public IReadOnlySet<int> DynamicArrayCellMetadata { get; init; } = new HashSet<int>();

    /// <summary>True when the workbook's metadata part is written whole: each cell keeps its own
    /// cell and value metadata indexes (cm, vm) as BrtCellMeta and BrtValueMeta.</summary>
    public bool KeepsAllMetadata { get; init; }

    private bool IsDynamicArray(XElement cell) =>
        int.TryParse(cell.Attribute("cm")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) &&
        DynamicArrayCellMetadata.Contains(index);

    public byte[] Write()
    {
        _writer.Write(XlsbRecordType.BeginSheet);

        WriteSheetProperties(_root.Element(M("sheetPr")));
        WriteDimension();
        WriteSheetViews(_root.Element(M("sheetViews")));
        WriteSheetFormat(_root.Element(M("sheetFormatPr")));
        WriteColumns(_root.Element(M("cols")));
        WriteSheetData(_root.Element(M("sheetData")));

        foreach (var element in _root.Elements())
        {
            switch (element.Name.LocalName)
            {
                case "sheetPr" or "dimension" or "sheetViews" or "sheetFormatPr" or "cols" or "sheetData":
                    break; // written above, in the order BIFF12 requires
                case "sheetProtection":
                    WriteSheetProtection(element);
                    break;
                case "protectedRanges":
                    WriteProtectedRanges(element);
                    break;
                case "autoFilter":
                    WriteAutoFilter(element);
                    break;
                case "mergeCells":
                    WriteMergeCells(element);
                    break;
                case "conditionalFormatting":
                    // BIFF12 wants every block together, with sheet-unique priorities: write them all at the first.
                    if (element.ElementsBeforeSelf(M("conditionalFormatting")).Any())
                        break;
                    XlsbConditionalFormatWriter.WriteAll(_writer, _root.Elements(M("conditionalFormatting")).ToList(), _formulas, _sheetIndex, _sheetName, _warnings);
                    break;
                case "dataValidations":
                    WriteDataValidations(element);
                    break;
                case "hyperlinks":
                    WriteHyperlinks(element);
                    break;
                case "printOptions":
                    WritePrintOptions(element);
                    break;
                case "pageMargins":
                    _writer.Write(XlsbRecordType.Margins, B
                        .F64(element.DoubleAttr("left", 0.7)).F64(element.DoubleAttr("right", 0.7))
                        .F64(element.DoubleAttr("top", 0.75)).F64(element.DoubleAttr("bottom", 0.75))
                        .F64(element.DoubleAttr("header", 0.3)).F64(element.DoubleAttr("footer", 0.3)));
                    break;
                case "pageSetup":
                    WritePageSetup(element);
                    break;
                case "headerFooter":
                    WriteHeaderFooter(element);
                    break;
                case "rowBreaks":
                    WriteBreaks(element, XlsbRecordType.BeginRwBrk, XlsbRecordType.EndRwBrk);
                    break;
                case "colBreaks":
                    WriteBreaks(element, XlsbRecordType.BeginColBrk, XlsbRecordType.EndColBrk);
                    break;
                case "drawing":
                    WriteRelationshipRecord(element, XlsbRecordType.Drawing);
                    break;
                case "legacyDrawing":
                    WriteRelationshipRecord(element, XlsbRecordType.LegacyDrawing);
                    break;
                case "legacyDrawingHF":
                    WriteRelationshipRecord(element, XlsbRecordType.LegacyDrawingHf);
                    break;
                case "picture":
                    WriteRelationshipRecord(element, XlsbRecordType.BkHim);
                    break;
                case "tableParts":
                    WriteTableParts(element);
                    break;
                case "ignoredErrors" or "phoneticPr" or "sheetCalcPr":
                    break; // view-only details Excel rebuilds; nothing is lost from the data
                case "extLst":
                    if (element.Elements().Any())
                        _warnings.Add("[xlsb]: Newer Excel features stored as extensions (for example sparklines, slicers or extended conditional formats) are not written to .xlsb files yet.");
                    break;
                default:
                    _warnings.Add($"[xlsb]: The worksheet element <{element.Name.LocalName}> is not written to .xlsb files yet, so it was left out.");
                    break;
            }
        }

        _writer.Write(XlsbRecordType.EndSheet);
        return _stream.ToArray();
    }

    // BrtWsProp
    private void WriteSheetProperties(XElement? sheetPr)
    {
        var outline = sheetPr?.Element(M("outlinePr"));
        var pageSetup = sheetPr?.Element(M("pageSetUpPr"));
        var flags = 0x0001 | 0x0400; // fShowAutoBreaks, fShowOutlineSymbols
        if (outline?.BoolAttr("showOutlineSymbols", true) == false) flags &= ~0x0400;
        if (sheetPr?.BoolAttr("published", true) ?? true) flags |= 0x0008;
        if (outline?.BoolAttr("applyStyles") == true) flags |= 0x0020;
        if (outline?.BoolAttr("summaryBelow", true) ?? true) flags |= 0x0040;
        if (outline?.BoolAttr("summaryRight", true) ?? true) flags |= 0x0080;
        if (pageSetup?.BoolAttr("fitToPage") == true) flags |= 0x0100;
        if (pageSetup?.BoolAttr("autoPageBreaks", true) == false) flags &= ~0x0001;
        if (sheetPr?.BoolAttr("syncHorizontal") == true) flags |= 0x1000;
        if (sheetPr?.BoolAttr("syncVertical") == true) flags |= 0x2000;
        if (sheetPr?.BoolAttr("transitionEvaluation") == true) flags |= 0x4000;
        if (sheetPr?.BoolAttr("transitionEntry") == true) flags |= 0x8000;

        var flags2 = 0x02; // fCondFmtCalc
        if (sheetPr?.BoolAttr("filterMode") == true) flags2 |= 0x01;
        if (sheetPr?.BoolAttr("enableFormatConditionsCalculation", true) == false) flags2 &= ~0x02;

        var b = B.U16(flags).U8(flags2);
        var tab = sheetPr?.Element(M("tabColor"));
        if (tab is null)
            b.U8(0x00).U8(0x40).U16(0).U32(0xFF000000);
        else
            WriteColor(b, tab);
        b.I32(-1).I32(-1).WideString(sheetPr?.Attr("codeName") ?? string.Empty);
        _writer.Write(XlsbRecordType.WsProp, b);
    }

    private void WriteDimension()
    {
        var range = XlsbCellRange.TryParse(_root.Element(M("dimension"))?.Attr("ref"), out var parsed)
            ? parsed
            : new XlsbCellRange(0, 0, 0, 0);
        _writer.Write(XlsbRecordType.WsDim, B.Range(range));
    }

    private void WriteSheetViews(XElement? views)
    {
        var list = views?.Elements(M("sheetView")).ToList() ?? [];
        if (list.Count == 0)
            list.Add(new XElement(M("sheetView"), new XAttribute("workbookViewId", "0")));

        _writer.Write(XlsbRecordType.BeginWsViews);
        foreach (var view in list)
        {
            var flags = 0;
            if (view.BoolAttr("windowProtection")) flags |= 0x0001;
            if (view.BoolAttr("showFormulas")) flags |= 0x0002;
            if (view.BoolAttr("showGridLines", true)) flags |= 0x0004;
            if (view.BoolAttr("showRowColHeaders", true)) flags |= 0x0008;
            if (view.BoolAttr("showZeros", true)) flags |= 0x0010;
            if (view.BoolAttr("rightToLeft")) flags |= 0x0020;
            if (view.BoolAttr("tabSelected")) flags |= 0x0040;
            if (view.BoolAttr("showRuler", true)) flags |= 0x0080;
            if (view.BoolAttr("showOutlineSymbols", true)) flags |= 0x0100;
            if (view.BoolAttr("defaultGridColor", true)) flags |= 0x0200;
            if (!view.BoolAttr("showWhiteSpace", true)) flags |= 0x0400;

            var viewType = view.Attr("view") switch
            {
                "pageBreakPreview" => 1,
                "pageLayout" => 2,
                _ => 0,
            };
            XlsbCellRange.TryParse(view.Attr("topLeftCell") ?? "A1", out var topLeft);
            var zoom = view.IntAttr("zoomScale", 100);
            _writer.Write(XlsbRecordType.BeginWsView, B
                .U16(flags)
                .I32(viewType)
                .I32(topLeft.FirstRow).I32(topLeft.FirstColumn)
                .I32(view.IntAttr("colorId", 64))
                .U16(zoom)
                .U16(view.IntAttr("zoomScaleNormal", 0))
                .U16(view.IntAttr("zoomScaleSheetLayoutView", 0))
                .U16(view.IntAttr("zoomScalePageLayoutView", 0))
                .I32(view.IntAttr("workbookViewId", 0)));

            if (view.Element(M("pane")) is { } pane)
            {
                XlsbCellRange.TryParse(pane.Attr("topLeftCell") ?? "A1", out var paneTopLeft);
                var paneFlags = pane.Attr("state") switch
                {
                    "frozen" => 0x03,
                    "frozenSplit" => 0x01,
                    _ => 0x00,
                };
                _writer.Write(XlsbRecordType.Pane, B
                    .F64(pane.DoubleAttr("xSplit"))
                    .F64(pane.DoubleAttr("ySplit"))
                    .I32(paneTopLeft.FirstRow).I32(paneTopLeft.FirstColumn)
                    .I32(PaneId(pane.Attr("activePane") ?? "topLeft"))
                    .U8(paneFlags));
            }

            foreach (var selection in view.Elements(M("selection")))
            {
                XlsbCellRange.TryParse(selection.Attr("activeCell") ?? "A1", out var active);
                var sqref = XlsbCellRange.ParseList(selection.Attr("sqref") ?? selection.Attr("activeCell") ?? "A1");
                if (sqref.Count == 0)
                    sqref.Add(active);
                _writer.Write(XlsbRecordType.Sel, B
                    .I32(PaneId(selection.Attr("pane") ?? "topLeft"))
                    .I32(active.FirstRow).I32(active.FirstColumn)
                    .I32(selection.IntAttr("activeCellId", 0))
                    .RangeList(sqref));
            }

            _writer.Write(XlsbRecordType.EndWsView);
        }
        _writer.Write(XlsbRecordType.EndWsViews);
    }

    internal static int PaneId(string pane) => pane switch
    {
        "bottomRight" => 0,
        "topRight" => 1,
        "bottomLeft" => 2,
        _ => 3,
    };

    // BrtWsFmtInfo
    private void WriteSheetFormat(XElement? format)
    {
        var defaultWidth = format?.Attribute("defaultColWidth") is null
            ? -1
            : (int)Math.Round(format.DoubleAttr("defaultColWidth") * 256);
        var rowHeight = (int)Math.Round((format?.DoubleAttr("defaultRowHeight", 15) ?? 15) * 20);
        var flags = 0;
        if (format?.BoolAttr("customHeight") == true) flags |= 0x1;
        if (format?.BoolAttr("zeroHeight") == true) flags |= 0x2;
        if (format?.BoolAttr("thickTop") == true) flags |= 0x4;
        if (format?.BoolAttr("thickBottom") == true) flags |= 0x8;
        _writer.Write(XlsbRecordType.WsFmtInfo, B
            .I32(defaultWidth)
            .U16(format?.IntAttr("baseColWidth", 8) ?? 8)
            .U16(rowHeight)
            .U16(flags)
            .U8(format?.IntAttr("outlineLevelRow") ?? 0)
            .U8(format?.IntAttr("outlineLevelCol") ?? 0));
    }

    private void WriteColumns(XElement? cols)
    {
        var columns = cols?.Elements(M("col")).ToList() ?? [];
        if (columns.Count == 0)
            return;
        _writer.Write(XlsbRecordType.BeginColInfos);
        foreach (var col in columns)
        {
            var flags = 0;
            if (col.BoolAttr("hidden")) flags |= 0x0001;
            if (col.BoolAttr("customWidth")) flags |= 0x0002;
            if (col.BoolAttr("bestFit")) flags |= 0x0004;
            if (col.BoolAttr("phonetic")) flags |= 0x0008;
            flags |= (col.IntAttr("outlineLevel") & 0x7) << 8;
            if (col.BoolAttr("collapsed")) flags |= 0x1000;
            var min = Math.Clamp(col.IntAttr("min", 1), 1, XlsbCellRange.MaxColumn + 1) - 1;
            var max = Math.Clamp(col.IntAttr("max", min + 1), 1, XlsbCellRange.MaxColumn + 1) - 1;
            var width = col.Attribute("width") is null ? 0 : (int)Math.Round(col.DoubleAttr("width") * 256);
            _writer.Write(XlsbRecordType.ColInfo, B.I32(min).I32(max).I32(width).I32(col.IntAttr("style")).U16(flags));
        }
        _writer.Write(XlsbRecordType.EndColInfos);
    }

    private void WriteSheetData(XElement? sheetData)
    {
        _writer.Write(XlsbRecordType.BeginSheetData);
        if (sheetData is not null)
        {
            var sharedAnchors = new Dictionary<string, (int Row, int Column)>(StringComparer.Ordinal);
            sheetData = WithEveryArrayCell(sheetData);
            var nextRow = 0;
            foreach (var row in sheetData.Elements(M("row")))
            {
                var rowIndex = row.Attribute("r") is null ? nextRow : row.IntAttr("r") - 1;
                nextRow = rowIndex + 1;
                WriteRow(row, rowIndex, sharedAnchors);
            }
        }
        _writer.Write(XlsbRecordType.EndSheetData);
    }

    private void WriteRow(XElement row, int rowIndex, Dictionary<string, (int Row, int Column)> sharedAnchors)
    {
        var cells = row.Elements(M("c")).ToList();
        var columns = new int[cells.Count];
        var nextColumn = 0;
        for (var i = 0; i < cells.Count; i++)
        {
            columns[i] = XlsbCellRange.TryParse(cells[i].Attr("r"), out var address) ? address.FirstColumn : nextColumn;
            nextColumn = columns[i] + 1;
        }

        var flags1 = 0;
        if (row.BoolAttr("thickTop")) flags1 |= 0x0001;
        if (row.BoolAttr("thickBot")) flags1 |= 0x0002;
        flags1 |= (row.IntAttr("outlineLevel") & 0x7) << 8;
        if (row.BoolAttr("collapsed")) flags1 |= 0x0800;
        if (row.BoolAttr("hidden")) flags1 |= 0x1000;
        if (row.BoolAttr("customHeight")) flags1 |= 0x2000;
        if (row.BoolAttr("customFormat")) flags1 |= 0x4000;
        var height = row.Attribute("ht") is null ? 0x012C : (int)Math.Round(row.DoubleAttr("ht") * 20);
        if (row.Attribute("ht") is null)
        {
            var defaultHeight = _root.Element(M("sheetFormatPr"))?.DoubleAttr("defaultRowHeight", 15) ?? 15;
            height = (int)Math.Round(defaultHeight * 20);
        }

        var b = B.I32(rowIndex).I32(row.BoolAttr("customFormat") ? row.IntAttr("s") : 0).U16(height).U16(flags1)
            .U8(row.BoolAttr("ph") ? 0x01 : 0x00);
        if (cells.Count == 0)
        {
            b.I32(0);
        }
        else
        {
            b.I32(1).I32(columns.Min()).I32(columns.Max());
        }
        _writer.Write(XlsbRecordType.RowHdr, b);

        for (var i = 0; i < cells.Count; i++)
            WriteCell(cells[i], rowIndex, columns[i], sharedAnchors);
    }

    private void WriteCell(XElement cell, int row, int column, Dictionary<string, (int Row, int Column)> sharedAnchors)
    {
        var style = cell.IntAttr("s");
        var type = cell.Attr("t") ?? "n";
        var valueText = cell.Element(M("v"))?.Value;
        var formula = cell.Element(M("f"));

        if (KeepsAllMetadata)
        {
            // Before the cell's record: a dynamic-array formula's cell metadata, and the value
            // metadata of a rich value (a #SPILL! cached as #VALUE!, a picture in the cell).
            if (formula is not null && cell.IntAttr("cm") is > 0 and var cellMetadata)
                _writer.Write(XlsbRecordType.CellMeta, new XlsbRecordBuilder().I32(cellMetadata));
            if (cell.IntAttr("vm") is > 0 and var valueMetadata)
                _writer.Write(XlsbRecordType.ValueMeta, new XlsbRecordBuilder().I32(valueMetadata));
        }

        if (formula is not null && TryWriteFormulaCell(cell, formula, type, valueText, style, row, column, sharedAnchors))
            return;
        if (formula is null && ArrayAnchorOf(row, column) is { } anchor)
        {
            WriteArrayMemberCell(type, valueText, style, column, anchor);
            return;
        }

        switch (type)
        {
            case "s":
                if (int.TryParse(valueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sst))
                {
                    _strings.TotalReferences++;
                    _writer.Write(XlsbRecordType.CellIsst, CellHeader(column, style).I32(sst));
                    return;
                }
                break;
            case "inlineStr":
            {
                var inline = cell.Element(M("is"));
                if (inline is not null)
                {
                    var index = _strings.Add(XlsbSharedStringTable.ReadRichString(inline, _styles));
                    _strings.TotalReferences++;
                    _writer.Write(XlsbRecordType.CellIsst, CellHeader(column, style).I32(index));
                    return;
                }
                break;
            }
            case "str":
                if (valueText is not null)
                {
                    _writer.Write(XlsbRecordType.CellSt, CellHeader(column, style).WideString(valueText));
                    return;
                }
                break;
            case "b":
                if (valueText is not null)
                {
                    _writer.Write(XlsbRecordType.CellBool, CellHeader(column, style).U8(IsTrue(valueText) ? 1 : 0));
                    return;
                }
                break;
            case "e":
                if (valueText is not null)
                {
                    _writer.Write(XlsbRecordType.CellError, CellHeader(column, style).U8(ErrorCode(valueText)));
                    return;
                }
                break;
            case "d":
                if (DateTime.TryParse(valueText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date))
                {
                    WriteNumberCell(column, style, date.ToOADate());
                    return;
                }
                break;
            default:
                if (valueText is not null && double.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                {
                    WriteNumberCell(column, style, number);
                    return;
                }
                break;
        }

        _writer.Write(XlsbRecordType.CellBlank, CellHeader(column, style));
    }

    private static bool IsTrue(string? text) => text is "1" or "true" or "TRUE";

    private static byte ErrorCode(string? text) =>
        text is not null && XlsbErrorCodes.TryGetCode(text.Trim(), out var code) ? code : (byte)0x2A;

    // Cell: column (int32), then iStyleRef (24 bits) with flags in the top byte.
    private XlsbRecordBuilder CellHeader(int column, int style) => B.I32(column).I32(style & 0xFFFFFF);

    private void WriteNumberCell(int column, int style, double value)
    {
        if (TryEncodeRk(value, out var rk))
            _writer.Write(XlsbRecordType.CellRk, CellHeader(column, style).U32(rk));
        else
            _writer.Write(XlsbRecordType.CellReal, CellHeader(column, style).F64(value));
    }

    /// <summary>RkNumber: a 30-bit integer or the top 30 bits of a double, optionally divided by 100.</summary>
    internal static bool TryEncodeRk(double value, out uint rk)
    {
        rk = 0;
        if (double.IsNaN(value) || double.IsInfinity(value))
            return false;

        if (value == Math.Floor(value) && value >= -(1 << 29) && value < (1 << 29) && !(value == 0 && double.IsNegative(value)))
        {
            rk = ((uint)(int)value << 2) | 0x2;
            return true;
        }

        var bits = (ulong)BitConverter.DoubleToInt64Bits(value);
        if ((bits & 0x3_FFFF_FFFFUL) == 0)
        {
            rk = (uint)(bits >> 32);
            return true;
        }

        var scaled = value * 100;
        if (scaled == Math.Floor(scaled) && scaled >= -(1 << 29) && scaled < (1 << 29) && (int)scaled / 100.0 == value)
        {
            rk = ((uint)(int)scaled << 2) | 0x3;
            return true;
        }

        return false;
    }

    private bool TryWriteFormulaCell(
        XElement cell,
        XElement formula,
        string type,
        string? valueText,
        int style,
        int row,
        int column,
        Dictionary<string, (int Row, int Column)> sharedAnchors)
    {
        var formulaType = formula.Attr("t") ?? "normal";
        var text = formula.Value;
        byte[] tokens;
        byte[] extra;
        XlsbCompiledFormula? arrayFormula = null;
        XlsbCompiledFormula? sharedFormula = null;
        XlsbCellRange formulaRange = default;

        try
        {
            switch (formulaType)
            {
                case "array":
                {
                    if (!XlsbCellRange.TryParse(formula.Attr("ref"), out formulaRange))
                        formulaRange = XlsbCellRange.Cell(row, column);
                    arrayFormula = XlsbFormulaCompiler.Compile(text, _formulas, XlsbFormulaKind.Array, _sheetIndex, row, column);
                    (tokens, extra) = ExpToken(row, column);

                    // A spilled formula (a dynamic array) is marked by the cell metadata part; one
                    // whose metadata is not that, Excel reads as a fixed array.
                    if (cell.Attribute("cm") is not null && !IsDynamicArray(cell) &&
                        (formulaRange.FirstRow != formulaRange.LastRow || formulaRange.FirstColumn != formulaRange.LastColumn))
                        _warnings.AddCell("[xlsb]: Spilled formulas are saved to .xlsb as fixed array formulas, so their results no longer grow or shrink with their data", _sheetName, row, column);
                    break;
                }
                case "shared":
                {
                    var id = formula.Attr("si") ?? string.Empty;
                    if (!string.IsNullOrEmpty(text) && formula.Attribute("ref") is not null)
                    {
                        if (!XlsbCellRange.TryParse(formula.Attr("ref"), out formulaRange))
                            formulaRange = XlsbCellRange.Cell(row, column);
                        sharedFormula = XlsbFormulaCompiler.Compile(text, _formulas, XlsbFormulaKind.Shared, _sheetIndex, row, column);
                        sharedAnchors[id] = (row, column);
                        (tokens, extra) = ExpToken(row, column);
                    }
                    else if (sharedAnchors.TryGetValue(id, out var anchor))
                    {
                        (tokens, extra) = ExpToken(anchor.Row, anchor.Column);
                    }
                    else
                    {
                        return false;
                    }
                    break;
                }
                case "dataTable":
                    // Excel keeps the result cells as values, after a BrtTable record.
                    if (!TryWriteDataTable(formula, row, column))
                        _warnings.Add("[xlsb]: What-if data tables are written to .xlsb as their current values only.");
                    return false;
                default:
                {
                    if (string.IsNullOrWhiteSpace(text))
                        return false;
                    var compiled = XlsbFormulaCompiler.Compile(text, _formulas, XlsbFormulaKind.Cell, _sheetIndex, row, column);
                    (tokens, extra) = (compiled.Tokens, compiled.ExtraData);
                    break;
                }
            }
        }
        catch (XlsbFormulaException ex)
        {
            _warnings.AddCell("[xlsb]: Some formulas could not be stored in the .xlsb format and were saved as their current values", _sheetName, row, column, ex.Message);
            return false;
        }

        const int flags = 0;
        var header = CellHeader(column, style);
        int recordType;
        switch (type)
        {
            case "str":
                recordType = XlsbRecordType.FmlaString;
                header.WideString(valueText ?? string.Empty);
                break;
            case "b":
                recordType = XlsbRecordType.FmlaBool;
                header.U8(IsTrue(valueText) ? 1 : 0);
                break;
            case "e":
                recordType = XlsbRecordType.FmlaError;
                header.U8(ErrorCode(valueText));
                break;
            default:
                recordType = XlsbRecordType.FmlaNum;
                header.F64(double.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0);
                break;
        }
        header.U16(flags).I32(tokens.Length).Bytes(tokens).I32(extra.Length).Bytes(extra);
        if (!KeepsAllMetadata && arrayFormula is not null && IsDynamicArray(cell))
            _writer.Write(XlsbRecordType.CellMeta, new XlsbRecordBuilder().I32(1)); // BrtCellMeta: the dynamic-array record
        _writer.Write(recordType, header);

        if (arrayFormula is not null)
        {
            // BrtArrFmla: range, flags (fAlwaysCalc), then the array's formula.
            _writer.Write(XlsbRecordType.ArrFmla, B
                .Range(formulaRange)
                .U8(0)
                .I32(arrayFormula.Tokens.Length).Bytes(arrayFormula.Tokens)
                .I32(arrayFormula.ExtraData.Length).Bytes(arrayFormula.ExtraData));
        }
        if (sharedFormula is not null)
        {
            _writer.Write(XlsbRecordType.ShrFmla, B
                .Range(formulaRange)
                .I32(sharedFormula.Tokens.Length).Bytes(sharedFormula.Tokens)
                .I32(sharedFormula.ExtraData.Length).Bytes(sharedFormula.ExtraData));
        }
        return true;
    }

    // BrtTable: the result range, the row and column input cells (the first one only for a table
    // with one input), then the flags as Excel 365 writes them: fRw 0x01, fTbl2 0x02, and
    // fDeleted1 0x04 and fDeleted2 0x08 for an input cell that was deleted, at its old address.
    // With fRw at 0x02 and fTbl2 at 0x10, Excel read a table along a row as one with two inputs
    // and a table with two inputs as one down a column.
    private bool TryWriteDataTable(XElement formula, int row, int column)
    {
        if (!XlsbCellRange.TryParse(formula.Attr("ref"), out var range) ||
            range.FirstRow != row || range.FirstColumn != column ||
            !XlsbCellRange.TryParse(formula.Attr("r1"), out var first) || !first.IsSingleCell)
        {
            return false;
        }

        var twoInputs = IsTrue(formula.Attr("dt2D"));
        var second = XlsbCellRange.Cell(0, 0);
        if (twoInputs && (!XlsbCellRange.TryParse(formula.Attr("r2"), out second) || !second.IsSingleCell))
            return false;

        var flags = (IsTrue(formula.Attr("dtr")) ? 0x01 : 0) | (twoInputs ? 0x02 : 0) |
                    (IsTrue(formula.Attr("del1")) ? 0x04 : 0) | (IsTrue(formula.Attr("del2")) ? 0x08 : 0);
        _writer.Write(XlsbRecordType.Table, B
            .Range(range)
            .I32(first.FirstRow).I32(first.FirstColumn)
            .I32(second.FirstRow).I32(second.FirstColumn)
            .U8(flags));
        return true;
    }

    // The cells of the sheet's array formulas (a spilled formula or one entered with
    // Ctrl+Shift+Enter) other than the one holding the formula, each with that first cell.
    private readonly Dictionary<(int Row, int Column), (int Row, int Column)> _arrayMembers = [];

    private (int Row, int Column)? ArrayAnchorOf(int row, int column) =>
        _arrayMembers.TryGetValue((row, column), out var anchor) ? anchor : null;

    // SpreadsheetML keeps an array formula in its first cell and only values in the rest of its
    // range; .xlsb needs every cell of the range to be a formula cell pointing at the first one,
    // and Excel stops responding on a file where one is a plain value or missing. Returns the
    // sheet's data with a cell for each place of an array range that has none.
    private XElement WithEveryArrayCell(XElement sheetData)
    {
        _arrayMembers.Clear();
        var arrays = new List<XlsbCellRange>();
        foreach (var row in sheetData.Elements(M("row")))
        {
            foreach (var cell in row.Elements(M("c")))
            {
                if (cell.Element(M("f")) is not { } formula || formula.Attr("t") != "array" ||
                    !XlsbCellRange.TryParse(formula.Attr("ref"), out var range) || range.IsSingleCell ||
                    !XlsbCellRange.TryParse(cell.Attr("r"), out var anchor))
                {
                    continue;
                }

                arrays.Add(range);
                for (var rowIndex = range.FirstRow; rowIndex <= range.LastRow; rowIndex++)
                {
                    for (var column = range.FirstColumn; column <= range.LastColumn; column++)
                    {
                        if (rowIndex != anchor.FirstRow || column != anchor.FirstColumn)
                            _arrayMembers.TryAdd((rowIndex, column), (anchor.FirstRow, anchor.FirstColumn));
                    }
                }
            }
        }

        if (arrays.Count == 0)
            return sheetData;

        var copy = new XElement(sheetData);
        var rows = new SortedDictionary<int, XElement>();
        foreach (var row in copy.Elements(M("row")))
        {
            if (row.IntAttr("r") is var number and > 0)
                rows.TryAdd(number, row);
        }

        // Cells already in each row, by column, kept in step as cells are added.
        var cellsByRow = new Dictionary<int, SortedDictionary<int, XElement>>();
        SortedDictionary<int, XElement> CellsOf(int rowNumber, XElement row)
        {
            if (!cellsByRow.TryGetValue(rowNumber, out var cells))
            {
                cells = [];
                foreach (var cell in row.Elements(M("c")))
                {
                    if (XlsbCellRange.TryParse(cell.Attr("r"), out var at))
                        cells.TryAdd(at.FirstColumn, cell);
                }

                cellsByRow[rowNumber] = cells;
            }

            return cells;
        }

        foreach (var range in arrays)
        {
            for (var rowIndex = range.FirstRow; rowIndex <= range.LastRow; rowIndex++)
            {
                var rowNumber = rowIndex + 1;
                if (!rows.TryGetValue(rowNumber, out var row))
                {
                    row = new XElement(M("row"), new XAttribute("r", rowNumber));
                    var after = rows.Keys.LastOrDefault(r => r < rowNumber);
                    if (after == 0)
                        copy.AddFirst(row);
                    else
                        rows[after].AddAfterSelf(row);
                    rows[rowNumber] = row;
                }

                var cells = CellsOf(rowNumber, row);
                for (var column = range.FirstColumn; column <= range.LastColumn; column++)
                {
                    if (cells.ContainsKey(column))
                        continue;

                    var cell = new XElement(M("c"), new XAttribute("r", XlsbCellRange.CellName(rowIndex, column)));
                    var before = cells.Keys.LastOrDefault(c => c < column, -1);
                    if (before < 0)
                        row.AddFirst(cell);
                    else
                        cells[before].AddAfterSelf(cell);
                    cells[column] = cell;
                }
            }
        }

        return copy;
    }

    // A cell of an array formula's range other than its first: the value it shows, and PtgExp
    // pointing at the first cell, as Excel writes it.
    private void WriteArrayMemberCell(string type, string? valueText, int style, int column, (int Row, int Column) anchor)
    {
        var (tokens, extra) = ExpToken(anchor.Row, anchor.Column);
        var header = CellHeader(column, style);
        int recordType;
        switch (type)
        {
            case "s" when int.TryParse(valueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sst):
                recordType = XlsbRecordType.FmlaString;
                header.WideString(_strings.Text(sst));
                break;
            case "str" or "inlineStr":
                recordType = XlsbRecordType.FmlaString;
                header.WideString(valueText ?? string.Empty);
                break;
            case "b":
                recordType = XlsbRecordType.FmlaBool;
                header.U8(IsTrue(valueText) ? 1 : 0);
                break;
            case "e":
                recordType = XlsbRecordType.FmlaError;
                header.U8(ErrorCode(valueText));
                break;
            default:
                recordType = XlsbRecordType.FmlaNum;
                header.F64(double.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0);
                break;
        }

        header.U16(0).I32(tokens.Length).Bytes(tokens).I32(extra.Length).Bytes(extra);
        _writer.Write(recordType, header);
    }

    // PtgExp points at the anchor cell of a shared or array formula: row in the token, column in the extra data.
    private static (byte[] Tokens, byte[] Extra) ExpToken(int row, int column)
    {
        var tokens = new XlsbRecordBuilder().U8(0x01).I32(row).ToArray();
        var extra = new XlsbRecordBuilder().I32(column).ToArray();
        return (tokens, extra);
    }

    private void WriteSheetProtection(XElement protection)
    {
        if (XlsbPasswordHash.HasUnreadable(protection, "") && protection.Attribute("password") is null)
            _warnings.Add("[xlsb]: A sheet protection password could not be read from its hash; the sheet stays protected without a password.");

        // Each permission is stored as 1 = allowed / not protected (the inverse of the SpreadsheetML attributes).
        (string Name, bool Default)[] permissions =
        [
            ("objects", false), ("scenarios", false), ("formatCells", true), ("formatColumns", true),
            ("formatRows", true), ("insertColumns", true), ("insertRows", true), ("insertHyperlinks", true),
            ("deleteColumns", true), ("deleteRows", true), ("selectLockedCells", false), ("sort", true),
            ("autoFilter", true), ("pivotTables", true), ("selectUnlockedCells", false),
        ];

        // BrtSheetProtectionIso with the password's hash (SHA-512), before BrtSheetProtection, as
        // Excel writes it.
        if (XlsbPasswordHash.From(protection, "") is { } passwordHash)
        {
            var iso = B.U32(passwordHash.SpinCount).I32(protection.BoolAttr("sheet") ? 1 : 0);
            foreach (var (name, fallback) in permissions)
                iso.I32(protection.BoolAttr(name, fallback) ? 0 : 1);
            _writer.Write(XlsbRecordType.SheetProtectionIso, XlsbPasswordHash.Write(iso, passwordHash));
        }

        var password = protection.Attr("password") is { } hex && ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hash)
            ? hash
            : (ushort)0;
        var b = B.U16(password).I32(protection.BoolAttr("sheet") ? 1 : 0);
        foreach (var (name, fallback) in permissions)
            b.I32(protection.BoolAttr(name, fallback) ? 0 : 1);
        _writer.Write(XlsbRecordType.SheetProtection, b);
    }

    // Allow Users to Edit Ranges as Excel writes them: BrtRangeProtection for each range, after a
    // BrtRangeProtectionIso with the password's hash when the range has a modern one (MS-XLSB
    // 2.4.765, 2.4.767). The users allowed to edit without the password, SDDL text here, are
    // written in both records as the binary security descriptor the .xlsb holds. When they cannot
    // be converted (off Windows, or SDDL that is not valid), a range that has them and no
    // password, or a password hash that cannot be written, is left out, so its cells stay locked
    // while the sheet is protected rather than open to everyone.
    private void WriteProtectedRanges(XElement protectedRanges)
    {
        var index = 0;
        foreach (var protectedRange in protectedRanges.Elements(M("protectedRange")))
        {
            index++;
            var cells = XlsbCellRange.ParseList(protectedRange.Attr("sqref"));
            if (cells.Count == 0)
                continue;
            var title = protectedRange.Attr("name") is { Length: > 0 } name ? name : $"Range{index}";

            byte[]? hash = null, salt = null;
            var algorithm = protectedRange.Attr("algorithmName");
            var hashText = protectedRange.Attr("hashValue");
            if (!string.IsNullOrEmpty(hashText))
            {
                try
                {
                    hash = Convert.FromBase64String(hashText);
                    salt = Convert.FromBase64String(protectedRange.Attr("saltValue") ?? "");
                }
                catch (FormatException)
                {
                    hash = null;
                }
                if (hash is not { Length: > 0 } || string.IsNullOrEmpty(algorithm))
                {
                    _warnings.Add($"[xlsb]: The password of range \"{title}\" on sheet \"{_sheetName}\" could not be saved; the range was left out, so its cells stay locked while the sheet is protected.");
                    continue;
                }
            }

            ushort verifier = 0;
            if (hash is null && protectedRange.Attr("password") is { Length: > 0 } hex &&
                !ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out verifier))
            {
                _warnings.Add($"[xlsb]: The password of range \"{title}\" on sheet \"{_sheetName}\" could not be saved; the range was left out, so its cells stay locked while the sheet is protected.");
                continue;
            }

            byte[] users = [];
            if (protectedRange.Attr("securityDescriptor") is { Length: > 0 } sddl &&
                AllowEditRangeGroups.BinaryFromSddl(sddl) is { } binary)
            {
                users = binary;
            }
            else if (protectedRange.Attr("securityDescriptor") is { Length: > 0 })
            {
                if (hash is null && verifier == 0)
                {
                    _warnings.Add($"[xlsb]: Range \"{title}\" on sheet \"{_sheetName}\" can be edited only by the users listed for it, which FreeX could not write to the .xlsb file; it was left out, so its cells stay locked while the sheet is protected.");
                    continue;
                }
                _warnings.Add($"[xlsb]: The users allowed to edit range \"{title}\" on sheet \"{_sheetName}\" without its password could not be written to the .xlsb file; everyone will need the range's password.");
            }

            if (hash is not null)
            {
                var spinCount = uint.TryParse(protectedRange.Attr("spinCount"), NumberStyles.None, CultureInfo.InvariantCulture, out var spins) ? spins : 0;
                _writer.Write(XlsbRecordType.RangeProtectionIso, B
                    .U32(spinCount).RangeList(cells).WideString(title).I32(users.Length).Bytes(users)
                    .I32(hash.Length).Bytes(hash).I32(salt!.Length).Bytes(salt).NullableWideString(algorithm));
            }
            _writer.Write(XlsbRecordType.RangeProtection, B.U16(verifier).RangeList(cells).WideString(title).I32(users.Length).Bytes(users));
        }
    }

    private void WriteAutoFilter(XElement autoFilter) => XlsbAutoFilterCodec.Write(_writer, autoFilter, _warnings);

    private void WriteMergeCells(XElement merges)
    {
        var ranges = merges.Elements(M("mergeCell"))
            .Select(m => XlsbCellRange.TryParse(m.Attr("ref"), out var r) ? r : (XlsbCellRange?)null)
            .Where(r => r is not null)
            .Select(r => r!.Value)
            .ToList();
        if (ranges.Count == 0)
            return;
        _writer.Write(XlsbRecordType.BeginMergeCells, B.I32(ranges.Count));
        foreach (var range in ranges)
            _writer.Write(XlsbRecordType.MergeCell, B.Range(range));
        _writer.Write(XlsbRecordType.EndMergeCells);
    }

    private static readonly string[] ValidationTypes = ["none", "whole", "decimal", "list", "date", "time", "textLength", "custom"];

    private static readonly string[] ValidationOperators =
        ["between", "notBetween", "equal", "notEqual", "greaterThan", "lessThan", "greaterThanOrEqual", "lessThanOrEqual"];

    private void WriteDataValidations(XElement validations)
    {
        var records = new List<byte[]>();
        foreach (var validation in validations.Elements(M("dataValidation")))
        {
            var ranges = XlsbCellRange.ParseList(validation.Attr("sqref"));
            if (ranges.Count == 0)
                continue;
            var baseRow = ranges.Min(r => r.FirstRow);
            var baseColumn = ranges.Min(r => r.FirstColumn);

            var type = Math.Max(0, Array.IndexOf(ValidationTypes, validation.Attr("type") ?? "none"));
            var op = Math.Max(0, Array.IndexOf(ValidationOperators, validation.Attr("operator") ?? "between"));
            var errorStyle = validation.Attr("errorStyle") switch
            {
                "warning" => 1,
                "information" => 2,
                _ => 0,
            };
            var ime = validation.Attr("imeMode") switch
            {
                "off" => 1, "on" => 2, "disabled" => 3, "hiragana" => 4, "fullKatakana" => 5,
                "halfKatakana" => 6, "fullAlpha" => 7, "halfAlpha" => 8, "fullHangul" => 9, "halfHangul" => 10,
                _ => 0,
            };

            byte[] formula1, formula2;
            try
            {
                var text1 = validation.Element(M("formula1"))?.Value;
                var text2 = validation.Element(M("formula2"))?.Value;
                formula1 = CompileValidationFormula(text1, baseRow, baseColumn);
                formula2 = CompileValidationFormula(text2, baseRow, baseColumn);
            }
            catch (XlsbFormulaException ex)
            {
                _warnings.Add($"[xlsb]: A data validation rule on {_sheetName} could not be stored in .xlsb and was left out ({ex.Message}).");
                continue;
            }

            var flags = (uint)(type & 0xF)
                        | (uint)(errorStyle & 0x7) << 4
                        | (validation.BoolAttr("allowBlank") ? 0x100u : 0)
                        | (validation.BoolAttr("showDropDown") ? 0x200u : 0)
                        | (uint)(ime & 0xFF) << 10
                        | (validation.BoolAttr("showInputMessage") ? 0x40000u : 0)
                        | (validation.BoolAttr("showErrorMessage") ? 0x80000u : 0)
                        | (uint)(op & 0xF) << 20;
            var b = new XlsbRecordBuilder()
                .U32(flags)
                .RangeList(ranges)
                .NullableWideString(validation.Attr("errorTitle"))
                .NullableWideString(validation.Attr("error"))
                .NullableWideString(validation.Attr("promptTitle"))
                .NullableWideString(validation.Attr("prompt"))
                .Bytes(formula1)
                .Bytes(formula2);
            records.Add(b.ToArray());
        }

        if (records.Count == 0)
            return;
        _writer.Write(XlsbRecordType.BeginDVals, B.U16(0).I32(0).I32(0).I32(0).I32(records.Count));
        foreach (var record in records)
            _writer.Write(XlsbRecordType.DVal, record);
        _writer.Write(XlsbRecordType.EndDVals);
    }

    private byte[] CompileValidationFormula(string? text, int baseRow, int baseColumn)
    {
        var b = new XlsbRecordBuilder();
        if (string.IsNullOrWhiteSpace(text))
            return b.I32(0).I32(0).ToArray();
        var compiled = XlsbFormulaCompiler.Compile(text, _formulas, XlsbFormulaKind.DataValidation, _sheetIndex, baseRow, baseColumn);
        return b.I32(compiled.Tokens.Length).Bytes(compiled.Tokens).I32(compiled.ExtraData.Length).Bytes(compiled.ExtraData).ToArray();
    }

    private void WriteHyperlinks(XElement hyperlinks)
    {
        foreach (var link in hyperlinks.Elements(M("hyperlink")))
        {
            if (!XlsbCellRange.TryParse(link.Attr("ref"), out var range))
                continue;
            _writer.Write(XlsbRecordType.HLink, B
                .Range(range)
                .NullableWideString(link.Attribute(Rel + "id")?.Value ?? string.Empty)
                .WideString(link.Attr("location"))
                .WideString(link.Attr("tooltip"))
                .WideString(link.Attr("display")));
        }
    }

    private void WritePrintOptions(XElement options)
    {
        var flags = (options.BoolAttr("horizontalCentered") ? 0x1 : 0)
                    | (options.BoolAttr("verticalCentered") ? 0x2 : 0)
                    | (options.BoolAttr("headings") ? 0x4 : 0)
                    | (options.BoolAttr("gridLines") ? 0x8 : 0);
        _writer.Write(XlsbRecordType.PrintOptions, B.U16(flags));
    }

    private void WritePageSetup(XElement setup)
    {
        var flags = 0;
        if (setup.Attr("pageOrder") == "overThenDown") flags |= 0x0001;
        var orientation = setup.Attr("orientation");
        if (orientation == "landscape") flags |= 0x0002;
        if (setup.BoolAttr("blackAndWhite")) flags |= 0x0008;
        if (setup.BoolAttr("draft")) flags |= 0x0010;
        var comments = setup.Attr("cellComments");
        if (comments is "asDisplayed" or "atEnd") flags |= 0x0020;
        if (orientation is null or "default") flags |= 0x0040;
        if (setup.BoolAttr("useFirstPageNumber")) flags |= 0x0080;
        if (comments == "atEnd") flags |= 0x0100;
        var errors = setup.Attr("errors") switch
        {
            "blank" => 1,
            "dash" => 2,
            "NA" => 3,
            _ => 0,
        };
        flags |= errors << 9;

        _writer.Write(XlsbRecordType.PageSetup, B
            .I32(setup.IntAttr("paperSize", 1))
            .I32(setup.IntAttr("scale", 100))
            .I32(setup.IntAttr("horizontalDpi", 600))
            .I32(setup.IntAttr("verticalDpi", 600))
            .I32(setup.IntAttr("copies", 1))
            .I32(setup.IntAttr("firstPageNumber", 1))
            .I32(setup.IntAttr("fitToWidth", 1))
            .I32(setup.IntAttr("fitToHeight", 1))
            .U16(flags)
            .NullableWideString(setup.Attribute(Rel + "id")?.Value ?? string.Empty));
    }

    private void WriteHeaderFooter(XElement headerFooter) => WriteHeaderFooter(_writer, B, headerFooter);

    internal static void WriteHeaderFooter(XlsbRecordWriter writer, XlsbRecordBuilder builder, XElement headerFooter)
    {
        var flags = (headerFooter.BoolAttr("differentOddEven") ? 0x1 : 0)
                    | (headerFooter.BoolAttr("differentFirst") ? 0x2 : 0)
                    | (headerFooter.BoolAttr("scaleWithDoc", true) ? 0x4 : 0)
                    | (headerFooter.BoolAttr("alignWithMargins", true) ? 0x8 : 0);
        var b = builder.Clear().U16(flags);
        foreach (var part in new[] { "oddHeader", "oddFooter", "evenHeader", "evenFooter", "firstHeader", "firstFooter" })
            b.NullableWideString(headerFooter.Element(M(part))?.Value);
        writer.Write(XlsbRecordType.BeginHeaderFooter, b);
        writer.Write(XlsbRecordType.EndHeaderFooter);
    }

    private void WriteBreaks(XElement breaks, int begin, int end)
    {
        var items = breaks.Elements(M("brk")).ToList();
        _writer.Write(begin, B.I32(items.Count).I32(items.Count(i => i.BoolAttr("man"))));
        foreach (var item in items)
        {
            _writer.Write(XlsbRecordType.Brk, B
                .U32(item.UIntAttr("id"))
                .U32(item.UIntAttr("min"))
                .U32(item.UIntAttr("max"))
                .U32(item.BoolAttr("man") ? 1u : 0u)
                .U32(item.BoolAttr("pt") ? 1u : 0u));
        }
        _writer.Write(end);
    }

    private void WriteRelationshipRecord(XElement element, int recordType)
    {
        var id = element.Attribute(Rel + "id")?.Value;
        if (string.IsNullOrEmpty(id) || _droppedRelationshipIds.Contains(id))
            return;
        _writer.Write(recordType, B.WideString(id));
    }

    private void WriteTableParts(XElement tableParts)
    {
        var ids = tableParts.Elements(M("tablePart"))
            .Select(p => p.Attribute(Rel + "id")?.Value)
            .Where(id => !string.IsNullOrEmpty(id) && !_droppedRelationshipIds.Contains(id!))
            .ToList();
        if (ids.Count == 0)
            return;
        _writer.Write(XlsbRecordType.BeginListParts, B.I32(ids.Count));
        foreach (var id in ids)
            _writer.Write(XlsbRecordType.ListPart, B.WideString(id));
        _writer.Write(XlsbRecordType.EndListParts);
    }
}

/// <summary>
/// Collects save/load warnings once each. A warning about cells names the cells, so the user can
/// find them: the first <see cref="MaxCellsNamed"/>, then how many more there are.
/// </summary>
internal sealed class XlsbWarnings
{
    internal const int MaxCellsNamed = 10;

    // Each warning in the order it was first added: plain text, or the cells of one kind.
    private readonly List<object> _items = [];
    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _cells = new(StringComparer.Ordinal);

    public IReadOnlyList<string> Items => _items.Select(item => item as string ?? CellWarning((string)((object[])item)[0])).ToList();

    public void Add(string warning)
    {
        if (_keys.Add(warning))
            _items.Add(warning);
    }

    /// <summary>
    /// A warning about a cell: "<paramref name="message"/>: Sheet1!A1 (why), Sheet1!B2 (why)...".
    /// Warnings with the same message are one warning that lists every cell.
    /// </summary>
    public void AddCell(string message, string sheetName, int row, int column, string? reason = null)
    {
        if (!_cells.TryGetValue(message, out var cells))
        {
            _cells[message] = cells = [];
            _items.Add(new object[] { message });
        }

        var cell = XlsbFormulaWriterText.QualifiedCell(sheetName, row, column);
        cells.Add(string.IsNullOrEmpty(reason) ? cell : $"{cell} ({reason.TrimEnd('.')})");
    }

    private string CellWarning(string message)
    {
        var cells = _cells[message];
        var named = string.Join(", ", cells.Take(MaxCellsNamed));
        return cells.Count > MaxCellsNamed
            ? $"{message}: {named} and {cells.Count - MaxCellsNamed} more."
            : $"{message}: {named}.";
    }
}

internal static class XlsbFormulaWriterText
{
    /// <summary>Sheet1!A1, or 'My Sheet'!A1 when the sheet's name needs quotes.</summary>
    public static string QualifiedCell(string sheetName, int row, int column)
    {
        var plain = sheetName.Length > 0 && sheetName.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '.') && !char.IsDigit(sheetName[0]);
        var sheet = plain ? sheetName : "'" + sheetName.Replace("'", "''", StringComparison.Ordinal) + "'";
        return $"{sheet}!{XlsbCellRange.CellName(row, column)}";
    }
}
