using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// Converts a PivotTable part between SpreadsheetML (pivotTableN.xml) and BIFF12 (pivotTableN.bin,
/// [MS-XLSB] 2.1.7.40): the view, its location, pivot fields and items, row/column/page/data fields,
/// the row and column lines, label and value filters and the style. Formats, conditional formats and
/// chart formats are left out with a warning; OLAP views and data-field sort scopes are not written.
/// </summary>
internal static class XlsbPivotTablePart
{
    public const string ContentType = "application/vnd.ms-excel.pivotTable";
    public const string XmlContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotTable+xml";

    private const int MultipleItems = 0x001000FE;
    private const int DefaultBaseItem = 0x00100100;

    /// <summary>PivotItemType ([MS-XLSB] 2.5.105) in SpreadsheetML's ST_ItemType names.</summary>
    private static readonly string[] ItemTypes =
        ["data", "default", "sum", "countA", "avg", "max", "min", "product", "count", "stdDev", "stdDevP", "var", "varP", "grand", "blank"];

    /// <summary>DataConsolidationFunction ([MS-XLSB] 2.5.28) in ST_DataConsolidateFunction names.</summary>
    private static readonly string[] Subtotals =
        ["sum", "count", "average", "max", "min", "product", "countNums", "stdDev", "stdDevp", "var", "varp"];

    /// <summary>ShowDataAs ([MS-XLSB] 2.5.134) in ST_ShowDataAs names.</summary>
    private static readonly string[] ShowDataAs =
        ["normal", "difference", "percent", "percentDiff", "runTotal", "percentOfRow", "percentOfCol", "percentOfTotal", "index"];

    /// <summary>ShowDataAs values 9..14, which only Excel 2010's BrtSXDI14 carries (x14:dataField/@pivotShowAs).</summary>
    private static readonly string[] ShowDataAs14 =
        ["percentOfParentRow", "percentOfParentCol", "percentOfParent", "percentOfRunningTotal", "rankAscending", "rankDescending"];

    private static readonly XNamespace X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private const string X14DataFieldUri = "{E15A36E0-9728-4e99-A89B-3F7291B0FE68}";
    private static readonly XNamespace FreeXPivot = "urn:freex:pivot:2026";
    private const string X14PivotFieldUri = "{2946ED86-A175-432A-8AC1-64E0C546D7DE}";

    /// <summary>BrtFRTBegin's ProductVersion for Excel 2010 future records, as Excel writes it.</summary>
    private const int Excel2010FrtVersion = 0x0E02;

    /// <summary>PivotFilterType values 0..65 in ST_PivotFilterType names.</summary>
    private static readonly string[] FilterTypes =
    [
        "unknown", "count", "percent", "sum",
        "captionEqual", "captionNotEqual", "captionBeginsWith", "captionNotBeginsWith", "captionEndsWith", "captionNotEndsWith",
        "captionContains", "captionNotContains", "captionGreaterThan", "captionGreaterThanOrEqual", "captionLessThan",
        "captionLessThanOrEqual", "captionBetween", "captionNotBetween",
        "valueEqual", "valueNotEqual", "valueGreaterThan", "valueGreaterThanOrEqual", "valueLessThan", "valueLessThanOrEqual",
        "valueBetween", "valueNotBetween",
        "dateEqual", "dateOlderThan", "dateNewerThan", "dateBetween", "tomorrow", "today", "yesterday", "nextWeek", "thisWeek",
        "lastWeek", "nextMonth", "thisMonth", "lastMonth", "nextQuarter", "thisQuarter", "lastQuarter", "nextYear", "thisYear",
        "lastYear", "yearToDate", "Q1", "Q2", "Q3", "Q4", "M1", "M2", "M3", "M4", "M5", "M6", "M7", "M8", "M9", "M10", "M11", "M12",
        "dateNotEqual", "dateOlderThanOrEqual", "dateNewerThanOrEqual", "dateNotBetween",
    ];

    // BrtBeginSXView flag bits, counted from the start of the record (bVerSxMacro is bits 0-7).
    // (bit, attribute, default, stored inverted)
    private static readonly (int Bit, string Attribute, bool Default, bool Inverted)[] ViewFlags =
    [
        (8, "showItems", true, false), (9, "editData", false, false), (10, "disableFieldList", false, false),
        (12, "showCalcMbrs", true, true), (13, "visualTotals", true, true), (14, "showMultipleLabel", true, false),
        (16, "showDataDropDown", true, true), (20, "showDrill", true, true), (21, "printDrill", false, false),
        (22, "showMemberPropertyTips", true, false), (23, "showDataTips", true, true), (31, "showHeaders", true, true),
        (33, "asteriskTotals", false, false), (34, "showEmptyRow", false, false), (35, "showEmptyCol", false, false),
        (36, "enableWizard", true, false), (37, "enableDrill", true, false), (38, "enableFieldProperties", true, false),
        (39, "preserveFormatting", true, false), (40, "useAutoFormatting", false, false), (41, "showError", false, false),
        (42, "showMissing", true, false), (43, "pageOverThenDown", false, false), (44, "subtotalHiddenItems", false, false),
        (45, "rowGrandTotals", true, false), (46, "colGrandTotals", true, false), (47, "fieldPrintTitles", false, false),
        (49, "itemPrintTitles", false, false), (50, "mergeItem", false, false),
        (56, "applyNumberFormats", false, false), (57, "applyFontFormats", false, false), (58, "applyAlignmentFormats", false, false),
        (59, "applyBorderFormats", false, false), (60, "applyPatternFormats", false, false), (61, "applyWidthHeightFormats", false, false),
        (64, "compact", true, false), (65, "outline", false, false), (66, "outlineData", false, false), (67, "compactData", true, false),
        (68, "gridDropZones", false, true), (69, "published", false, false), (72, "immersive", true, true),
        (73, "multipleFieldFilters", true, true), (76, "fieldListSortAscending", false, false), (78, "customListSort", true, true),
    ];

    // BrtBeginSXVD: first flag word (bits 0-31), second flag word (bits 0-31 of the word after ifmt).
    private static readonly (int Bit, string Attribute, bool Default, bool Inverted)[] FieldFlags1 =
    [
        (8, "defaultSubtotal", true, false), (9, "sumSubtotal", false, false), (10, "countASubtotal", false, false),
        (11, "avgSubtotal", false, false), (12, "maxSubtotal", false, false), (13, "minSubtotal", false, false),
        (14, "productSubtotal", false, false), (15, "countSubtotal", false, false), (16, "stdDevSubtotal", false, false),
        (17, "stdDevPSubtotal", false, false), (18, "varSubtotal", false, false), (19, "varPSubtotal", false, false),
        (25, "showDropDowns", true, true), (28, "compact", true, false),
    ];

    private static readonly (int Bit, string Attribute, bool Default, bool Inverted)[] FieldFlags2 =
    [
        (0, "dragToRow", true, false), (1, "dragToCol", true, false), (2, "dragToPage", true, false), (3, "dragOff", true, false),
        (4, "dragToData", true, false), (5, "showAll", true, false), (6, "outline", true, false), (7, "insertBlankRow", false, false),
        (8, "subtotalTop", true, false), (9, "serverField", false, false), (11, "insertPageBreak", false, false),
        (14, "autoShow", false, false), (15, "topAutoShow", true, false), (16, "hideNewItems", false, false),
        (17, "measureFilter", false, false), (18, "includeNewItemsInFilter", false, true),
        (19, "multipleItemSelectionAllowed", false, false), (20, "nonAutoSortDefault", false, false),
    ];

    // ---------------------------------------------------------------- write

    public static byte[] Write(XElement pivot, string sheetName, XlsbWarnings warnings)
    {
        Validate(pivot);
        var name = pivot.Attr("name") ?? "PivotTable1";
        using var stream = new MemoryStream();
        var writer = new XlsbRecordWriter(stream);
        var b = new XlsbRecordBuilder();

        WriteView(writer, b, pivot);

        var location = pivot.Element(M("location"));
        XlsbCellRange.TryParse(location?.Attr("ref"), out var range);
        writer.Write(XlsbRecordType.BeginSXLocation, b.Clear()
            .Range(range)
            .I32(range.FirstRow + (location?.IntAttr("firstHeaderRow") ?? 1))
            .I32(range.FirstRow + (location?.IntAttr("firstDataRow") ?? 1))
            .I32(range.FirstColumn + (location?.IntAttr("firstDataCol") ?? 1))
            .I32(location?.IntAttr("rowPageCount") ?? 0)
            .I32(location?.IntAttr("colPageCount") ?? 0));
        writer.Write(XlsbRecordType.EndSXLocation);

        var fields = pivot.Element(M("pivotFields"))?.Elements(M("pivotField")).ToList() ?? [];
        writer.Write(XlsbRecordType.BeginSXVDs, b.Clear().I32(fields.Count));
        var noRepeatedLabels = FreeXRepeatItemLabelsOff(pivot);
        foreach (var field in fields)
            WriteField(writer, b, field, noRepeatedLabels);
        writer.Write(XlsbRecordType.EndSXVDs);

        WriteFieldList(writer, b, pivot.Element(M("rowFields")), XlsbRecordType.BeginISXVDRws, XlsbRecordType.EndISXVDRws);
        WriteLines(writer, b, pivot.Element(M("rowItems")), XlsbRecordType.BeginSXLIRws, XlsbRecordType.EndSXLIRws);
        WriteFieldList(writer, b, pivot.Element(M("colFields")), XlsbRecordType.BeginISXVDCols, XlsbRecordType.EndISXVDCols);
        WriteLines(writer, b, pivot.Element(M("colItems")), XlsbRecordType.BeginSXLICols, XlsbRecordType.EndSXLICols);

        var pageFields = pivot.Element(M("pageFields"))?.Elements(M("pageField")).ToList() ?? [];
        if (pageFields.Count > 0)
        {
            writer.Write(XlsbRecordType.BeginSXPIs, b.Clear().I32(pageFields.Count));
            foreach (var page in pageFields)
            {
                writer.Write(XlsbRecordType.BeginSXPI, b.Clear()
                    .I32(page.IntAttr("fld"))
                    .I32(page.Attribute("item") is null ? MultipleItems : page.IntAttr("item"))
                    .I32(page.IntAttr("hier", -1))
                    .U8(0));
                writer.Write(XlsbRecordType.EndSXPI);
            }
            writer.Write(XlsbRecordType.EndSXPIs);
        }

        var dataFields = pivot.Element(M("dataFields"))?.Elements(M("dataField")).ToList() ?? [];
        if (dataFields.Count > 0)
        {
            writer.Write(XlsbRecordType.BeginSXDIs, b.Clear().I32(dataFields.Count));
            foreach (var data in dataFields)
            {
                var displayName = data.Attr("name");
                b.Clear()
                    .I32(data.IntAttr("fld"))
                    .I32(Math.Max(0, Array.IndexOf(Subtotals, data.Attr("subtotal") ?? "sum")))
                    .I32(Math.Max(0, Array.IndexOf(ShowDataAs, data.Attr("showDataAs") ?? "normal")))
                    .I32(data.IntAttr("baseField", -1))
                    .I32(data.Attribute("baseItem") is null ? DefaultBaseItem : (int)data.UIntAttr("baseItem"))
                    .I32(data.IntAttr("numFmtId"))
                    .U8(displayName is null ? 0 : 1);
                if (displayName is not null)
                    b.WideString(displayName);
                writer.Write(XlsbRecordType.BeginSXDI, b);
                var showAs14 = Array.IndexOf(ShowDataAs14, PivotShowAs(data));
                if (showAs14 >= 0)
                {
                    // FRTSXDI: BrtFRTBegin, BrtSXDI14 (FRTBlank, df, isxvd = -1, no unique name), BrtFRTEnd.
                    writer.Write(XlsbRecordType.FrtBegin, b.Clear().U16(Excel2010FrtVersion).U16(0));
                    writer.Write(XlsbRecordType.SXDI14, b.Clear().I32(0).I32(9 + showAs14).I32(-1).U8(0));
                    writer.Write(XlsbRecordType.FrtEnd);
                }
                writer.Write(XlsbRecordType.EndSXDI);
            }
            writer.Write(XlsbRecordType.EndSXDIs);
        }

        var filters = pivot.Element(M("filters"))?.Elements(M("filter")).ToList() ?? [];
        if (filters.Count > 0)
        {
            writer.Write(XlsbRecordType.BeginPtFilters, b.Clear().I32(filters.Count));
            foreach (var filter in filters)
                WriteFilter(writer, b, filter, warnings);
            writer.Write(XlsbRecordType.EndPtFilters);
        }

        if (pivot.Element(M("pivotTableStyleInfo")) is { } style)
        {
            var styleFlags = (style.BoolAttr("showLastColumn") ? 0x02 : 0)
                             | (style.BoolAttr("showRowStripes") ? 0x04 : 0)
                             | (style.BoolAttr("showColStripes") ? 0x08 : 0)
                             | (style.BoolAttr("showRowHeaders") ? 0x10 : 0)
                             | (style.BoolAttr("showColHeaders") ? 0x20 : 0);
            writer.Write(XlsbRecordType.TableStyleClient, b.Clear().U16(styleFlags).NullableWideString(style.Attr("name")));
        }

        foreach (var element in pivot.Elements())
        {
            switch (element.Name.LocalName)
            {
                case "formats" or "conditionalFormats" or "chartFormats" when element.HasElements:
                    warnings.Add($"[xlsb]: Formatting applied to parts of the PivotTable \"{name}\" on sheet \"{sheetName}\" is not written to .xlsb files yet; the PivotTable keeps its style.");
                    break;
            }
        }
        // A Show Values As base item that names no item of its base field has no index to store.
        if (pivot.Descendants(FreeXPivot + "dataField").Any(e => e.Attribute("baseItem") is not null))
            warnings.Add($"[xlsb]: A \"Show Values As\" base item in the PivotTable \"{name}\" on sheet \"{sheetName}\" names no item of its base field, so it is not written to the .xlsb file.");

        writer.Write(XlsbRecordType.EndSXView);
        return stream.ToArray();
    }

    /// <summary>Throws <see cref="XlsbPivotNotSupportedException"/> for views this writer cannot encode.</summary>
    public static void Validate(XElement pivot)
    {
        if (pivot.Element(M("pivotHierarchies")) is not null || pivot.Element(M("rowHierarchiesUsage")) is not null ||
            pivot.Element(M("colHierarchiesUsage")) is not null)
            throw new XlsbPivotNotSupportedException("it is an OLAP PivotTable");
        if (!XlsbCellRange.TryParse(pivot.Element(M("location"))?.Attr("ref"), out _))
            throw new XlsbPivotNotSupportedException("it has no location");
        foreach (var field in pivot.Element(M("pivotFields"))?.Elements(M("pivotField")) ?? [])
        {
            if (field.Element(M("autoSortScope")) is not null)
                throw new XlsbPivotNotSupportedException("a field is sorted by its values");
        }
        foreach (var filter in pivot.Element(M("filters"))?.Elements(M("filter")) ?? [])
        {
            if (Array.IndexOf(FilterTypes, filter.Attr("type")) < 0)
                throw new XlsbPivotNotSupportedException("it has a filter FreeX cannot write");
        }
    }

    private static void WriteView(XlsbRecordWriter writer, XlsbRecordBuilder b, XElement pivot)
    {
        var bits = new byte[12];
        bits[0] = (byte)pivot.IntAttr("createdVersion");
        foreach (var (bit, attribute, fallback, inverted) in ViewFlags)
            SetBit(bits, bit, pivot.BoolAttr(attribute, fallback) != inverted);
        var indent = Math.Clamp(pivot.IntAttr("indent", 1), 0, 127);
        bits[3] = (byte)((bits[3] & 0x80) | indent);
        SetBit(bits, 48, true); // Excel always sets this unused bit
        SetBit(bits, 51, true); // fDisplayData: the data caption is always stored

        var grandTotal = pivot.Attr("grandTotalCaption");
        var error = pivot.Attr("errorCaption");
        var missing = pivot.Attr("missingCaption");
        var pageStyle = pivot.Attr("pageStyle");
        var tableStyle = pivot.Attr("pivotTableStyle");
        var vacated = pivot.Attr("vacatedStyle");
        var tag = pivot.Attr("tag");
        var colHeader = pivot.Attr("colHeaderCaption");
        var rowHeader = pivot.Attr("rowHeaderCaption");
        SetBit(bits, 52, grandTotal is not null);
        SetBit(bits, 53, pageStyle is not null);
        SetBit(bits, 54, tableStyle is not null);
        SetBit(bits, 55, vacated is not null);
        SetBit(bits, 62, tag is not null);
        SetBit(bits, 70, error is null);
        SetBit(bits, 71, missing is null);
        SetBit(bits, 74, rowHeader is not null);
        SetBit(bits, 75, colHeader is not null);

        b.Clear().Bytes(bits)
            .U8(pivot.BoolAttr("dataOnRows") ? 1 : 2)
            .U8(pivot.IntAttr("pageWrap"))
            .U8(pivot.IntAttr("updatedVersion"))
            .U8(pivot.IntAttr("minRefreshableVersion"))
            .I32(pivot.IntAttr("dataPosition", -1))
            .U16(pivot.IntAttr("autoFormatId", 1))
            .U16(0)
            .I32(pivot.IntAttr("chartFormat"))
            .I32(pivot.IntAttr("cacheId"))
            .WideString(pivot.Attr("name") ?? "PivotTable1")
            .WideString(pivot.Attr("dataCaption") ?? "Values");
        foreach (var text in new[] { grandTotal, error, missing, pageStyle, tableStyle, vacated, tag, colHeader, rowHeader })
        {
            if (text is not null)
                b.WideString(text);
        }
        writer.Write(XlsbRecordType.BeginSXView, b);
    }

    private static void WriteField(XlsbRecordWriter writer, XlsbRecordBuilder b, XElement field, bool noRepeatedLabels)
    {
        var flags1 = field.Attr("axis") switch
        {
            "axisRow" => 0x1,
            "axisCol" => 0x2,
            "axisPage" => 0x4,
            _ => 0,
        };
        if (field.BoolAttr("dataField")) flags1 |= 0x8;
        foreach (var (bit, attribute, fallback, inverted) in FieldFlags1)
        {
            if (field.BoolAttr(attribute, fallback) != inverted)
                flags1 |= 1 << bit;
        }
        var name = field.Attr("name");
        var subtotalCaption = field.Attr("subtotalCaption");
        if (name is not null) flags1 |= 1 << 29;
        if (subtotalCaption is not null) flags1 |= 1 << 30;

        var flags2 = 0;
        foreach (var (bit, attribute, fallback, inverted) in FieldFlags2)
        {
            if (field.BoolAttr(attribute, fallback) != inverted)
                flags2 |= 1 << bit;
        }
        switch (field.Attr("sortType"))
        {
            case "ascending":
                flags2 |= 0x1000 | 0x2000;
                break;
            case "descending":
                flags2 |= 0x1000;
                break;
        }

        b.Clear()
            .U32((uint)flags1)
            .I32(field.IntAttr("numFmtId"))
            .U32((uint)flags2)
            .I32(field.IntAttr("itemPageCount", 10))
            .I32(field.IntAttr("rankBy", -1));
        if (name is not null) b.WideString(name);
        if (subtotalCaption is not null) b.WideString(subtotalCaption);
        writer.Write(XlsbRecordType.BeginSXVD, b);

        var items = field.Element(M("items"))?.Elements(M("item")).ToList() ?? [];
        if (items.Count > 0)
        {
            writer.Write(XlsbRecordType.BeginSXVIs, b.Clear().I32(items.Count));
            foreach (var item in items)
            {
                var type = Math.Max(0, Array.IndexOf(ItemTypes, item.Attr("t") ?? "data"));
                var displayName = item.Attr("n");
                var itemFlags = (item.BoolAttr("h") ? 0x01 : 0)
                                | (item.BoolAttr("sd", true) ? 0 : 0x02)
                                | (item.BoolAttr("f") ? 0x04 : 0)
                                | (item.BoolAttr("m") ? 0x08 : 0)
                                | (displayName is not null ? 0x10 : 0);
                b.Clear().U8(type).U16(itemFlags).I32(type == 0 ? item.IntAttr("x") : -1);
                if (displayName is not null)
                    b.WideString(displayName);
                writer.Write(XlsbRecordType.BeginSXVI, b);
                writer.Write(XlsbRecordType.EndSXVI);
            }
            writer.Write(XlsbRecordType.EndSXVIs);
        }
        // FreeX marks "Repeat Item Labels" off in its own extension, which .xlsb cannot hold; say it
        // explicitly on the axis fields instead.
        var fillDownLabels = FillDownLabels(field)
            ?? (noRepeatedLabels && field.Attr("axis") is "axisRow" or "axisCol" ? false : null);
        if (fillDownLabels is { } fillDown)
        {
            // FRTSXVD: BrtFRTBegin, BrtSXVD14 (FRTBlank, fFillDownLabels, fIgnorable), BrtFRTEnd.
            writer.Write(XlsbRecordType.FrtBegin, b.Clear().U16(Excel2010FrtVersion).U16(0));
            writer.Write(XlsbRecordType.SXVD14, b.Clear().I32(0).I32(fillDown ? 1 : 0).I32(0));
            writer.Write(XlsbRecordType.FrtEnd);
        }
        writer.Write(XlsbRecordType.EndSXVD);
    }

    private static void WriteFieldList(XlsbRecordWriter writer, XlsbRecordBuilder b, XElement? list, int begin, int end)
    {
        var fields = list?.Elements(M("field")).Select(f => f.IntAttr("x")).ToList() ?? [];
        if (fields.Count == 0)
            return;
        b.Clear().I32(fields.Count);
        foreach (var field in fields)
            b.I32(field);
        writer.Write(begin, b);
        writer.Write(end);
    }

    private static void WriteLines(XlsbRecordWriter writer, XlsbRecordBuilder b, XElement? lines, int begin, int end)
    {
        var items = lines?.Elements(M("i")).ToList() ?? [];
        if (items.Count == 0)
            return;
        writer.Write(begin, b.Clear().I32(items.Count));
        foreach (var line in items)
        {
            var entries = line.Elements(M("x")).Select(x => x.IntAttr("v")).ToList();
            writer.Write(XlsbRecordType.BeginSXLI, b.Clear()
                .U16(line.IntAttr("r"))
                .U8(Math.Max(0, Array.IndexOf(ItemTypes, line.Attr("t") ?? "data")))
                .U8(0)
                .I32(entries.Count)
                .I32(line.IntAttr("i")));
            if (entries.Count > 0)
            {
                b.Clear();
                foreach (var entry in entries)
                    b.I32(entry);
                writer.Write(XlsbRecordType.BeginISXVIs, b);
                writer.Write(XlsbRecordType.EndISXVIs);
            }
            writer.Write(XlsbRecordType.EndSXLI);
        }
        writer.Write(end);
    }

    private static void WriteFilter(XlsbRecordWriter writer, XlsbRecordBuilder b, XElement filter, XlsbWarnings warnings)
    {
        var name = filter.Attr("name");
        var description = filter.Attr("description");
        var value1 = filter.Attr("stringValue1");
        var value2 = filter.Attr("stringValue2");
        var flags = (name is not null ? 0x1 : 0) | (description is not null ? 0x2 : 0) | (value1 is not null ? 0x4 : 0) | (value2 is not null ? 0x8 : 0);
        b.Clear()
            .I32(filter.IntAttr("fld"))
            .I32(filter.IntAttr("mpFld", -1))
            .I32(Array.IndexOf(FilterTypes, filter.Attr("type")))
            .I32(filter.IntAttr("evalOrder"))
            .I32(filter.IntAttr("id"))
            .I32(filter.IntAttr("iMeasureFld", -1))
            .I32(filter.IntAttr("iMeasureHier", -1))
            .U16(flags);
        foreach (var text in new[] { name, description, value1, value2 })
        {
            if (text is not null)
                b.WideString(text);
        }
        writer.Write(XlsbRecordType.BeginPtFilter, b);
        if (filter.Element(M("autoFilter")) is { } autoFilter)
            XlsbAutoFilterCodec.Write(writer, autoFilter, warnings);
        writer.Write(XlsbRecordType.EndPtFilter);
    }

    /// <summary>The Excel 2010 Show Values As mode in the data field's x14 extension, if any.</summary>
    private static string? PivotShowAs(XElement dataField) =>
        dataField.Element(M("extLst"))?.Elements(M("ext"))
            .Where(e => string.Equals(e.Attr("uri"), X14DataFieldUri, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Element(X14 + "dataField")?.Attr("pivotShowAs"))
            .FirstOrDefault(v => v is not null);

    /// <summary>Repeat Item Labels as the pivot field's x14 extension states it (fillDownLabels), if it does.</summary>
    private static bool? FillDownLabels(XElement field) =>
        field.Element(M("extLst"))?.Elements(M("ext"))
            .Where(e => string.Equals(e.Attr("uri"), X14PivotFieldUri, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Element(X14 + "pivotField"))
            .Where(f => f?.Attribute("fillDownLabels") is not null)
            .Select(f => (bool?)f!.BoolAttr("fillDownLabels"))
            .FirstOrDefault();

    /// <summary>Whether FreeX's own pivot extension (fx:tableProps) turns Repeat Item Labels off.</summary>
    private static bool FreeXRepeatItemLabelsOff(XElement pivot) =>
        pivot.Element(M("extLst"))?.Elements(M("ext"))
            .Select(e => e.Element(FreeXPivot + "tableProps"))
            .Any(t => t?.Attribute("repeatItemLabels") is not null && !t.BoolAttr("repeatItemLabels", true)) == true;

    private static void SetBit(byte[] bits, int bit, bool value)
    {
        if (value)
            bits[bit >> 3] |= (byte)(1 << (bit & 7));
        else
            bits[bit >> 3] &= (byte)~(1 << (bit & 7));
    }

    private static bool GetBit(ReadOnlySpan<byte> bits, int bit) => (bits[bit >> 3] & (1 << (bit & 7))) != 0;

    // ---------------------------------------------------------------- read

    public static XDocument Read(byte[] bytes)
    {
        var records = XlsbRecordReader.ReadAll(bytes).ToList();
        var root = new XElement(M("pivotTableDefinition"));
        var children = new List<XElement>();
        XElement? currentDataField = null;
        XElement? fields = null, field = null, items = null, lines = null, line = null, pages = null, dataFields = null, filters = null, filter = null;
        for (var i = 0; i < records.Count; i++)
        {
            var record = records[i];
            var r = new XlsbPayloadReader(record.Data);
            switch (record.Type)
            {
                case XlsbRecordType.BeginSXView:
                    ReadView(r, root);
                    break;
                case XlsbRecordType.BeginSXLocation:
                {
                    var range = r.Range();
                    var location = new XElement(M("location"),
                        new XAttribute("ref", range.ToString()),
                        new XAttribute("firstHeaderRow", r.I32() - range.FirstRow),
                        new XAttribute("firstDataRow", r.I32() - range.FirstRow),
                        new XAttribute("firstDataCol", r.I32() - range.FirstColumn));
                    var rowPages = r.I32();
                    var colPages = r.I32();
                    if (rowPages != 0) location.SetAttributeValue("rowPageCount", rowPages);
                    if (colPages != 0) location.SetAttributeValue("colPageCount", colPages);
                    children.Add(location);
                    break;
                }
                case XlsbRecordType.BeginSXVDs:
                    fields = new XElement(M("pivotFields"), new XAttribute("count", r.I32()));
                    children.Add(fields);
                    break;
                case XlsbRecordType.BeginSXVD:
                    field = ReadField(r);
                    fields?.Add(field);
                    break;
                case XlsbRecordType.BeginSXVIs:
                    items = new XElement(M("items"), new XAttribute("count", r.I32()));
                    field?.Add(items);
                    break;
                case XlsbRecordType.BeginSXVI:
                {
                    var type = r.U8();
                    var flags = r.U16();
                    var cacheIndex = r.I32();
                    var item = new XElement(M("item"));
                    if ((flags & 0x10) != 0) item.SetAttributeValue("n", r.WideString());
                    if (type != 0) item.SetAttributeValue("t", type < ItemTypes.Length ? ItemTypes[type] : "data");
                    if ((flags & 0x01) != 0) item.SetAttributeValue("h", "1");
                    if ((flags & 0x02) != 0) item.SetAttributeValue("sd", "0");
                    if ((flags & 0x04) != 0) item.SetAttributeValue("f", "1");
                    if ((flags & 0x08) != 0) item.SetAttributeValue("m", "1");
                    if (type == 0) item.SetAttributeValue("x", cacheIndex);
                    items?.Add(item);
                    break;
                }
                case XlsbRecordType.SXVD14 when field is not null:
                {
                    r.I32(); // FRTBlank
                    var fillDown = r.I32() != 0;
                    field.Add(new XElement(M("extLst"),
                        new XElement(M("ext"),
                            new XAttribute("uri", X14PivotFieldUri),
                            new XAttribute(XNamespace.Xmlns + "x14", X14.NamespaceName),
                            new XElement(X14 + "pivotField", new XAttribute("fillDownLabels", fillDown ? "1" : "0")))));
                    break;
                }
                case XlsbRecordType.EndSXVD:
                    field = null;
                    items = null;
                    break;
                case XlsbRecordType.BeginISXVDRws:
                case XlsbRecordType.BeginISXVDCols:
                {
                    var count = r.I32();
                    var list = new XElement(M(record.Type == XlsbRecordType.BeginISXVDRws ? "rowFields" : "colFields"), new XAttribute("count", count));
                    for (var k = 0; k < count; k++)
                        list.Add(new XElement(M("field"), new XAttribute("x", r.I32())));
                    children.Add(list);
                    break;
                }
                case XlsbRecordType.BeginSXLIRws:
                case XlsbRecordType.BeginSXLICols:
                    lines = new XElement(M(record.Type == XlsbRecordType.BeginSXLIRws ? "rowItems" : "colItems"), new XAttribute("count", r.I32()));
                    children.Add(lines);
                    break;
                case XlsbRecordType.BeginSXLI:
                {
                    var repeat = r.U16();
                    var type = r.U8();
                    r.U8();
                    r.I32();
                    var data = r.I32();
                    line = new XElement(M("i"));
                    if (type != 0) line.SetAttributeValue("t", type < ItemTypes.Length ? ItemTypes[type] : "data");
                    if (repeat != 0) line.SetAttributeValue("r", repeat);
                    if (data != 0) line.SetAttributeValue("i", data);
                    lines?.Add(line);
                    break;
                }
                case XlsbRecordType.BeginISXVIs:
                    while (r.Remaining >= 4)
                    {
                        var value = r.I32();
                        line?.Add(value == 0 ? new XElement(M("x")) : new XElement(M("x"), new XAttribute("v", value)));
                    }
                    break;
                case XlsbRecordType.BeginSXPIs:
                    pages = new XElement(M("pageFields"), new XAttribute("count", r.I32()));
                    children.Add(pages);
                    break;
                case XlsbRecordType.BeginSXPI:
                {
                    var page = new XElement(M("pageField"), new XAttribute("fld", r.I32()));
                    var item = r.I32();
                    var hierarchy = r.I32();
                    if (item != MultipleItems) page.SetAttributeValue("item", item);
                    page.SetAttributeValue("hier", hierarchy);
                    pages?.Add(page);
                    break;
                }
                case XlsbRecordType.BeginSXDIs:
                    dataFields = new XElement(M("dataFields"), new XAttribute("count", r.I32()));
                    children.Add(dataFields);
                    break;
                case XlsbRecordType.BeginSXDI:
                {
                    var fld = r.I32();
                    var subtotal = r.I32();
                    var showAs = r.I32();
                    var baseField = r.I32();
                    var baseItem = r.I32();
                    var numFmt = r.I32();
                    var hasName = r.U8();
                    var data = new XElement(M("dataField"));
                    if (hasName == 1) data.SetAttributeValue("name", r.WideString());
                    data.SetAttributeValue("fld", fld);
                    if (subtotal > 0 && subtotal < Subtotals.Length) data.SetAttributeValue("subtotal", Subtotals[subtotal]);
                    if (showAs > 0 && showAs < ShowDataAs.Length) data.SetAttributeValue("showDataAs", ShowDataAs[showAs]);
                    if (baseField != -1) data.SetAttributeValue("baseField", baseField);
                    if (baseItem != DefaultBaseItem) data.SetAttributeValue("baseItem", (uint)baseItem);
                    if (numFmt != 0) data.SetAttributeValue("numFmtId", numFmt);
                    dataFields?.Add(data);
                    currentDataField = data;
                    break;
                }
                case XlsbRecordType.SXDI14 when currentDataField is not null:
                {
                    r.I32(); // FRTBlank
                    var showAs = r.I32();
                    if (showAs >= 9 && showAs - 9 < ShowDataAs14.Length)
                    {
                        currentDataField.SetAttributeValue("showDataAs", null);
                        currentDataField.Add(new XElement(M("extLst"),
                            new XElement(M("ext"),
                                new XAttribute("uri", X14DataFieldUri),
                                new XAttribute(XNamespace.Xmlns + "x14", X14.NamespaceName),
                                new XElement(X14 + "dataField", new XAttribute("pivotShowAs", ShowDataAs14[showAs - 9])))));
                    }
                    break;
                }
                case XlsbRecordType.EndSXDI:
                    currentDataField = null;
                    break;
                case XlsbRecordType.BeginPtFilters:
                    filters = new XElement(M("filters"), new XAttribute("count", r.I32()));
                    children.Add(filters);
                    break;
                case XlsbRecordType.BeginPtFilter:
                {
                    var fld = r.I32();
                    var memberField = r.I32();
                    var type = r.I32();
                    var evalOrder = r.I32();
                    var id = r.I32();
                    var measureField = r.I32();
                    var measureHierarchy = r.I32();
                    var flags = r.U16();
                    filter = new XElement(M("filter"), new XAttribute("fld", fld));
                    if (memberField != -1) filter.SetAttributeValue("mpFld", memberField);
                    filter.SetAttributeValue("type", type >= 0 && type < FilterTypes.Length ? FilterTypes[type] : "unknown");
                    if (evalOrder != 0) filter.SetAttributeValue("evalOrder", evalOrder);
                    filter.SetAttributeValue("id", id);
                    if (measureHierarchy != -1) filter.SetAttributeValue("iMeasureHier", measureHierarchy);
                    if (measureField != -1) filter.SetAttributeValue("iMeasureFld", measureField);
                    if ((flags & 0x1) != 0) filter.SetAttributeValue("name", r.WideString());
                    if ((flags & 0x2) != 0) filter.SetAttributeValue("description", r.WideString());
                    if ((flags & 0x4) != 0) filter.SetAttributeValue("stringValue1", r.WideString());
                    if ((flags & 0x8) != 0) filter.SetAttributeValue("stringValue2", r.WideString());
                    filters?.Add(filter);
                    break;
                }
                case XlsbRecordType.BeginAFilter when filter is not null:
                    filter.Add(XlsbAutoFilterCodec.Read(records, ref i));
                    break;
                case XlsbRecordType.EndPtFilter:
                    filter = null;
                    break;
                case XlsbRecordType.TableStyleClient:
                {
                    var flags = r.U16();
                    var style = new XElement(M("pivotTableStyleInfo"));
                    if (r.NullableWideString() is { } styleName)
                        style.SetAttributeValue("name", styleName);
                    style.SetAttributeValue("showRowHeaders", (flags & 0x10) != 0 ? "1" : "0");
                    style.SetAttributeValue("showColHeaders", (flags & 0x20) != 0 ? "1" : "0");
                    style.SetAttributeValue("showRowStripes", (flags & 0x04) != 0 ? "1" : "0");
                    style.SetAttributeValue("showColStripes", (flags & 0x08) != 0 ? "1" : "0");
                    style.SetAttributeValue("showLastColumn", (flags & 0x02) != 0 ? "1" : "0");
                    children.Add(style);
                    break;
                }
                case XlsbRecordType.BeginAutoSortScope:
                    throw new XlsbPivotNotSupportedException("a field is sorted by its values");
            }
        }
        if (root.Attribute("name") is null || !children.Any(c => c.Name == M("location")))
            throw new XlsbPivotNotSupportedException("its definition is incomplete");

        string[] order = ["location", "pivotFields", "rowFields", "rowItems", "colFields", "colItems", "pageFields", "dataFields", "filters", "pivotTableStyleInfo"];
        root.Add(children.OrderBy(c => Array.IndexOf(order, c.Name.LocalName)));
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root);
    }

    private static void ReadView(XlsbPayloadReader r, XElement root)
    {
        var bits = r.Bytes(12).ToArray();
        var axis = r.U8();
        var pageWrap = r.U8();
        var updated = r.U8();
        var minRefreshable = r.U8();
        var dataPosition = r.I32();
        var autoFormat = r.U16();
        r.U16();
        var chartFormat = r.I32();
        var cacheId = r.I32();
        var name = r.WideString();
        var dataCaption = GetBit(bits, 51) ? r.WideString() : null;
        var grandTotal = GetBit(bits, 52) ? r.WideString() : null;
        var error = !GetBit(bits, 70) ? r.WideString() : null;
        var missing = !GetBit(bits, 71) ? r.WideString() : null;
        var pageStyle = GetBit(bits, 53) ? r.WideString() : null;
        var tableStyle = GetBit(bits, 54) ? r.WideString() : null;
        var vacated = GetBit(bits, 55) ? r.WideString() : null;
        var tag = GetBit(bits, 62) ? r.WideString() : null;
        var colHeader = GetBit(bits, 75) ? r.WideString() : null;
        var rowHeader = GetBit(bits, 74) ? r.WideString() : null;

        root.SetAttributeValue("name", name);
        root.SetAttributeValue("cacheId", cacheId);
        if (axis == 1) root.SetAttributeValue("dataOnRows", "1");
        if (dataPosition != -1) root.SetAttributeValue("dataPosition", dataPosition);
        if (autoFormat != 1) root.SetAttributeValue("autoFormatId", autoFormat);
        foreach (var (bit, attribute, fallback, inverted) in ViewFlags)
        {
            var value = GetBit(bits, bit) != inverted;
            if (value != fallback || attribute.StartsWith("apply", StringComparison.Ordinal))
                root.SetAttributeValue(attribute, value ? "1" : "0");
        }
        if (dataCaption is not null) root.SetAttributeValue("dataCaption", dataCaption);
        if (grandTotal is not null) root.SetAttributeValue("grandTotalCaption", grandTotal);
        if (error is not null) root.SetAttributeValue("errorCaption", error);
        if (missing is not null) root.SetAttributeValue("missingCaption", missing);
        if (pageStyle is not null) root.SetAttributeValue("pageStyle", pageStyle);
        if (tableStyle is not null) root.SetAttributeValue("pivotTableStyle", tableStyle);
        if (vacated is not null) root.SetAttributeValue("vacatedStyle", vacated);
        if (tag is not null) root.SetAttributeValue("tag", tag);
        root.SetAttributeValue("updatedVersion", updated);
        root.SetAttributeValue("minRefreshableVersion", minRefreshable);
        root.SetAttributeValue("createdVersion", bits[0]);
        root.SetAttributeValue("indent", bits[3] & 0x7F);
        if (pageWrap != 0) root.SetAttributeValue("pageWrap", pageWrap);
        if (chartFormat != 0) root.SetAttributeValue("chartFormat", chartFormat);
        if (rowHeader is not null) root.SetAttributeValue("rowHeaderCaption", rowHeader);
        if (colHeader is not null) root.SetAttributeValue("colHeaderCaption", colHeader);
    }

    private static XElement ReadField(XlsbPayloadReader r)
    {
        var flags1 = r.U32();
        var numFmt = r.I32();
        var flags2 = r.U32();
        var itemPageCount = r.I32();
        var rankBy = r.I32();
        var field = new XElement(M("pivotField"));
        if ((flags1 & (1u << 29)) != 0) field.SetAttributeValue("name", r.WideString());
        if ((flags1 & 0x7) != 0)
            field.SetAttributeValue("axis", (flags1 & 0x1) != 0 ? "axisRow" : (flags1 & 0x2) != 0 ? "axisCol" : "axisPage");
        if ((flags1 & 0x8) != 0) field.SetAttributeValue("dataField", "1");
        if ((flags1 & (1u << 30)) != 0) field.SetAttributeValue("subtotalCaption", r.WideString());
        foreach (var (bit, attribute, fallback, inverted) in FieldFlags1)
        {
            var value = ((flags1 >> bit) & 1) != 0 != inverted;
            if (value != fallback)
                field.SetAttributeValue(attribute, value ? "1" : "0");
        }
        if (numFmt != 0) field.SetAttributeValue("numFmtId", numFmt);
        foreach (var (bit, attribute, fallback, inverted) in FieldFlags2)
        {
            var value = ((flags2 >> bit) & 1) != 0 != inverted;
            if (value != fallback)
                field.SetAttributeValue(attribute, value ? "1" : "0");
        }
        if ((flags2 & 0x1000) != 0)
            field.SetAttributeValue("sortType", (flags2 & 0x2000) != 0 ? "ascending" : "descending");
        if (itemPageCount != 10) field.SetAttributeValue("itemPageCount", itemPageCount);
        if (rankBy != -1) field.SetAttributeValue("rankBy", rankBy);
        return field;
    }
}
