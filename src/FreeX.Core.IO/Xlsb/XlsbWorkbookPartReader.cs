using System.Globalization;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>Decodes the BIFF12 workbook part (workbook.bin) into SpreadsheetML (workbook.xml).</summary>
internal sealed class XlsbWorkbookPartReader
{
    private readonly XlsbWarnings _warnings;

    private readonly Func<string, XlsbExternalBook?> _readExternalBook;

    /// <param name="readExternalBook">Reads the externalLink part a BrtSupBookSrc relationship id names; null when it cannot.</param>
    public XlsbWorkbookPartReader(XlsbWarnings warnings, Func<string, XlsbExternalBook?>? readExternalBook = null)
    {
        _warnings = warnings;
        _readExternalBook = readExternalBook ?? (_ => null);
    }

    /// <summary>The linked workbooks read, with the relationship id of each one's part, in formula number order.</summary>
    public List<(string RelId, XlsbExternalBook Book)> ExternalBooks { get; } = [];

    /// <summary>The sheets in tab order: relationship id and name.</summary>
    public List<(string? RelId, string Name)> Sheets { get; } = [];

    public XlsbFormulaWorkbook Formulas { get; private set; } = new([]);

    /// <summary>The PivotCaches (BrtBeginPivotCacheID): cache id and relationship id.</summary>
    public List<(int CacheId, string RelId)> PivotCaches { get; } = [];

    public XDocument Read(byte[] bytes)
    {
        var records = XlsbRecordReader.ReadAll(bytes).ToList();
        var root = new XElement(M("workbook"), new XAttribute(XNamespace.Xmlns + "r", Rel.NamespaceName));
        XElement? workbookPr = null;
        XElement? protection = null;
        var bookViews = new XElement(M("bookViews"));
        var sheets = new XElement(M("sheets"));
        XElement? calcPr = null;
        var nameRecords = new List<(XlsbDefinedName Name, byte[] Payload, int FormulaOffset)>();
        var externSheets = new List<(int SupBook, int First, int Last)>();
        var supBookIsSelf = new List<bool>();
        var supBooks = new Dictionary<int, XlsbExternalBook>();

        foreach (var record in records)
        {
            var r = new XlsbPayloadReader(record.Data);
            switch (record.Type)
            {
                case XlsbRecordType.WbProp:
                {
                    var flags = r.U32();
                    var theme = r.I32();
                    var codeName = r.Remaining >= 4 ? r.WideString() : string.Empty;
                    workbookPr = new XElement(M("workbookPr"));
                    if ((flags & 0x0001) != 0) workbookPr.SetAttributeValue("date1904", "1");
                    if ((flags & 0x0004) != 0) workbookPr.SetAttributeValue("showBorderUnselectedTables", "0");
                    if ((flags & 0x0008) != 0) workbookPr.SetAttributeValue("filterPrivacy", "1");
                    if ((flags & 0x0010) != 0) workbookPr.SetAttributeValue("promptedSolutions", "1");
                    if ((flags & 0x0020) == 0) workbookPr.SetAttributeValue("showInkAnnotation", "0");
                    if ((flags & 0x0040) != 0) workbookPr.SetAttributeValue("backupFile", "1");
                    if ((flags & 0x0080) != 0) workbookPr.SetAttributeValue("saveExternalLinkValues", "0");
                    var updateLinks = (flags >> 8) & 0x3;
                    if (updateLinks != 0) workbookPr.SetAttributeValue("updateLinks", updateLinks == 1 ? "never" : "always");
                    if (codeName.Length > 0) workbookPr.SetAttributeValue("codeName", codeName);
                    if ((flags & 0x0400) != 0) workbookPr.SetAttributeValue("hidePivotFieldList", "1");
                    if ((flags & 0x0800) != 0) workbookPr.SetAttributeValue("publishItems", "1");
                    if ((flags & 0x1000) != 0) workbookPr.SetAttributeValue("checkCompatibility", "1");
                    var objects = (flags >> 13) & 0x3;
                    if (objects != 0) workbookPr.SetAttributeValue("showObjects", objects == 1 ? "placeholders" : "none");
                    if ((flags & 0x8000) != 0) workbookPr.SetAttributeValue("showPivotChartFilter", "1");
                    if ((flags & 0x1_0000) == 0) workbookPr.SetAttributeValue("autoCompressPictures", "0");
                    if ((flags & 0x4_0000) != 0) workbookPr.SetAttributeValue("refreshAllConnections", "1");
                    if (theme > 0) workbookPr.SetAttributeValue("defaultThemeVersion", theme);
                    break;
                }
                case XlsbRecordType.BookProtectionIso:
                {
                    // The passwords' hashes; the BrtBookProtection after it repeats the flags.
                    protection = XlsbPasswordHash.TryRead(M("workbookProtection"), hashes =>
                    {
                        var bookSpinCount = r.U32();
                        var revSpinCount = r.U32();
                        r.U16();
                        XlsbPasswordHash.Read(r, bookSpinCount, hashes, "workbook");
                        XlsbPasswordHash.Read(r, revSpinCount, hashes, "revisions");
                    });
                    if (protection is null)
                        _warnings.Add("[xlsb]: The workbook protection password could not be read; the workbook stays protected without a password.");
                    break;
                }
                case XlsbRecordType.BookProtection:
                {
                    var bookPassword = r.U16();
                    var revPassword = r.U16();
                    var flags = r.U16();
                    protection ??= new XElement(M("workbookProtection"));
                    if (bookPassword != 0) protection.SetAttributeValue("workbookPassword", bookPassword.ToString("X4", CultureInfo.InvariantCulture));
                    if (revPassword != 0) protection.SetAttributeValue("revisionsPassword", revPassword.ToString("X4", CultureInfo.InvariantCulture));
                    if ((flags & 0x1) != 0) protection.SetAttributeValue("lockStructure", "1");
                    if ((flags & 0x2) != 0) protection.SetAttributeValue("lockWindows", "1");
                    if ((flags & 0x4) != 0) protection.SetAttributeValue("lockRevision", "1");
                    break;
                }
                case XlsbRecordType.BookView:
                {
                    var view = new XElement(M("workbookView"),
                        new XAttribute("xWindow", r.I32()), new XAttribute("yWindow", r.I32()),
                        new XAttribute("windowWidth", r.I32()), new XAttribute("windowHeight", r.I32()));
                    var tabRatio = r.I32();
                    var firstSheet = r.I32();
                    var activeTab = r.I32();
                    var flags = r.U8();
                    if ((flags & 0x01) != 0) view.SetAttributeValue("visibility", "hidden");
                    if ((flags & 0x02) != 0) view.SetAttributeValue("minimized", "1");
                    if ((flags & 0x08) == 0) view.SetAttributeValue("showHorizontalScroll", "0");
                    if ((flags & 0x10) == 0) view.SetAttributeValue("showVerticalScroll", "0");
                    if ((flags & 0x20) == 0) view.SetAttributeValue("showSheetTabs", "0");
                    if (tabRatio != 600) view.SetAttributeValue("tabRatio", tabRatio);
                    if (firstSheet != 0) view.SetAttributeValue("firstSheet", firstSheet);
                    if (activeTab != 0) view.SetAttributeValue("activeTab", activeTab);
                    if ((flags & 0x40) == 0) view.SetAttributeValue("autoFilterDateGrouping", "0");
                    bookViews.Add(view);
                    break;
                }
                case XlsbRecordType.BundleSh:
                {
                    var state = r.U32();
                    var id = r.U32();
                    var relId = r.NullableWideString();
                    var name = r.WideString();
                    Sheets.Add((relId, name));
                    var sheet = new XElement(M("sheet"), new XAttribute("name", name), new XAttribute("sheetId", id));
                    if (state == 1) sheet.SetAttributeValue("state", "hidden");
                    if (state == 2) sheet.SetAttributeValue("state", "veryHidden");
                    if (relId is not null) sheet.SetAttributeValue(Rel + "id", relId);
                    sheets.Add(sheet);
                    break;
                }
                case XlsbRecordType.SupSelf:
                case 0x0166: // BrtSupSame
                    supBookIsSelf.Add(true);
                    break;
                case 0x0163: // BrtSupBookSrc (another workbook)
                {
                    var relId = r.WideString();
                    if (_readExternalBook(relId) is { } book)
                    {
                        book.Number = ExternalBooks.Count + 1;
                        ExternalBooks.Add((relId, book));
                        supBooks[supBookIsSelf.Count] = book;
                    }
                    supBookIsSelf.Add(false);
                    break;
                }
                case 0x029B: // BrtSupAddin
                    supBookIsSelf.Add(false);
                    break;
                case XlsbRecordType.ExternSheet:
                {
                    var count = r.I32();
                    for (var i = 0; i < count && r.Remaining >= 12; i++)
                        externSheets.Add((r.I32(), r.I32(), r.I32()));
                    break;
                }
                case XlsbRecordType.Name:
                {
                    var flags = r.U32();
                    r.U8(); // chKey
                    var itab = r.U32();
                    var nameText = r.WideString();
                    var builtIn = (flags & 0x20) != 0;
                    var name = new XlsbDefinedName
                    {
                        Name = nameText,
                        ScopeSheet = itab == 0xFFFFFFFF ? -1 : (int)itab,
                        IsHidden = (flags & 0x1) != 0,
                        IsFunction = (flags & 0x2) != 0,
                        IsVbProcedure = (flags & 0x4) != 0,
                        IsXlm = (flags & 0x8) != 0,
                        IsBuiltIn = builtIn,
                        FunctionGroupId = (int)((flags >> 6) & 0x1FF),
                        IsFutureFunction = (flags & 0x2_0000) != 0,
                    };
                    nameRecords.Add((name, record.Data.ToArray(), r.Position));
                    break;
                }
                case XlsbRecordType.BeginPivotCacheId:
                    PivotCaches.Add((r.I32(), r.WideString()));
                    break;
                case XlsbRecordType.CalcProp:
                {
                    var calcId = r.I32();
                    var mode = r.I32();
                    var count = r.I32();
                    var delta = r.F64();
                    var threads = r.I32();
                    var flags = r.U16();
                    calcPr = new XElement(M("calcPr"), new XAttribute("calcId", calcId));
                    if (mode == 0) calcPr.SetAttributeValue("calcMode", "manual");
                    if (mode == 2) calcPr.SetAttributeValue("calcMode", "autoNoTable");
                    if ((flags & 0x0001) != 0) calcPr.SetAttributeValue("fullCalcOnLoad", "1");
                    if ((flags & 0x0002) == 0) calcPr.SetAttributeValue("refMode", "R1C1");
                    if ((flags & 0x0004) != 0) calcPr.SetAttributeValue("iterate", "1");
                    if (count != 100) calcPr.SetAttributeValue("iterateCount", count);
                    if (Math.Abs(delta - 0.001) > 1e-12) calcPr.SetAttributeValue("iterateDelta", Num(delta));
                    if ((flags & 0x0008) == 0) calcPr.SetAttributeValue("fullPrecision", "0");
                    if ((flags & 0x0010) != 0) calcPr.SetAttributeValue("calcCompleted", "0");
                    if ((flags & 0x0020) == 0) calcPr.SetAttributeValue("calcOnSave", "0");
                    if ((flags & 0x0040) == 0) calcPr.SetAttributeValue("concurrentCalc", "0");
                    if (threads > 1) calcPr.SetAttributeValue("concurrentManualCount", threads);
                    if ((flags & 0x0100) != 0) calcPr.SetAttributeValue("forceFullCalc", "1");
                    break;
                }
            }
        }

        Formulas = new XlsbFormulaWorkbook(Sheets.Select(s => s.Name));
        foreach (var (supBook, first, last) in externSheets)
        {
            if (supBooks.TryGetValue(supBook, out var external))
            {
                Formulas.AddExternalSheet(external, first, last);
                continue;
            }
            var isSelf = supBook >= 0 && supBook < supBookIsSelf.Count && supBookIsSelf[supBook];
            // -2 marks another workbook; such references are not resolved.
            if (isSelf)
                Formulas.AddExternSheet(first, last);
            else
                Formulas.AddOtherWorkbookSheet();
        }
        foreach (var (name, _, _) in nameRecords)
            Formulas.AddName(name);

        var definedNames = new XElement(M("definedNames"));
        foreach (var (name, payload, offset) in nameRecords)
        {
            if (name.IsFunction && !name.IsVbProcedure && !name.IsXlm)
                continue; // hidden entries for future/add-in functions are rebuilt on save
            if (name.IsParameter)
                continue; // LET/LAMBDA parameter entries, likewise
            var r = new XlsbPayloadReader(payload) { Position = offset };
            string formula;
            try
            {
                formula = XlsbFormulaDecompiler.Decompile(r, Formulas, XlsbFormulaKind.Name, 0, 0);
                // Cell formulas lose their storage prefixes on load; names get the same treatment,
                // so a LAMBDA kept in a name reads like one typed in FreeX.
                if (formula.Contains("_xl", StringComparison.OrdinalIgnoreCase))
                    formula = XlsxClosedXmlCellMapper.NormalizeFormulaText(formula);
            }
            catch (Exception ex) when (ex is XlsbFormulaException or XlsbFormulaDecompiler.SharedFormulaReference or InvalidDataException)
            {
                _warnings.Add($"[xlsb]: The defined name \"{name.Name}\" could not be read from the .xlsb file and was left out.");
                continue;
            }
            // A name with no formula is one a formula calls as a function the workbook does not
            // define (a user-defined or add-in function, =MyUdf(1)). Excel's .xlsx leaves it out,
            // and an empty definedName cannot be read back.
            if (formula.Length == 0)
                continue;
            string? comment = null;
            try
            {
                comment = r.Remaining >= 4 ? r.NullableWideString() : null;
            }
            catch (InvalidDataException)
            {
                // The comment is optional trailing data; a truncated one only loses the comment,
                // never the name or its formula.
            }
            var element = new XElement(M("definedName"),
                new XAttribute("name", name.IsBuiltIn ? "_xlnm." + name.Name : name.Name), formula);
            if (!string.IsNullOrEmpty(comment)) element.SetAttributeValue("comment", comment);
            if (name.ScopeSheet >= 0) element.SetAttributeValue("localSheetId", name.ScopeSheet);
            if (name.IsHidden) element.SetAttributeValue("hidden", "1");
            if (name.IsFunction) element.SetAttributeValue("function", "1");
            if (name.IsVbProcedure) element.SetAttributeValue("vbProcedure", "1");
            if (name.IsXlm) element.SetAttributeValue("xlm", "1");
            if (name.FunctionGroupId != 0) element.SetAttributeValue("functionGroupId", name.FunctionGroupId);
            definedNames.Add(element);
        }

        root.Add(workbookPr ?? new XElement(M("workbookPr")));
        if (protection is not null) root.Add(protection);
        if (!bookViews.HasElements) bookViews.Add(new XElement(M("workbookView")));
        root.Add(bookViews, sheets);
        if (ExternalBooks.Count > 0)
            root.Add(new XElement(M("externalReferences"), ExternalBooks.Select(b => new XElement(M("externalReference"), new XAttribute(Rel + "id", b.RelId)))));
        if (definedNames.HasElements) root.Add(definedNames);
        root.Add(calcPr ?? new XElement(M("calcPr"), new XAttribute("calcId", 191029)));
        if (PivotCaches.Count > 0)
        {
            root.Add(new XElement(M("pivotCaches"), PivotCaches.Select(c =>
                new XElement(M("pivotCache"), new XAttribute("cacheId", c.CacheId), new XAttribute(Rel + "id", c.RelId)))));
        }
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root);
    }
}
