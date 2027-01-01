using System.Globalization;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>Decodes one BIFF12 worksheet part (sheetN.bin) into SpreadsheetML (sheetN.xml).</summary>
internal sealed class XlsbWorksheetReader
{
    // CT_Worksheet child order.
    private static readonly string[] ElementOrder =
    [
        "sheetPr", "dimension", "sheetViews", "sheetFormatPr", "cols", "sheetData", "sheetCalcPr", "sheetProtection",
        "protectedRanges", "scenarios", "autoFilter", "sortState", "dataConsolidate", "customSheetViews", "mergeCells",
        "phoneticPr", "conditionalFormatting", "dataValidations", "hyperlinks", "printOptions", "pageMargins", "pageSetup",
        "headerFooter", "rowBreaks", "colBreaks", "customProperties", "cellWatches", "ignoredErrors", "smartTags",
        "drawing", "legacyDrawing", "legacyDrawingHF", "picture", "oleObjects", "controls", "webPublishItems",
        "tableParts", "extLst",
    ];

    private readonly byte[] _bytes;
    private readonly int _sheetIndex;
    private readonly string _sheetName;
    private readonly XlsbFormulaWorkbook _formulas;
    private readonly XlsbStylesReader _styles;
    private readonly XlsbWarnings _warnings;
    private readonly List<XElement> _elements = [];
    private readonly Dictionary<(int Row, int Column), (byte[] Tokens, byte[] Extra, XlsbCellRange Range)> _shared = [];
    private readonly HashSet<(int Row, int Column)> _arrayAnchors = [];
    private (int Row, int Column, XElement Formula)? _dataTable; // BrtTable, for the cell that follows
    private int _cellMetadata; // BrtCellMeta: the metadata of the next cell, 1-based; 0 for none
    private int _valueMetadata; // BrtValueMeta: the value metadata of the next cell, 1-based; 0 for none

    /// <summary>The cell metadata records (1-based) that mark dynamic-array formulas; the converted
    /// package keeps one such record, cm="1".</summary>
    public IReadOnlySet<int> DynamicArrayMetadata { get; init; } = new HashSet<int>();

    /// <summary>True when the converted package keeps the .xlsb's metadata part whole: each cell
    /// keeps its own cell and value metadata indexes (cm, vm).</summary>
    public bool KeepsAllMetadata { get; init; }

    public XlsbWorksheetReader(byte[] bytes, int sheetIndex, string sheetName, XlsbFormulaWorkbook formulas, XlsbStylesReader styles, XlsbWarnings warnings)
    {
        _bytes = bytes;
        _sheetIndex = sheetIndex;
        _sheetName = sheetName;
        _formulas = formulas;
        _styles = styles;
        _warnings = warnings;
    }

    public XDocument Read()
    {
        var records = XlsbRecordReader.ReadAll(_bytes).ToList();
        XElement? sheetViews = null, currentView = null, cols = null, sheetData = null, currentRow = null;
        XElement? merges = null, validations = null, hyperlinks = null, protectedRanges = null;
        XAttribute[]? strongPassword = null;
        XElement? sheetPasswordHash = null;
        XElement? rowBreaks = null, colBreaks = null, currentBreaks = null, tableParts = null;
        var row = -1;
        string? defaultRowHeight = null;

        for (var i = 0; i < records.Count; i++)
        {
            var record = records[i];
            var r = new XlsbPayloadReader(record.Data);
            switch (record.Type)
            {
                case XlsbRecordType.WsProp:
                    _elements.Add(ReadSheetProperties(r));
                    break;
                case XlsbRecordType.WsDim:
                    _elements.Add(new XElement(M("dimension"), new XAttribute("ref", r.Range().ToString())));
                    break;
                case XlsbRecordType.BeginWsViews:
                    sheetViews = new XElement(M("sheetViews"));
                    _elements.Add(sheetViews);
                    break;
                case XlsbRecordType.BeginWsView:
                    currentView = ReadSheetView(r);
                    sheetViews?.Add(currentView);
                    break;
                case XlsbRecordType.EndWsView:
                    currentView = null;
                    break;
                case XlsbRecordType.Pane:
                    currentView?.Add(ReadPane(r));
                    break;
                case XlsbRecordType.Sel:
                    currentView?.Add(ReadSelection(r));
                    break;
                case XlsbRecordType.WsFmtInfo:
                {
                    var format = ReadSheetFormat(r);
                    defaultRowHeight = format.Attr("defaultRowHeight");
                    _elements.Add(format);
                    break;
                }
                case XlsbRecordType.BeginColInfos:
                    cols = new XElement(M("cols"));
                    _elements.Add(cols);
                    break;
                case XlsbRecordType.ColInfo:
                    cols?.Add(ReadColumn(r));
                    break;
                case XlsbRecordType.BeginSheetData:
                    sheetData = new XElement(M("sheetData"));
                    _elements.Add(sheetData);
                    break;
                case XlsbRecordType.RowHdr:
                    (row, currentRow) = ReadRow(r, defaultRowHeight);
                    sheetData?.Add(currentRow);
                    break;
                case XlsbRecordType.CellMeta:
                    _cellMetadata = r.I32();
                    break;
                case XlsbRecordType.ValueMeta:
                    _valueMetadata = r.I32();
                    break;
                case XlsbRecordType.Table:
                    _dataTable = ReadDataTable(r, row);
                    break;
                case >= XlsbRecordType.CellBlank and <= XlsbRecordType.FmlaError:
                case XlsbRecordType.CellRString:
                    if (currentRow is not null)
                    {
                        var cell = ReadCell(record, r, row, records, i);
                        if (_dataTable is { } table && cell.Attr("r") == XlsbCellRange.CellName(table.Row, table.Column))
                        {
                            cell.Element(M("f"))?.Remove();
                            cell.AddFirst(table.Formula);
                        }
                        _dataTable = null;
                        currentRow.Add(cell);
                    }
                    _cellMetadata = 0;
                    _valueMetadata = 0;
                    break;
                case XlsbRecordType.SheetProtectionIso:
                {
                    // The password's hash; the BrtSheetProtection after it repeats the permissions.
                    sheetPasswordHash = XlsbPasswordHash.TryRead(M("sheetProtection"), hash =>
                    {
                        var spinCount = r.U32();
                        r.Skip(4 + 15 * 4);
                        XlsbPasswordHash.Read(r, spinCount, hash, "");
                    });
                    if (sheetPasswordHash is null)
                        _warnings.Add($"[xlsb]: The protection password of sheet \"{_sheetName}\" could not be read; the sheet stays protected without a password.");
                    break;
                }
                case XlsbRecordType.SheetProtection:
                {
                    var protection = ReadSheetProtection(r);
                    if (sheetPasswordHash is not null)
                        protection.Add(sheetPasswordHash.Attributes());
                    sheetPasswordHash = null;
                    _elements.Add(protection);
                    break;
                }
                case XlsbRecordType.RangeProtectionIso:
                    strongPassword = ReadStrongRangePassword(r);
                    break;
                case XlsbRecordType.RangeProtection:
                    protectedRanges ??= AddElement(new XElement(M("protectedRanges")));
                    if (ReadRangeProtection(r, strongPassword) is { } protectedRange)
                        protectedRanges.Add(protectedRange);
                    strongPassword = null;
                    break;
                case XlsbRecordType.BeginAFilter:
                    _elements.Add(XlsbAutoFilterCodec.Read(records, ref i));
                    break;
                case XlsbRecordType.BeginMergeCells:
                    merges = new XElement(M("mergeCells"));
                    _elements.Add(merges);
                    break;
                case XlsbRecordType.MergeCell:
                    merges?.Add(new XElement(M("mergeCell"), new XAttribute("ref", r.Range().ToString())));
                    break;
                case XlsbRecordType.BeginConditionalFormatting:
                    if (XlsbConditionalFormatReader.Read(records, ref i, _formulas, _sheetName, _warnings) is { } conditionalFormatting)
                        _elements.Add(conditionalFormatting);
                    break;
                case XlsbRecordType.BeginDVals:
                    validations = new XElement(M("dataValidations"));
                    _elements.Add(validations);
                    break;
                case XlsbRecordType.DVal:
                    if (ReadValidation(r) is { } validation)
                        validations?.Add(validation);
                    break;
                case XlsbRecordType.HLink:
                {
                    hyperlinks ??= AddElement(new XElement(M("hyperlinks")));
                    var range = r.Range();
                    var relId = r.NullableWideString();
                    var location = r.WideString();
                    var tooltip = r.WideString();
                    var display = r.WideString();
                    var link = new XElement(M("hyperlink"), new XAttribute("ref", range.ToString()));
                    if (!string.IsNullOrEmpty(relId)) link.SetAttributeValue(Rel + "id", relId);
                    if (location.Length > 0) link.SetAttributeValue("location", location);
                    if (tooltip.Length > 0) link.SetAttributeValue("tooltip", tooltip);
                    if (display.Length > 0) link.SetAttributeValue("display", display);
                    hyperlinks.Add(link);
                    break;
                }
                case XlsbRecordType.PrintOptions:
                {
                    var flags = r.U16();
                    var options = new XElement(M("printOptions"));
                    if ((flags & 0x1) != 0) options.SetAttributeValue("horizontalCentered", "1");
                    if ((flags & 0x2) != 0) options.SetAttributeValue("verticalCentered", "1");
                    if ((flags & 0x4) != 0) options.SetAttributeValue("headings", "1");
                    if ((flags & 0x8) != 0) options.SetAttributeValue("gridLines", "1");
                    if (options.HasAttributes)
                        _elements.Add(options);
                    break;
                }
                case XlsbRecordType.Margins:
                    _elements.Add(new XElement(M("pageMargins"),
                        new XAttribute("left", Num(r.F64())), new XAttribute("right", Num(r.F64())),
                        new XAttribute("top", Num(r.F64())), new XAttribute("bottom", Num(r.F64())),
                        new XAttribute("header", Num(r.F64())), new XAttribute("footer", Num(r.F64()))));
                    break;
                case XlsbRecordType.PageSetup:
                    _elements.Add(ReadPageSetup(r));
                    break;
                case XlsbRecordType.BeginHeaderFooter:
                    if (ReadHeaderFooter(r) is { } headerFooter)
                        _elements.Add(headerFooter);
                    break;
                case XlsbRecordType.BeginRwBrk:
                    currentBreaks = rowBreaks = AddElement(new XElement(M("rowBreaks")));
                    SetBreakCounts(currentBreaks, r);
                    break;
                case XlsbRecordType.BeginColBrk:
                    currentBreaks = colBreaks = AddElement(new XElement(M("colBreaks")));
                    SetBreakCounts(currentBreaks, r);
                    break;
                case XlsbRecordType.Brk:
                {
                    var brk = new XElement(M("brk"), new XAttribute("id", r.U32()));
                    var min = r.U32();
                    var max = r.U32();
                    if (min != 0) brk.SetAttributeValue("min", min);
                    if (max != 0) brk.SetAttributeValue("max", max);
                    if (r.U32() != 0) brk.SetAttributeValue("man", "1");
                    if (r.U32() != 0) brk.SetAttributeValue("pt", "1");
                    currentBreaks?.Add(brk);
                    break;
                }
                case XlsbRecordType.Drawing:
                    _elements.Add(new XElement(M("drawing"), new XAttribute(Rel + "id", r.WideString())));
                    break;
                case XlsbRecordType.LegacyDrawing:
                    _elements.Add(new XElement(M("legacyDrawing"), new XAttribute(Rel + "id", r.WideString())));
                    break;
                case XlsbRecordType.LegacyDrawingHf:
                    _elements.Add(new XElement(M("legacyDrawingHF"), new XAttribute(Rel + "id", r.WideString())));
                    break;
                case XlsbRecordType.BkHim:
                    _elements.Add(new XElement(M("picture"), new XAttribute(Rel + "id", r.WideString())));
                    break;
                case XlsbRecordType.BeginListParts:
                    tableParts = AddElement(new XElement(M("tableParts")));
                    break;
                case XlsbRecordType.ListPart:
                    tableParts?.Add(new XElement(M("tablePart"), new XAttribute(Rel + "id", r.WideString())));
                    break;
            }
        }

        foreach (var element in new[] { merges, validations, tableParts, rowBreaks, colBreaks })
        {
            if (element is not null)
                element.SetAttributeValue("count", element.Elements().Count());
        }

        var root = new XElement(M("worksheet"),
            new XAttribute(XNamespace.Xmlns + "r", Rel.NamespaceName));
        if (!_elements.Any(e => e.Name.LocalName == "sheetData"))
            _elements.Add(new XElement(M("sheetData")));
        foreach (var element in _elements
                     .Where(e => !(e.Name.LocalName is "dataValidations" or "mergeCells" or "tableParts" or "hyperlinks" && !e.HasElements))
                     .OrderBy(e => Array.IndexOf(ElementOrder, e.Name.LocalName)))
        {
            root.Add(element);
        }
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root);
    }

    private XElement AddElement(XElement element)
    {
        _elements.Add(element);
        return element;
    }

    private static void SetBreakCounts(XElement breaks, XlsbPayloadReader r)
    {
        r.I32();
        var manual = r.I32();
        breaks.SetAttributeValue("manualBreakCount", manual);
    }

    private static XElement ReadSheetProperties(XlsbPayloadReader r)
    {
        var flags = r.U16();
        var flags2 = r.U8();
        var tab = ReadColor(r, "tabColor");
        r.I32();
        r.I32();
        var codeName = r.Remaining >= 4 ? r.WideString() : string.Empty;

        var sheetPr = new XElement(M("sheetPr"));
        if ((flags & 0x1000) != 0) sheetPr.SetAttributeValue("syncHorizontal", "1");
        if ((flags & 0x2000) != 0) sheetPr.SetAttributeValue("syncVertical", "1");
        if ((flags & 0x4000) != 0) sheetPr.SetAttributeValue("transitionEvaluation", "1");
        if ((flags & 0x8000) != 0) sheetPr.SetAttributeValue("transitionEntry", "1");
        if ((flags & 0x0008) == 0) sheetPr.SetAttributeValue("published", "0");
        if (codeName.Length > 0) sheetPr.SetAttributeValue("codeName", codeName);
        if ((flags2 & 0x01) != 0) sheetPr.SetAttributeValue("filterMode", "1");
        if ((flags2 & 0x02) == 0) sheetPr.SetAttributeValue("enableFormatConditionsCalculation", "0");
        if (tab is not null && tab.Attribute("auto") is null)
            sheetPr.Add(tab);

        var outline = new XElement(M("outlinePr"));
        if ((flags & 0x0020) != 0) outline.SetAttributeValue("applyStyles", "1");
        if ((flags & 0x0040) == 0) outline.SetAttributeValue("summaryBelow", "0");
        if ((flags & 0x0080) == 0) outline.SetAttributeValue("summaryRight", "0");
        if ((flags & 0x0400) == 0) outline.SetAttributeValue("showOutlineSymbols", "0");
        if (outline.HasAttributes) sheetPr.Add(outline);

        var pageSetup = new XElement(M("pageSetUpPr"));
        if ((flags & 0x0001) == 0) pageSetup.SetAttributeValue("autoPageBreaks", "0");
        if ((flags & 0x0100) != 0) pageSetup.SetAttributeValue("fitToPage", "1");
        if (pageSetup.HasAttributes) sheetPr.Add(pageSetup);
        return sheetPr;
    }

    private static readonly string[] PaneNames = ["bottomRight", "topRight", "bottomLeft", "topLeft"];

    private static XElement ReadSheetView(XlsbPayloadReader r)
    {
        var flags = r.U16();
        var viewType = r.I32();
        var top = r.I32();
        var left = r.I32();
        var colorId = r.I32();
        var zoom = r.U16();
        var zoomNormal = r.U16();
        var zoomBreak = r.U16();
        var zoomLayout = r.U16();
        var workbookView = r.I32();

        var view = new XElement(M("sheetView"));
        if ((flags & 0x0001) != 0) view.SetAttributeValue("windowProtection", "1");
        if ((flags & 0x0002) != 0) view.SetAttributeValue("showFormulas", "1");
        if ((flags & 0x0004) == 0) view.SetAttributeValue("showGridLines", "0");
        if ((flags & 0x0008) == 0) view.SetAttributeValue("showRowColHeaders", "0");
        if ((flags & 0x0010) == 0) view.SetAttributeValue("showZeros", "0");
        if ((flags & 0x0020) != 0) view.SetAttributeValue("rightToLeft", "1");
        if ((flags & 0x0040) != 0) view.SetAttributeValue("tabSelected", "1");
        if ((flags & 0x0080) == 0) view.SetAttributeValue("showRuler", "0");
        if ((flags & 0x0100) == 0) view.SetAttributeValue("showOutlineSymbols", "0");
        if ((flags & 0x0200) == 0) view.SetAttributeValue("defaultGridColor", "0");
        if ((flags & 0x0400) != 0) view.SetAttributeValue("showWhiteSpace", "0");
        if (viewType == 1) view.SetAttributeValue("view", "pageBreakPreview");
        if (viewType == 2) view.SetAttributeValue("view", "pageLayout");
        if (top != 0 || left != 0) view.SetAttributeValue("topLeftCell", XlsbCellRange.CellName(top, left));
        if (colorId != 64 && (flags & 0x0200) == 0) view.SetAttributeValue("colorId", colorId);
        if (zoom != 100 && zoom != 0) view.SetAttributeValue("zoomScale", zoom);
        if (zoomNormal != 0) view.SetAttributeValue("zoomScaleNormal", zoomNormal);
        if (zoomBreak != 0) view.SetAttributeValue("zoomScaleSheetLayoutView", zoomBreak);
        if (zoomLayout != 0) view.SetAttributeValue("zoomScalePageLayoutView", zoomLayout);
        view.SetAttributeValue("workbookViewId", workbookView);
        return view;
    }

    private static XElement ReadPane(XlsbPayloadReader r)
    {
        var x = r.F64();
        var y = r.F64();
        var top = r.I32();
        var left = r.I32();
        var active = r.I32();
        var flags = r.U8();
        var pane = new XElement(M("pane"));
        if (x != 0) pane.SetAttributeValue("xSplit", Num(x));
        if (y != 0) pane.SetAttributeValue("ySplit", Num(y));
        pane.SetAttributeValue("topLeftCell", XlsbCellRange.CellName(top, left));
        if (active is >= 0 and < 3) pane.SetAttributeValue("activePane", PaneNames[active]);
        if ((flags & 0x1) != 0)
            pane.SetAttributeValue("state", (flags & 0x2) != 0 ? "frozen" : "frozenSplit");
        return pane;
    }

    private static XElement ReadSelection(XlsbPayloadReader r)
    {
        var pane = r.I32();
        var row = r.I32();
        var column = r.I32();
        var activeId = r.I32();
        var ranges = r.RangeList();
        var selection = new XElement(M("selection"));
        if (pane is >= 0 and < 3) selection.SetAttributeValue("pane", PaneNames[pane]);
        selection.SetAttributeValue("activeCell", XlsbCellRange.CellName(row, column));
        if (activeId != 0) selection.SetAttributeValue("activeCellId", activeId);
        selection.SetAttributeValue("sqref", ranges.Count == 0 ? XlsbCellRange.CellName(row, column) : XlsbCellRange.ToSqref(ranges));
        return selection;
    }

    private static XElement ReadSheetFormat(XlsbPayloadReader r)
    {
        var width = r.I32();
        var baseWidth = r.U16();
        var height = r.U16();
        var flags = r.U16();
        var outlineRow = r.U8();
        var outlineCol = r.U8();
        var format = new XElement(M("sheetFormatPr"));
        if (baseWidth != 8) format.SetAttributeValue("baseColWidth", baseWidth);
        if (width >= 0) format.SetAttributeValue("defaultColWidth", Num(width / 256.0));
        format.SetAttributeValue("defaultRowHeight", Num(height / 20.0));
        if ((flags & 0x1) != 0) format.SetAttributeValue("customHeight", "1");
        if ((flags & 0x2) != 0) format.SetAttributeValue("zeroHeight", "1");
        if ((flags & 0x4) != 0) format.SetAttributeValue("thickTop", "1");
        if ((flags & 0x8) != 0) format.SetAttributeValue("thickBottom", "1");
        if (outlineRow != 0) format.SetAttributeValue("outlineLevelRow", outlineRow);
        if (outlineCol != 0) format.SetAttributeValue("outlineLevelCol", outlineCol);
        return format;
    }

    private static XElement ReadColumn(XlsbPayloadReader r)
    {
        var min = r.I32();
        var max = r.I32();
        var width = r.I32();
        var style = r.I32();
        var flags = r.U16();
        var col = new XElement(M("col"), new XAttribute("min", min + 1), new XAttribute("max", max + 1),
            new XAttribute("width", Num(width / 256.0)));
        if (style != 0) col.SetAttributeValue("style", style);
        if ((flags & 0x0001) != 0) col.SetAttributeValue("hidden", "1");
        if ((flags & 0x0004) != 0) col.SetAttributeValue("bestFit", "1");
        if ((flags & 0x0002) != 0) col.SetAttributeValue("customWidth", "1");
        if ((flags & 0x0008) != 0) col.SetAttributeValue("phonetic", "1");
        var level = (flags >> 8) & 0x7;
        if (level != 0) col.SetAttributeValue("outlineLevel", level);
        if ((flags & 0x1000) != 0) col.SetAttributeValue("collapsed", "1");
        return col;
    }

    private static (int Row, XElement Element) ReadRow(XlsbPayloadReader r, string? defaultRowHeight)
    {
        var index = r.I32();
        var style = r.I32();
        var height = r.U16();
        var flags = r.U16();
        var flags2 = r.Remaining >= 1 ? r.U8() : 0;
        var row = new XElement(M("row"), new XAttribute("r", index + 1));
        if ((flags & 0x4000) != 0)
        {
            row.SetAttributeValue("s", style);
            row.SetAttributeValue("customFormat", "1");
        }
        // Every row holds its height; one Excel fitted to its contents has no fUnsynced, and is
        // written, as in an .xlsx, as ht without customHeight where it is not the default height.
        if ((flags & 0x2000) != 0)
        {
            row.SetAttributeValue("ht", Num(height / 20.0));
            row.SetAttributeValue("customHeight", "1");
        }
        else if (height > 0 && Num(height / 20.0) != defaultRowHeight)
        {
            row.SetAttributeValue("ht", Num(height / 20.0));
        }
        if ((flags & 0x1000) != 0) row.SetAttributeValue("hidden", "1");
        var level = (flags >> 8) & 0x7;
        if (level != 0) row.SetAttributeValue("outlineLevel", level);
        if ((flags & 0x0800) != 0) row.SetAttributeValue("collapsed", "1");
        if ((flags & 0x0001) != 0) row.SetAttributeValue("thickTop", "1");
        if ((flags & 0x0002) != 0) row.SetAttributeValue("thickBot", "1");
        if ((flags2 & 0x01) != 0) row.SetAttributeValue("ph", "1");
        return (index, row);
    }

    // BrtTable: the table's result range, the row and column input cells, then its flags. Excel keeps
    // the result cells as values; SpreadsheetML keeps the table on the first of them.
    private (int Row, int Column, XElement Formula)? ReadDataTable(XlsbPayloadReader r, int row)
    {
        var range = r.Range();
        var first = (Row: r.I32(), Column: r.I32());
        var second = (Row: r.I32(), Column: r.I32());
        var flags = r.U8();
        // As Excel 365 writes them: fRw 0x01, fTbl2 0x02, and fDeleted1 0x04 and fDeleted2 0x08
        // for an input cell that was deleted, whose old address Excel keeps (as del1 and del2 with
        // r1 and r2 in an .xlsx). Excel's own tables set no other bit.
        var twoInputs = (flags & 0x02) != 0;
        var formula = new XElement(M("f"),
            new XAttribute("t", "dataTable"),
            new XAttribute("ref", range.ToString()),
            new XAttribute("dt2D", twoInputs ? "1" : "0"),
            new XAttribute("dtr", (flags & 0x01) != 0 ? "1" : "0"),
            new XAttribute("r1", XlsbCellRange.CellName(first.Row, first.Column)));
        if (twoInputs)
            formula.SetAttributeValue("r2", XlsbCellRange.CellName(second.Row, second.Column));
        if ((flags & 0x04) != 0)
            formula.SetAttributeValue("del1", "1");
        if ((flags & 0x08) != 0)
            formula.SetAttributeValue("del2", "1");
        return (range.FirstRow, range.FirstColumn, formula);
    }

    private XElement ReadCell(XlsbRecord record, XlsbPayloadReader r, int row, List<XlsbRecord> records, int index)
    {
        var column = r.I32();
        var styleAndFlags = r.U32();
        var style = (int)(styleAndFlags & 0xFFFFFF);
        var cell = new XElement(M("c"), new XAttribute("r", XlsbCellRange.CellName(row, column)));
        if (style != 0)
            cell.SetAttributeValue("s", style);
        if ((styleAndFlags & 0x01000000) != 0)
            cell.SetAttributeValue("ph", "1");
        if (KeepsAllMetadata)
        {
            // The metadata part is kept whole: a dynamic-array formula, and a cell whose value is a
            // rich value (a #SPILL! cached as #VALUE!, a picture in the cell).
            if (_cellMetadata > 0 && record.Type is >= XlsbRecordType.FmlaString and <= XlsbRecordType.FmlaError)
                cell.SetAttributeValue("cm", _cellMetadata);
            if (_valueMetadata > 0)
                cell.SetAttributeValue("vm", _valueMetadata);
        }
        // A dynamic-array formula: the converted package keeps one cell metadata record for them.
        else if (DynamicArrayMetadata.Contains(_cellMetadata) && record.Type is >= XlsbRecordType.FmlaString and <= XlsbRecordType.FmlaError)
        {
            cell.SetAttributeValue("cm", 1);
        }

        switch (record.Type)
        {
            case XlsbRecordType.CellBlank:
                return cell;
            case XlsbRecordType.CellRk:
                cell.Add(new XElement(M("v"), Num(DecodeRk(r.U32()))));
                return cell;
            case XlsbRecordType.CellReal:
                cell.Add(new XElement(M("v"), Num(r.F64())));
                return cell;
            case XlsbRecordType.CellBool:
                cell.SetAttributeValue("t", "b");
                cell.Add(new XElement(M("v"), r.U8() != 0 ? "1" : "0"));
                return cell;
            case XlsbRecordType.CellError:
                cell.SetAttributeValue("t", "e");
                cell.Add(new XElement(M("v"), XlsbErrorCodes.GetText(r.U8())));
                return cell;
            case XlsbRecordType.CellIsst:
                cell.SetAttributeValue("t", "s");
                cell.Add(new XElement(M("v"), r.I32().ToString(CultureInfo.InvariantCulture)));
                return cell;
            case XlsbRecordType.CellSt:
            {
                cell.SetAttributeValue("t", "inlineStr");
                var text = r.WideString();
                var t = new XElement(M("t"), text);
                if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])))
                    t.SetAttributeValue(XNamespace.Xml + "space", "preserve");
                cell.Add(new XElement(M("is"), t));
                return cell;
            }
            case XlsbRecordType.CellRString:
                cell.SetAttributeValue("t", "inlineStr");
                cell.Add(XlsbSharedPartsReader.ReadRichString(r, _styles, "is"));
                return cell;
        }

        // Formula cells: cached value, flags, formula.
        string? value;
        switch (record.Type)
        {
            case XlsbRecordType.FmlaString:
                cell.SetAttributeValue("t", "str");
                value = r.WideString();
                break;
            case XlsbRecordType.FmlaBool:
                cell.SetAttributeValue("t", "b");
                value = r.U8() != 0 ? "1" : "0";
                break;
            case XlsbRecordType.FmlaError:
                cell.SetAttributeValue("t", "e");
                value = XlsbErrorCodes.GetText(r.U8());
                break;
            default:
                value = Num(r.F64());
                break;
        }
        var formulaFlags = r.U16();
        XElement? f = null;
        try
        {
            var text = XlsbFormulaDecompiler.Decompile(r, _formulas, XlsbFormulaKind.Cell, row, column);
            f = new XElement(M("f"), text);
        }
        catch (XlsbFormulaDecompiler.SharedFormulaReference reference)
        {
            f = ResolveExpReference(reference.Row, reference.Column, row, column, records, index);
        }
        catch (Exception ex) when (ex is XlsbFormulaException or InvalidDataException)
        {
            _warnings.AddCell("[xlsb]: Some formulas could not be read from the .xlsb file and were kept as their values", _sheetName, row, column, ex.Message);
        }

        if (f is not null)
        {
            if ((formulaFlags & 0x0002) != 0)
                f.SetAttributeValue("ca", "1");
            cell.Add(f);
        }
        if (value is not null)
            cell.Add(new XElement(M("v"), value));
        return cell;
    }

    /// <summary>
    /// A PtgExp points at the anchor of a shared or array formula. The anchor cell is followed by
    /// BrtShrFmla/BrtArrFmla; the other cells of an array only carry values.
    /// </summary>
    private XElement? ResolveExpReference(int anchorRow, int anchorColumn, int row, int column, List<XlsbRecord> records, int index)
    {
        if (anchorRow == row && anchorColumn == column && index + 1 < records.Count)
        {
            var next = records[index + 1];
            var r = new XlsbPayloadReader(next.Data);
            if (next.Type == XlsbRecordType.ArrFmla)
            {
                var range = r.Range();
                r.U8();
                try
                {
                    var text = XlsbFormulaDecompiler.Decompile(r, _formulas, XlsbFormulaKind.Array, row, column);
                    _arrayAnchors.Add((row, column));
                    return new XElement(M("f"), new XAttribute("t", "array"), new XAttribute("ref", range.ToString()), text);
                }
                catch (Exception ex) when (ex is XlsbFormulaException or InvalidDataException)
                {
                    _warnings.AddCell("[xlsb]: Some formulas could not be read from the .xlsb file and were kept as their values", _sheetName, row, column, ex.Message);
                    return null;
                }
            }
            if (next.Type == XlsbRecordType.ShrFmla)
            {
                var range = r.Range();
                var cce = r.I32();
                var tokens = r.Bytes(cce).ToArray();
                var cb = r.I32();
                var extra = r.Bytes(cb).ToArray();
                _shared[(row, column)] = (tokens, extra, range);
            }
        }

        if (_shared.TryGetValue((anchorRow, anchorColumn), out var shared))
        {
            try
            {
                var text = XlsbFormulaDecompiler.Decompile(shared.Tokens, shared.Extra, _formulas, XlsbFormulaKind.Shared, row, column);
                return new XElement(M("f"), text);
            }
            catch (Exception ex) when (ex is XlsbFormulaException or InvalidDataException or XlsbFormulaDecompiler.SharedFormulaReference)
            {
                _warnings.AddCell("[xlsb]: Some formulas could not be read from the .xlsb file and were kept as their values", _sheetName, row, column, ex.Message);
                return null;
            }
        }
        // Part of an array formula range (or an unknown anchor): the value is all there is.
        return null;
    }

    internal static double DecodeRk(uint rk)
    {
        double value;
        if ((rk & 0x2) != 0)
        {
            value = (int)rk >> 2;
        }
        else
        {
            var bits = (ulong)(rk & 0xFFFFFFFC) << 32;
            value = BitConverter.Int64BitsToDouble((long)bits);
        }
        return (rk & 0x1) != 0 ? value / 100 : value;
    }

    // BrtRangeProtectionIso: the password of the range in the BrtRangeProtection after it, which
    // repeats the cells and the title, with protPwd 0 (MS-XLSB 2.4.767).
    private static XAttribute[]? ReadStrongRangePassword(XlsbPayloadReader r)
    {
        var spinCount = r.U32();
        r.RangeList();
        r.WideString();
        r.Skip(r.I32());
        var hash = r.Bytes(r.I32()).ToArray();
        var salt = r.Bytes(r.I32()).ToArray();
        var algorithm = r.NullableWideString();
        return hash.Length == 0 || string.IsNullOrEmpty(algorithm)
            ? null
            :
            [
                new XAttribute("algorithmName", algorithm),
                new XAttribute("hashValue", Convert.ToBase64String(hash)),
                new XAttribute("saltValue", Convert.ToBase64String(salt)),
                new XAttribute("spinCount", spinCount.ToString(CultureInfo.InvariantCulture)),
            ];
    }

    // BrtRangeProtection (MS-XLSB 2.4.765): a range of Allow Users to Edit Ranges, with its
    // password's 16-bit verifier, its cells, its title and the users who may edit it without the
    // password (a Windows security descriptor). The users are kept as the .xlsx keeps them, as
    // SDDL text (securityDescriptor). When they cannot be converted (off Windows, or a descriptor
    // that is not valid), a range only they could edit would be open to everyone; one with no
    // password of its own is left out, so its cells stay locked by the sheet's protection.
    private XElement? ReadRangeProtection(XlsbPayloadReader r, XAttribute[]? strongPassword)
    {
        var password = r.U16();
        var cells = r.RangeList();
        var title = r.WideString();
        var usersLength = r.Remaining >= 4 ? r.I32() : 0;
        var users = usersLength > 0 && usersLength <= r.Remaining ? r.Bytes(usersLength).ToArray() : [];
        var hasUsers = usersLength > 0;
        if (cells.Count == 0)
            return null;
        var usersSddl = users.Length > 0 ? AllowEditRangeGroups.SddlFromBinary(users) : null;
        if (hasUsers && usersSddl is null)
        {
            if (password == 0 && strongPassword is null)
            {
                _warnings.Add($"[xlsb]: Range \"{title}\" on sheet \"{_sheetName}\" can be edited only by the users listed for it, which FreeX could not read; it was left out, so its cells stay locked while the sheet is protected.");
                return null;
            }
            _warnings.Add($"[xlsb]: The users allowed to edit range \"{title}\" on sheet \"{_sheetName}\" without its password could not be read; everyone now needs the range's password.");
        }
        var range = new XElement(M("protectedRange"),
            new XAttribute("sqref", XlsbCellRange.ToSqref(cells)),
            new XAttribute("name", title));
        if (password != 0)
            range.SetAttributeValue("password", password.ToString("X4", CultureInfo.InvariantCulture));
        if (strongPassword is not null)
            range.Add(strongPassword);
        if (usersSddl is not null)
            range.SetAttributeValue("securityDescriptor", usersSddl);
        return range;
    }

    private static XElement ReadSheetProtection(XlsbPayloadReader r)
    {
        var password = r.U16();
        var locked = r.I32() != 0;
        var protection = new XElement(M("sheetProtection"));
        if (password != 0)
            protection.SetAttributeValue("password", password.ToString("X4", CultureInfo.InvariantCulture));
        if (locked)
            protection.SetAttributeValue("sheet", "1");
        (string Name, bool Default)[] permissions =
        [
            ("objects", false), ("scenarios", false), ("formatCells", true), ("formatColumns", true),
            ("formatRows", true), ("insertColumns", true), ("insertRows", true), ("insertHyperlinks", true),
            ("deleteColumns", true), ("deleteRows", true), ("selectLockedCells", false), ("sort", true),
            ("autoFilter", true), ("pivotTables", true), ("selectUnlockedCells", false),
        ];
        foreach (var (name, fallback) in permissions)
        {
            if (r.Remaining < 4)
                break;
            // 1 = the action is allowed, which is the SpreadsheetML attribute set to false.
            var value = r.I32() == 0;
            if (value != fallback)
                protection.SetAttributeValue(name, value ? "1" : "0");
        }
        return protection;
    }

    private static readonly string[] ValidationTypes = ["none", "whole", "decimal", "list", "date", "time", "textLength", "custom"];

    private static readonly string[] ValidationOperators =
        ["between", "notBetween", "equal", "notEqual", "greaterThan", "lessThan", "greaterThanOrEqual", "lessThanOrEqual"];

    private static readonly string[] ImeModes =
        ["noControl", "off", "on", "disabled", "hiragana", "fullKatakana", "halfKatakana", "fullAlpha", "halfAlpha", "fullHangul", "halfHangul"];

    private XElement? ReadValidation(XlsbPayloadReader r)
    {
        var flags = r.U32();
        var ranges = r.RangeList();
        var errorTitle = r.NullableWideString();
        var error = r.NullableWideString();
        var promptTitle = r.NullableWideString();
        var prompt = r.NullableWideString();
        if (ranges.Count == 0)
            return null;
        var baseRow = ranges.Min(x => x.FirstRow);
        var baseColumn = ranges.Min(x => x.FirstColumn);

        string formula1, formula2;
        try
        {
            formula1 = XlsbFormulaDecompiler.Decompile(r, _formulas, XlsbFormulaKind.DataValidation, baseRow, baseColumn);
            formula2 = XlsbFormulaDecompiler.Decompile(r, _formulas, XlsbFormulaKind.DataValidation, baseRow, baseColumn);
        }
        catch (Exception ex) when (ex is XlsbFormulaException or InvalidDataException or XlsbFormulaDecompiler.SharedFormulaReference)
        {
            _warnings.Add($"[xlsb]: A data validation rule on {_sheetName} could not be read from the .xlsb file and was left out ({ex.Message}).");
            return null;
        }

        var type = (int)(flags & 0xF);
        var errorStyle = (int)((flags >> 4) & 0x7);
        var ime = (int)((flags >> 10) & 0xFF);
        var op = (int)((flags >> 20) & 0xF);
        var validation = new XElement(M("dataValidation"));
        if (type is > 0 and < 8) validation.SetAttributeValue("type", ValidationTypes[type]);
        if (errorStyle == 1) validation.SetAttributeValue("errorStyle", "warning");
        if (errorStyle == 2) validation.SetAttributeValue("errorStyle", "information");
        if (ime is > 0 and < 11) validation.SetAttributeValue("imeMode", ImeModes[ime]);
        if (op is > 0 and < 8) validation.SetAttributeValue("operator", ValidationOperators[op]);
        if ((flags & 0x100) != 0) validation.SetAttributeValue("allowBlank", "1");
        if ((flags & 0x200) != 0) validation.SetAttributeValue("showDropDown", "1");
        if ((flags & 0x40000) != 0) validation.SetAttributeValue("showInputMessage", "1");
        if ((flags & 0x80000) != 0) validation.SetAttributeValue("showErrorMessage", "1");
        if (errorTitle is not null) validation.SetAttributeValue("errorTitle", errorTitle);
        if (error is not null) validation.SetAttributeValue("error", error);
        if (promptTitle is not null) validation.SetAttributeValue("promptTitle", promptTitle);
        if (prompt is not null) validation.SetAttributeValue("prompt", prompt);
        validation.SetAttributeValue("sqref", XlsbCellRange.ToSqref(ranges));
        if (formula1.Length > 0) validation.Add(new XElement(M("formula1"), formula1));
        if (formula2.Length > 0) validation.Add(new XElement(M("formula2"), formula2));
        return validation;
    }

    private static XElement ReadPageSetup(XlsbPayloadReader r)
    {
        var paper = r.I32();
        var scale = r.I32();
        var hDpi = r.I32();
        var vDpi = r.I32();
        var copies = r.I32();
        var firstPage = r.I32();
        var fitWidth = r.I32();
        var fitHeight = r.I32();
        var flags = r.U16();
        var relId = r.Remaining >= 4 ? r.NullableWideString() : null;

        var setup = new XElement(M("pageSetup"));
        if (paper != 1) setup.SetAttributeValue("paperSize", paper);
        if (scale != 100) setup.SetAttributeValue("scale", scale);
        if (firstPage != 1) setup.SetAttributeValue("firstPageNumber", firstPage);
        if (fitWidth != 1) setup.SetAttributeValue("fitToWidth", fitWidth);
        if (fitHeight != 1) setup.SetAttributeValue("fitToHeight", fitHeight);
        if ((flags & 0x0001) != 0) setup.SetAttributeValue("pageOrder", "overThenDown");
        if ((flags & 0x0040) == 0) setup.SetAttributeValue("orientation", (flags & 0x0002) != 0 ? "landscape" : "portrait");
        if ((flags & 0x0008) != 0) setup.SetAttributeValue("blackAndWhite", "1");
        if ((flags & 0x0010) != 0) setup.SetAttributeValue("draft", "1");
        if ((flags & 0x0020) != 0) setup.SetAttributeValue("cellComments", (flags & 0x0100) != 0 ? "atEnd" : "asDisplayed");
        if ((flags & 0x0080) != 0) setup.SetAttributeValue("useFirstPageNumber", "1");
        var errors = (flags >> 9) & 0x3;
        if (errors != 0) setup.SetAttributeValue("errors", errors switch { 1 => "blank", 2 => "dash", _ => "NA" });
        if (hDpi != 600) setup.SetAttributeValue("horizontalDpi", hDpi);
        if (vDpi != 600) setup.SetAttributeValue("verticalDpi", vDpi);
        if (copies != 1) setup.SetAttributeValue("copies", copies);
        if (!string.IsNullOrEmpty(relId)) setup.SetAttributeValue(Rel + "id", relId);
        return setup;
    }

    internal static XElement? ReadHeaderFooter(XlsbPayloadReader r)
    {
        var flags = r.U16();
        var headerFooter = new XElement(M("headerFooter"));
        if ((flags & 0x1) != 0) headerFooter.SetAttributeValue("differentOddEven", "1");
        if ((flags & 0x2) != 0) headerFooter.SetAttributeValue("differentFirst", "1");
        if ((flags & 0x4) == 0) headerFooter.SetAttributeValue("scaleWithDoc", "0");
        if ((flags & 0x8) == 0) headerFooter.SetAttributeValue("alignWithMargins", "0");
        foreach (var part in new[] { "oddHeader", "oddFooter", "evenHeader", "evenFooter", "firstHeader", "firstFooter" })
        {
            if (r.Remaining < 4)
                break;
            var text = r.NullableWideString();
            if (!string.IsNullOrEmpty(text))
                headerFooter.Add(new XElement(M(part), text));
        }
        return headerFooter.HasAttributes || headerFooter.HasElements ? headerFooter : null;
    }
}
