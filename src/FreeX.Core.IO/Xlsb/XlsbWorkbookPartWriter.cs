using System.Globalization;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>Encodes workbook.xml as the BIFF12 workbook part (workbook.bin), [MS-XLSB] 2.1.7.61.</summary>
internal static class XlsbWorkbookPartWriter
{
    // Matches the version stamp Excel (Microsoft 365) writes into its own .xlsb files.
    private const string AppName = "xl";
    private const string LastEdited = "7";
    private const string LowestEdited = "7";
    private const string BuildNumber = "22026";
    private const int DefaultThemeVersion = 124226;

    public static byte[] Write(
        XDocument workbookXml,
        IReadOnlyList<XlsbPackageWriter.SheetEntry> sheets,
        IReadOnlyDictionary<int, int> sourceToKept,
        XlsbFormulaWorkbook formulas,
        IReadOnlyDictionary<XlsbDefinedName, XlsbCompiledFormula?> compiledNames,
        XlsbWarnings warnings,
        IReadOnlyList<(int CacheId, string RelId)>? pivotCaches = null)
    {
        using var stream = new MemoryStream();
        var writer = new XlsbRecordWriter(stream);
        var b = new XlsbRecordBuilder();
        var root = workbookXml.Root ?? new XElement(M("workbook"));

        writer.Write(XlsbRecordType.BeginBook);
        writer.Write(XlsbRecordType.FileVersion, b.Clear().Zeros(16)
            .WideString(AppName).WideString(LastEdited).WideString(LowestEdited).WideString(BuildNumber));

        // BrtWbProp ([MS-XLSB] 2.4.820): flags, theme version, code name.
        var pr = root.Element(M("workbookPr"));
        uint flags = 0;
        if (pr?.BoolAttr("date1904") == true) flags |= 0x0001;
        if (pr?.BoolAttr("showBorderUnselectedTables", true) == false) flags |= 0x0004;
        if (pr?.BoolAttr("filterPrivacy") == true) flags |= 0x0008;
        if (pr?.BoolAttr("promptedSolutions") == true) flags |= 0x0010;
        if (pr?.BoolAttr("showInkAnnotation", true) ?? true) flags |= 0x0020;
        if (pr?.BoolAttr("backupFile") == true) flags |= 0x0040;
        if (pr?.BoolAttr("saveExternalLinkValues", true) == false) flags |= 0x0080;
        flags |= (pr?.Attr("updateLinks") switch { "never" => 1u, "always" => 2u, _ => 0u }) << 8;
        if (pr?.BoolAttr("hidePivotFieldList") == true) flags |= 0x0400;
        if (pr?.BoolAttr("publishItems") == true) flags |= 0x0800;
        if (pr?.BoolAttr("checkCompatibility") == true) flags |= 0x1000;
        flags |= (pr?.Attr("showObjects") switch { "placeholders" => 1u, "none" => 2u, _ => 0u }) << 13;
        if (pr?.BoolAttr("showPivotChartFilter") == true) flags |= 0x8000;
        if (pr?.BoolAttr("autoCompressPictures", true) ?? true) flags |= 0x1_0000;
        if (pr?.BoolAttr("refreshAllConnections") == true) flags |= 0x4_0000;
        var themeVersion = pr?.Attribute("defaultThemeVersion") is not null ? pr.IntAttr("defaultThemeVersion") : DefaultThemeVersion;
        writer.Write(XlsbRecordType.WbProp, b.Clear().U32(flags).I32(themeVersion).WideString(pr?.Attr("codeName") ?? string.Empty));

        // BrtBookProtection.
        if (root.Element(M("workbookProtection")) is { } protection)
        {
            if (XlsbPasswordHash.HasUnreadable(protection, "workbook") && protection.Attribute("workbookPassword") is null)
                warnings.Add("[xlsb]: A workbook protection password could not be read from its hash; the workbook stays protected without a password.");
            var bookPassword = ParseHex(protection.Attr("workbookPassword"));
            var revPassword = ParseHex(protection.Attr("revisionsPassword"));
            var protectionFlags = (protection.BoolAttr("lockStructure") ? 0x1 : 0)
                | (protection.BoolAttr("lockWindows") ? 0x2 : 0)
                | (protection.BoolAttr("lockRevision") ? 0x4 : 0);

            // BrtBookProtectionIso with the passwords' hashes (SHA-512), before BrtBookProtection,
            // as Excel writes it.
            var bookHash = XlsbPasswordHash.From(protection, "workbook");
            var revisionsHash = XlsbPasswordHash.From(protection, "revisions");
            if (bookHash is not null || revisionsHash is not null)
            {
                var iso = b.Clear().U32(bookHash?.SpinCount ?? 0).U32(revisionsHash?.SpinCount ?? 0).U16(protectionFlags);
                XlsbPasswordHash.Write(XlsbPasswordHash.Write(iso, bookHash), revisionsHash);
                writer.Write(XlsbRecordType.BookProtectionIso, iso);
            }

            writer.Write(XlsbRecordType.BookProtection, b.Clear().U16(bookPassword).U16(revPassword).U16(protectionFlags));
        }

        // Book views.
        var views = root.Element(M("bookViews"))?.Elements(M("workbookView")).ToList() ?? [];
        if (views.Count == 0)
            views.Add(new XElement(M("workbookView")));
        writer.Write(XlsbRecordType.BeginBookViews);
        foreach (var view in views)
        {
            var activeTab = sourceToKept.TryGetValue(view.IntAttr("activeTab"), out var kept) ? kept : 0;
            var firstSheet = sourceToKept.TryGetValue(view.IntAttr("firstSheet"), out var keptFirst) ? keptFirst : 0;
            var viewFlags = (view.Attr("visibility") == "hidden" ? 0x01 : 0)
                | (view.Attr("visibility") == "veryHidden" ? 0x01 : 0)
                | (view.Attr("minimized") is not null && view.BoolAttr("minimized") ? 0x02 : 0)
                | (view.BoolAttr("showHorizontalScroll", true) ? 0x08 : 0)
                | (view.BoolAttr("showVerticalScroll", true) ? 0x10 : 0)
                | (view.BoolAttr("showSheetTabs", true) ? 0x20 : 0)
                | (view.BoolAttr("autoFilterDateGrouping", true) ? 0x40 : 0);
            writer.Write(XlsbRecordType.BookView, b.Clear()
                .I32(view.IntAttr("xWindow")).I32(view.IntAttr("yWindow"))
                .I32(view.IntAttr("windowWidth", 16384)).I32(view.IntAttr("windowHeight", 8192))
                .I32(view.IntAttr("tabRatio", 600))
                .I32(firstSheet).I32(activeTab)
                .U8(viewFlags));
        }
        writer.Write(XlsbRecordType.EndBookViews);

        // Sheets.
        writer.Write(XlsbRecordType.BeginBundleShs);
        var usedIds = new HashSet<int>();
        foreach (var sheet in sheets)
        {
            var state = sheet.Element.Attr("state") switch { "hidden" => 1, "veryHidden" => 2, _ => 0 };
            var id = sheet.Element.IntAttr("sheetId");
            if (id <= 0 || !usedIds.Add(id))
            {
                id = 1;
                while (!usedIds.Add(id))
                    id++;
            }
            writer.Write(XlsbRecordType.BundleSh, b.Clear().I32(state).I32(id).NullableWideString(sheet.Rel.Id).WideString(sheet.Name));
        }
        writer.Write(XlsbRecordType.EndBundleShs);

        // References to sheets (EXTERNALS): the linked workbooks first, by the relationship to each
        // one's part, then this workbook; every 3-D reference and every name of a linked workbook
        // goes through an XTI of one of them.
        if (formulas.ExternSheets.Count > 0 || formulas.WrittenLinkedBooks.Any())
        {
            writer.Write(XlsbRecordType.BeginSupBooks);
            foreach (var book in formulas.WrittenLinkedBooks)
                writer.Write(XlsbRecordType.SupBookSrc, b.Clear().WideString(book.RelId ?? string.Empty));
            if (formulas.RefersToOwnSheets || !formulas.WrittenLinkedBooks.Any())
                writer.Write(XlsbRecordType.SupSelf);
            b.Clear().I32(formulas.ExternSheets.Count);
            foreach (var (supBook, first, last) in formulas.ExternSheetEntries)
                b.I32(supBook).I32(first).I32(last);
            writer.Write(XlsbRecordType.ExternSheet, b);
            writer.Write(XlsbRecordType.EndSupBooks);
        }

        // Defined names, in index order (formula tokens refer to them by position).
        foreach (var name in formulas.Names)
        {
            uint nameFlags = 0;
            if (name.IsHidden) nameFlags |= 0x1;
            if (name.IsFunction) nameFlags |= 0x2;
            if (name.IsVbProcedure) nameFlags |= 0x4;
            if (name.IsXlm) nameFlags |= 0x8;
            if (name.IsBuiltIn) nameFlags |= 0x20;
            nameFlags |= (uint)(Math.Clamp(name.FunctionGroupId, 0, 0x1FF) << 6);
            if (name.IsFutureFunction) nameFlags |= 0x2_0000;

            b.Clear().U32(nameFlags).U8(0)
                .U32(name.ScopeSheet < 0 ? 0xFFFFFFFF : (uint)name.ScopeSheet)
                .WideString(name.Name);
            compiledNames.TryGetValue(name, out var compiled);
            WriteFormula(b, compiled);
            b.NullableWideString(name.Comment);
            if (name.IsVbProcedure || name.IsXlm)
            {
                // unusedstring1..4 (description, help topic, ...) for macro names.
                b.NullableWideString(null).NullableWideString(null).NullableWideString(null).NullableWideString(null);
            }
            writer.Write(XlsbRecordType.Name, b);
        }

        // BrtCalcProp. FreeX may save before recalculating, so ask Excel to recalculate on open.
        var calc = root.Element(M("calcPr"));
        var calcFlags = 0x0001 // fFullCalcOnLoad
            | (calc?.Attr("refMode") == "R1C1" ? 0 : 0x0002)
            | (calc?.BoolAttr("iterate") == true ? 0x0004 : 0)
            | (calc?.BoolAttr("fullPrecision", true) ?? true ? 0x0008 : 0)
            | (calc?.BoolAttr("calcCompleted", true) ?? true ? 0 : 0x0010)
            | (calc?.BoolAttr("calcOnSave", true) ?? true ? 0x0020 : 0)
            | (calc?.BoolAttr("concurrentCalc", true) ?? true ? 0x0040 : 0)
            | (calc?.Attr("forceFullCalc") is not null && calc.BoolAttr("forceFullCalc") ? 0x0100 : 0);
        var calcMode = calc?.Attr("calcMode") switch { "manual" => 0, "autoNoTable" => 2, _ => 1 };
        writer.Write(XlsbRecordType.CalcProp, b.Clear()
            .I32(calc?.IntAttr("calcId", 191029) ?? 191029)
            .I32(calcMode)
            .I32(calc?.IntAttr("iterateCount", 100) ?? 100)
            .F64(calc?.DoubleAttr("iterateDelta", 0.001) ?? 0.001)
            .I32(calc?.Attribute("concurrentManualCount") is not null ? calc.IntAttr("concurrentManualCount") : 1)
            .U16(calcFlags));

        // PIVOTCACHEIDS
        if (pivotCaches is { Count: > 0 })
        {
            writer.Write(XlsbRecordType.BeginPivotCacheIds);
            foreach (var (cacheId, relId) in pivotCaches)
            {
                writer.Write(XlsbRecordType.BeginPivotCacheId, b.Clear().I32(cacheId).WideString(relId));
                writer.Write(XlsbRecordType.EndPivotCacheId);
            }
            writer.Write(XlsbRecordType.EndPivotCacheIds);
        }

        writer.Write(XlsbRecordType.EndBook);
        return stream.ToArray();
    }

    private static void WriteFormula(XlsbRecordBuilder b, XlsbCompiledFormula? compiled)
    {
        if (compiled is null)
        {
            b.I32(0).I32(0);
            return;
        }
        b.I32(compiled.Tokens.Length).Bytes(compiled.Tokens).I32(compiled.ExtraData.Length).Bytes(compiled.ExtraData);
    }

    private static int ParseHex(string? value) =>
        value is not null && ushort.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hash) ? hash : 0;
}
