using System.Globalization;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using ExcelDataReader;
using Free.Shared.Opc;
using NPOI.HSSF.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Common;
using NPOI.HSSF.Record.PivotTable;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.POIFS.FileSystem;
using NPOI.SS.UserModel;
using NPOI.SS.Util;
using NPOICell = NPOI.SS.UserModel.ICell;
using NPOICellStyle = NPOI.SS.UserModel.ICellStyle;
using NPOIWorkbook = NPOI.SS.UserModel.IWorkbook;
using ModelBorderStyle = FreeX.Core.Model.BorderStyle;
using ModelCellAddress = FreeX.Core.Model.CellAddress;
using ModelCellStyle = FreeX.Core.Model.CellStyle;
using ModelHorizontalAlignment = FreeX.Core.Model.HorizontalAlignment;
using ModelVerticalAlignment = FreeX.Core.Model.VerticalAlignment;

namespace FreeX.Core.IO;

public sealed partial class LegacyXlsFileAdapter : IFileAdapter
{
    private const int LegacyXlsMaxColumnIndex = 255;
    private const short LegacyPaperSizeLetter = 1;
    private const short LegacyPaperSizeLegal = 5;
    private const short LegacyPaperSizeA4 = 9;

    // OADate (1900-epoch) serial for 1904-01-01 — the day-count offset between Excel's two date
    // systems. NPOI's HSSFCell.DateCellValue already resolves the workbook's 1904 windowing and
    // hands us a true calendar DateTime, but our formula layer's 1904-aware functions
    // (YEAR/MONTH/DAY/EDATE/DATEDIF/... — see BuiltInFunctions.DateTime.cs / ExcelDateSystem)
    // interpret a stored serial as day-count-since-1904-01-01 when Workbook.Uses1904DateSystem is
    // true. So for a 1904-system workbook the stored serial must be 1904-epoch-relative (not the
    // default 1900-epoch OADate), matching how XlsxClosedXmlCellMapper handles xlsx.
    private const double Date1904EpochOADate = 1462;

    private static readonly FieldInfo? LbsSelectedIndexField =
        typeof(LbsDataSubRecord).GetField("_iSel", BindingFlags.Instance | BindingFlags.NonPublic);

    internal static readonly FieldInfo? UnknownRecordRawDataField =
        typeof(UnknownRecord).GetField("_rawData", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? TabIdRecordTabIdsField =
        typeof(TabIdRecord).GetField("_tabids", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static readonly FieldInfo? UseSelFsRecordOptionsField =
        typeof(UseSelFSRecord).GetField("_options", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static readonly MethodInfo? HssfGetOptRecordMethod =
        typeof(HSSFShape).GetMethod(
            "GetOptRecord",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static readonly MethodInfo? HssfGetTextObjectRecordMethod =
        typeof(HSSFSimpleShape).GetMethod(
            "GetTextObjectRecord",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static readonly MethodInfo? HssfGetObjRecordMethod =
        typeof(HSSFSimpleShape).GetMethod(
            "GetObjRecord",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotViewDefinitionNameField =
        typeof(ViewDefinitionRecord).GetField("name", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotViewDefinitionCacheField =
        typeof(ViewDefinitionRecord).GetField("iCache", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotViewDefinitionFirstRowField =
        typeof(ViewDefinitionRecord).GetField("rwFirst", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotViewDefinitionLastRowField =
        typeof(ViewDefinitionRecord).GetField("rwLast", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotViewDefinitionFirstColumnField =
        typeof(ViewDefinitionRecord).GetField("colFirst", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotViewDefinitionLastColumnField =
        typeof(ViewDefinitionRecord).GetField("colLast", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotViewDefinitionFirstHeaderRowField =
        typeof(ViewDefinitionRecord).GetField("rwFirstHead", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotViewDefinitionFirstDataRowField =
        typeof(ViewDefinitionRecord).GetField("rwFirstData", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotViewDefinitionFirstDataColumnField =
        typeof(ViewDefinitionRecord).GetField("colFirstData", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotViewDefinitionDataCaptionField =
        typeof(ViewDefinitionRecord).GetField("dataField", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotViewFieldAxisField =
        typeof(ViewFieldsRecord).GetField("sxaxis", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotDataItemSourceField =
        typeof(DataItemRecord).GetField("isxvdData", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotDataItemFunctionField =
        typeof(DataItemRecord).GetField("df", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotDataItemNumberFormatField =
        typeof(DataItemRecord).GetField("ifmt", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PivotDataItemNameField =
        typeof(DataItemRecord).GetField("name", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly HashSet<string> ExcelReservedDefinedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Print_Area",
        "Print_Titles",
        "_FilterDatabase",
        "Criteria",
        "Database",
        "Extract",
        "Consolidate_Area"
    };

    public string Extension => ".xls";
    public string FormatName => "XLS 97-2003 Workbook";
    public IReadOnlyList<FileFormatDescriptor> Formats { get; } =
    [
        new(".xls", "XLS 97-2003 Workbook", CanOpen: true, CanSave: true),
        new(".xlt", "XLT 97-2003 Template", CanOpen: true, CanSave: true, OpensAsTemplate: true)
    ];

    // R92-io-legacy-format-read-5-1: message reported whenever the workbook could not be parsed
    // as a BIFF8 (.xls) stream and had to fall back to ExcelDataReader's values-only reader -- the
    // guaranteed path for every .xlsb (BIFF12/BRT) file, and also the path taken when NPOI's
    // HSSFWorkbook throws on a corrupt/unsupported .xls. That reader only reads computed cell
    // values (MapExcelDataReaderCellValue -> reader.GetValue), never formula text, and does not
    // read charts, conditional formatting, data validation, autofilter, or defined names at all,
    // so every one of those features is silently dropped without this warning.
    private const string LegacyBinaryFallbackWarning =
        "[legacy-binary-fallback]: This workbook could not be read as an Excel 97-2003 (BIFF8) file " +
        "and was loaded as static values only -- formulas, charts, conditional formatting, data " +
        "validation, autofilter, and defined names were not preserved.";

    // R92-io-legacy-format-read-5-2: saving back to .xls/.xlt keeps the VBA project (see
    // LegacyXlsFileAdapter.Save.cs), but no code path carries it into a newly-written OOXML package
    // or any other format. Surface that at open time so the user knows before choosing Save As.
    private const string MacroProjectNotPreservedWarning =
        "[macros]: This workbook contains a VBA macro project. FreeX cannot run or edit its macros. " +
        "They are kept when you save in the Excel 97-2003 format (.xls or .xlt), and discarded if " +
        "you save in any other format.";

    public Workbook Load(Stream stream) => LoadWithWarnings(stream).Workbook;

    /// <summary>
    /// Loads a workbook the same way as <see cref="Load"/>, but also returns any non-fatal
    /// diagnostic messages describing legacy-format features that could not be preserved
    /// (see <see cref="XlsxLoadResult.Warnings"/>).
    /// </summary>
    public XlsxLoadResult LoadWithWarnings(Stream stream)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var warnings = new List<string>();

        if (stream.CanSeek)
        {
            var start = stream.Position;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            var bytes = buffer.ToArray();
            try
            {
                using var hssfStream = new MemoryStream(bytes, writable: false);
                var workbook = LoadHssf(hssfStream, bytes, warnings);
                return new XlsxLoadResult(workbook, warnings);
            }
            catch (Exception primaryFailure)
            {
                // An Excel 5.0/95 workbook: rewritten as Excel 97-2003 records, so its formulas,
                // names and formatting load rather than its values only.
                if (Biff5WorkbookConverter.TryConvert(bytes) is { } biff5 && TryLoadBiff5(biff5, warnings) is { } converted)
                    return new XlsxLoadResult(converted, warnings);

                warnings.Clear();
                stream.Position = start;
                using var fallbackStream = new MemoryStream(bytes, writable: false);
                var workbook = LoadWithExcelDataReaderOrThrowInvalidData(fallbackStream, primaryFailure);
                warnings.Add(LegacyBinaryFallbackWarning);
                MarkValuesOnly(workbook);
                return new XlsxLoadResult(workbook, warnings);
            }
        }

        var nonSeekableWorkbook = LoadWithExcelDataReaderOrThrowInvalidData(stream, primaryFailure: null);
        warnings.Add(LegacyBinaryFallbackWarning);
        MarkValuesOnly(nonSeekableWorkbook);
        return new XlsxLoadResult(nonSeekableWorkbook, warnings);
    }

    private static Workbook? TryLoadBiff5(Biff5WorkbookConverter.Result biff5, List<string> warnings)
    {
        warnings.Clear();
        Workbook workbook;
        try
        {
            using var converted = new MemoryStream(biff5.File, writable: false);
            workbook = LoadHssf(converted, biff5.File, warnings);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }

        foreach (var note in biff5.Notes)
        {
            if (note.Sheet < workbook.Sheets.Count)
            {
                var sheet = workbook.Sheets[note.Sheet];
                sheet.Comments[new FreeX.Core.Model.CellAddress(sheet.Id, (uint)note.Row + 1, (uint)note.Col + 1)] = note.Text;
            }
        }

        Biff5Sources.AddOrUpdate(workbook, biff5);
        var leftOut = Excel95LeftOut(biff5);
        warnings.Insert(0, "[excel-95]: This workbook is in the Excel 5.0/95 format. FreeX opened its formulas, names and formatting" +
                           (leftOut.Count == 0 ? "." : $", but not: {string.Join("; ", leftOut)}.") +
                           " FreeX does not save over it: use Save As to keep a copy in the Excel 97-2003 format (.xls) or later, which Excel 5.0 and 95 cannot open.");
        return workbook;
    }

    // What FreeX left out of an Excel 5.0/95 workbook, as the warnings name it.
    private static List<string> Excel95LeftOut(Biff5WorkbookConverter.Result biff5)
    {
        var leftOut = biff5.LeftOut.Select(item => item.Value > 1 && !item.Key.StartsWith("the ", StringComparison.Ordinal)
            ? $"{item.Key} ({item.Value})" : item.Key).ToList();
        if (biff5.FormulasAsValues > 0)
            leftOut.Add($"{biff5.FormulasAsValues} {(biff5.FormulasAsValues == 1 ? "formula FreeX could not read, which keeps the value it showed" : "formulas FreeX could not read, which keep the values they showed")}");
        return leftOut;
    }

    /// <summary>
    /// Why the workbook may not be saved to <paramref name="path"/>, or null: a workbook opened
    /// from Excel 5.0/95 is never written over an Excel 5.0/95 file, its own original above all.
    /// FreeX writes the Excel 97-2003 format, which Excel 5.0 and 95 cannot open, without what it
    /// left out; and the original stays as a check on the conversion. Save As another file is fine.
    /// </summary>
    public static string? Excel95OverwriteRefusal(Workbook workbook, string path)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        if (!Biff5Sources.TryGetValue(workbook, out var biff5))
            return null;
        var leftOut = Excel95LeftOut(biff5);

        byte[] existing;
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;
            existing = File.ReadAllBytes(path);
        }
        // A file FreeX cannot read is not checked here: the save itself reports it.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null;
        }

        return Biff5WorkbookConverter.IsExcel95(existing)
            ? $"\"{Path.GetFileName(path)}\" is an Excel 5.0/95 workbook. FreeX saves in the Excel 97-2003 format, which Excel 5.0 and 95 cannot open, " +
              (leftOut.Count == 0 ? "so it does not save over the original. " : $"and without what it could not read: {string.Join("; ", leftOut)}. So it does not save over the original. ") +
              "Use Save As to save a copy in another file."
            : null;
    }

    // Workbooks opened from Excel 5.0/95, with what the conversion left out: a save names it.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Workbook, Biff5WorkbookConverter.Result> Biff5Sources = new();

    private static Workbook LoadHssf(Stream stream, byte[] sourceBytes, List<string> warnings)
    {
        var hasVbaProjectPackage = TryHasVbaProjectPackage(stream);
        if (hasVbaProjectPackage)
            warnings.Add(MacroProjectNotPreservedWarning);

        using var hssf = OpenHssfWorkbook(sourceBytes, out var moduleSheetIndexes);
        // Reading adds nothing to the lists; a save checks it could isolate them.
        NpoiSharedValues.TryIsolate(hssf);
        var workbook = new Workbook("Untitled", NormalStyle(hssf))
        {
            Uses1904DateSystem = hssf.IsDate1904(),
            HasVbaProjectPackage = hasVbaProjectPackage
        };
        LoadWorkbookView(hssf, workbook);
        LoadWorkbookCountrySettings(hssf, workbook);
        LoadWorkbookLegacyMenuSettings(hssf, workbook);
        LoadWorkbookLegacyWorkbookSettings(hssf, workbook);
        LoadWorkbookFunctionGroups(hssf, workbook);
        LoadWorkbookProperties(hssf, workbook);
        LoadWorkbookProtection(hssf, workbook);
        LoadFileSharing(hssf, workbook);
        var linkTable = LoadExternalLinks(sourceBytes, workbook);
        LoadCalculationOptions(hssf, workbook);
        if (hssf.ActiveSheetIndex >= 0 && hssf.ActiveSheetIndex < hssf.NumberOfSheets)
            workbook.ActiveSheetIndex = hssf.ActiveSheetIndex;

        var styleCache = new Dictionary<short, StyleId>();
        var palette = hssf.GetCustomPalette();
        var sheetObjects = new List<(SheetObjectCounts File, Sheet Sheet)>();
        var unreadFormulaCells = new Dictionary<SheetId, IReadOnlyDictionary<(uint Row, uint Col), UnreadFormula>>();
        var embeddedCharts = new List<(Sheet Sheet, HSSFSheet Source, IReadOnlyList<EmbeddedChartStream> Charts)>();
        var chartSheets = new List<(Sheet Sheet, HSSFSheet Source)>();
        for (var sheetIndex = 0; sheetIndex < hssf.NumberOfSheets; sheetIndex++)
        {
            var sourceSheet = hssf.GetSheetAt(sheetIndex);
            var sheet = workbook.AddSheet(string.IsNullOrWhiteSpace(sourceSheet.SheetName)
                ? $"Sheet{sheetIndex + 1}"
                : sourceSheet.SheetName);
            if (IsHssfChartSheet(sourceSheet))
            {
                // A chart sheet has no cells: its records are its chart's. It is read after the
                // worksheets, whose names its series refer to.
                var chartVisibility = hssf.GetSheetVisibility(sheetIndex);
                sheet.Kind = SheetKind.Chartsheet;
                sheet.IsHidden = chartVisibility is SheetVisibility.Hidden or SheetVisibility.VeryHidden;
                sheet.IsVeryHidden = chartVisibility is SheetVisibility.VeryHidden;
                chartSheets.Add((sheet, (HSSFSheet)sourceSheet));
                continue;
            }
            if (sourceSheet is HSSFSheet objectSheet)
            {
                sheetObjects.Add((CountSheetObjects(objectSheet), sheet));
                embeddedCharts.Add((sheet, objectSheet, SetAsideEmbeddedChartStreams(objectSheet)));
            }

            var visibility = hssf.GetSheetVisibility(sheetIndex);
            sheet.IsHidden = visibility is SheetVisibility.Hidden or SheetVisibility.VeryHidden;
            sheet.IsVeryHidden = visibility is SheetVisibility.VeryHidden;
            // An Excel 5 module has no cells; Excel lists it among the workbook's sheets but never
            // shows it, and its code is in the VBA project. It stays in the workbook, hidden, so
            // that a save keeps it where the file has it.
            if (moduleSheetIndexes.Contains(sheetIndex))
            {
                sheet.IsHidden = true;
                sheet.IsVeryHidden = true;
                continue;
            }

            sheet.CodeName = ReadHssfSheetCodeName(sourceSheet);

            LoadSheetLayout(sourceSheet, sheet, palette);
            LoadMergedRegions(sourceSheet, sheet);
            var unreadCells = new Dictionary<(uint Row, uint Col), UnreadFormula>();
            LoadCells(hssf, sourceSheet, workbook, sheet, styleCache, warnings, unreadCells);
            if (unreadCells.Count > 0)
                unreadFormulaCells[sheet.Id] = unreadCells;
            // An Excel 4.0 macro sheet: its cells load, and the .xls save writes it back as the
            // macro sheet it is. The other formats have no such sheet in FreeX, so say what a save
            // to them does.
            if (sourceSheet is HSSFSheet { Sheet.Records: [BOFRecord { Type: BOFRecordType.Excel4Macro }, ..] })
            {
                warnings.Add($"[macro-sheet]: Sheet '{sheet.Name}' is an Excel 4.0 macro sheet. FreeX shows its cells but does not run its macros. " +
                    "Saving to the Excel 97-2003 format keeps it as a macro sheet; saving to another format writes it as a worksheet, " +
                    "with the value each macro formula last showed.");
            }
            if (sourceSheet is HSSFSheet dataTableSheet)
                LegacyXlsDataTables.Load(dataTableSheet, sheet, warnings);
            if (sourceSheet is HSSFSheet hssfSheet)
                LoadHyperlinks(hssfSheet, sheet);
            if (sourceSheet is HSSFSheet tableSheet)
                LegacyXlsStructuredTables.LoadCalculatedColumns(tableSheet, sheet);
            LoadDrawingObjects(hssf, workbook, sourceSheet, sheet, warnings);
            LoadLegacyPivotTables(workbook, sourceSheet, sheet);
        }

        if (workbook.Sheets.Count == 0)
            workbook.AddSheet("Sheet1");

        // A chart named by the chart reader is not counted again among the objects not shown.
        var chartsNamed = LoadEmbeddedCharts(hssf, workbook, embeddedCharts, warnings);
        foreach (var (counts, countedSheet) in sheetObjects)
            counts.Charts -= chartsNamed.GetValueOrDefault(countedSheet);
        LoadChartSheets(hssf, workbook, chartSheets, warnings);
        LoadConditionalFormats(hssf, workbook);
        LoadDataValidations(hssf, workbook);
        LoadDefinedNames(hssf, workbook);
        LoadTableFilterRows(workbook);

        // Charts, and any picture, shape, text box or control the reader could not take in, stay
        // in the file but are not shown. Charts anchored only by an "_xlchart.N" name count too.
        var namedCharts = CountEmbeddedLegacyCharts(hssf);
        if (namedCharts > 0 && sheetObjects.Sum(pair => pair.File.Charts) == 0 && sheetObjects.Count > 0)
            sheetObjects[0].File.Charts = namedCharts;
        AddUnshownObjectsWarning(sheetObjects, warnings);

        LoadLinkedWorkbookNameFormulas(hssf, workbook, linkTable);

        var sourceSheetIds = workbook.Sheets
            .Take(hssf.NumberOfSheets)
            .Select(sheet => sheet.Id)
            .ToList();
        RegisterSource(workbook, sourceBytes, sourceSheetIds, styleCache,
            new UnreadFormulaCells(unreadFormulaCells, sourceSheetIds, workbook.LayoutEditBalance));
        return workbook;
    }

    // An embedded chart is a substream of its own, BOF to EOF, between the sheet's drawing
    // records. NPOI reads the drawing records only up to it, so every note, shape and control that
    // Excel wrote after the chart was lost, and a note lost its text. The reader works on its own
    // copy of the file (the save starts again from the file), so the chart streams are taken out
    // of the copy before anything reads the drawing.
    private static IReadOnlyList<EmbeddedChartStream> SetAsideEmbeddedChartStreams(HSSFSheet sheet)
    {
        var charts = new List<EmbeddedChartStream>();
        var records = sheet.Sheet.Records;
        for (var index = 1; index < records.Count; index++)
        {
            if (records[index] is not BOFRecord)
                continue;

            var end = index;
            var depth = 0;
            for (; end < records.Count; end++)
            {
                if (records[end] is BOFRecord)
                    depth++;
                else if (records[end] is EOFRecord && --depth == 0)
                    break;
            }

            if (end >= records.Count - 1)
                return charts;
            // The chart's OBJ record comes right before its substream.
            if (records[index - 1] is ObjRecord obj &&
                obj.SubRecords.OfType<CommonObjectDataSubRecord>().FirstOrDefault() is { ObjectType: CommonObjectType.Chart } common)
            {
                charts.Add(new EmbeddedChartStream(common.ObjectId, records.GetRange(index, end - index + 1)));
            }
            records.RemoveRange(index, end - index + 1);
            index--;
        }
        return charts;
    }

    // True when the sheet's records hold an embedded chart's substream. The drawing of such a
    // sheet is not one block NPOI can rewrite: the chart's records must stay right after its OBJ
    // record, and NPOI would write the drawing back in one piece without them.
    internal static bool HasEmbeddedChartStream(HSSFSheet sheet)
    {
        var records = sheet.Sheet.Records;
        for (var index = 1; index < records.Count - 1; index++)
        {
            if (records[index] is BOFRecord)
                return true;
        }
        return false;
    }

    private static int CountEmbeddedLegacyCharts(NPOIWorkbook sourceWorkbook)
    {
        var count = 0;
        for (var index = 0; index < sourceWorkbook.NumberOfNames; index++)
        {
            var definedName = sourceWorkbook.GetNameAt(index);
            if (definedName is { IsDeleted: false } &&
                definedName.NameName is { } name &&
                name.Trim().StartsWith("_xlchart.", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }

    internal static POIFSFileSystem OpenHssfFileSystem(byte[] bytes) => OpenHssfFileSystem(bytes, out _);

    /// <summary>
    /// The file's compound document, as NPOI should read it. Only the copy NPOI reads is changed,
    /// never the file:
    /// <list type="bullet">
    /// <item>NPOI 2.8.1 reads an encrypted Workbook stream as if it never ended: after the last EOF
    /// it takes the next four bytes from what is left of the previous 1,024-byte block as another
    /// record header. When those bytes happen to read as a BOF (about one encrypted file in 65,536,
    /// Excel's or FreeX's own), NPOI fails on the file and it opens as values only. Four zero bytes
    /// after the stream give NPOI a real header that ends the read.</item>
    /// <item>NPOI skips the sheet of an Excel 5 module (a BOF of type VBModule) but keeps its entry
    /// in the sheet list, so every later sheet is read under the name of the sheet before it, the
    /// last one is lost, and a save writes a sheet list Excel cannot open. The module's BOF is read
    /// as a worksheet's instead; <paramref name="moduleSheetIndexes"/> names those sheets, so that a
    /// save can write them as modules again (see <see cref="WriteModuleSheetsAsModules"/>).</item>
    /// </list>
    /// </summary>
    internal static POIFSFileSystem OpenHssfFileSystem(byte[] bytes, out IReadOnlySet<int> moduleSheetIndexes)
    {
        moduleSheetIndexes = new HashSet<int>();
        var fileSystem = new POIFSFileSystem(new MemoryStream(bytes, writable: false));
        if (!fileSystem.Root.HasEntry(WorkbookStreamName))
            return fileSystem;

        byte[] workbookStream;
        using (var input = fileSystem.CreateDocumentInputStream(WorkbookStreamName))
        {
            using var copy = new MemoryStream();
            input.CopyTo(copy);
            workbookStream = copy.ToArray();
        }

        if (workbookStream.Length < 8 || BitConverter.ToUInt16(workbookStream, 0) != BOFRecord.sid)
            return fileSystem;

        var modules = ReadModuleSheetsAsWorksheets(workbookStream);
        moduleSheetIndexes = modules;

        // FILEPASS (0x002F) follows the first BOF of an encrypted workbook.
        var bofLength = BitConverter.ToUInt16(workbookStream, 2);
        var next = 4 + bofLength;
        var encrypted = next + 2 <= workbookStream.Length &&
            BitConverter.ToUInt16(workbookStream, next) == FilePassRecord.sid;
        if (!encrypted && modules.Count == 0)
            return fileSystem;

        var read = workbookStream;
        if (encrypted)
        {
            read = new byte[workbookStream.Length + 4];
            workbookStream.CopyTo(read, 0);
        }

        fileSystem.Root.CreateOrUpdateDocument(WorkbookStreamName, new MemoryStream(read, writable: false));
        return fileSystem;
    }

    private const ushort BofTypeVBModule = 0x0006;
    private const ushort BofTypeWorksheet = 0x0010;

    // Reads the workbook's sheet list (BOUNDSHEET, whose stream position is never encrypted) and
    // turns each Excel 5 module's BOF (never encrypted either) into a worksheet's, in place.
    // Returns the sheet indexes of the modules.
    private static HashSet<int> ReadModuleSheetsAsWorksheets(byte[] workbookStream)
    {
        var modules = new HashSet<int>();
        var sheetIndex = 0;
        var offset = 0;
        while (offset + 4 <= workbookStream.Length)
        {
            var sid = BitConverter.ToUInt16(workbookStream, offset);
            var length = BitConverter.ToUInt16(workbookStream, offset + 2);
            if (sid == EOFRecord.sid)
                break;
            if (sid == BoundSheetRecord.sid && length >= 4 && offset + 8 <= workbookStream.Length)
            {
                var position = (int)BitConverter.ToUInt32(workbookStream, offset + 4);
                if (position >= 0 && position + 8 <= workbookStream.Length &&
                    BitConverter.ToUInt16(workbookStream, position) == BOFRecord.sid &&
                    BitConverter.ToUInt16(workbookStream, position + 2) >= 4 &&
                    BitConverter.ToUInt16(workbookStream, position + 6) == BofTypeVBModule)
                {
                    workbookStream[position + 6] = (byte)BofTypeWorksheet;
                    workbookStream[position + 7] = 0;
                    modules.Add(sheetIndex);
                }

                sheetIndex++;
            }

            offset += 4 + length;
        }

        return modules;
    }

    private static readonly FieldInfo? InternalSheetRowsField =
        typeof(InternalSheet).GetField("_rowsAggregate", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>
    /// Writes the sheets that were read from Excel 5 modules (see <see cref="OpenHssfFileSystem(byte[], out IReadOnlySet{int})"/>)
    /// as modules again, as Excel keeps them when it saves the file. NPOI gives every sheet it
    /// reads a cell table (DIMENSIONS, and the INDEX it writes after the BOF); Excel does not open
    /// a file whose module has one, so the module is written with the records the file gave it.
    /// Returns false when a module cannot be written that way.
    /// </summary>
    internal static bool WriteModuleSheetsAsModules(IEnumerable<HSSFSheet> moduleSheets)
    {
        foreach (var sheet in moduleSheets)
        {
            var records = sheet.Sheet.Records;
            if (records.Count == 0 || records[0] is not BOFRecord bof || InternalSheetRowsField is null)
                return false;
            bof.Type = BOFRecordType.VBModule;
            records.RemoveAll(record => record is DimensionsRecord or NPOI.HSSF.Record.Aggregates.RowRecordsAggregate);
            InternalSheetRowsField.SetValue(sheet.Sheet, null);
        }

        return true;
    }

    private const string WorkbookStreamName = "Workbook";

    /// <summary>
    /// The file as NPOI reads it. NPOI 2.8.1 cannot read some chart records Excel writes (a
    /// CHARTFRTINFO longer than it expects, a short SHTPROPS) and then fails on the whole file, which
    /// opened as values only. FreeX shows no chart from these records, so a chart record NPOI cannot
    /// read is given to it under a record number it does not know, kept as raw bytes, and put back
    /// under its own number before anything reads or writes the records: a save writes it as the
    /// file had it.
    /// </summary>
    internal static HSSFWorkbook OpenHssfWorkbook(byte[] bytes, out IReadOnlySet<int> moduleSheetIndexes)
    {
        try
        {
            return new HSSFWorkbook(OpenHssfFileSystem(bytes, out moduleSheetIndexes), preserveNodes: true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            var fileSystem = OpenHssfFileSystem(bytes, out moduleSheetIndexes);
            var masked = MaskUnreadableChartRecords(fileSystem);
            if (masked.Count == 0)
                throw;
            var hssf = new HSSFWorkbook(fileSystem, preserveNodes: true);
            RestoreMaskedChartRecords(hssf, masked);
            return hssf;
        }
    }

    // Record numbers BIFF8 does not use, one for each record number masked in a file.
    private const int MaskedRecordSidBase = 0x7F00;

    private static List<int> MaskUnreadableChartRecords(POIFSFileSystem fileSystem)
    {
        var masked = new List<int>();
        if (!fileSystem.Root.HasEntry(WorkbookStreamName))
            return masked;
        byte[] stream;
        using (var input = fileSystem.CreateDocumentInputStream(WorkbookStreamName))
        {
            using var copy = new MemoryStream();
            input.CopyTo(copy);
            stream = copy.ToArray();
        }

        var chartDepth = 0;
        var position = 0;
        var changed = false;
        while (position + 4 <= stream.Length)
        {
            int sid = BitConverter.ToUInt16(stream, position);
            int length = BitConverter.ToUInt16(stream, position + 2);
            if (position + 4 + length > stream.Length)
                break;
            if (sid == FilePassRecord.sid)
                return [];
            if (sid == BOFRecord.sid)
            {
                if (length >= 4 && BitConverter.ToUInt16(stream, position + 6) == 0x20)
                    chartDepth++;
            }
            else if (sid == EOFRecord.sid)
            {
                if (chartDepth > 0)
                    chartDepth--;
            }
            else if (chartDepth > 0 && sid != ContinueRecord.sid && !CanNpoiReadRecord(stream, position, length))
            {
                var slot = masked.IndexOf(sid);
                if (slot < 0)
                {
                    if (masked.Count == 0xFF)
                        break;
                    masked.Add(sid);
                    slot = masked.Count - 1;
                }
                BitConverter.TryWriteBytes(stream.AsSpan(position, 2), (ushort)(MaskedRecordSidBase + slot));
                changed = true;
            }
            position += 4 + length;
        }

        if (!changed)
            return [];
        fileSystem.Root.CreateOrUpdateDocument(WorkbookStreamName, new MemoryStream(stream, writable: false));
        return masked;
    }

    private static bool CanNpoiReadRecord(byte[] stream, int position, int length)
    {
        try
        {
            var input = new RecordInputStream(new MemoryStream(stream, position, 4 + length, writable: false));
            input.NextRecord();
            RecordFactory.CreateSingleRecord(input);
            return input.Remaining == 0;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static void RestoreMaskedChartRecords(HSSFWorkbook hssf, List<int> masked)
    {
        for (var index = 0; index < hssf.NumberOfSheets; index++)
        {
            if (hssf.GetSheetAt(index) is not HSSFSheet sheet)
                continue;
            var records = sheet.Sheet.Records;
            for (var position = 0; position < records.Count; position++)
            {
                if (records[position] is UnknownRecord unknown &&
                    unknown.Sid - MaskedRecordSidBase is var slot && slot >= 0 && slot < masked.Count)
                {
                    var data = UnknownRecordRawDataField?.GetValue(unknown) as byte[] ?? [];
                    records[position] = new UnknownRecord(masked[slot], data);
                }
            }
        }
    }

    private static bool TryHasVbaProjectPackage(Stream stream)
    {
        if (!stream.CanSeek)
            return false;

        var start = stream.Position;
        try
        {
            var poifs = new POIFSFileSystem(POIFSFileSystem.CreateNonClosingInputStream(stream));
            return DirectoryContainsVbaProject(poifs.Root);
        }
        catch
        {
            return false;
        }
        finally
        {
            stream.Position = start;
        }
    }

    private static bool DirectoryContainsVbaProject(DirectoryEntry directory)
    {
        var entries = directory.Entries;
        while (entries.MoveNext())
        {
            var entry = entries.Current;
            if (string.Equals(entry.Name, "_VBA_PROJECT_CUR", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(entry.Name, "VBA", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (entry is DirectoryEntry child && DirectoryContainsVbaProject(child))
                return true;
        }

        return false;
    }

    private static void LoadWorkbookView(HSSFWorkbook sourceWorkbook, Workbook workbook)
    {
        if (sourceWorkbook.FirstVisibleTab >= 0 && sourceWorkbook.FirstVisibleTab < sourceWorkbook.NumberOfSheets)
            workbook.FirstVisibleSheetIndex = sourceWorkbook.FirstVisibleTab;

        if (sourceWorkbook.Workbook.FindFirstRecordBySid(WindowOneRecord.sid) is not WindowOneRecord window)
            return;

        workbook.ShowSheetTabs = window.DisplayTabs;
        workbook.SheetTabRatio = Math.Clamp((int)window.TabWidthRatio, 0, 1000);
        if (window.FirstVisibleTab >= 0 && window.FirstVisibleTab < sourceWorkbook.NumberOfSheets)
            workbook.FirstVisibleSheetIndex = window.FirstVisibleTab;
    }

    private static void LoadWorkbookCountrySettings(HSSFWorkbook sourceWorkbook, Workbook workbook)
    {
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(CountryRecord.sid) is not CountryRecord country)
            return;

        workbook.CountrySettings = new WorkbookCountrySettingsModel
        {
            DefaultCountryId = PositiveOrNull(country.DefaultCountry),
            CurrentCountryId = PositiveOrNull(country.CurrentCountry)
        };
    }

    private static void LoadWorkbookLegacyMenuSettings(HSSFWorkbook sourceWorkbook, Workbook workbook)
    {
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(MMSRecord.sid) is not MMSRecord menuSettings)
            return;

        var addMenuCount = PositiveOrNull(menuSettings.AddMenuCount);
        var deleteMenuCount = PositiveOrNull(menuSettings.DelMenuCount);
        if (addMenuCount is null && deleteMenuCount is null)
            return;

        workbook.LegacyMenuSettings = new WorkbookLegacyMenuSettingsModel
        {
            AddMenuCount = addMenuCount,
            DeleteMenuCount = deleteMenuCount
        };
    }

    private static void LoadWorkbookLegacyWorkbookSettings(HSSFWorkbook sourceWorkbook, Workbook workbook)
    {
        var sheetTabIds = ReadHssfSheetTabIds(sourceWorkbook);
        var useNaturalLanguageFormulas = ReadHssfUseNaturalLanguageFormulas(sourceWorkbook);
        if (sheetTabIds.Count == 0 && useNaturalLanguageFormulas is null)
            return;

        workbook.LegacyWorkbookSettings = new WorkbookLegacyWorkbookSettingsModel
        {
            SheetTabIds = sheetTabIds,
            UseNaturalLanguageFormulas = useNaturalLanguageFormulas
        };
    }

    private static List<int> ReadHssfSheetTabIds(HSSFWorkbook sourceWorkbook)
    {
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(TabIdRecord.sid) is not TabIdRecord tabIdRecord ||
            TabIdRecordTabIdsField?.GetValue(tabIdRecord) is not short[] tabIds)
        {
            return [];
        }

        return tabIds
            .Select(value => (int)value)
            .Where(value => value >= 0)
            .ToList();
    }

    private static bool? ReadHssfUseNaturalLanguageFormulas(HSSFWorkbook sourceWorkbook)
    {
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(UseSelFSRecord.sid) is not UseSelFSRecord useSelFs ||
            UseSelFsRecordOptionsField?.GetValue(useSelFs) is not { } options)
        {
            return null;
        }

        return Convert.ToInt32(options, CultureInfo.InvariantCulture) != 0;
    }

    private static void LoadWorkbookFunctionGroups(HSSFWorkbook sourceWorkbook, Workbook workbook)
    {
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(FnGroupCountRecord.sid) is not FnGroupCountRecord functionGroups ||
            PositiveOrNull(functionGroups.Count) is not { } builtInGroupCount)
        {
            return;
        }

        workbook.FunctionGroups ??= new WorkbookFunctionGroupsModel();
        workbook.FunctionGroups.BuiltInGroupCount = builtInGroupCount.ToString(CultureInfo.InvariantCulture);
    }

    private static void LoadWorkbookProperties(HSSFWorkbook sourceWorkbook, Workbook workbook)
    {
        var nativeAttributes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (ReadHssfWorkbookCodeName(sourceWorkbook) is { } codeName)
            nativeAttributes["codeName"] = codeName;
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(BackupRecord.sid) is BackupRecord backup)
            nativeAttributes["backupFile"] = backup.Backup != 0 ? "1" : "0";
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(HideObjRecord.sid) is HideObjRecord hideObjects)
            nativeAttributes["showObjects"] = MapShowObjects(hideObjects.GetHideObj());
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(BookBoolRecord.sid) is BookBoolRecord bookBool)
            nativeAttributes["saveExternalLinkValues"] = bookBool.SaveLinkValues != 0 ? "1" : "0";
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(RefreshAllRecord.sid) is RefreshAllRecord refreshAll)
            nativeAttributes["refreshAllConnections"] = refreshAll.RefreshAll ? "1" : "0";
        if (nativeAttributes.Count == 0)
            return;

        var serializedMetadata = XmlNativeBagSerializer.Serialize(nativeAttributes);
        if (serializedMetadata is null)
            return;

        workbook.Properties ??= new NativeXmlPreserveBag();
        workbook.Properties.Set("workbookPr", serializedMetadata);
    }

    private static string MapShowObjects(short hideObjects) =>
        hideObjects switch
        {
            HideObjRecord.HIDE_ALL => "none",
            HideObjRecord.SHOW_PLACEHOLDERS => "placeholders",
            _ => "all"
        };

    private static void LoadWorkbookProtection(HSSFWorkbook sourceWorkbook, Workbook workbook)
    {
        var isStructureProtected =
            sourceWorkbook.Workbook.FindFirstRecordBySid(ProtectRecord.sid) is ProtectRecord protect &&
            protect.Protect;
        var isWindowProtected =
            sourceWorkbook.Workbook.FindFirstRecordBySid(WindowProtectRecord.sid) is WindowProtectRecord windowProtect &&
            windowProtect.Protect;

        workbook.IsStructureProtected = isStructureProtected;
        if ((isStructureProtected || isWindowProtected) &&
            sourceWorkbook.Workbook.FindFirstRecordBySid(PasswordRecord.sid) is PasswordRecord { Password: not 0 } password)
            workbook.StructureProtectionPassword = ((ushort)password.Password).ToString("X4", CultureInfo.InvariantCulture);

        if (!isWindowProtected)
            return;

        var serializedMetadata = XmlNativeBagSerializer.Serialize(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["lockWindows"] = "1"
            });
        if (serializedMetadata is null)
            return;

        workbook.ProtectionMetadata = new NativeXmlPreserveBag();
        workbook.ProtectionMetadata.Set("workbookProtection", serializedMetadata);
    }

    private static void LoadFileSharing(HSSFWorkbook sourceWorkbook, Workbook workbook)
    {
        var writeAccessUser = GetWriteAccessUser(sourceWorkbook);
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(FileSharingRecord.sid) is not FileSharingRecord fileSharing)
        {
            if (writeAccessUser is not null)
            {
                workbook.FileSharing = new WorkbookFileSharingModel
                {
                    UserName = writeAccessUser
                };
            }

            return;
        }

        var readOnlyRecommended = fileSharing.ReadOnly != 0;
        var userName = string.IsNullOrWhiteSpace(fileSharing.Username) ? writeAccessUser : fileSharing.Username.Trim();
        var reservationPassword = fileSharing.Password != 0
            ? ((ushort)fileSharing.Password).ToString("X4", CultureInfo.InvariantCulture)
            : null;

        if (!readOnlyRecommended &&
            userName is null &&
            reservationPassword is null)
        {
            return;
        }

        workbook.FileSharing = new WorkbookFileSharingModel
        {
            ReadOnlyRecommended = readOnlyRecommended,
            UserName = userName,
            ReservationPassword = reservationPassword
        };
    }

    private static string? GetWriteAccessUser(HSSFWorkbook sourceWorkbook)
    {
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(WriteAccessRecord.sid) is not WriteAccessRecord writeAccess)
            return null;

        var userName = writeAccess.Username?.Trim();
        return string.IsNullOrWhiteSpace(userName) ? null : userName;
    }

    private static void LoadCalculationOptions(HSSFWorkbook sourceWorkbook, Workbook workbook)
    {
        // RECALCID holds the version of the calculation engine that last calculated the file; 0
        // asks for a full calculation when the file opens. NPOI's ForceFormulaRecalculation reads it
        // the other way round, so every .xls Excel saved looked like one asking for it. A file
        // without the record keeps its cached values, as before.
        workbook.FullCalculationOnLoad = sourceWorkbook.Workbook.FindFirstRecordBySid(NPOI.HSSF.Record.RecalcIdRecord.sid)
            is NPOI.HSSF.Record.RecalcIdRecord { EngineId: 0 };

        if (FindCalculationRecord<CalcModeRecord>(sourceWorkbook, CalcModeRecord.sid) is { } calcMode)
        {
            workbook.CalculationMode = ReadCalculationMode(calcMode);
        }

        if (FindCalculationRecord<IterationRecord>(sourceWorkbook, IterationRecord.sid) is { } iteration)
            workbook.IterativeCalculation = iteration.Iteration;

        if (FindCalculationRecord<CalcCountRecord>(sourceWorkbook, CalcCountRecord.sid) is { } calcCount &&
            calcCount.Iterations is > 0 and not 100)
        {
            workbook.MaxCalculationIterations = calcCount.Iterations;
        }

        if (FindCalculationRecord<DeltaRecord>(sourceWorkbook, DeltaRecord.sid) is { } delta &&
            delta.MaxChange > 0 &&
            Math.Abs(delta.MaxChange - 0.001) > 0.0000000001)
        {
            workbook.MaxCalculationChange = delta.MaxChange;
        }
    }

    private static TRecord? FindCalculationRecord<TRecord>(HSSFWorkbook sourceWorkbook, short sid)
        where TRecord : class
    {
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(sid) is TRecord workbookRecord)
            return workbookRecord;

        if (sourceWorkbook.NumberOfSheets == 0 ||
            sourceWorkbook.GetSheetAt(0) is not HSSFSheet firstSheet)
        {
            return null;
        }

        return firstSheet.Sheet.FindFirstRecordBySid(sid) as TRecord;
    }

    /// <summary>
    /// Runs the ExcelDataReader fallback, converting any reader failure into
    /// <see cref="InvalidDataException"/>.
    /// <para>
    /// This is the last resort for a legacy binary workbook: the primary NPOI path has already
    /// failed (or the stream is not seekable). ExcelDataReader throws its own exception types for a
    /// corrupt/truncated file or one whose extension lies about its format, and those escaped
    /// uncaught — from inside a catch block, which also discarded the original NPOI failure. Callers
    /// such as <c>StartupWorkbookLoader</c> filter on the standard IO exception types, so normalise
    /// to <see cref="InvalidDataException"/> and keep the primary failure as the inner exception.
    /// </para>
    /// </summary>
    private static Workbook LoadWithExcelDataReaderOrThrowInvalidData(Stream stream, Exception? primaryFailure)
    {
        try
        {
            return LoadWithExcelDataReader(stream);
        }
        catch (Exception fallbackFailure)
        {
            throw new InvalidDataException(
                "The file could not be read as a legacy Excel workbook. It may be corrupt, truncated, " +
                "or not actually in the format its file extension indicates.",
                primaryFailure ?? fallbackFailure);
        }
    }

    private static Workbook LoadWithExcelDataReader(Stream stream)
    {
        using var reader = ExcelReaderFactory.CreateReader(stream);
        var workbook = new Workbook("Untitled");
        var styleCache = new Dictionary<ExcelDataReaderStyleKey, StyleId>();

        do
        {
            var sheetIndex = workbook.Sheets.Count;
            var sheet = workbook.AddSheet(string.IsNullOrWhiteSpace(reader.Name) ? $"Sheet{workbook.Sheets.Count + 1}" : reader.Name);
            if (reader.IsActiveSheet)
                workbook.ActiveSheetIndex = sheetIndex;

            LoadExcelDataReaderSheetLayout(reader, sheet);
            var row = 1u;
            while (reader.Read())
            {
                if (reader.RowHeight > 0)
                    sheet.RowHeights[row] = PointsToPixels(reader.RowHeight);

                for (var col = 0; col < reader.FieldCount; col++)
                {
                    var value = MapExcelDataReaderCellValue(reader, col);
                    if (value is BlankValue)
                        continue;

                    var cell = Cell.FromValue(value);
                    cell.StyleId = GetExcelDataReaderStyleId(reader, workbook, col, styleCache);
                    sheet.SetCell(new ModelCellAddress(sheet.Id, row, (uint)(col + 1)), cell);
                }

                row++;
            }
        }
        while (reader.NextResult());

        if (workbook.Sheets.Count == 0)
            workbook.AddSheet("Sheet1");

        return workbook;
    }

    private static void LoadExcelDataReaderSheetLayout(IExcelDataReader reader, Sheet sheet)
    {
        LoadExcelDataReaderSheetState(reader, sheet);

        foreach (var range in reader.MergeCells ?? [])
        {
            if (range.FromRow <= range.ToRow &&
                range.FromColumn <= range.ToColumn)
            {
                sheet.AddMergedRegion(ToGridRange(range, sheet.Id));
            }
        }

        for (var col = 0; col < reader.FieldCount; col++)
        {
            var width = reader.GetColumnWidth(col);
            if (width > 0)
                sheet.ColumnWidths[ToModelIndex(col)] = width;
        }
    }

    private static void LoadExcelDataReaderSheetState(IExcelDataReader reader, Sheet sheet)
    {
        sheet.IsVeryHidden = string.Equals(reader.VisibleState, "veryHidden", StringComparison.OrdinalIgnoreCase);
        sheet.IsHidden = sheet.IsVeryHidden ||
            string.Equals(reader.VisibleState, "hidden", StringComparison.OrdinalIgnoreCase);
        sheet.CodeName = NullIfWhiteSpace(reader.CodeName);

        if (reader.HeaderFooter is { } headerFooter)
        {
            sheet.PageHeader = ParseHeaderFooterRawText(headerFooter.OddHeader);
            sheet.PageFooter = ParseHeaderFooterRawText(headerFooter.OddFooter);
        }
    }

    private static StyleId GetExcelDataReaderStyleId(
        IExcelDataReader reader,
        Workbook workbook,
        int column,
        Dictionary<ExcelDataReaderStyleKey, StyleId> styleCache)
    {
        var sourceStyle = reader.GetCellStyle(column);
        var numberFormat = reader.GetNumberFormatString(column);
        var styleKey = new ExcelDataReaderStyleKey(
            string.IsNullOrWhiteSpace(numberFormat)
                ? ModelCellStyle.Default.NumberFormat
                : numberFormat,
            sourceStyle.HorizontalAlignment,
            sourceStyle.VerticalAlignment,
            sourceStyle.IndentLevel,
            sourceStyle.Locked,
            sourceStyle.Hidden);

        if (IsDefaultExcelDataReaderStyle(styleKey))
            return StyleId.Default;

        if (styleCache.TryGetValue(styleKey, out var cached))
            return cached;

        var style = new ModelCellStyle
        {
            NumberFormat = styleKey.NumberFormat,
            HorizontalAlignment = MapExcelDataReaderHorizontalAlignment(styleKey.HorizontalAlignment),
            VerticalAlignment = MapExcelDataReaderVerticalAlignment(styleKey.VerticalAlignment),
            IndentLevel = styleKey.IndentLevel,
            Locked = styleKey.Locked,
            Hidden = styleKey.Hidden
        };

        var styleId = workbook.RegisterStyle(style);
        styleCache[styleKey] = styleId;
        return styleId;
    }

    private static bool IsDefaultExcelDataReaderStyle(ExcelDataReaderStyleKey styleKey) =>
        string.Equals(styleKey.NumberFormat, ModelCellStyle.Default.NumberFormat, StringComparison.Ordinal) &&
        MapExcelDataReaderHorizontalAlignment(styleKey.HorizontalAlignment) == ModelCellStyle.Default.HorizontalAlignment &&
        MapExcelDataReaderVerticalAlignment(styleKey.VerticalAlignment) == ModelCellStyle.Default.VerticalAlignment &&
        styleKey.IndentLevel == ModelCellStyle.Default.IndentLevel &&
        styleKey.Locked == ModelCellStyle.Default.Locked &&
        styleKey.Hidden == ModelCellStyle.Default.Hidden;

    private static void LoadSheetLayout(ISheet sourceSheet, Sheet sheet, HSSFPalette palette)
    {
        LoadSheetKind(sourceSheet, sheet);
        LoadPaneState(sourceSheet, sheet);
        LoadPrintTitles(sourceSheet, sheet);
        LoadPageLayout(sourceSheet, sheet);
        LoadSheetView(sourceSheet, sheet, palette);
        LoadSheetProtection(sourceSheet, sheet);
        if (sourceSheet is HSSFSheet protectedSource)
            LoadProtectionOptions(protectedSource, sheet);
        LoadAllowEditRanges(sourceSheet, sheet);
        if (sourceSheet is HSSFSheet tableSheet)
            LegacyXlsStructuredTables.Load(tableSheet, sheet);
        sheet.FullCalculationOnLoad = sourceSheet.ForceFormulaRecalculation;

        if (ReadStandardColumnWidth(sourceSheet) is { } standardWidth)
            sheet.DefaultColumnWidth = standardWidth;
        else if (sourceSheet.DefaultColumnWidth > 0)
            sheet.DefaultColumnWidth = FromBiffDefaultColumnWidth(sourceSheet.DefaultColumnWidth);
        if (sourceSheet.DefaultRowHeightInPoints > 0)
        {
            sheet.DefaultRowHeight = PointsToPixels(sourceSheet.DefaultRowHeightInPoints);
            // Without fUnsynced the default is the Normal font's natural height (12.5pt for Arial
            // 10), which an .xlsx save writes back as it is rather than as a custom height.
            if (sourceSheet is HSSFSheet { Sheet: var internalSheet } &&
                internalSheet.FindFirstRecordBySid(NPOI.HSSF.Record.DefaultRowHeightRecord.sid) is NPOI.HSSF.Record.DefaultRowHeightRecord record &&
                (record.Serialize()[4] & 0x01) == 0)
            {
                XlsxLoadedSheetLayout.CaptureNaturalDefaultRowHeight(sheet, sourceSheet.DefaultRowHeightInPoints);
            }
        }

        for (var rowIndex = sourceSheet.FirstRowNum; rowIndex <= sourceSheet.LastRowNum; rowIndex++)
        {
            var sourceRow = sourceSheet.GetRow(rowIndex);
            if (sourceRow is null)
                continue;

            var rowNumber = ToModelIndex(rowIndex);
            if (sourceRow.ZeroHeight)
                sheet.HiddenRows.Add(rowNumber);
            if (sourceRow.HeightInPoints > 0)
            {
                sheet.RowHeights[rowNumber] = PointsToPixels(sourceRow.HeightInPoints);
                // Without fUnsynced the height is the one Excel fitted the row to, not one set by
                // hand: the row keeps growing and shrinking with its content.
                if (sourceRow is HSSFRow { RowRecord.BadFontHeight: false })
                    sheet.AutoFitRowHeights.Add(rowNumber);
            }
            if (sourceRow.OutlineLevel > 0)
                sheet.RowOutlineLevels[rowNumber] = sourceRow.OutlineLevel;
        }

        // Widths and hidden columns are in COLINFO records, which may lie past the last cell. A
        // column at the sheet's default width (Excel writes one for every column when the default
        // is not a whole number of characters) keeps no width of its own.
        var columnInfos = sourceSheet is HSSFSheet hssfSheet ? hssfSheet.Sheet.ColumnInfos : null;
        var defaultWidth = BiffWorkbookWriter.ToBiffColumnWidth(sheet.DefaultColumnWidth);
        var maxColumn = Math.Min(Math.Max(FindLastColumn(sourceSheet), columnInfos?.MaxColumnIndex ?? 0), 255);
        for (var columnIndex = 0; columnIndex <= maxColumn; columnIndex++)
        {
            var columnNumber = ToModelIndex(columnIndex);
            if (sourceSheet.IsColumnHidden(columnIndex))
                sheet.HiddenCols.Add(columnNumber);

            if (columnInfos is not null && columnInfos.FindColumnInfo(columnIndex) is null)
                continue;

            var width = sourceSheet.GetColumnWidth(columnIndex);
            if (width > 0 && (columnInfos is null || width != defaultWidth))
                sheet.ColumnWidths[columnNumber] = ExcelColumnWidthConverter.FileWidthToColumnWidth(width / 256.0);
        }

        LoadColumnOutlineLevels(sourceSheet, sheet);
        LoadOutlineSettings(sourceSheet, sheet);
        LoadCollapsedOutlineGroups(sourceSheet, sheet);
    }

    // The collapsed mark on a group's summary row or column, and the hidden rows and columns it
    // collapses, classified as the .xlsx reader does, so that the group expands in FreeX and is
    // saved collapsed again.
    private static void LoadCollapsedOutlineGroups(ISheet sourceSheet, Sheet sheet)
    {
        if (sourceSheet is not HSSFSheet hssfSheet)
            return;

        for (var rowIndex = sourceSheet.FirstRowNum; rowIndex <= sourceSheet.LastRowNum; rowIndex++)
        {
            if (sourceSheet.GetRow(rowIndex) is HSSFRow { RowRecord.Colapsed: true })
                sheet.CollapsedAnchorRows.Add(ToModelIndex(rowIndex));
        }

        for (var columnIndex = 0; columnIndex <= LegacyXlsMaxColumnIndex; columnIndex++)
        {
            if (hssfSheet.Sheet.ColumnInfos.FindColumnInfo(columnIndex) is { IsCollapsed: true })
                sheet.CollapsedAnchorCols.Add(ToModelIndex(columnIndex));
        }

        foreach (var anchor in sheet.CollapsedAnchorRows)
        {
            XlsxWorksheetRowColumnLayoutReader.ClassifyDetailRun(anchor, sheet.OutlineSummaryBelow ?? true,
                FreeX.Core.Model.CellAddress.MaxRow, sheet.HiddenRows, sheet.RowOutlineLevels, sheet.GroupHiddenRows);
        }
        sheet.HiddenRows.ExceptWith(sheet.GroupHiddenRows);

        foreach (var anchor in sheet.CollapsedAnchorCols)
        {
            XlsxWorksheetRowColumnLayoutReader.ClassifyDetailRun(anchor, sheet.OutlineSummaryRight ?? true,
                FreeX.Core.Model.CellAddress.MaxCol, sheet.HiddenCols, sheet.ColOutlineLevels, sheet.GroupHiddenCols);
        }
        sheet.HiddenCols.ExceptWith(sheet.GroupHiddenCols);
    }

    // The inverse of BiffWorkbookWriter.ToBiffDefaultColumnWidth: characters plus the padding,
    // widened to a multiple of 8 px, as Excel shows it.
    internal static double FromBiffDefaultColumnWidth(double characters) =>
        ExcelColumnWidthConverter.PixelsToColumnWidth(Math.Ceiling((characters * 7.0 + 5) / 8) * 8);

    // The whole number of characters (DEFCOLWIDTH, or an .xlsx baseColWidth) Excel shows as this
    // default width, or null for a width no whole number gives. 10 is shown as 80 px, 10.71: the
    // widening to 8 px means 10.71 is not rounded to 11, which Excel shows as 88 px.
    internal static int? WholeDefaultColumnWidth(double width)
    {
        var pixels = ExcelColumnWidthConverter.ColumnWidthToPixels(width);
        var whole = (int)Math.Floor((pixels - 5) / 7.0);
        if (whole is < 1 or > 255 || Math.Abs(FromBiffDefaultColumnWidth(whole) - width) > 0.005)
            return null;
        // 12 and 13 are both widened to 96 px; the smaller is the one a file would hold.
        while (whole > 1 && Math.Abs(FromBiffDefaultColumnWidth(whole - 1) - width) <= 0.005)
            whole--;
        return whole;
    }

    // STANDARDWIDTH: the default column width Excel shows, in 1/256 of a character with the
    // padding. NPOI keeps it as an unknown record.
    private static double? ReadStandardColumnWidth(ISheet sourceSheet)
    {
        if (sourceSheet is not HSSFSheet hssfSheet ||
            hssfSheet.Sheet.FindFirstRecordBySid(0x99) is not UnknownRecord record ||
            UnknownRecordRawDataField?.GetValue(record) is not byte[] { Length: >= 2 } data)
        {
            return null;
        }

        var units = data[0] | (data[1] << 8);
        return units > 0 ? ExcelColumnWidthConverter.FileWidthToColumnWidth(units / 256.0) : null;
    }

    private static void LoadSheetKind(ISheet sourceSheet, Sheet sheet)
    {
        if (sourceSheet is HSSFSheet hssfSheet &&
            hssfSheet.Sheet.FindFirstRecordBySid(WSBoolRecord.sid) is WSBoolRecord { Dialog: true })
        {
            sheet.Kind = SheetKind.DialogSheet;
        }
    }

    private static void LoadSheetProtection(ISheet sourceSheet, Sheet sheet)
    {
        var isObjectProtected = sourceSheet is HSSFSheet hssfSheet && hssfSheet.ObjectProtect;
        var isScenarioProtected = sourceSheet.ScenarioProtect;
        sheet.IsProtected = sourceSheet.Protect || isObjectProtected || isScenarioProtected;

        if (sourceSheet is HSSFSheet { Password: not 0 } protectedSheet)
            sheet.ProtectionPassword = ((ushort)protectedSheet.Password).ToString("X4", CultureInfo.InvariantCulture);

        // Mirror XlsxSheetProtectionPermissionMapper.Read's polarity: "objects"/"scenarios" TRUE
        // means the action is denied while protected, so it's only added to Permissions (meaning
        // "allowed") when the source sheet did NOT protect it. Without this, a .xls whose Protect
        // Sheet dialog left Objects/Scenarios editable would always re-save as .xlsx with them
        // denied (Sheet.ProtectionPermissions defaults to just the two Select* entries).
        // An unprotected sheet keeps the model's defaults, the options Excel's Protect Sheet dialog
        // starts with, as XlsxSheetProtectionPermissionMapper.Read does for a sheet with no
        // sheetProtection.
        if (sheet.IsProtected && !isObjectProtected)
            sheet.ProtectionPermissions.Add(SheetProtectionPermission.EditObjects);
        if (sheet.IsProtected && !isScenarioProtected)
            sheet.ProtectionPermissions.Add(SheetProtectionPermission.EditScenarios);

        var nativeAttributes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (isObjectProtected)
            nativeAttributes["objects"] = "1";
        if (isScenarioProtected)
            nativeAttributes["scenarios"] = "1";

        var serializedMetadata = XmlNativeBagSerializer.Serialize(nativeAttributes);
        if (serializedMetadata is not null)
        {
            var metadata = new NativeXmlPreserveBag();
            metadata.Set("sheetProtection", serializedMetadata);
            sheet.ProtectionMetadata = metadata;
        }
    }

    /// <summary>
    /// Reads Excel's binary "Allow Users to Edit Ranges" feature (a <c>FeatHdrRecord</c> +
    /// per-range <c>FeatRecord</c>s of shared-feature type <c>SHAREDFEATURES_ISFPROTECTION</c>,
    /// each carrying a <see cref="NPOI.HSSF.Record.Common.FeatProtection"/> payload with the
    /// range's own password verifier) into <see cref="Sheet.AllowEditRanges"/>/
    /// <see cref="Sheet.AllowEditRangePasswords"/>, mirroring how <c>XlsxAllowEditRangeMapper.Read</c>
    /// models the equivalent OOXML <c>&lt;protectedRanges&gt;</c> element. Without this, every
    /// range a .xls sheet left editable under protection would silently become fully locked the
    /// moment FreeX opens and re-saves it as .xlsx.
    /// </summary>
    private static void LoadAllowEditRanges(ISheet sourceSheet, Sheet sheet)
    {
        if (sourceSheet is not HSSFSheet hssfSheet)
            return;

        foreach (var featRecord in hssfSheet.Sheet.Records.OfType<FeatRecord>())
        {
            if (featRecord.Isf_sharedFeatureType != FeatHdrRecord.SHAREDFEATURES_ISFPROTECTION)
                continue;

            string? rangePassword = null;
            AllowEditRangeInfo? info = null;
            if (featRecord.SharedFeature is FeatProtection featProtection)
            {
                var verifier = featProtection.GetPasswordVerifier();
                if (verifier != 0)
                    rangePassword = ((ushort)verifier).ToString("X4", CultureInfo.InvariantCulture);
                var title = featProtection.GetTitle();
                var users = ReadEditRangeUsers(featRecord);
                if (!string.IsNullOrEmpty(title) || users is not null)
                    info = new AllowEditRangeInfo(string.IsNullOrEmpty(title) ? null : title, UsersBinary: users);
            }

            foreach (var cellRef in featRecord.CellRefs ?? [])
            {
                var range = ToGridRange(cellRef, sheet.Id);
                sheet.AllowEditRanges.Add(range);
                if (rangePassword is not null)
                    sheet.AllowEditRangePasswords[range] = rangePassword;
                if (info is not null)
                    sheet.AllowEditRangeInfo[range] = info;
            }
        }
    }

    // The users who may edit a range without its password: the security descriptor that follows
    // the title in the FEAT record's protection when its fSD flag is set (MS-XLS 2.5.92). NPOI
    // keeps it but does not expose it, so it is read from the record as NPOI writes it back.
    private static byte[]? ReadEditRangeUsers(FeatRecord record)
    {
        if (record.SharedFeature is not FeatProtection { } protection || protection.GetFSD() == 0)
            return null;
        try
        {
            var bytes = record.Serialize();
            var position = 4 + 12 + 2 + 1 + 4;
            var refs = BitConverter.ToUInt16(bytes, position);
            position += 2 + 4 + 2 + (8 * refs) + 4 + 4;
            var length = BitConverter.ToUInt16(bytes, position);
            var highByte = (bytes[position + 2] & 1) != 0;
            position += 3 + (highByte ? 2 * length : length);
            var size = BitConverter.ToInt32(bytes, position);
            position += 4;
            return size > 0 && position + size <= bytes.Length ? bytes.AsSpan(position, size).ToArray() : null;
        }
        catch (ArgumentException)
        {
            // A record shorter than its own lengths say: no users are read.
            return null;
        }
    }

    private static void LoadDataValidations(HSSFWorkbook sourceWorkbook, Workbook workbook)
    {
        for (var sheetIndex = 0; sheetIndex < sourceWorkbook.NumberOfSheets && sheetIndex < workbook.Sheets.Count; sheetIndex++)
        {
            if (sourceWorkbook.GetSheetAt(sheetIndex) is HSSFSheet sourceSheet)
                LegacyXlsDataValidations.Load(sourceWorkbook, sourceSheet, workbook.GetSheetAt(sheetIndex));
        }
    }

    private static GridRange ToGridRange(CellRangeAddressBase range, SheetId sheetId) =>
        new(
            new ModelCellAddress(sheetId, ToModelIndex(range.FirstRow), ToModelIndex(range.FirstColumn)),
            new ModelCellAddress(sheetId, ToModelIndex(range.LastRow), ToModelIndex(range.LastColumn)));

    private static GridRange ToGridRange(ExcelDataReader.CellRange range, SheetId sheetId) =>
        new(
            new ModelCellAddress(sheetId, ToModelIndex(range.FromRow), ToModelIndex(range.FromColumn)),
            new ModelCellAddress(sheetId, ToModelIndex(range.ToRow), ToModelIndex(range.ToColumn)));

    private static DvType MapDataValidationType(int validationType) =>
        validationType switch
        {
            ValidationType.INTEGER => DvType.WholeNumber,
            ValidationType.DECIMAL => DvType.Decimal,
            ValidationType.LIST => DvType.List,
            ValidationType.DATE => DvType.Date,
            ValidationType.TIME => DvType.Time,
            ValidationType.TEXT_LENGTH => DvType.TextLength,
            ValidationType.FORMULA => DvType.Custom,
            _ => DvType.Any
        };

    private static DvOperator MapDataValidationOperator(int operatorType) =>
        operatorType switch
        {
            OperatorType.NOT_BETWEEN => DvOperator.NotBetween,
            OperatorType.EQUAL => DvOperator.Equal,
            OperatorType.NOT_EQUAL => DvOperator.NotEqual,
            OperatorType.GREATER_THAN => DvOperator.GreaterThan,
            OperatorType.LESS_THAN => DvOperator.LessThan,
            OperatorType.GREATER_OR_EQUAL => DvOperator.GreaterThanOrEqual,
            OperatorType.LESS_OR_EQUAL => DvOperator.LessThanOrEqual,
            _ => DvOperator.Between
        };

    private static DvAlertStyle MapDataValidationAlertStyle(int errorStyle) =>
        errorStyle switch
        {
            ERRORSTYLE.WARNING => DvAlertStyle.Warning,
            ERRORSTYLE.INFO => DvAlertStyle.Information,
            _ => DvAlertStyle.Stop
        };

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrEmpty(value) ? null : value;

    private static CfOperator MapConditionalFormatOperator(ComparisonOperator op) =>
        op switch
        {
            ComparisonOperator.NotBetween => CfOperator.NotBetween,
            ComparisonOperator.Equal => CfOperator.Equal,
            ComparisonOperator.NotEqual => CfOperator.NotEqual,
            ComparisonOperator.GreaterThan => CfOperator.GreaterThan,
            ComparisonOperator.LessThan => CfOperator.LessThan,
            ComparisonOperator.GreaterThanOrEqual => CfOperator.GreaterThanOrEqual,
            ComparisonOperator.LessThanOrEqual => CfOperator.LessThanOrEqual,
            _ => CfOperator.Between
        };

    private static void LoadColumnOutlineLevels(ISheet sourceSheet, Sheet sheet)
    {
        for (var columnIndex = 0; columnIndex <= LegacyXlsMaxColumnIndex; columnIndex++)
        {
            var outlineLevel = sourceSheet.GetColumnOutlineLevel(columnIndex);
            if (outlineLevel > 0)
                sheet.ColOutlineLevels[ToModelIndex(columnIndex)] = outlineLevel;
        }
    }

    private static void LoadOutlineSettings(ISheet sourceSheet, Sheet sheet)
    {
        var hasOutlineLevels = sheet.RowOutlineLevels.Count > 0 || sheet.ColOutlineLevels.Count > 0;
        if (!hasOutlineLevels &&
            sourceSheet.RowSumsBelow &&
            sourceSheet.RowSumsRight &&
            sourceSheet.DisplayGuts)
        {
            return;
        }

        sheet.OutlineSummaryBelow = sourceSheet.RowSumsBelow;
        sheet.OutlineSummaryRight = sourceSheet.RowSumsRight;
        sheet.ShowOutlineSymbols = sourceSheet.DisplayGuts;
    }

    private static void LoadPaneState(ISheet sourceSheet, Sheet sheet)
    {
        var pane = sourceSheet.PaneInformation;
        if (pane is null)
            return;

        if (pane.IsFreezePane())
        {
            sheet.FrozenCols = (uint)Math.Max(0, (int)pane.VerticalSplitPosition);
            sheet.FrozenRows = (uint)Math.Max(0, (int)pane.HorizontalSplitPosition);
            sheet.SplitColumn = null;
            sheet.SplitRow = null;
            return;
        }

        if (pane.HorizontalSplitPosition > 0 && pane.HorizontalSplitTopRow >= 0)
            sheet.SplitRow = ToModelIndex(pane.HorizontalSplitTopRow);
        if (pane.VerticalSplitPosition > 0 && pane.VerticalSplitLeftColumn >= 0)
            sheet.SplitColumn = ToModelIndex(pane.VerticalSplitLeftColumn);

        // The PANE record keeps a split in twips, as .xlsx keeps xSplit/ySplit, and the first
        // cell of the lower right pane. Both are kept beside the split row and column the grid
        // shows, so an .xlsx or .xlsb save places the split bars and scrolls the panes where
        // Excel does, not at the boundaries of the rows and columns. Moving or removing the
        // split in FreeX clears them.
        var x = (ushort)pane.VerticalSplitPosition;
        var y = (ushort)pane.HorizontalSplitPosition;
        if (x > 0 || y > 0)
        {
            var topLeft = ToA1(sheet.Id, Math.Max(0, (int)(ushort)pane.HorizontalSplitTopRow), Math.Max(0, (int)(ushort)pane.VerticalSplitLeftColumn));
            var active = ToPaneName((byte)pane.ActivePane);
            sheet.UnalignedSplitPane = new WorksheetSplitPaneGeometry(
                x > 0 ? x : null, y > 0 ? y : null, topLeft,
                string.Equals(active, "topLeft", StringComparison.Ordinal) ? null : active);
        }
    }

    private static void LoadPrintTitles(ISheet sourceSheet, Sheet sheet)
    {
        if (TryCreateRepeatRows(sourceSheet.RepeatingRows, out var rows))
            sheet.PrintTitleRows = rows;
        if (TryCreateRepeatColumns(sourceSheet.RepeatingColumns, out var columns))
            sheet.PrintTitleColumns = columns;
    }

    private static void LoadPageLayout(ISheet sourceSheet, Sheet sheet)
    {
        sheet.PageMargins = new WorksheetPageMargins(
            ValidMarginOrDefault(sourceSheet.GetMargin(MarginType.LeftMargin), sheet.PageMargins.Left),
            ValidMarginOrDefault(sourceSheet.GetMargin(MarginType.RightMargin), sheet.PageMargins.Right),
            ValidMarginOrDefault(sourceSheet.GetMargin(MarginType.TopMargin), sheet.PageMargins.Top),
            ValidMarginOrDefault(sourceSheet.GetMargin(MarginType.BottomMargin), sheet.PageMargins.Bottom));

        sheet.PrintGridlines = sourceSheet.IsPrintGridlines;
        sheet.PrintHeadings = sourceSheet.IsPrintRowAndColumnHeadings;
        sheet.CenterHorizontallyOnPage = sourceSheet.HorizontallyCenter;
        sheet.CenterVerticallyOnPage = sourceSheet.VerticallyCenter;
        sheet.FitToPage = sourceSheet.FitToPage;
        sheet.AutoPageBreaks = sourceSheet.Autobreaks;
        sheet.PageHeader = ToWorksheetHeaderFooter(sourceSheet.Header);
        sheet.PageFooter = ToWorksheetHeaderFooter(sourceSheet.Footer);
        LoadHeaderFooterOptions(sourceSheet, sheet);

        LoadManualPageBreaks(sourceSheet, sheet);
        LoadPrintSetup(sourceSheet.PrintSetup, sheet);
        LoadPrintOptionsMetadata(sourceSheet, sheet);
        LoadLegacyPrintSize(sourceSheet, sheet);
    }

    private static void LoadPrintOptionsMetadata(ISheet sourceSheet, Sheet sheet)
    {
        if (sourceSheet is not HSSFSheet hssfSheet ||
            hssfSheet.Sheet.FindFirstRecordBySid(GridsetRecord.sid) is not GridsetRecord gridset)
        {
            return;
        }

        var serializedMetadata = XmlNativeBagSerializer.Serialize(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["gridLinesSet"] = gridset.Gridset ? "1" : "0"
            });
        if (serializedMetadata is null)
            return;

        sheet.PrintOptionsMetadata ??= new NativeXmlPreserveBag();
        sheet.PrintOptionsMetadata.Set("printOptions", serializedMetadata);
    }

    private static void LoadLegacyPrintSize(ISheet sourceSheet, Sheet sheet)
    {
        if (sourceSheet is not HSSFSheet hssfSheet ||
            hssfSheet.Sheet.FindFirstRecordBySid(PrintSizeRecord.sid) is not PrintSizeRecord printSize)
        {
            return;
        }

        sheet.LegacyPrintSize = PositiveOrNull(printSize.PrintSize);
    }

    private static void LoadSheetView(ISheet sourceSheet, Sheet sheet, HSSFPalette palette)
    {
        sheet.ShowGridlines = sourceSheet.DisplayGridlines;
        sheet.ShowHeadings = sourceSheet.DisplayRowColHeadings;
        sheet.ShowFormulas = sourceSheet.DisplayFormulas;
        sheet.ShowZeros = sourceSheet.DisplayZeros;
        // The first cell of the window is one cell: a window scrolled down only still starts in
        // column A, which .xlsx's topLeftCell needs to name.
        if (sourceSheet.TopRow > 0 || sourceSheet.LeftCol > 0)
        {
            sheet.ViewTopRow = ToModelIndex(Math.Max(0, (int)(ushort)sourceSheet.TopRow));
            sheet.ViewLeftCol = ToModelIndex(Math.Max(0, (int)(ushort)sourceSheet.LeftCol));
        }
        if (sourceSheet.ActiveCell is { } activeCell &&
            (activeCell.Row > 0 || activeCell.Column > 0))
        {
            sheet.ActiveRow = ToModelIndex(activeCell.Row);
            sheet.ActiveCol = ToModelIndex(activeCell.Column);
        }

        if (TryGetWindowTwoRecord(sourceSheet) is { } window)
        {
            LoadPrimaryViewMetadata(sourceSheet, window, sheet);

            sheet.IsRightToLeft = window.Arabic;
            if (window.SavedInPageBreakPreview)
                sheet.ViewMode = WorksheetViewMode.PageBreakPreview;

            if (GetValidWindowZoom(window) is { } zoom)
                sheet.ZoomPercent = zoom;
            else if (GetValidScaleZoom(sourceSheet) is { } scaleZoom)
                sheet.ZoomPercent = scaleZoom;
        }
        else if (GetValidScaleZoom(sourceSheet) is { } scaleZoom)
        {
            sheet.ZoomPercent = scaleZoom;
        }

        if (sourceSheet is HSSFSheet hssfSheet)
            LoadPageLayoutView(hssfSheet, sheet);

        LoadTabColor(sourceSheet, sheet, palette);
    }

    private static int? GetValidWindowZoom(WindowTwoRecord window)
    {
        // Excel writes no page break preview zoom (0) when the sheet uses the default, and keeps
        // the zoom it shows in SCL then; the normal zoom is not the one shown.
        if (window.SavedInPageBreakPreview && window.PageBreakZoom == 0)
            return null;
        var zoom = window.SavedInPageBreakPreview
            ? window.PageBreakZoom
            : window.NormalZoom;
        return zoom is >= 10 and <= 400 ? zoom : null;
    }

    private static int? GetValidScaleZoom(ISheet sourceSheet)
    {
        if (sourceSheet is not HSSFSheet hssfSheet ||
            hssfSheet.Sheet.FindFirstRecordBySid(SCLRecord.sid) is not SCLRecord scale ||
            scale.Denominator <= 0)
        {
            return null;
        }

        var zoom = (int)Math.Round(scale.Numerator * 100d / scale.Denominator, MidpointRounding.AwayFromZero);
        return zoom is >= 10 and <= 400 ? zoom : null;
    }

    private static void LoadPrimaryViewMetadata(ISheet sourceSheet, WindowTwoRecord window, Sheet sheet)
    {
        var nativeAttributes = new Dictionary<string, string>(StringComparer.Ordinal);
        var nativeChildren = new List<string>();
        if (window.IsSelected)
            nativeAttributes["tabSelected"] = "1";
        if (!window.DefaultHeader)
            nativeAttributes["defaultGridColor"] = "0";
        if (window.HeaderColor != 64)
            nativeAttributes["colorId"] = window.HeaderColor.ToString(CultureInfo.InvariantCulture);
        nativeChildren.AddRange(CreateSelectionMetadata(sourceSheet, sheet.Id));
        if (nativeAttributes.Count == 0 && nativeChildren.Count == 0)
            return;

        var serializedMetadata = XmlNativeBagSerializer.Serialize(nativeAttributes, nativeChildren);
        if (serializedMetadata is null)
            return;

        sheet.PrimaryViewMetadata ??= new NativeXmlPreserveBag();
        sheet.PrimaryViewMetadata.Set("sheetView", serializedMetadata);
    }

    // BIFF writes one SELECTION record per pane when the sheet has frozen/split panes (each
    // carrying its own Pane byte identifying which of the 4 possible panes it belongs to).
    // Building metadata from only the first record found (regardless of which pane it actually
    // came from) silently discards every other pane's selection extent/activeCellId and can
    // mislabel a non-topLeft pane's data as topLeft's own. Iterate every SelectionRecord and emit
    // one <selection> per pane, tagging each with its real pane name whenever more than one
    // pane's worth of selection state exists so downstream pane-matching attributes each fragment
    // to the correct pane instead of assuming "topLeft" for all of them.
    private static List<string> CreateSelectionMetadata(ISheet sourceSheet, SheetId sheetId)
    {
        var result = new List<string>();
        var selections = GetSelectionRecords(sourceSheet);
        var includePaneAttribute = selections.Count > 1;
        foreach (var selection in selections)
        {
            if (TryCreateSelectionElement(selection, sheetId, includePaneAttribute, out var metadata))
                result.Add(metadata);
        }

        return result;
    }

    private static bool TryCreateSelectionElement(
        SelectionRecord selection,
        SheetId sheetId,
        bool includePaneAttribute,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? metadata)
    {
        metadata = null;
        var activeCell = ToA1(sheetId, selection.ActiveCellRow, selection.ActiveCellCol);
        var selectedRange = ToSqref(sheetId, selection.CellReferences);
        var hasSelectedRange = !string.IsNullOrWhiteSpace(selectedRange) &&
            !string.Equals(selectedRange, activeCell, StringComparison.Ordinal);
        var hasActiveCellId = selection.ActiveCellRef > 0;
        if (!hasSelectedRange && !hasActiveCellId)
            return false;

        var element = new XElement(
            XName.Get("selection", "http://schemas.openxmlformats.org/spreadsheetml/2006/main"),
            includePaneAttribute ? new XAttribute("pane", ToPaneName(selection.Pane)) : null,
            new XAttribute("activeCell", activeCell),
            new XAttribute("sqref", hasSelectedRange ? selectedRange : activeCell));
        if (hasActiveCellId)
            element.SetAttributeValue("activeCellId", selection.ActiveCellRef.ToString(CultureInfo.InvariantCulture));

        metadata = element.ToString(SaveOptions.DisableFormatting);
        return true;
    }

    // Mirrors NPOI.SS.Util.PaneInformation's PANE_LOWER_RIGHT/PANE_UPPER_RIGHT/PANE_LOWER_LEFT/
    // PANE_UPPER_LEFT constants (0/1/2/3), which is also how NPOI.HSSF.Record.SelectionRecord.Pane
    // is populated -- matching ECMA-376's CT_Selection/@pane ST_Pane enum names.
    private static string ToPaneName(byte pane) => pane switch
    {
        0 => "bottomRight",
        1 => "topRight",
        2 => "bottomLeft",
        _ => "topLeft"
    };

    private static string ToSqref(SheetId sheetId, IEnumerable<CellRangeAddress8Bit> ranges) =>
        string.Join(" ", ranges.Select(range => ToA1Range(sheetId, range)));

    private static string ToA1Range(SheetId sheetId, CellRangeAddress8Bit range)
    {
        var first = ToA1(sheetId, range.FirstRow, range.FirstColumn);
        var last = ToA1(sheetId, range.LastRow, range.LastColumn);
        return string.Equals(first, last, StringComparison.Ordinal) ? first : $"{first}:{last}";
    }

    private static string ToA1(SheetId sheetId, int rowIndex, int columnIndex) =>
        new ModelCellAddress(sheetId, ToModelIndex(rowIndex), ToModelIndex(columnIndex)).ToA1();

    private static WindowTwoRecord? TryGetWindowTwoRecord(ISheet sourceSheet) =>
        sourceSheet is HSSFSheet hssfSheet
            ? hssfSheet.Sheet.FindFirstRecordBySid(WindowTwoRecord.sid) as WindowTwoRecord
            : null;

    // FindFirstRecordBySid only ever returns the first SELECTION record in the BIFF stream, which
    // silently drops every other pane's selection when the sheet has frozen/split panes (BIFF
    // writes one SelectionRecord per pane). Read the full underlying record list instead so every
    // pane's selection state can be preserved (see CreateSelectionMetadata above).
    private static List<SelectionRecord> GetSelectionRecords(ISheet sourceSheet) =>
        sourceSheet is HSSFSheet hssfSheet
            ? hssfSheet.Sheet.Records.OfType<SelectionRecord>().ToList()
            : [];

    private static void LoadTabColor(ISheet sourceSheet, Sheet sheet, HSSFPalette palette)
    {
        if (TryGetTabColor(sourceSheet, palette, out var tabColor))
            sheet.TabColor = sourceSheet is HSSFSheet hssfSheet && ReadExactTabColor(hssfSheet) is { } exact ? exact : tabColor;
    }

    private static bool TryGetTabColor(ISheet sourceSheet, HSSFPalette palette, out CellColor tabColor)
    {
        tabColor = default;
        if (sourceSheet is not HSSFSheet hssfSheet)
            return false;

        try
        {
            if (hssfSheet.IsAutoTabColor)
                return false;

            var color = palette.GetColor(hssfSheet.TabColorIndex);
            if (color is null)
                return false;

            var triplet = color.GetTriplet();
            if (triplet.Length < 3)
                return false;

            tabColor = new CellColor(triplet[0], triplet[1], triplet[2]);
            return true;
        }
        catch
        {
            return false;
        }
    }

    // NPOI gives a break as the zero-based row (column) before it; the model keeps the one-based
    // first row (column) of the new page. Checked in Excel: a break Excel shows at row 6 and
    // columns C and F comes through NPOI as 4, and 1 and 4.
    internal static uint PageBreakToModel(int npoiBreak) => (uint)npoiBreak + 2;

    internal static int PageBreakToNpoi(uint modelBreak) => (int)modelBreak - 2;

    private static readonly PropertyInfo? RowBreaksRecordProperty =
        typeof(NPOI.HSSF.Record.Aggregates.PageSettingsBlock).GetProperty("RowBreaksRecord", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static readonly PropertyInfo? ColumnBreaksRecordProperty =
        typeof(NPOI.HSSF.Record.Aggregates.PageSettingsBlock).GetProperty("ColumnBreaksRecord", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    // A break set inside a print area spans only its columns (or rows); that span is kept as the
    // break's min and max, as .xlsx keeps it (zero-based), so a save writes it back.
    private static void LoadManualPageBreaks(ISheet sourceSheet, Sheet sheet)
    {
        var pageSettings = (sourceSheet as HSSFSheet)?.Sheet.PageSettings;
        LoadPageBreaks(
            pageSettings is null ? null : RowBreaksRecordProperty?.GetValue(pageSettings) as PageBreakRecord,
            sourceSheet.RowBreaks, sheet.RowPageBreaks, ModelCellAddress.MaxRow, 255,
            metadata => sheet.RowPageBreaksMetadata ??= metadata);
        LoadPageBreaks(
            pageSettings is null ? null : ColumnBreaksRecordProperty?.GetValue(pageSettings) as PageBreakRecord,
            sourceSheet.ColumnBreaks, sheet.ColumnPageBreaks, ModelCellAddress.MaxCol, 65535,
            metadata => sheet.ColumnPageBreaksMetadata ??= metadata);
    }

    private static void LoadPageBreaks(
        PageBreakRecord? record, int[] breaks, SortedSet<uint> modelBreaks, uint max, int fullSpanEnd,
        Func<WorksheetPageBreaksMetadataModel, WorksheetPageBreaksMetadataModel> metadata)
    {
        foreach (var npoiBreak in breaks)
        {
            var modelBreak = PageBreakToModel(npoiBreak);
            if (modelBreak is < 2 || modelBreak > max)
                continue;

            modelBreaks.Add(modelBreak);
            if (record?.GetBreak(npoiBreak) is not { } span || (span.subFrom == 0 && span.subTo >= fullSpanEnd))
                continue;

            var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["max"] = span.subTo.ToString(CultureInfo.InvariantCulture),
                ["man"] = "1",
            };
            if (span.subFrom > 0)
                attributes["min"] = span.subFrom.ToString(CultureInfo.InvariantCulture);
            metadata(new WorksheetPageBreaksMetadataModel()).BreakNativeAttributes[modelBreak] = attributes;
        }
    }

    private static void LoadPrintSetup(IPrintSetup printSetup, Sheet sheet)
    {
        // A sheet never set up for a printer (fNoPls, which NPOI calls ValidSettings) holds leftover
        // values for the paper, orientation, scale, copies and resolution that Excel ignores, using
        // the printer's defaults instead; they stay at the defaults of a new sheet here too.
        var printerSettings = !printSetup.ValidSettings;
        if (printerSettings)
        {
            sheet.PageOrientation = printSetup.Landscape
                ? WorksheetPageOrientation.Landscape
                : WorksheetPageOrientation.Portrait;
            // An exotic paper size keeps its code, as on opening an .xlsx.
            sheet.PaperSizeCode = printSetup.PaperSize > 0 ? printSetup.PaperSize : PaperSizeCodes.DefaultCode;
            sheet.PaperSize = PaperSizeCodes.TryGetEnum(sheet.PaperSizeCode, out var paperSize) ? paperSize : MapPaperSize(printSetup.PaperSize);
        }
        sheet.HeaderMargin = ValidMarginOrDefault(printSetup.HeaderMargin, sheet.HeaderMargin);
        sheet.FooterMargin = ValidMarginOrDefault(printSetup.FooterMargin, sheet.FooterMargin);
        sheet.PageOrder = printSetup.LeftToRight
            ? WorksheetPageOrder.OverThenDown
            : WorksheetPageOrder.DownThenOver;
        sheet.FirstPageNumber = printSetup.UsePage && printSetup.PageStart > 0
            ? printSetup.PageStart
            : null;
        sheet.PrintCopies = printerSettings && printSetup.Copies > 0 ? printSetup.Copies : null;
        sheet.PrintBlackAndWhite = printSetup.NoColor;
        sheet.PrintDraftQuality = printSetup.Draft;
        sheet.PrintQualityDpi = printerSettings && printSetup.HResolution > 0 ? printSetup.HResolution : null;
        sheet.PrintQualityVerticalDpi = printerSettings && printSetup.VResolution > 0 && printSetup.VResolution != printSetup.HResolution
            ? printSetup.VResolution
            : null;
        sheet.PrintComments = ReadPrintComments(printSetup);

        // The fit sizes count only when the sheet is set to fit to pages: Excel keeps 1 by 1 in
        // every sheet's setup, and a sheet that doesn't fit prints at its scale.
        sheet.ScaleToFit = sheet.FitToPage == true && (printSetup.FitWidth > 0 || printSetup.FitHeight > 0)
            ? new WorksheetScaleToFit(null, PositiveOrNull(printSetup.FitWidth), PositiveOrNull(printSetup.FitHeight))
            : new WorksheetScaleToFit(printerSettings ? PositiveOrDefault(printSetup.Scale, 100) : 100, null, null);
    }

    private static WorksheetPaperSize MapPaperSize(short paperSize) =>
        paperSize switch
        {
            LegacyPaperSizeLetter => WorksheetPaperSize.Letter,
            LegacyPaperSizeLegal => WorksheetPaperSize.Legal,
            LegacyPaperSizeA4 => WorksheetPaperSize.A4,
            _ => WorksheetPaperSize.A4
        };

    private static int? PositiveOrNull(short value) =>
        value > 0 ? value : null;

    private static int PositiveOrDefault(short value, int defaultValue) =>
        value > 0 ? value : defaultValue;

    private static double ValidMarginOrDefault(double value, double defaultValue) =>
        double.IsFinite(value) && value >= 0 ? value : defaultValue;

    private static WorksheetHeaderFooter ToWorksheetHeaderFooter(IHeaderFooter headerFooter)
    {
        if (headerFooter is NPOI.HSSF.UserModel.HeaderFooter legacyHeaderFooter)
            return ParseHeaderFooterRawText(legacyHeaderFooter.RawText);

        return new(headerFooter.Left ?? "", headerFooter.Center ?? "", headerFooter.Right ?? "");
    }

    private static WorksheetHeaderFooter ParseHeaderFooterRawText(string? rawText)
    {
        if (string.IsNullOrEmpty(rawText))
            return new WorksheetHeaderFooter("", "", "");

        var left = new StringBuilder();
        var center = new StringBuilder();
        var right = new StringBuilder();
        var current = center;

        for (var index = 0; index < rawText.Length; index++)
        {
            if (rawText[index] == '&' && index + 1 < rawText.Length && rawText[index + 1] == '&')
            {
                // A literal ampersand, written twice.
                current.Append("&&");
                index++;
                continue;
            }

            if (rawText[index] == '&' && index + 1 < rawText.Length)
            {
                current = rawText[index + 1] switch
                {
                    'L' => left,
                    'C' => center,
                    'R' => right,
                    _ => current
                };

                if (rawText[index + 1] is 'L' or 'C' or 'R')
                {
                    index++;
                    continue;
                }
            }

            current.Append(rawText[index]);
        }

        // The model writes the codes as Excel shows them in its dialog (&[Page] for &P), as on
        // opening an .xlsx.
        return new WorksheetHeaderFooter(
            XlsxWorksheetPageSetupMapper.FromHeaderFooterText(left.ToString()),
            XlsxWorksheetPageSetupMapper.FromHeaderFooterText(center.ToString()),
            XlsxWorksheetPageSetupMapper.FromHeaderFooterText(right.ToString()));
    }

    private static void LoadMergedRegions(ISheet sourceSheet, Sheet sheet)
    {
        for (var i = 0; i < sourceSheet.NumMergedRegions; i++)
        {
            var region = sourceSheet.GetMergedRegion(i);
            sheet.AddMergedRegion(new GridRange(
                new ModelCellAddress(sheet.Id, ToModelIndex(region.FirstRow), ToModelIndex(region.FirstColumn)),
                new ModelCellAddress(sheet.Id, ToModelIndex(region.LastRow), ToModelIndex(region.LastColumn))));
        }
    }

    // One object FreeX cannot read is named and left out; the rest of the sheet, and the rest of
    // its objects, are read as usual. The file keeps every object when it is saved as .xls.
    private static void LoadDrawingObjects(
        HSSFWorkbook sourceWorkbook, Workbook workbook, ISheet sourceSheet, Sheet sheet, List<string> warnings)
    {
        HSSFPatriarch? patriarch;
        try
        {
            patriarch = (sourceSheet as HSSFSheet)?.DrawingPatriarch as HSSFPatriarch;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            warnings.Add($"[drawings]: The pictures, shapes and other objects on sheet '{sheet.Name}' could not be read, " +
                         "so they are not shown. They are kept when the workbook is saved as .xls, and left out when " +
                         "it is saved in another format.");
            return;
        }
        if (patriarch is null)
            return;

        var unread = new List<string>();
        void Read<TShape>(IEnumerable<TShape> shapes, Action<TShape> read) where TShape : HSSFShape =>
            ReadEachDrawingObject(shapes, read, unread);

        Read(EnumeratePictures(patriarch.Children), sourcePicture =>
        {
            if (TryCreatePicture(sourcePicture, sheet, out var picture))
            {
                sheet.Pictures.Add(picture);
                RememberDrawingObject(picture, sourcePicture.ShapeId);
            }
        });
        Read(EnumerateTextBoxes(patriarch.Children), sourceTextBox =>
        {
            if (TryCreateTextBox(sourceTextBox, sheet, out var textBox))
            {
                sheet.TextBoxes.Add(textBox);
                RememberDrawingObject(textBox, sourceTextBox.ShapeId);
            }
        });
        Read(EnumerateFormControls(patriarch.Children), sourceControl =>
        {
            if (TryCreateFormControl(sourceWorkbook, workbook, sourceControl, sheet, out var control))
                sheet.FormControls.Add(control);
        });
        Read(EnumerateSimpleShapes(patriarch.Children), sourceShape =>
        {
            if (TryCreateDrawingShape(sourceShape, sheet, out var shape))
            {
                sheet.DrawingShapes.Add(shape);
                RememberDrawingObject(shape, sourceShape.ShapeId);
            }
        });

        if (unread.Count > 0)
        {
            var shown = unread.Count <= 10 ? unread : [.. unread.Take(10), $"{unread.Count - 10} more"];
            warnings.Add($"[drawings]: On sheet '{sheet.Name}', FreeX could not read {string.Join("; ", shown)}, so " +
                         (unread.Count == 1 ? "it is" : "they are") + " not shown. They are kept when the workbook is " +
                         "saved as .xls, and left out when it is saved in another format.");
        }
    }

    internal static void ReadEachDrawingObject<TShape>(IEnumerable<TShape> shapes, Action<TShape> read, List<string> unread)
        where TShape : HSSFShape
    {
        foreach (var shape in shapes)
        {
            try
            {
                read(shape);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                unread.Add(UnreadShapeLabel(shape));
            }
        }
    }

    private static string UnreadShapeLabel(HSSFShape shape)
    {
        string? name;
        try
        {
            name = FirstNonBlank(shape.Name, shape.ShapeName);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            name = null;
        }
        var kind = shape switch
        {
            HSSFPicture => "picture",
            HSSFTextbox => "text box",
            _ => "shape"
        };
        return name is null ? $"a {kind}" : $"{kind} '{name}'";
    }

    private static void LoadLegacyPivotTables(Workbook workbook, ISheet sourceSheet, Sheet sheet)
    {
        if (sourceSheet is not HSSFSheet hssfSheet)
            return;

        var records = hssfSheet.Sheet.Records.Cast<object>().ToArray();
        for (var recordIndex = 0; recordIndex < records.Length; recordIndex++)
        {
            if (records[recordIndex] is not ViewDefinitionRecord definition)
                continue;

            var viewFields = new List<ViewFieldsRecord>();
            var dataItems = new List<DataItemRecord>();
            for (var nextIndex = recordIndex + 1; nextIndex < records.Length; nextIndex++)
            {
                if (records[nextIndex] is ViewDefinitionRecord)
                    break;
                if (records[nextIndex] is ViewFieldsRecord viewField)
                    viewFields.Add(viewField);
                else if (records[nextIndex] is DataItemRecord dataItem)
                    dataItems.Add(dataItem);
            }

            if (CreateLegacyPivotTable(sheet, definition, viewFields, dataItems, sheet.PivotTables.Count + 1) is not { } pivot)
                continue;

            if (!workbook.PivotCaches.Any(cache => cache.CacheId == pivot.CacheId))
            {
                workbook.PivotCaches.Add(new PivotCacheModel
                {
                    CacheId = pivot.CacheId,
                    SourceType = PivotCacheSourceType.Unknown
                });
            }

            sheet.PivotTables.Add(pivot);
        }
    }

    internal static PivotTableModel? CreateLegacyPivotTable(
        Sheet sheet,
        ViewDefinitionRecord definition,
        IReadOnlyList<ViewFieldsRecord> viewFields,
        IReadOnlyList<DataItemRecord> dataItems,
        int ordinal)
    {
        if (!TryGetPivotRecordInt(definition, PivotViewDefinitionFirstRowField, out var firstRow) ||
            !TryGetPivotRecordInt(definition, PivotViewDefinitionLastRowField, out var lastRow) ||
            !TryGetPivotRecordInt(definition, PivotViewDefinitionFirstColumnField, out var firstColumn) ||
            !TryGetPivotRecordInt(definition, PivotViewDefinitionLastColumnField, out var lastColumn))
        {
            return null;
        }

        if (lastRow < firstRow || lastColumn < firstColumn)
            return null;

        var cacheId = TryGetPivotRecordInt(definition, PivotViewDefinitionCacheField, out var cacheIndex)
            ? Math.Max(0, cacheIndex)
            : 0;
        var targetRange = new GridRange(
            new ModelCellAddress(sheet.Id, ToModelIndex(firstRow), ToModelIndex(firstColumn)),
            new ModelCellAddress(sheet.Id, ToModelIndex(lastRow), ToModelIndex(lastColumn)));
        var sourceRange = sheet.GetUsedRange() ?? targetRange;
        var pivot = new PivotTableModel
        {
            Name = ReadPivotRecordString(definition, PivotViewDefinitionNameField) ?? $"PivotTable{ordinal}",
            CacheId = cacheId,
            SourceRange = sourceRange,
            TargetRange = targetRange,
            LastRenderedRange = targetRange,
            FirstHeaderRow = ToOneBasedOffset(firstRow, PivotViewDefinitionFirstHeaderRowField, definition),
            FirstDataRow = ToOneBasedOffset(firstRow, PivotViewDefinitionFirstDataRowField, definition),
            FirstDataColumn = ToOneBasedOffset(firstColumn, PivotViewDefinitionFirstDataColumnField, definition),
            DataCaption = ReadPivotRecordString(definition, PivotViewDefinitionDataCaptionField),
            StyleName = "PivotStyleLight16"
        };

        for (var fieldIndex = 0; fieldIndex < viewFields.Count; fieldIndex++)
        {
            if (!TryGetPivotRecordInt(viewFields[fieldIndex], PivotViewFieldAxisField, out var axis))
                continue;

            var field = new PivotFieldModel(fieldIndex);
            if ((axis & 0x1) != 0)
                pivot.RowFields.Add(field);
            if ((axis & 0x2) != 0)
                pivot.ColumnFields.Add(field);
            if ((axis & 0x4) != 0)
                pivot.PageFields.Add(field);
        }

        foreach (var dataItem in dataItems)
        {
            var sourceFieldIndex = TryGetPivotRecordInt(dataItem, PivotDataItemSourceField, out var dataSource)
                ? dataSource
                : Math.Max(0, viewFields.Count - 1);
            var numberFormatId = TryGetPivotRecordInt(dataItem, PivotDataItemNumberFormatField, out var formatId) && formatId >= 0
                ? formatId
                : null as int?;
            var name = ReadPivotRecordString(dataItem, PivotDataItemNameField);
            pivot.DataFields.Add(new PivotDataFieldModel(
                sourceFieldIndex,
                string.IsNullOrWhiteSpace(name) ? $"Data Field {pivot.DataFields.Count + 1}" : name,
                MapLegacyPivotSummaryFunction(TryGetPivotRecordInt(dataItem, PivotDataItemFunctionField, out var function) ? function : 0),
                numberFormatId));
        }

        if (pivot.DataFields.Count == 0 && viewFields.Count > 0)
            pivot.DataFields.Add(new PivotDataFieldModel(viewFields.Count - 1, "Data Field 1", "sum"));

        return pivot;
    }

    private static int ToOneBasedOffset(int firstZeroBased, FieldInfo? field, object record) =>
        TryGetPivotRecordInt(record, field, out var absoluteZeroBased) && absoluteZeroBased >= firstZeroBased
            ? absoluteZeroBased - firstZeroBased + 1
            : 1;

    private static bool TryGetPivotRecordInt(object record, FieldInfo? field, out int value)
    {
        value = 0;
        if (field?.GetValue(record) is not { } raw)
            return false;

        switch (raw)
        {
            case byte byteValue:
                value = byteValue;
                return true;
            case short shortValue:
                value = shortValue;
                return true;
            case ushort ushortValue:
                value = ushortValue;
                return true;
            case int intValue:
                value = intValue;
                return true;
            case uint uintValue when uintValue <= int.MaxValue:
                value = (int)uintValue;
                return true;
            default:
                return false;
        }
    }

    private static string? ReadPivotRecordString(object record, FieldInfo? field) =>
        field?.GetValue(record) as string;

    private static string MapLegacyPivotSummaryFunction(int function) =>
        function switch
        {
            1 => "count",
            2 => "average",
            3 => "max",
            4 => "min",
            5 => "product",
            6 => "countNums",
            7 => "stdDev",
            8 => "stdDevP",
            9 => "var",
            10 => "varP",
            _ => "sum"
        };

    private static IEnumerable<HSSFPicture> EnumeratePictures(IEnumerable<HSSFShape> shapes)
    {
        foreach (var shape in shapes)
        {
            if (shape is HSSFPicture picture)
                yield return picture;

            if (shape is HSSFShapeGroup group)
            {
                foreach (var nestedPicture in EnumeratePictures(group.Children))
                    yield return nestedPicture;
            }
        }
    }

    private static IEnumerable<HSSFTextbox> EnumerateTextBoxes(IEnumerable<HSSFShape> shapes)
    {
        foreach (var shape in shapes)
        {
            if (shape is HSSFTextbox textBox && shape is not HSSFComment)
                yield return textBox;

            if (shape is HSSFShapeGroup group)
            {
                foreach (var nestedTextBox in EnumerateTextBoxes(group.Children))
                    yield return nestedTextBox;
            }
        }
    }

    private static IEnumerable<HSSFSimpleShape> EnumerateSimpleShapes(IEnumerable<HSSFShape> shapes)
    {
        foreach (var shape in shapes)
        {
            if (shape is HSSFSimpleShape simpleShape &&
                shape is not HSSFTextbox &&
                shape is not HSSFComment &&
                shape is not HSSFPicture &&
                shape is not HSSFCombobox)
            {
                yield return simpleShape;
            }

            if (shape is HSSFShapeGroup group)
            {
                foreach (var nestedShape in EnumerateSimpleShapes(group.Children))
                    yield return nestedShape;
            }
        }
    }

    // NPOI gives charts, buttons, check boxes and the other controls the same shape type as a
    // drop-down (a host control), so the OBJ record says which one a shape is.
    private static IEnumerable<HSSFSimpleShape> EnumerateFormControls(IEnumerable<HSSFShape> shapes)
    {
        foreach (var shape in shapes)
        {
            if (shape is HSSFSimpleShape { ShapeType: HSSFSimpleShape.OBJECT_TYPE_COMBO_BOX } controlShape &&
                MapHssfFormControlKind(controlShape) is not null)
            {
                yield return controlShape;
            }

            if (shape is HSSFShapeGroup group)
            {
                foreach (var nestedControl in EnumerateFormControls(group.Children))
                    yield return nestedControl;
            }
        }
    }

    private static bool TryCreatePicture(HSSFPicture sourcePicture, Sheet sheet, out PictureModel picture)
    {
        picture = new PictureModel();
        var data = sourcePicture.PictureData;
        if (data?.Data is not { Length: > 0 } bytes ||
            sourcePicture.Anchor is not HSSFClientAnchor anchor ||
            anchor.Row1 < 0 ||
            anchor.Col1 < 0)
        {
            return false;
        }

        var anchorRow = ToModelIndex(Math.Min(anchor.Row1, anchor.Row2));
        var anchorCol = ToModelIndex(Math.Min(anchor.Col1, anchor.Col2));
        picture = new PictureModel
        {
            Anchor = new ModelCellAddress(sheet.Id, anchorRow, anchorCol),
            Kind = PictureKind.Image,
            Name = FirstNonBlank(sourcePicture.Name, sourcePicture.ShapeName, sourcePicture.FileName),
            ImageBytes = bytes.ToArray(),
            ContentType = NormalizePictureContentType(data.MimeType),
            AnchorOffsetX = HssfColumnOffsetToPixels(sheet, anchorCol, HssfAnchorBounds(anchor).FromDx),
            AnchorOffsetY = HssfRowOffsetToPixels(sheet, anchorRow, HssfAnchorBounds(anchor).FromDy),
            FlipHorizontal = anchor.IsHorizontallyFlipped || sourcePicture.FlipHorizontal,
            FlipVertical = anchor.IsVerticallyFlipped || sourcePicture.FlipVertical
        };

        var (width, height) = GetHssfAnchorSize(sheet, anchor);
        if (width > 0)
            picture.Width = width;
        if (height > 0)
            picture.Height = height;

        return true;
    }

    private static bool TryCreateTextBox(HSSFTextbox sourceTextBox, Sheet sheet, out TextBoxModel textBox)
    {
        textBox = new TextBoxModel();
        if (sourceTextBox.Anchor is not HSSFClientAnchor anchor ||
            anchor.Row1 < 0 ||
            anchor.Col1 < 0)
        {
            return false;
        }

        var anchorRow = ToModelIndex(Math.Min(anchor.Row1, anchor.Row2));
        var anchorCol = ToModelIndex(Math.Min(anchor.Col1, anchor.Col2));
        textBox = new TextBoxModel
        {
            Anchor = new ModelCellAddress(sheet.Id, anchorRow, anchorCol),
            Name = FirstNonBlank(sourceTextBox.Name, sourceTextBox.ShapeName),
            Text = ReadHssfShapeText(sourceTextBox) ?? "",
            AnchorOffsetX = HssfColumnOffsetToPixels(sheet, anchorCol, HssfAnchorBounds(anchor).FromDx),
            AnchorOffsetY = HssfRowOffsetToPixels(sheet, anchorRow, HssfAnchorBounds(anchor).FromDy),
            RotationDegrees = sourceTextBox.RotationDegree,
            FlipHorizontal = anchor.IsHorizontallyFlipped || sourceTextBox.FlipHorizontal || sourceTextBox.IsFlipHorizontal,
            FlipVertical = anchor.IsVerticallyFlipped || sourceTextBox.FlipVertical || sourceTextBox.IsFlipVertical,
            // Not IsSourceLoaded: that marks an object the .xlsx writer copies from the .xlsx it
            // came from, and leaves out of what it writes itself. An object from an .xls has no
            // such copy, so it was lost when the workbook was saved as .xlsx.
            HasFill = !sourceTextBox.IsNoFill
        };

        if (TryGetHssfRgbColor(sourceTextBox.FillColor, out var fillColor))
            textBox.FillColor = fillColor;
        if (TryGetHssfRgbColor(sourceTextBox.LineStyleColor, out var outlineColor))
            textBox.OutlineColor = outlineColor;

        var (width, height) = GetHssfAnchorSize(sheet, anchor);
        if (width > 0)
            textBox.Width = width;
        if (height > 0)
            textBox.Height = height;

        return true;
    }

    private static bool TryCreateFormControl(
        HSSFWorkbook sourceWorkbook,
        Workbook workbook,
        HSSFSimpleShape sourceControl,
        Sheet sheet,
        out FormControlModel control)
    {
        control = new FormControlModel();
        if (MapHssfFormControlKind(sourceControl) is not { } kind ||
            sourceControl.Anchor is not HSSFClientAnchor anchor ||
            anchor.Row1 < 0 ||
            anchor.Col1 < 0 ||
            IsAutoFilterDropDown(sourceWorkbook, workbook, anchor))
        {
            return false;
        }

        var fromRow = Math.Min(anchor.Row1, anchor.Row2);
        var fromCol = Math.Min(anchor.Col1, anchor.Col2);
        var toRow = Math.Max(anchor.Row1, anchor.Row2);
        var toCol = Math.Max(anchor.Col1, anchor.Col2);
        control = new FormControlModel
        {
            Kind = kind,
            Name = FirstNonBlank(sourceControl.Name, sourceControl.ShapeName) ?? DefaultFormControlName(kind, sourceControl),
            ShapeId = sourceControl.ShapeId > 0 ? (uint)sourceControl.ShapeId : null,
            Anchor = new GridRange(
                new ModelCellAddress(sheet.Id, ToModelIndex(fromRow), ToModelIndex(fromCol)),
                new ModelCellAddress(sheet.Id, ToModelIndex(toRow), ToModelIndex(toCol))),
            AnchorOffsets = new DrawingAnchorRange(
                new DrawingAnchorPoint(
                    (uint)fromCol,
                    DrawingMlCoordinateUnits.PixelsToEmu(HssfColumnOffsetToPixels(sheet, ToModelIndex(fromCol), HssfAnchorBounds(anchor).FromDx)),
                    (uint)fromRow,
                    DrawingMlCoordinateUnits.PixelsToEmu(HssfRowOffsetToPixels(sheet, ToModelIndex(fromRow), HssfAnchorBounds(anchor).FromDy))),
                new DrawingAnchorPoint(
                    (uint)toCol,
                    DrawingMlCoordinateUnits.PixelsToEmu(HssfColumnOffsetToPixels(sheet, ToModelIndex(toCol), HssfAnchorBounds(anchor).ToDx)),
                    (uint)toRow,
                    DrawingMlCoordinateUnits.PixelsToEmu(HssfRowOffsetToPixels(sheet, ToModelIndex(toRow), HssfAnchorBounds(anchor).ToDy))))
        };

        TryPopulateFormControlListMetadata(sourceWorkbook, sourceControl, control);
        TryPopulateFormControlState(sourceWorkbook, sourceControl, control);
        return true;
    }

    // Excel names a control the file gives no name by its kind and object id, as "Check Box 2".
    private static string? DefaultFormControlName(FormControlKind kind, HSSFSimpleShape sourceControl)
    {
        var id = TryGetObjRecord(sourceControl)?.SubRecords.OfType<CommonObjectDataSubRecord>().FirstOrDefault()?.ObjectId;
        var noun = kind switch
        {
            FormControlKind.Button => "Button",
            FormControlKind.CheckBox => "Check Box",
            FormControlKind.OptionButton => "Option Button",
            FormControlKind.DropDown => "Drop Down",
            FormControlKind.ListBox => "List Box",
            FormControlKind.GroupBox => "Group Box",
            FormControlKind.Label => "Label",
            FormControlKind.ScrollBar => "Scroll Bar",
            FormControlKind.Spinner => "Spinner",
            _ => null,
        };
        return noun is null || id is not > 0 ? null : noun + " " + id.Value.ToString(CultureInfo.InvariantCulture);
    }

    // A control's state, from its OBJ sub-records (MS-XLS 2.5.x): the caption from its TXO; the
    // assigned macro from ftMacro (0x0004); the linked cell from ftCblsFmla (0x0014) or ftSbsFmla (0x000E); the check state from
    // ftCblsData (0x0012); value, minimum, maximum, step and page from ftSbs (0x000C).
    private static void TryPopulateFormControlState(
        HSSFWorkbook sourceWorkbook,
        HSSFSimpleShape sourceControl,
        FormControlModel control)
    {
        try
        {
            if (control.Kind is FormControlKind.Button or FormControlKind.CheckBox or FormControlKind.OptionButton or
                FormControlKind.GroupBox or FormControlKind.Label)
            {
                control.Caption = ReadHssfShapeText(sourceControl)?.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            }

            if (TryGetObjRecord(sourceControl) is not { } obj)
                return;
            foreach (var subRecord in obj.SubRecords)
            {
                if (subRecord is CommonObjectDataSubRecord or EndSubRecord or LbsDataSubRecord)
                    continue;
                var bytes = subRecord.Serialize();
                if (bytes.Length < 4)
                    continue;
                var sid = BitConverter.ToUInt16(bytes, 0);
                var data = bytes.AsSpan(4);
                switch (sid)
                {
                    case 0x0014 or 0x000E when TryReadObjectFormula(sourceWorkbook, data, out var linked):
                        control.LinkedCell = linked;
                        break;
                    // ftMacro: the assigned macro, a name (Excel writes one with no formula).
                    case 0x0004 when TryReadObjectFormula(sourceWorkbook, data, out var macro):
                        control.Macro = macro;
                        break;
                    case 0x0012 when data.Length >= 2 && control.Kind is FormControlKind.CheckBox or FormControlKind.OptionButton:
                        var state = BitConverter.ToUInt16(data);
                        control.IsChecked = state == 1;
                        control.Value = state is <= 2 ? state : null;
                        break;
                    case 0x000C when data.Length >= 14:
                        control.Value = BitConverter.ToInt16(data[4..]);
                        if (control.Kind is FormControlKind.Spinner or FormControlKind.ScrollBar)
                        {
                            control.Min = BitConverter.ToInt16(data[6..]);
                            control.Max = BitConverter.ToInt16(data[8..]);
                            control.Increment = BitConverter.ToInt16(data[10..]);
                            control.PageChange = BitConverter.ToInt16(data[12..]);
                        }
                        break;
                }
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // What was read stays; the control is still shown.
        }
    }

    // An ObjFmla's formula (MS-XLS 2.5.(ObjectParsedFormula)): its token size, four reserved bytes,
    // then the tokens.
    private static bool TryReadObjectFormula(HSSFWorkbook sourceWorkbook, ReadOnlySpan<byte> data, out string formula)
    {
        formula = "";
        if (data.Length < 6)
            return false;
        var size = BitConverter.ToUInt16(data) & 0x7FFF;
        if (size == 0 || data.Length < 6 + size)
            return false;
        var tokens = NPOI.SS.Formula.PTG.Ptg.ReadTokens(size, new NPOI.Util.LittleEndianByteArrayInputStream(data.Slice(6, size).ToArray()));
        var text = NormalizeFormula(HSSFFormulaParser.ToFormulaString(sourceWorkbook, tokens)).Trim();
        if (text.Length == 0)
            return false;
        formula = text;
        return true;
    }

    private static void TryPopulateFormControlListMetadata(
        HSSFWorkbook sourceWorkbook,
        HSSFSimpleShape sourceControl,
        FormControlModel control)
    {
        if (control.Kind is not (FormControlKind.DropDown or FormControlKind.ListBox) ||
            TryGetLbsDataSubRecord(sourceControl) is not { } lbsData)
        {
            return;
        }

        if (TryFormatLbsListFillRange(sourceWorkbook, lbsData, out var listFillRange))
            control.ListFillRange = listFillRange;

        if (TryGetLbsSelectedIndex(lbsData, out var selectedIndex))
            control.SelectedIndex = selectedIndex;
    }

    private static LbsDataSubRecord? TryGetLbsDataSubRecord(HSSFSimpleShape sourceControl)
    {
        try
        {
            return TryGetObjRecord(sourceControl)?.SubRecords
                    .OfType<LbsDataSubRecord>()
                    .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    internal static ObjRecord? TryGetObjRecord(HSSFSimpleShape sourceControl) =>
        HssfGetObjRecordMethod?.Invoke(sourceControl, null) as ObjRecord;

    internal static bool TryFormatLbsListFillRange(
        HSSFWorkbook sourceWorkbook,
        LbsDataSubRecord lbsData,
        out string listFillRange)
    {
        listFillRange = "";
        if (lbsData.Formula is not { } formula)
            return false;

        try
        {
            var text = NormalizeFormula(HSSFFormulaParser.ToFormulaString(sourceWorkbook, [formula])).Trim();
            if (string.IsNullOrWhiteSpace(text))
                return false;

            listFillRange = text;
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static bool TryGetLbsSelectedIndex(LbsDataSubRecord lbsData, out int selectedIndex)
    {
        selectedIndex = 0;
        if (LbsSelectedIndexField?.GetValue(lbsData) is not int raw || raw <= 0)
            return false;

        selectedIndex = raw;
        return true;
    }

    private static bool IsAutoFilterDropDown(HSSFWorkbook sourceWorkbook, Workbook workbook, HSSFClientAnchor anchor)
    {
        var anchorRow = ToModelIndex(Math.Min(anchor.Row1, anchor.Row2));
        var anchorCol = ToModelIndex(Math.Min(anchor.Col1, anchor.Col2));

        for (var index = 0; index < sourceWorkbook.NumberOfNames; index++)
        {
            var definedName = sourceWorkbook.GetNameAt(index);
            if (definedName is null ||
                definedName.IsDeleted ||
                !IsAutoFilterDefinedName(definedName.NameName) ||
                !TryParseNamedRangeRefersTo(workbook, definedName.RefersToFormula, out var range))
            {
                continue;
            }

            if (range.Start.Sheet == range.End.Sheet &&
                anchorRow == range.Start.Row &&
                anchorCol >= range.Start.Col &&
                anchorCol <= range.End.Col)
            {
                return true;
            }
        }

        return false;
    }

    // NPOI gives every control (and a chart) the drop-down's shape type; the OBJ record says
    // which one it is. A drop-down whose list is an AutoFilter arrow or a validation list is not
    // a control placed on the sheet.
    private static FormControlKind? MapHssfFormControlKind(HSSFSimpleShape shape)
    {
        if (shape.ShapeType != HSSFSimpleShape.OBJECT_TYPE_COMBO_BOX)
            return null;
        var obj = TryGetObjRecord(shape);
        var common = obj?.SubRecords.OfType<CommonObjectDataSubRecord>().FirstOrDefault();
        // fUIObj (MS-XLS 2.5.(FtCmo)): an object Excel made for its own use, such as a
        // PivotTable field's arrow, not a control placed on the sheet.
        if ((common?.Option & 0x0100) != 0 && common?.ObjectType == CommonObjectType.ComboBox)
            return null;
        return common?.ObjectType switch
        {
            null => FormControlKind.DropDown,
            // A PivotTable field's or a validation list's arrow is a drop-down too (see
            // IsSheetDropDownControl), drawn by Excel for the table or the cell. An AutoFilter's
            // is told by its place (see IsAutoFilterDropDown).
            CommonObjectType.ComboBox => ListKind(obj!) is 2 or 5 or 6 or 7 ? null : FormControlKind.DropDown,
            CommonObjectType.Button => FormControlKind.Button,
            CommonObjectType.Checkbox => FormControlKind.CheckBox,
            CommonObjectType.OptionButton => FormControlKind.OptionButton,
            CommonObjectType.ListBox => FormControlKind.ListBox,
            CommonObjectType.GroupBox => FormControlKind.GroupBox,
            CommonObjectType.Label => FormControlKind.Label,
            CommonObjectType.ScrollBar => FormControlKind.ScrollBar,
            CommonObjectType.Spinner => FormControlKind.Spinner,
            _ => null,
        };
    }

    private static bool TryCreateDrawingShape(HSSFSimpleShape sourceShape, Sheet sheet, out DrawingShapeModel shape)
    {
        shape = new DrawingShapeModel();
        if (MapHssfShapeKind(sourceShape.ShapeType) is not { } kind ||
            sourceShape.Anchor is not HSSFClientAnchor anchor ||
            anchor.Row1 < 0 ||
            anchor.Col1 < 0)
        {
            return false;
        }

        var anchorRow = ToModelIndex(Math.Min(anchor.Row1, anchor.Row2));
        var anchorCol = ToModelIndex(Math.Min(anchor.Col1, anchor.Col2));
        shape = new DrawingShapeModel
        {
            Anchor = new ModelCellAddress(sheet.Id, anchorRow, anchorCol),
            Kind = kind,
            Name = FirstNonBlank(sourceShape.Name, sourceShape.ShapeName),
            AnchorOffsetX = HssfColumnOffsetToPixels(sheet, anchorCol, HssfAnchorBounds(anchor).FromDx),
            AnchorOffsetY = HssfRowOffsetToPixels(sheet, anchorRow, HssfAnchorBounds(anchor).FromDy),
            RotationDegrees = sourceShape.RotationDegree,
            FlipHorizontal = anchor.IsHorizontallyFlipped || sourceShape.FlipHorizontal || sourceShape.IsFlipHorizontal,
            FlipVertical = anchor.IsVerticallyFlipped || sourceShape.FlipVertical || sourceShape.IsFlipVertical,
            // Not IsSourceLoaded, as for a text box: the .xlsx writer would leave it out.
            HasFill = kind is not DrawingShapeKind.Line && !sourceShape.IsNoFill
        };

        if (TryGetHssfRgbColor(sourceShape.FillColor, out var fillColor))
            shape.FillColor = fillColor;
        if (TryGetHssfRgbColor(sourceShape.LineStyleColor, out var outlineColor))
            shape.OutlineColor = outlineColor;
        if (kind is not DrawingShapeKind.Line && ReadHssfShapeText(sourceShape) is { Length: > 0 } text)
            shape.ShapeText = text;
        if (kind is DrawingShapeKind.Line)
        {
            shape.HeadArrowhead = ReadHssfArrowhead(sourceShape, 0x01D0);
            shape.TailArrowhead = ReadHssfArrowhead(sourceShape, 0x01D1);
        }

        var (width, height) = GetHssfAnchorSize(sheet, anchor);
        if (width > 0)
            shape.Width = width;
        if (height > 0)
            shape.Height = height;

        return true;
    }

    // A shape's text, from its TXO record. A shape without text has none, and NPOI's String
    // throws for it.
    private static string? ReadHssfShapeText(HSSFSimpleShape shape) =>
        HssfGetTextObjectRecordMethod?.Invoke(shape, null) is TextObjectRecord { Str: { } text } ? text.String : null;

    // A line's arrowheads, from its shape properties (MS-ODRAW 2.3.8): the kind at 0x01D0 (start)
    // or 0x01D1 (end), its width and its length in the two properties after the end's own.
    private static DrawingArrowhead? ReadHssfArrowhead(HSSFSimpleShape shape, int kindProperty)
    {
        if (HssfGetOptRecordMethod?.Invoke(shape, null) is not NPOI.DDF.EscherOptRecord options)
            return null;
        int? Value(int id) => options.EscherProperties
            .OfType<NPOI.DDF.EscherSimpleProperty>()
            .FirstOrDefault(property => property.PropertyNumber == id)?.PropertyValue;

        var type = Value(kindProperty) switch
        {
            1 => DrawingArrowheadType.Triangle,
            2 => DrawingArrowheadType.Stealth,
            3 => DrawingArrowheadType.Diamond,
            4 => DrawingArrowheadType.Oval,
            5 => DrawingArrowheadType.Arrow,
            _ => DrawingArrowheadType.None,
        };
        if (type == DrawingArrowheadType.None)
            return null;

        var sizes = kindProperty == 0x01D0 ? (Width: 0x01D2, Length: 0x01D3) : (Width: 0x01D4, Length: 0x01D5);
        static DrawingArrowheadSize Size(int? value) => value switch
        {
            0 => DrawingArrowheadSize.Small,
            2 => DrawingArrowheadSize.Large,
            _ => DrawingArrowheadSize.Medium,
        };
        return new DrawingArrowhead(type, Size(Value(sizes.Width)), Size(Value(sizes.Length)));
    }

    // A drawing colour is RGB, or (with 0x08000000 set, fSchemeIndex in MS-ODRAW 2.2.2) an index
    // into the workbook's colours: 0x40 the window text, black, 0x41 its background, white, and
    // 8 to 63 the palette. A shape whose colour is left at its default has such an index (NPOI
    // reports the default too), and without it a line would be saved to .xlsx with no line at all.
    private static bool TryGetHssfRgbColor(int value, out CellColor color)
    {
        color = default;
        if ((value & ~0xFF) == 0x08000000)
        {
            var index = (short)(value & 0xFF);
            if (index == 0x40)
            {
                color = new CellColor(0, 0, 0);
                return true;
            }
            if (index == 0x41)
            {
                color = new CellColor(255, 255, 255);
                return true;
            }
            if (NPOI.HSSF.Util.HSSFColor.GetIndexHash().TryGetValue(index, out var paletteColor) &&
                paletteColor.RGB is [var red, var green, var blue])
            {
                color = new CellColor(red, green, blue);
                return true;
            }
            return false;
        }
        if (value < 0 || value > 0xFFFFFF)
            return false;

        color = new CellColor(
            (byte)(value & 0xFF),
            (byte)((value >> 8) & 0xFF),
            (byte)((value >> 16) & 0xFF));
        return true;
    }

    private static string? FirstNonBlank(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static string NormalizePictureContentType(string? contentType) =>
        string.IsNullOrWhiteSpace(contentType) ? "image/png" : contentType;

    // The anchor's top-left and bottom-right points, each a cell and the offset into it. An offset
    // goes with its own cell: an object from E2 + 230 to E5 + 168 starts 230 into E2, not 168.
    // A point given second that lies before the first (NPOI keeps a flipped anchor that way) is
    // swapped whole.
    private static (int FromDx, int FromDy, int ToDx, int ToDy) HssfAnchorBounds(HSSFClientAnchor anchor)
    {
        var (fromDx, toDx) = anchor.Col1 < anchor.Col2 || (anchor.Col1 == anchor.Col2 && anchor.Dx1 <= anchor.Dx2)
            ? (anchor.Dx1, anchor.Dx2)
            : (anchor.Dx2, anchor.Dx1);
        var (fromDy, toDy) = anchor.Row1 < anchor.Row2 || (anchor.Row1 == anchor.Row2 && anchor.Dy1 <= anchor.Dy2)
            ? (anchor.Dy1, anchor.Dy2)
            : (anchor.Dy2, anchor.Dy1);
        return (fromDx, fromDy, toDx, toDy);
    }

    private static (double Width, double Height) GetHssfAnchorSize(Sheet sheet, HSSFClientAnchor anchor)
    {
        var fromColumn = ToModelIndex(Math.Min(anchor.Col1, anchor.Col2));
        var toColumn = ToModelIndex(Math.Max(anchor.Col1, anchor.Col2));
        var fromRow = ToModelIndex(Math.Min(anchor.Row1, anchor.Row2));
        var toRow = ToModelIndex(Math.Max(anchor.Row1, anchor.Row2));
        var fromColumnOffset = HssfColumnOffsetToPixels(sheet, fromColumn, HssfAnchorBounds(anchor).FromDx);
        var toColumnOffset = HssfColumnOffsetToPixels(sheet, toColumn, HssfAnchorBounds(anchor).ToDx);
        var fromRowOffset = HssfRowOffsetToPixels(sheet, fromRow, HssfAnchorBounds(anchor).FromDy);
        var toRowOffset = HssfRowOffsetToPixels(sheet, toRow, HssfAnchorBounds(anchor).ToDy);

        var width = WorksheetMetricSpanCalculator.SumColumnPixels(sheet, fromColumn, toColumn - fromColumn) + toColumnOffset - fromColumnOffset;
        var height = WorksheetMetricSpanCalculator.SumRowPixels(sheet, fromRow, toRow - fromRow) + toRowOffset - fromRowOffset;
        return (width, height);
    }

    private static double HssfColumnOffsetToPixels(Sheet sheet, uint column, int offset) =>
        Math.Clamp(offset, 0, 1023) / 1024.0 * GetColumnPixelWidth(sheet, column);

    private static double HssfRowOffsetToPixels(Sheet sheet, uint row, int offset) =>
        Math.Clamp(offset, 0, 255) / 256.0 * GetRowPixelHeight(sheet, row);

    private static double GetColumnPixelWidth(Sheet sheet, uint column) =>
        ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(column, sheet.DefaultColumnWidth));

    private static double GetRowPixelHeight(Sheet sheet, uint row) =>
        sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight);

    private static void LoadCells(
        NPOIWorkbook sourceWorkbook,
        ISheet sourceSheet,
        Workbook workbook,
        Sheet sheet,
        Dictionary<short, StyleId> styleCache,
        List<string> warnings,
        Dictionary<(uint Row, uint Col), UnreadFormula> unreadCells)
    {
        var uses1904DateSystem = workbook.Uses1904DateSystem;
        var unreadFormulas = new List<string>();
        for (var rowIndex = sourceSheet.FirstRowNum; rowIndex <= sourceSheet.LastRowNum; rowIndex++)
        {
            var sourceRow = sourceSheet.GetRow(rowIndex);
            if (sourceRow is null)
                continue;

            foreach (var sourceCell in sourceRow.Cells)
            {
                var address = new ModelCellAddress(sheet.Id, ToModelIndex(sourceCell.RowIndex), ToModelIndex(sourceCell.ColumnIndex));
                var cell = MapCell(sourceCell, uses1904DateSystem);
                if (sourceCell.CellType == CellType.Formula && !cell.HasFormula && !LegacyXlsDataTables.IsResultCell(sourceCell))
                {
                    unreadFormulas.Add(new CellReference(sourceCell.RowIndex, sourceCell.ColumnIndex).FormatAsString());
                    // An array formula is written back whole or not at all: its cells keep values.
                    if (!sourceCell.IsPartOfArrayFormulaGroup && UnreadFormulaTokens(sourceWorkbook, sourceCell) is { } tokens)
                        unreadCells[(address.Row, address.Col)] = new UnreadFormula(cell.Value, tokens);
                }
                var styleId = GetStyleId(sourceWorkbook, workbook, sourceCell.CellStyle, styleCache);
                LoadCellAnnotations(sourceCell, address, sheet);

                if (cell.Value is BlankValue && !cell.HasFormula)
                {
                    if (styleId != StyleId.Default)
                        sheet.SetStyleOnly(address.Row, address.Col, styleId);
                    continue;
                }

                cell.StyleId = styleId;
                LoadRichTextRuns(sourceWorkbook, sourceCell, address, sheet);

                // Legacy CSE array formula (Ctrl+Shift+Enter): NPOI reports every cell physically
                // covered by the declared array range via IsPartOfArrayFormulaGroup, and the anchor
                // (top-left) cell of the group via ArrayFormulaRange. Mirror the XLSX loader's model:
                // only the anchor becomes an independent (Dynamic/array) formula cell; every other
                // covered cell is registered as a provisional spill/array member so Sheet.TryGetArrayExtent
                // recognises the whole declared range (CommandGuards.RejectIfSplitsArray then blocks
                // splitting it, matching Excel's "You cannot change part of an array" rule) and so the
                // range round-trips as a real array formula if the workbook is later saved as XLSX.
                if (cell.HasFormula && TryGetArrayFormulaRange(sourceCell, out var arrayRange))
                {
                    var anchorRow = ToModelIndex(arrayRange.FirstRow);
                    var anchorCol = ToModelIndex(arrayRange.FirstColumn);
                    var isAnchor = address.Row == anchorRow && address.Col == anchorCol;

                    if (isAnchor)
                    {
                        // Every declared BIFF8 array-formula anchor — including a 1x1 range (FirstRow==
                        // LastRow && FirstColumn==LastColumn) — is a genuine legacy Ctrl+Shift+Enter CSE
                        // array: BIFF8 predates Excel 365 dynamic arrays, so unlike the XLSX loader's
                        // equivalent 1x1 case (XlsxFileAdapter's isDynamicArrayMetadataCell check) there
                        // is no "this might actually be a modern dynamic-array formula that currently
                        // happens to be 1x1" ambiguity to resolve here — a .xls file simply cannot
                        // contain that concept. Route it through the same LegacyArrayRows/Cols-confinement
                        // machinery as a multi-cell declared range (RecalcEngine.cs's "cell.LegacyArrayRows
                        // > 0" branch), which implements Excel's real CSE rule of always taking the
                        // declared range's top-left element. FormulaArrayMode.Implicit would be wrong
                        // here: it routes through ImplicitIntersection.Resolve, which positionally
                        // intersects against the formula cell's OWN row/column — the rule for an ordinary
                        // non-array formula's automatic @ operator, not for a declared CSE array, and it
                        // silently returns the wrong element whenever the formula cell doesn't happen to
                        // sit at the array's top-left row/column. See freex-array-formulas F2.
                        cell.ArrayMode = FormulaArrayMode.Dynamic;
                        cell.LegacyArrayRows = (uint)(arrayRange.LastRow - arrayRange.FirstRow + 1);
                        cell.LegacyArrayCols = (uint)(arrayRange.LastColumn - arrayRange.FirstColumn + 1);
                        sheet.SetCell(address, cell);
                    }
                    else
                    {
                        // Non-anchor member: NPOI (BIFF8) physically stores a copy of the array
                        // formula's tokens on every covered cell, but the model must mirror the XLSX
                        // loader here — only the anchor is an independent formula cell. Registering
                        // this cell WITH its formula (cell.HasFormula == true) would add it to
                        // Sheet._formulaCells and make RecalcEngine evaluate it as its own standalone
                        // formula, fighting the anchor's array/spill write. Strip the formula and keep
                        // only the cached result as a plain provisional value, exactly like a
                        // non-anchor XLSX spill-continuation cell.
                        var anchorAddr = new ModelCellAddress(sheet.Id, anchorRow, anchorCol);
                        var memberCell = Cell.FromValue(cell.Value);
                        memberCell.StyleId = cell.StyleId;
                        sheet.SetProvisionalSpillCell(anchorAddr, address.Row, address.Col, memberCell);
                    }
                    continue;
                }

                sheet.SetCell(address, cell);
            }
        }

        LoadNotesWithoutCells(sourceSheet, sheet);

        if (unreadFormulas.Count > 0)
        {
            var shown = unreadFormulas.Count <= 10 ? string.Join(", ", unreadFormulas)
                : string.Join(", ", unreadFormulas.Take(10)) + $" and {unreadFormulas.Count - 10} more";
            warnings.Add($"[formulas]: On sheet '{sheet.Name}', FreeX cannot read the formula in {shown}. " +
                         "Each cell keeps the value it last showed, and FreeX does not update that value when cells the formula uses change; " +
                         "Excel calculates it again when it opens the file. Saving to the Excel 97-2003 format keeps the formula as the file has it " +
                         "while the cell is unchanged and no rows, columns or cells have been inserted, deleted, moved or sorted; " +
                         "otherwise, or in another format, saving writes the value in place of the formula.");
        }
    }

    // A name deleted in FreeX stays in an opened .xls as a hidden NAME record at #NAME? (see
    // RemoveDeletedNames), so the records after it keep their indexes.
    private static bool IsDeletedInFreeX(NPOIWorkbook sourceWorkbook, int index, IName definedName) =>
        sourceWorkbook is HSSFWorkbook hssf &&
        hssf.Workbook.GetNameRecord(index).IsHiddenName &&
        string.Equals(NormalizeFormula(definedName.RefersToFormula ?? "").Trim(), "#NAME?", StringComparison.Ordinal);

    // Whether the loader makes a FreeX name of a NAME record (built-in, reserved, function, invalid
    // and #REF! names it leaves to the file).
    internal static bool IsLoadedDefinedName(Workbook workbook, IName definedName) =>
        !definedName.IsDeleted &&
        !definedName.IsFunctionName &&
        !IsPrintAreaDefinedName(definedName.NameName) &&
        !IsPrintTitlesDefinedName(definedName.NameName) &&
        !IsAutoFilterDefinedName(definedName.NameName) &&
        !IsExcelReservedDefinedName(definedName.NameName) &&
        workbook.ValidateNamedRangeName(definedName.NameName) is null &&
        !string.IsNullOrWhiteSpace(NormalizeFormula(definedName.RefersToFormula ?? ""));

    private static void LoadDefinedNames(NPOIWorkbook sourceWorkbook, Workbook workbook)
    {
        for (var index = 0; index < sourceWorkbook.NumberOfNames; index++)
        {
            var definedName = sourceWorkbook.GetNameAt(index);
            if (definedName is null ||
                definedName.IsDeleted ||
                definedName.IsFunctionName ||
                IsDeletedInFreeX(sourceWorkbook, index, definedName))
            {
                continue;
            }

            if (TryLoadPrintDefinedName(workbook, definedName))
                continue;

            if (TryLoadAutoFilterDefinedName(sourceWorkbook, workbook, definedName))
                continue;

            if (IsExcelReservedDefinedName(definedName.NameName) ||
                workbook.ValidateNamedRangeName(definedName.NameName) is not null)
            {
                continue;
            }

            var refersTo = NormalizeFormula(definedName.RefersToFormula ?? "");
            if (string.IsNullOrWhiteSpace(refersTo))
                continue;

            var scopeSheetId = GetDefinedNameScopeSheetId(sourceWorkbook, workbook, definedName);

            if (TryParseNamedRangeRefersTo(workbook, refersTo, out var range))
            {
                var metadata = new NamedRangeMetadata(GetDefinedNameScope(sourceWorkbook, definedName), definedName.Comment ?? "");
                if (scopeSheetId is { } rangeSheetId)
                    workbook.DefineNamedRange(definedName.NameName, range, metadata, rangeSheetId);
                else
                    workbook.DefineNamedRange(definedName.NameName, range, metadata);
                continue;
            }

            if (scopeSheetId is { } formulaSheetId)
                workbook.DefineNamedFormula(definedName.NameName, refersTo.Trim(), formulaSheetId);
            else
                workbook.NamedFormulas[definedName.NameName] = refersTo.Trim();
        }
    }

    private static bool TryLoadAutoFilterDefinedName(NPOIWorkbook sourceWorkbook, Workbook workbook, IName definedName)
    {
        if (!IsAutoFilterDefinedName(definedName.NameName))
            return false;

        if (!TryParseNamedRangeRefersTo(workbook, definedName.RefersToFormula, out var range) ||
            range.Start.Sheet != range.End.Sheet ||
            workbook.GetSheet(range.Start.Sheet) is not { } sheet)
        {
            return true;
        }

        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        var sheetIndex = workbook.Sheets.ToList().IndexOf(sheet);
        if (sourceWorkbook is HSSFWorkbook hssf && sheetIndex >= 0 && sheetIndex < hssf.NumberOfSheets)
        {
            // The criteria, so that the filter can be changed or cleared in FreeX; the rows they hide
            // move from the hidden rows to the filter's, as for .xlsx.
            var records = LegacyXlsAutoFilters.FindSheetFilterRecords((HSSFSheet)hssf.GetSheetAt(sheetIndex));
            sheet.AutoFilter.FilterColumns.AddRange(LegacyXlsAutoFilters.ReadColumns(records));
            XlsxWorksheetAutoFilterMaterializer.MaterializeFilters(sheet, workbook);

            // Excel shows every row of a filtered range again when the filter is cleared or removed,
            // also a row hidden by hand, so while a filter is applied its rows belong to the filter.
            if (records.ByEntry.Count > 0)
            {
                for (var row = range.Start.Row + 1; row <= range.End.Row; row++)
                {
                    if (sheet.HiddenRows.Remove(row))
                        sheet.FilterHiddenRows.Add(row);
                }
            }
        }

        return true;
    }

    // A table's filter criteria hide its rows, as for .xlsx; while a filter is applied every hidden
    // row of the table's data belongs to it, as for a sheet filter (see TryLoadAutoFilterDefinedName).
    private static void LoadTableFilterRows(Workbook workbook)
    {
        foreach (var sheet in workbook.Sheets)
        {
            foreach (var table in sheet.StructuredTables.Where(table => table.FilterColumns.Count > 0))
            {
                XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);
                var lastRow = table.TotalsRowShown && table.Range.End.Row > table.Range.Start.Row
                    ? table.Range.End.Row - 1
                    : table.Range.End.Row;
                for (var row = table.Range.Start.Row + (table.HeaderRowCount is 0 ? 0u : 1u); row <= lastRow; row++)
                {
                    if (sheet.HiddenRows.Remove(row))
                        sheet.FilterHiddenRows.Add(row);
                }
            }
        }
    }

    private static bool TryLoadPrintDefinedName(Workbook workbook, IName definedName)
    {
        if (!IsPrintAreaDefinedName(definedName.NameName) &&
            !IsPrintTitlesDefinedName(definedName.NameName))
        {
            return false;
        }

        var refersTo = NormalizeFormula(definedName.RefersToFormula ?? "");
        if (string.IsNullOrWhiteSpace(refersTo))
            return true;

        if (IsPrintAreaDefinedName(definedName.NameName))
        {
            Sheet? printSheet = null;
            var printAreas = new List<GridRange>();
            foreach (var reference in SplitFormulaReferences(refersTo))
            {
                if (TryParseNamedRangeRefersTo(workbook, reference, out var printArea) &&
                    workbook.GetSheet(printArea.Start.Sheet) is { } sheet)
                {
                    printSheet ??= sheet;
                    printAreas.Add(printArea);
                }
            }

            if (printSheet is not null && printAreas.Count > 0)
                printSheet.SetPrintAreas(printAreas);

            return true;
        }

        foreach (var reference in SplitFormulaReferences(refersTo))
            TryLoadPrintTitleReference(workbook, reference);

        return true;
    }

    private static bool TryLoadPrintTitleReference(Workbook workbook, string reference)
    {
        if (!WorkbookNamedRangeReferenceParser.TrySplitSheetQualifiedReference(
                reference.Trim(),
                out var sheetName,
                out var rangeText))
            return false;

        var sheet = workbook.GetSheet(sheetName);
        if (sheet is null)
            return false;

        if (TryParseRepeatRows(rangeText, out var rows))
        {
            sheet.PrintTitleRows = rows;
            return true;
        }

        if (TryParseRepeatColumns(rangeText, out var columns))
        {
            sheet.PrintTitleColumns = columns;
            return true;
        }

        return false;
    }

    private static IEnumerable<string> SplitFormulaReferences(string formula)
    {
        var start = 0;
        var inQuote = false;
        for (var index = 0; index < formula.Length; index++)
        {
            if (formula[index] == '\'')
            {
                if (inQuote && index + 1 < formula.Length && formula[index + 1] == '\'')
                {
                    index++;
                    continue;
                }

                inQuote = !inQuote;
                continue;
            }

            if (!inQuote && formula[index] == ',')
            {
                var token = formula[start..index].Trim();
                if (token.Length > 0)
                    yield return token;
                start = index + 1;
            }
        }

        var lastToken = formula[start..].Trim();
        if (lastToken.Length > 0)
            yield return lastToken;
    }

    private static bool TryParseRepeatRows(string rangeText, out WorksheetRepeatRange rows)
    {
        rows = default;
        var parts = rangeText.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length is < 1 or > 2)
            return false;

        if (!TryParseRowReference(parts[0], out var start))
            return false;

        var endText = parts.Length == 2 ? parts[1] : parts[0];
        if (!TryParseRowReference(endText, out var end) ||
            start < 1 ||
            start > end ||
            end > ModelCellAddress.MaxRow)
        {
            return false;
        }

        rows = new WorksheetRepeatRange(start, end);
        return true;
    }

    private static bool TryCreateRepeatRows(CellRangeAddress? range, out WorksheetRepeatRange rows)
    {
        rows = default;
        if (range is null ||
            range.FirstRow < 0 ||
            range.LastRow < range.FirstRow)
        {
            return false;
        }

        rows = new WorksheetRepeatRange(ToModelIndex(range.FirstRow), ToModelIndex(range.LastRow));
        return true;
    }

    private static bool TryParseRepeatColumns(string rangeText, out WorksheetRepeatRange columns)
    {
        columns = default;
        var parts = rangeText.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length is < 1 or > 2)
            return false;

        if (!TryParseColumnReference(parts[0], out var start))
            return false;

        var endText = parts.Length == 2 ? parts[1] : parts[0];
        if (!TryParseColumnReference(endText, out var end) ||
            start < 1 ||
            start > end ||
            end > ModelCellAddress.MaxCol)
        {
            return false;
        }

        columns = new WorksheetRepeatRange(start, end);
        return true;
    }

    private static bool TryCreateRepeatColumns(CellRangeAddress? range, out WorksheetRepeatRange columns)
    {
        columns = default;
        if (range is null ||
            range.FirstColumn < 0 ||
            range.LastColumn < range.FirstColumn)
        {
            return false;
        }

        columns = new WorksheetRepeatRange(ToModelIndex(range.FirstColumn), ToModelIndex(range.LastColumn));
        return true;
    }

    private static bool TryParseRowReference(string text, out uint row) =>
        uint.TryParse(text.Trim().Replace("$", "", StringComparison.Ordinal), NumberStyles.Integer, CultureInfo.InvariantCulture, out row);

    private static bool TryParseColumnReference(string text, out uint column)
    {
        column = default;
        var normalized = text.Trim().Replace("$", "", StringComparison.Ordinal);
        if (normalized.Length == 0 || normalized.Any(character => !IsAsciiLetter(character)))
            return false;

        try
        {
            column = ModelCellAddress.ColumnNameToNumber(normalized);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool IsAsciiLetter(char character) =>
        character is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

    // A note can belong to a cell the file has no record for (Excel writes none for an empty,
    // unformatted cell, and neither does a save that keeps a sheet's drawing as it was): only its
    // NOTE record names the cell, so such notes are not reached through the cells above.
    private static void LoadNotesWithoutCells(ISheet sourceSheet, Sheet sheet)
    {
        if (sourceSheet is not HSSFSheet hssfSheet)
            return;
        Dictionary<NPOI.SS.Util.CellAddress, IComment> comments;
        try
        {
            comments = hssfSheet.GetCellComments();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The sheet's drawing could not be read; LoadDrawingObjects names that already.
            return;
        }

        foreach (var (cell, comment) in comments)
        {
            var address = new ModelCellAddress(sheet.Id, ToModelIndex(cell.Row), ToModelIndex(cell.Column));
            var text = comment.String?.String;
            if (sheet.Comments.ContainsKey(address) || string.IsNullOrWhiteSpace(text))
                continue;
            sheet.Comments[address] = text;
            if (comment.Visible)
                sheet.ShownComments.Add(address);
            if (!string.IsNullOrWhiteSpace(comment.Author))
                sheet.CommentAuthors[address] = comment.Author;
            LoadCommentRuns(hssfSheet.Workbook, comment, address, sheet);
        }
    }

    // A note's formatting runs (Excel makes its author line bold), for a save in another format.
    private static void LoadCommentRuns(NPOIWorkbook sourceWorkbook, IComment comment, ModelCellAddress address, Sheet sheet)
    {
        if (comment.String is HSSFRichTextString rich && ReadRichTextRuns(sourceWorkbook, rich) is { } runs)
            sheet.CommentRuns[address] = runs;
    }

    private static void LoadCellAnnotations(NPOICell sourceCell, ModelCellAddress address, Sheet sheet)
    {
        var comment = sourceCell.CellComment;
        var commentText = comment?.String?.String;
        if (!string.IsNullOrWhiteSpace(commentText))
        {
            sheet.Comments[address] = commentText;
            if (comment is HSSFComment { Visible: true })
                sheet.ShownComments.Add(address);
            if (!string.IsNullOrWhiteSpace(comment!.Author))
                sheet.CommentAuthors[address] = comment.Author;
            LoadCommentRuns(sourceCell.Sheet.Workbook, comment, address, sheet);
        }
    }

    private static string GetDefinedNameScope(NPOIWorkbook sourceWorkbook, IName definedName)
    {
        var sheetIndex = definedName.SheetIndex;
        return sheetIndex >= 0 && sheetIndex < sourceWorkbook.NumberOfSheets
            ? sourceWorkbook.GetSheetName(sheetIndex)
            : NamedRangeMetadata.WorkbookScope.Scope;
    }

    /// <summary>
    /// Resolves the BIFF NAME record's itab (sheet index) to the corresponding loaded sheet's
    /// <see cref="SheetId"/> so sheet-scoped defined names are registered in
    /// <see cref="Workbook.ScopedNamedRanges"/> instead of collapsing into workbook-global scope.
    /// Returns null for workbook-global names (itab == 0 / unset).
    /// </summary>
    private static SheetId? GetDefinedNameScopeSheetId(NPOIWorkbook sourceWorkbook, Workbook workbook, IName definedName)
    {
        var sheetIndex = definedName.SheetIndex;
        if (sheetIndex < 0 || sheetIndex >= sourceWorkbook.NumberOfSheets || sheetIndex >= workbook.Sheets.Count)
            return null;

        return workbook.Sheets[sheetIndex].Id;
    }

    private static bool TryParseNamedRangeRefersTo(Workbook workbook, string? refersTo, out GridRange range)
    {
        range = default;
        if (string.IsNullOrWhiteSpace(refersTo))
            return false;

        var text = NormalizeFormula(refersTo).Trim();
        return WorkbookNamedRangeReferenceParser.TryParse(workbook, text, out range);
    }

    private static bool IsExcelReservedDefinedName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return true;

        var trimmedName = name.Trim();
        return trimmedName.StartsWith("_xlchart.", StringComparison.OrdinalIgnoreCase) ||
               trimmedName.StartsWith("_xlnm.", StringComparison.OrdinalIgnoreCase) ||
               ExcelReservedDefinedNames.Contains(trimmedName);
    }

    private static bool IsPrintAreaDefinedName(string? name) =>
        IsBuiltInDefinedName(name, "Print_Area");

    private static bool IsPrintTitlesDefinedName(string? name) =>
        IsBuiltInDefinedName(name, "Print_Titles");

    private static bool IsAutoFilterDefinedName(string? name) =>
        IsBuiltInDefinedName(name, "_FilterDatabase") ||
        IsBuiltInDefinedName(name, "FilterDatabase");

    private static bool IsBuiltInDefinedName(string? name, string builtInName)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        var trimmedName = name.Trim();
        return string.Equals(trimmedName, builtInName, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmedName, "_xlnm." + builtInName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Detects whether <paramref name="sourceCell"/> is part of a legacy CSE (Ctrl+Shift+Enter) array
    /// formula group and, if so, returns the declared array range (anchor + bounding box), matching
    /// NPOI's <see cref="ICell.ArrayFormulaRange"/> semantics (0-based, covers every physical cell of
    /// the group including the anchor).
    /// </summary>
    private static bool TryGetArrayFormulaRange(NPOICell sourceCell, out CellRangeAddress range)
    {
        if (sourceCell.IsPartOfArrayFormulaGroup)
        {
            try
            {
                range = sourceCell.ArrayFormulaRange;
                return range is not null;
            }
            catch (InvalidOperationException)
            {
                // Defensive: some NPOI cell implementations throw if queried on a cell whose sheet
                // is not (yet) fully loaded, or for edge cases outside the documented contract.
                // Fall back to treating the cell as a plain (non-array) formula rather than crashing
                // the whole load.
            }
        }

        range = null!;
        return false;
    }

    // A string cell's formatting runs, as the .xlsx loader keeps them: text before the first run
    // takes the cell's own font (a run with no properties); each run is its font's full set.
    private static void LoadRichTextRuns(NPOIWorkbook sourceWorkbook, NPOICell sourceCell, ModelCellAddress address, Sheet sheet)
    {
        if (sourceCell.CellType == CellType.String &&
            sourceCell.RichStringCellValue is HSSFRichTextString rich &&
            ReadRichTextRuns(sourceWorkbook, rich) is { } runs)
        {
            sheet.RichTextRuns[address] = runs;
        }
    }

    // The runs a BIFF rich string loads as, or null when it has none worth keeping.
    internal static List<CellTextRun>? ReadRichTextRuns(NPOIWorkbook sourceWorkbook, HSSFRichTextString rich)
    {
        if (rich.NumFormattingRuns <= 0)
            return null;

        var text = rich.String ?? "";
        var runs = new List<CellTextRun>();
        var firstStart = Math.Clamp(rich.GetIndexOfFormattingRun(0), 0, text.Length);
        if (firstStart > 0)
            runs.Add(new CellTextRun(text[..firstStart], null, null, null, null, null, null, null));

        for (var i = 0; i < rich.NumFormattingRuns; i++)
        {
            var start = Math.Clamp(rich.GetIndexOfFormattingRun(i), 0, text.Length);
            var end = i + 1 < rich.NumFormattingRuns
                ? Math.Clamp(rich.GetIndexOfFormattingRun(i + 1), start, text.Length)
                : text.Length;
            if (end <= start)
                continue;

            var font = sourceWorkbook.GetFontAt(rich.GetFontOfFormattingRun(i));
            runs.Add(font is null
                ? new CellTextRun(text[start..end], null, null, null, null, null, null, null)
                : new CellTextRun(
                    text[start..end],
                    font.IsBold,
                    font.IsItalic,
                    font.Underline != FontUnderlineType.None,
                    font.IsStrikeout,
                    font.FontName,
                    font.FontHeight / 20.0,
                    font.Color == 0x7FFF ? CellRunColor.Auto() : CellRunColor.FromRgb(GetIndexedColor(sourceWorkbook, font.Color)),
                    font.TypeOffset switch
                    {
                        FontSuperScript.Super => CellTextRunVertAlign.Superscript,
                        FontSuperScript.Sub => CellTextRunVertAlign.Subscript,
                        _ => CellTextRunVertAlign.None,
                    },
                    DoubleUnderline: font.Underline is FontUnderlineType.Double or FontUnderlineType.DoubleAccounting,
                    AccountingUnderline: font.Underline is FontUnderlineType.SingleAccounting or FontUnderlineType.DoubleAccounting));
        }

        return runs.Count > 1 || (runs.Count == 1 && runs[0].FontColor is not null) ? runs : null;
    }

    private static Cell MapCell(NPOICell sourceCell, bool uses1904DateSystem)
    {
        // A data table's result cell: its value; the table is registered from its TABLE record.
        if (sourceCell.CellType == CellType.Formula && LegacyXlsDataTables.IsResultCell(sourceCell))
            return Cell.FromValue(MapCachedFormulaValue(sourceCell, uses1904DateSystem));

        if (sourceCell.CellType == CellType.Formula)
        {
            if (ReadFormulaText(sourceCell) is not { } sourceFormula)
                return Cell.FromValue(MapCachedFormulaValue(sourceCell, uses1904DateSystem));
            var formulaText = NormalizeFormula(sourceFormula);
            var cell = Cell.FromFormula(formulaText);
            cell.ArrayMode = FormulaArrayMode.Implicit;
            cell.Value = MapCachedFormulaValue(sourceCell, uses1904DateSystem);
            return cell;
        }

        return Cell.FromValue(MapNpoiValue(sourceCell, sourceCell.CellType, uses1904DateSystem));
    }

    /// <summary>
    /// The cell's formula. A formula naming a defined name the file does not have (a NAME index
    /// past the end of the name table) shows #REF! in its place in Excel; NPOI throws on it, which
    /// cost the whole workbook its formulas. It is rendered with #REF! for that name. Null when the
    /// formula still cannot be read: the cell keeps its last value and is named in a warning.
    /// </summary>
    private static string? ReadFormulaText(NPOICell sourceCell)
    {
        try
        {
            return sourceCell.CellFormula;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Rendered again below with the names it cannot find replaced. NPOI also throws a
            // plain Exception ("bad function index") on an Excel 4 macro function such as
            // ARGUMENT (81) or RETURN (55), which cost the whole workbook its formulas; such a
            // cell keeps its value and its tokens, and is named in a warning.
        }

        try
        {
            if (sourceCell is not HSSFCell { CellValueRecord: NPOI.HSSF.Record.Aggregates.FormulaRecordAggregate aggregate } ||
                sourceCell.Sheet.Workbook is not HSSFWorkbook hssf)
                return null;
            var nameCount = hssf.Workbook.NumNames;
            var tokens = aggregate.FormulaTokens
                .Select(token => token is NPOI.SS.Formula.PTG.NamePtg name && name.Index >= nameCount ? NPOI.SS.Formula.PTG.ErrPtg.REF_INVALID : token)
                .ToArray();
            return HSSFFormulaParser.ToFormulaString(hssf, tokens);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    // The tokens of a formula FreeX cannot read, as the file has them. A name the file does not
    // have shows #REF! in Excel; written as it is, it would name whatever name a save adds there.
    private static NPOI.SS.Formula.PTG.Ptg[]? UnreadFormulaTokens(NPOIWorkbook sourceWorkbook, NPOICell sourceCell)
    {
        if (sourceCell is not HSSFCell { CellValueRecord: NPOI.HSSF.Record.Aggregates.FormulaRecordAggregate formula } ||
            sourceWorkbook is not HSSFWorkbook hssf)
            return null;
        try
        {
            var nameCount = hssf.Workbook.NumNames;
            return formula.FormulaTokens
                .Select(token => token is NPOI.SS.Formula.PTG.NamePtg name && name.Index >= nameCount
                    ? NPOI.SS.Formula.PTG.ErrPtg.REF_INVALID
                    : token)
                .ToArray();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Its tokens cannot be taken either: the cell is saved with its value.
            return null;
        }
    }

    private static ScalarValue MapCachedFormulaValue(NPOICell sourceCell, bool uses1904DateSystem) =>
        MapNpoiValue(sourceCell, sourceCell.CachedFormulaResultType, uses1904DateSystem);

    private static ScalarValue MapNpoiValue(NPOICell sourceCell, CellType cellType, bool uses1904DateSystem) =>
        cellType switch
        {
            CellType.Numeric when DateUtil.IsCellDateFormatted(sourceCell) && sourceCell.DateCellValue is { } date => MapDateTimeValue(date, uses1904DateSystem),
            CellType.Numeric => new NumberValue(sourceCell.NumericCellValue),
            CellType.Boolean => new BoolValue(sourceCell.BooleanCellValue),
            CellType.String => string.IsNullOrEmpty(sourceCell.StringCellValue)
                ? BlankValue.Instance
                : new TextValue(sourceCell.StringCellValue),
            CellType.Error => MapErrorValue(sourceCell.ErrorCellValue),
            _ => BlankValue.Instance
        };

    // Converts the true calendar DateTime NPOI surfaces (it has already resolved the workbook's 1904
    // windowing) into the internal ScalarValue serial. The internal convention must match how the
    // 1904-aware date functions interpret a stored serial: Excel 1900 serial when the workbook is not
    // 1904, 1904-epoch-relative (day-count since 1904-01-01) when it is. This is the read-side mirror of
    // XlsxClosedXmlCellMapper.MapDateTimeValue for the legacy .xls (NPOI) path — including its use of
    // DateTimeValue.FromDateTime for the 1900 branch: NPOI's DateUtil.GetJavaDate(15) returns the true
    // 1900-01-15, whose OADate (16) is one day past the Excel serial that cell actually holds.
    private static DateTimeValue MapDateTimeValue(DateTime date, bool uses1904DateSystem) =>
        uses1904DateSystem
            ? new DateTimeValue(date.ToOADate() - Date1904EpochOADate)
            : DateTimeValue.FromDateTime(date);

    // The workbook's default format takes the Normal style's font: the font of the first format
    // record. Excel measures widths and the default row height in it and gives it to each value
    // typed into an empty cell; the .xlsx writer writes it as the Normal style.
    private static ModelCellStyle NormalStyle(HSSFWorkbook hssf)
    {
        var style = new ModelCellStyle();
        if (hssf.NumCellStyles == 0 || hssf.GetFontAt(hssf.GetCellStyleAt(0).FontIndex) is not { } font)
            return style;
        if (!string.IsNullOrWhiteSpace(font.FontName))
            style.FontName = font.FontName;
        if (font.FontHeightInPoints > 0)
            style.FontSize = font.FontHeightInPoints;
        style.Bold = font.IsBold;
        style.Italic = font.IsItalic;
        return style;
    }

    private static StyleId GetStyleId(
        NPOIWorkbook sourceWorkbook,
        Workbook workbook,
        NPOICellStyle? sourceStyle,
        Dictionary<short, StyleId> styleCache)
    {
        if (sourceStyle is null)
            return StyleId.Default;

        var styleIndex = sourceStyle.Index;
        if (styleIndex == 0)
            return StyleId.Default;
        if (styleCache.TryGetValue(styleIndex, out var cached))
            return cached;

        var style = MapStyle(sourceWorkbook, sourceStyle);
        var styleId = workbook.RegisterStyle(style);
        styleCache[styleIndex] = styleId;
        return styleId;
    }

    private static ModelCellStyle MapStyle(NPOIWorkbook sourceWorkbook, NPOICellStyle sourceStyle)
    {
        var style = new ModelCellStyle
        {
            NumberFormat = sourceStyle.GetDataFormatString(),
            HorizontalAlignment = MapHorizontalAlignment(sourceStyle.Alignment),
            VerticalAlignment = MapVerticalAlignment(sourceStyle.VerticalAlignment),
            WrapText = sourceStyle.WrapText,
            ShrinkToFit = sourceStyle.ShrinkToFit,
            IndentLevel = sourceStyle.Indention,
            TextRotation = MapTextRotation(sourceStyle.Rotation),
            Locked = sourceStyle.IsLocked,
            Hidden = sourceStyle.IsHidden,
            FillPatternStyle = MapFillPattern(sourceStyle.FillPattern),
            BorderTop = new CellBorder(MapBorderStyle(sourceStyle.BorderTop), GetIndexedColor(sourceWorkbook, sourceStyle.TopBorderColor)),
            BorderRight = new CellBorder(MapBorderStyle(sourceStyle.BorderRight), GetIndexedColor(sourceWorkbook, sourceStyle.RightBorderColor)),
            BorderBottom = new CellBorder(MapBorderStyle(sourceStyle.BorderBottom), GetIndexedColor(sourceWorkbook, sourceStyle.BottomBorderColor)),
            BorderLeft = new CellBorder(MapBorderStyle(sourceStyle.BorderLeft), GetIndexedColor(sourceWorkbook, sourceStyle.LeftBorderColor))
        };

        // One diagonal line style and color, drawn down (Backward), up (Forward) or both.
        if (sourceStyle.BorderDiagonal != BorderDiagonal.None && sourceStyle.BorderDiagonalLineStyle != NPOI.SS.UserModel.BorderStyle.None)
        {
            var diagonal = new CellBorder(MapBorderStyle(sourceStyle.BorderDiagonalLineStyle), GetIndexedColor(sourceWorkbook, sourceStyle.BorderDiagonalColor));
            if (sourceStyle.BorderDiagonal is BorderDiagonal.Backward or BorderDiagonal.Both)
                style.BorderDiagonalDown = diagonal;
            if (sourceStyle.BorderDiagonal is BorderDiagonal.Forward or BorderDiagonal.Both)
                style.BorderDiagonalUp = diagonal;
        }

        // Index 64 is the BIFF/HSSF automatic-color sentinel (HSSFColor.Automatic.Index);
        // index 0 is a real palette entry (black) and must not be excluded.
        // A solid fill is its foreground color. A pattern is drawn in the foreground color over
        // the background color, as OOXML's fgColor/bgColor (checked in Excel).
        if (sourceStyle.FillPattern == FillPattern.SolidForeground)
        {
            if (sourceStyle.FillForegroundColor != 64)
                style.FillColor = GetIndexedColor(sourceWorkbook, sourceStyle.FillForegroundColor);
        }
        else if (sourceStyle.FillPattern != FillPattern.NoFill)
        {
            if (sourceStyle.FillForegroundColor != 64)
                style.FillPatternColor = GetIndexedColor(sourceWorkbook, sourceStyle.FillForegroundColor);
            if (sourceStyle.FillBackgroundColor != 64)
                style.FillColor = GetIndexedColor(sourceWorkbook, sourceStyle.FillBackgroundColor);
        }

        var font = sourceWorkbook.GetFontAt(sourceStyle.FontIndex);
        if (font is not null)
        {
            style.FontName = string.IsNullOrWhiteSpace(font.FontName) ? style.FontName : font.FontName;
            if (font.FontHeightInPoints > 0)
                style.FontSize = font.FontHeightInPoints;
            style.Bold = font.IsBold;
            style.Italic = font.IsItalic;
            style.Strikethrough = font.IsStrikeout;
            style.Underline = font.Underline != FontUnderlineType.None;
            style.DoubleUnderline = font.Underline is FontUnderlineType.Double or FontUnderlineType.DoubleAccounting;
            style.AccountingUnderline = font.Underline is FontUnderlineType.SingleAccounting or FontUnderlineType.DoubleAccounting;
            style.FontColor = GetIndexedColor(sourceWorkbook, font.Color);
        }

        return style;
    }

    private static CellColor GetIndexedColor(NPOIWorkbook sourceWorkbook, short colorIndex)
    {
        if (sourceWorkbook is HSSFWorkbook hssf)
        {
            var color = hssf.GetCustomPalette().GetColor(colorIndex);
            var triplet = color?.GetTriplet();
            if (triplet is { Length: >= 3 })
                return new CellColor(Convert.ToByte(triplet[0]), Convert.ToByte(triplet[1]), Convert.ToByte(triplet[2]));
        }

        return CellColor.Black;
    }

    private static ErrorValue MapErrorValue(byte errorCode) =>
        FormulaError.ForInt(errorCode).String switch
        {
            "#DIV/0!" => ErrorValue.DivByZero,
            "#VALUE!" => ErrorValue.Value,
            "#REF!" => ErrorValue.Ref,
            "#NAME?" => ErrorValue.Name,
            "#NULL!" => ErrorValue.Null,
            "#N/A" => ErrorValue.NA,
            "#NUM!" => ErrorValue.Num,
            var code => new ErrorValue(code)
        };

    private static string NormalizeFormula(string formula)
    {
        formula = formula.StartsWith('=') ? formula[1..] : formula;
        // Excel stores functions newer than the format as names with its prefix (_xlfn.CONCAT);
        // they read as Excel shows them, and the save adds the prefixes back.
        formula = XlsxClosedXmlCellMapper.RemoveFormulaPrefixes(formula);
        if (formula.Contains("://", StringComparison.Ordinal))
            formula = WithoutWebAddressLength(formula);

        if (formula.Contains('/') && formula.Contains("'[", StringComparison.Ordinal))
            formula = WithBackslashBookPaths(formula);

        formula = formula.Contains(":", StringComparison.Ordinal) ? WithDriveRoot(formula) : formula;
        return formula.Contains("':", StringComparison.Ordinal) ? WithLinkedSheetSpans(formula) : formula;
    }

    // NPOI shows a 3-D reference to a linked workbook's sheets as '[Book.xlsx]Jan':Mar!A1 (or
    // ...:'Mar 2'!A1); Excel's form, which the formula engine reads, is '[Book.xlsx]Jan:Mar'!A1.
    private static readonly System.Text.RegularExpressions.Regex LinkedSheetSpan = new(
        @"'(\[(?:[^'\]]|'')+\](?:[^']|'')*)':(?:'((?:[^']|'')+)'|([^'!:()\s,]+))!",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    internal static string WithLinkedSheetSpans(string formula) =>
        LinkedSheetSpan.Replace(formula, match =>
            "'" + match.Groups[1].Value + ":" + (match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value.Replace("'", "''")) + "'!");

    // NPOI joins a linked workbook's folders with the platform's separator, so the same .xls shows
    // "[C:Data/Book.xlsx]" on Linux and macOS. The path is shown with backslashes everywhere, as
    // Excel does; a web address keeps its slashes.
    private static string WithBackslashBookPaths(string formula)
    {
        var result = new StringBuilder(formula);
        var inString = false;
        for (var index = 0; index < formula.Length; index++)
        {
            if (formula[index] == '"')
                inString = !inString;
            if (inString || formula[index] != '[' || index == 0 || formula[index - 1] != '\'')
                continue;

            var end = formula.IndexOf(']', index + 1);
            if (end < 0)
                break;

            if (formula.AsSpan(index + 1, end - index - 1).Contains("://", StringComparison.Ordinal))
            {
                index = end;
                continue;
            }

            for (var position = index + 1; position < end; position++)
            {
                if (result[position] == '/')
                    result[position] = '\\';
            }

            index = end;
        }

        return result.ToString();
    }

    // NPOI shows a linked workbook on a drive without the root folder's backslash
    // ("[C:Data\Book.xlsx]"); Excel's path is C:\Data\Book.xlsx.
    private static string WithDriveRoot(string formula)
    {
        var result = new StringBuilder(formula.Length + 2);
        var inString = false;
        for (var index = 0; index < formula.Length; index++)
        {
            var ch = formula[index];
            if (ch == '"')
                inString = !inString;

            result.Append(ch);
            if (!inString && ch == '[' && index + 3 < formula.Length &&
                char.IsAsciiLetter(formula[index + 1]) && formula[index + 2] == ':' &&
                formula[index + 3] is not ('\\' or '/' or ']'))
            {
                result.Append(formula[index + 1]).Append(":\\");
                index += 2;
            }
        }

        return result.ToString();
    }

    // An .xls keeps a linked workbook's web address as 0x05, the address's length and the address.
    // NPOI shows the length as a character in front of the address ("[&https://...]"); it is dropped.
    private static string WithoutWebAddressLength(string formula)
    {
        var result = new StringBuilder(formula.Length);
        for (var index = 0; index < formula.Length; index++)
        {
            result.Append(formula[index]);
            if (formula[index] != '[' || index + 2 >= formula.Length)
                continue;

            var end = formula.IndexOf(']', index + 2);
            if (end < 0)
                continue;

            var address = formula.AsSpan(index + 2, end - index - 2);
            if (formula[index + 1] == address.ToString().Replace("''", "'").Length &&
                (address.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                 address.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)))
            {
                index++;
            }
        }

        return result.ToString();
    }

    private static uint ToModelIndex(int zeroBasedIndex) => (uint)zeroBasedIndex + 1;

    private static int FindLastColumn(ISheet sourceSheet)
    {
        var maxColumn = 0;
        for (var rowIndex = sourceSheet.FirstRowNum; rowIndex <= sourceSheet.LastRowNum; rowIndex++)
        {
            var row = sourceSheet.GetRow(rowIndex);
            if (row is not null && row.LastCellNum > 0)
                maxColumn = Math.Max(maxColumn, row.LastCellNum - 1);
        }

        return maxColumn;
    }

    private static double PointsToPixels(double points) =>
        Math.Round(points * (96.0 / 72.0), MidpointRounding.AwayFromZero);

    private static string? ReadHssfWorkbookCodeName(HSSFWorkbook sourceWorkbook)
    {
        if (sourceWorkbook.Workbook.FindFirstRecordBySid(UnknownRecord.CODENAME_1BA) is not UnknownRecord codeNameRecord ||
            UnknownRecordRawDataField?.GetValue(codeNameRecord) is not byte[] rawData)
        {
            return null;
        }

        return DecodeBiffCodeName(rawData);
    }

    private static string? ReadHssfSheetCodeName(ISheet sourceSheet)
    {
        if (sourceSheet is not HSSFSheet hssfSheet ||
            hssfSheet.Sheet.FindFirstRecordBySid(UnknownRecord.CODENAME_1BA) is not UnknownRecord codeNameRecord ||
            UnknownRecordRawDataField?.GetValue(codeNameRecord) is not byte[] rawData)
        {
            return null;
        }

        return DecodeBiffCodeName(rawData);
    }

    private static string? DecodeBiffCodeName(byte[] rawData)
    {
        if (rawData.Length < 3)
            return null;

        var characterCount = rawData[0] | (rawData[1] << 8);
        var optionFlags = rawData[2];
        var isWide = (optionFlags & 0x01) != 0;
        var byteCount = isWide ? characterCount * 2 : characterCount;
        if (byteCount <= 0 || rawData.Length < 3 + byteCount)
            return null;

        var codeName = isWide
            ? Encoding.Unicode.GetString(rawData, 3, byteCount)
            : Encoding.Latin1.GetString(rawData, 3, byteCount);
        return NullIfWhiteSpace(codeName);
    }

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static ScalarValue MapExcelDataReaderCellValue(IExcelDataReader reader, int column) =>
        reader.GetCellError(column) is { } error
            ? MapExcelDataReaderErrorValue(error)
            : MapValue(reader.GetValue(column));

    internal static ErrorValue MapExcelDataReaderErrorValue(ExcelDataReader.CellError error) =>
        error switch
        {
            ExcelDataReader.CellError.NULL => ErrorValue.Null,
            ExcelDataReader.CellError.DIV0 => ErrorValue.DivByZero,
            ExcelDataReader.CellError.VALUE => ErrorValue.Value,
            ExcelDataReader.CellError.REF => ErrorValue.Ref,
            ExcelDataReader.CellError.NAME => ErrorValue.Name,
            ExcelDataReader.CellError.NUM => ErrorValue.Num,
            ExcelDataReader.CellError.NA => ErrorValue.NA,
            ExcelDataReader.CellError.GETTING_DATA => new ErrorValue("#GETTING_DATA"),
            _ => new ErrorValue(error.ToString())
        };

    private static ModelHorizontalAlignment MapHorizontalAlignment(NPOI.SS.UserModel.HorizontalAlignment alignment) =>
        alignment switch
        {
            NPOI.SS.UserModel.HorizontalAlignment.Left => ModelHorizontalAlignment.Left,
            NPOI.SS.UserModel.HorizontalAlignment.Center => ModelHorizontalAlignment.Center,
            NPOI.SS.UserModel.HorizontalAlignment.Right => ModelHorizontalAlignment.Right,
            NPOI.SS.UserModel.HorizontalAlignment.Justify => ModelHorizontalAlignment.Justify,
            NPOI.SS.UserModel.HorizontalAlignment.Distributed => ModelHorizontalAlignment.Distributed,
            NPOI.SS.UserModel.HorizontalAlignment.Fill => ModelHorizontalAlignment.Fill,
            NPOI.SS.UserModel.HorizontalAlignment.CenterSelection => ModelHorizontalAlignment.CenterAcrossSelection,
            _ => ModelHorizontalAlignment.General
        };

    private static ModelHorizontalAlignment MapExcelDataReaderHorizontalAlignment(ExcelDataReader.HorizontalAlignment alignment) =>
        alignment switch
        {
            ExcelDataReader.HorizontalAlignment.Left => ModelHorizontalAlignment.Left,
            ExcelDataReader.HorizontalAlignment.Center or ExcelDataReader.HorizontalAlignment.Centered => ModelHorizontalAlignment.Center,
            ExcelDataReader.HorizontalAlignment.CenteredAcrossSelection => ModelHorizontalAlignment.CenterAcrossSelection,
            ExcelDataReader.HorizontalAlignment.Filled => ModelHorizontalAlignment.Fill,
            ExcelDataReader.HorizontalAlignment.Right => ModelHorizontalAlignment.Right,
            ExcelDataReader.HorizontalAlignment.Justified => ModelHorizontalAlignment.Justify,
            ExcelDataReader.HorizontalAlignment.Distributed => ModelHorizontalAlignment.Distributed,
            _ => ModelHorizontalAlignment.General
        };

    private static ModelVerticalAlignment MapVerticalAlignment(NPOI.SS.UserModel.VerticalAlignment alignment) =>
        alignment switch
        {
            NPOI.SS.UserModel.VerticalAlignment.Top => ModelVerticalAlignment.Top,
            NPOI.SS.UserModel.VerticalAlignment.Center => ModelVerticalAlignment.Center,
            NPOI.SS.UserModel.VerticalAlignment.Justify => ModelVerticalAlignment.Justify,
            NPOI.SS.UserModel.VerticalAlignment.Distributed => ModelVerticalAlignment.Distributed,
            _ => ModelVerticalAlignment.Bottom
        };

    private static ModelVerticalAlignment MapExcelDataReaderVerticalAlignment(ExcelDataReader.VerticalAlignment alignment) =>
        alignment switch
        {
            ExcelDataReader.VerticalAlignment.Top => ModelVerticalAlignment.Top,
            ExcelDataReader.VerticalAlignment.Center => ModelVerticalAlignment.Center,
            ExcelDataReader.VerticalAlignment.Justify => ModelVerticalAlignment.Justify,
            ExcelDataReader.VerticalAlignment.Distributed => ModelVerticalAlignment.Distributed,
            _ => ModelVerticalAlignment.Bottom
        };

    private readonly record struct ExcelDataReaderStyleKey(
        string NumberFormat,
        ExcelDataReader.HorizontalAlignment HorizontalAlignment,
        ExcelDataReader.VerticalAlignment VerticalAlignment,
        int IndentLevel,
        bool Locked,
        bool Hidden);

    private static ModelBorderStyle MapBorderStyle(NPOI.SS.UserModel.BorderStyle borderStyle) =>
        borderStyle switch
        {
            NPOI.SS.UserModel.BorderStyle.Thin => ModelBorderStyle.Thin,
            NPOI.SS.UserModel.BorderStyle.Medium => ModelBorderStyle.Medium,
            NPOI.SS.UserModel.BorderStyle.Thick => ModelBorderStyle.Thick,
            NPOI.SS.UserModel.BorderStyle.Dashed => ModelBorderStyle.Dashed,
            NPOI.SS.UserModel.BorderStyle.Dotted => ModelBorderStyle.Dotted,
            NPOI.SS.UserModel.BorderStyle.Double => ModelBorderStyle.Double,
            _ => ModelBorderStyle.None
        };

    // A BIFF fill pattern (fls) is the OOXML patternType at the same position; NPOI's names for
    // them do not say so (FineDots is mediumGray, AltBars darkGray). Checked in Excel: each of its
    // 18 patterns saved as .xls and as .xlsx.
    internal static readonly CellFillPatternStyle[] BiffFillPatterns =
    [
        CellFillPatternStyle.None,
        CellFillPatternStyle.Solid,
        CellFillPatternStyle.MediumGray,
        CellFillPatternStyle.DarkGray,
        CellFillPatternStyle.LightGray,
        CellFillPatternStyle.DarkHorizontal,
        CellFillPatternStyle.DarkVertical,
        CellFillPatternStyle.DarkDown,
        CellFillPatternStyle.DarkUp,
        CellFillPatternStyle.DarkGrid,
        CellFillPatternStyle.DarkTrellis,
        CellFillPatternStyle.LightHorizontal,
        CellFillPatternStyle.LightVertical,
        CellFillPatternStyle.LightDown,
        CellFillPatternStyle.LightUp,
        CellFillPatternStyle.LightGrid,
        CellFillPatternStyle.LightTrellis,
        CellFillPatternStyle.Gray125,
        CellFillPatternStyle.Gray0625,
    ];

    private static CellFillPatternStyle MapFillPattern(FillPattern fillPattern) =>
        (int)fillPattern is var index && index >= 0 && index < BiffFillPatterns.Length
            ? BiffFillPatterns[index]
            : CellFillPatternStyle.None;

    private static int MapTextRotation(short rotation) =>
        rotation switch
        {
            255 => 255,
            > 90 => 90 - rotation,
            _ => rotation
        };

    // ExcelDataReader fallback path (used only when NPOI cannot parse the workbook). It surfaces true
    // calendar DateTimes and this path never sets Workbook.Uses1904DateSystem, so a 1900-epoch OADate
    // serial is self-consistent here (no 1904 conversion needed — unlike the NPOI path above, which
    // does propagate the workbook's 1904 flag via MapDateTimeValue).
    internal static ScalarValue MapValue(object? value) =>
        value switch
        {
            null => BlankValue.Instance,
            double number => new NumberValue(number),
            float number => new NumberValue(number),
            long number => new NumberValue(number),
            int number => new NumberValue(number),
            short number => new NumberValue(number),
            byte number => new NumberValue(number),
            sbyte number => new NumberValue(number),
            uint number => new NumberValue(number),
            ushort number => new NumberValue(number),
            ulong number => new NumberValue(number),
            decimal number => new NumberValue((double)number),
            bool boolean => new BoolValue(boolean),
            DateTime date => DateTimeValue.FromDateTime(date),
            TimeSpan time => new DateTimeValue(time.TotalDays),
            string text when text.Length == 0 => BlankValue.Instance,
            string text => new TextValue(text),
            _ => new TextValue(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "")
        };
}
