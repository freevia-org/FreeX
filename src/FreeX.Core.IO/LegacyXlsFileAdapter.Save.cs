using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.HSSF.Util;
using NPOI.POIFS.FileSystem;
using NPOI.SS.UserModel;
using NPOI.SS.Util;
using CellAddress = FreeX.Core.Model.CellAddress;
using ModelBorderStyle = FreeX.Core.Model.BorderStyle;
using ModelCellStyle = FreeX.Core.Model.CellStyle;
using ModelHorizontalAlignment = FreeX.Core.Model.HorizontalAlignment;
using ModelVerticalAlignment = FreeX.Core.Model.VerticalAlignment;

namespace FreeX.Core.IO;

// Writes a workbook back to the Excel 97-2003 (BIFF8) format used by .xls and .xlt.
//
// When the workbook was opened from a BIFF8 file, the save starts from that file's own bytes and
// rewrites only what FreeX models as cell content: sheet list/order/names/visibility, cell values,
// formulas, cell formatting, merged cells, row heights and column widths. Everything else in the
// original file -- the VBA project storage (_VBA_PROJECT_CUR) and its OBPROJ/CODENAME records,
// charts, drawings, comments, hyperlinks, data validation, print setup, protection and defined
// names -- is carried through unchanged, because NPOI keeps the source compound-file nodes and the
// records it does not model when the workbook is opened with preserveNodes. A sheet's conditional
// formats are carried through too unless they changed in FreeX; then they are written from the
// model (LegacyXlsFileAdapter.ConditionalFormats.Save.cs). A workbook that did not come from a
// BIFF8 file is written from scratch.
public sealed partial class LegacyXlsFileAdapter : IWarningCollectingFileAdapter
{
    private const int BiffMaxRows = 65536;
    private const int BiffMaxColumns = 256;
    private const int BiffMaxTextLength = 32767;

    private const string ValuesOnlySourceSaveMessage =
        "This workbook was opened as values only, so saving it back to the Excel 97-2003 format " +
        "would overwrite the original file's formulas and formatting. Use Save As to save a copy.";


    // The password Excel encrypts a file with when only its workbook structure has a password.
    private const string ExcelDefaultPassword = "VelvetSweatshop";

    private const string EncryptedPropertiesStream = "encryption";

    // fDocProps: the document properties stay in their own streams, unencrypted, as Excel keeps
    // them. Without it NPOI moves them into an "encryption" stream, where Excel does not find them.
    private const int DocumentPropertiesNotEncrypted = 0x08;

    private static NPOI.HSSF.Record.FilePassRecord PlainPropertiesFilePass()
    {
        var filePass = new NPOI.HSSF.Record.FilePassRecord(NPOI.POIFS.Crypt.EncryptionMode.CryptoAPI);
        // A 128-bit key from the Enhanced provider, as Excel writes it: NPOI's default 40-bit key
        // opens in Excel but not in LibreOffice, which asks for a password nobody knows. The
        // provider name must be the Enhanced one: Excel refuses a 128-bit key from the Base
        // provider, which only offers 40-bit RC4 ("The encryption type used is not available").
        var info = new NPOI.POIFS.Crypt.EncryptionInfo(
            NPOI.POIFS.Crypt.EncryptionMode.CryptoAPI, NPOI.POIFS.Crypt.CipherAlgorithm.rc4,
            NPOI.POIFS.Crypt.HashAlgorithm.sha1, 128, -1, null);
        info.Header.CspName = "Microsoft Enhanced Cryptographic Provider v1.0";
        typeof(NPOI.HSSF.Record.FilePassRecord)
            .GetField("encryptionInfo", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?
            .SetValue(filePass, info);
        info.Header.Flags |= DocumentPropertiesNotEncrypted;
        typeof(NPOI.POIFS.Crypt.EncryptionInfo)
            .GetField("_encryptionFlags", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?
            .SetValue(info, info.EncryptionFlags | DocumentPropertiesNotEncrypted);
        return filePass;
    }

    private const string ModuleSheetsNotWrittenMessage =
        "This workbook has an Excel 5 module sheet that FreeX could not write back to the Excel 97-2003 " +
        "format, so it was not saved. Use Save As to save it as an .xlsx or .xlsm file.";

    private const string MacrosNotCarriedWarning =
        "[macros]: The workbook's VBA macro project can only be kept when an Excel 97-2003 file is " +
        "saved back to the Excel 97-2003 format; it was not written to this file.";

    private static readonly ConditionalWeakTable<Workbook, LegacyXlsSource> Sources = new();
    private static readonly ConditionalWeakTable<Workbook, object> ValuesOnlyWorkbooks = new();

    private sealed record LegacyXlsSource(
        byte[] Bytes,
        IReadOnlyList<SheetId> SheetIdsBySourceIndex,
        IReadOnlyDictionary<StyleId, short> SourceXfIndexByStyleId,
        IReadOnlyDictionary<SheetId, string> UnmodeledFeatureFingerprint,
        string? ModelFingerprint,
        IReadOnlyDictionary<SheetId, string> NotesFingerprint,
        UnreadFormulaCells UnreadFormulas);

    /// <summary>
    /// The cells whose formula FreeX could not read when the file was opened, by sheet, with the
    /// workbook's sheets and its <see cref="Workbook.LayoutEditBalance"/> then. A save back to .xls
    /// writes such a formula as the file had it while the cell still holds the value it showed and
    /// no edit that could move cells is in effect (see KeepsUnreadFormulas). SourceHoldsThem says
    /// whether the file last opened or saved has them as formulas, or as values.
    /// </summary>
    private sealed record UnreadFormulaCells(
        IReadOnlyDictionary<SheetId, IReadOnlyDictionary<(uint Row, uint Col), UnreadFormula>> BySheet,
        IReadOnlyList<SheetId> SheetIdsAtLoad,
        long LayoutEditBalance,
        bool SourceHoldsThem = true)
    {
        public static readonly UnreadFormulaCells None = new(
            new Dictionary<SheetId, IReadOnlyDictionary<(uint Row, uint Col), UnreadFormula>>(), [], 0);

        public bool KeptIn(Workbook workbook) =>
            BySheet.Count > 0 &&
            workbook.Sheets.Select(sheet => sheet.Id).SequenceEqual(SheetIdsAtLoad) &&
            workbook.LayoutEditBalance == LayoutEditBalance;
    }

    /// <summary>A formula FreeX cannot read: the value it showed and its tokens as the file has them.</summary>
    private sealed record UnreadFormula(ScalarValue Value, NPOI.SS.Formula.PTG.Ptg[] Tokens);


    // Same bound the .xlsx no-edit fast path uses: fingerprinting serializes the whole model.
    private const int ModelFingerprintCellLimit = 100_000;

    public void Save(Workbook workbook, Stream stream) => SaveWithWarnings(workbook, stream);

    // The calculation engine of Excel 2003, as it writes RECALCID. Older than every Excel that
    // reads the file, so Excel still recalculates a FreeX file when it opens it, while FreeX, which
    // reads a non-zero id as "the saved values are current", shows the values it saved.
    internal const int FreeXRecalculationEngineId = 114210;

    // RECALCID: 0 asks for a full calculation on open. It is asked for only when the saved values
    // may not be current: a formula had to be written as its value, a manual-mode edit is still
    // waiting for a recalculation, or the file itself asked for one. Otherwise the file keeps its
    // own engine id, and a new file gets FreeXRecalculationEngineId.
    private static void WriteRecalculationId(HSSFWorkbook hssf, Workbook workbook, bool storedFormulasAsValues)
    {
        var valuesAreCurrent = !storedFormulasAsValues &&
                               !workbook.HasPendingManualRecalculation &&
                               !workbook.FullCalculationOnLoad &&
                               !workbook.ForceFullCalculation;
        var source = hssf.Workbook.FindFirstRecordBySid(NPOI.HSSF.Record.RecalcIdRecord.sid) as NPOI.HSSF.Record.RecalcIdRecord;
        var record = hssf.Workbook.RecalcId;
        record.EngineId = !valuesAreCurrent
            ? 0
            : source is { EngineId: > 0 and var engine }
                ? engine
                : FreeXRecalculationEngineId;
    }

    /// <summary>
    /// Saves <paramref name="workbook"/> as an Excel 97-2003 (BIFF8) workbook. Returns warnings for
    /// content the format or this writer could not keep.
    /// </summary>
    public XlsxSaveResult SaveWithWarnings(Workbook workbook, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(stream);

        if (ValuesOnlyWorkbooks.TryGetValue(workbook, out _))
            throw new NotSupportedException(ValuesOnlySourceSaveMessage);

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var warnings = new List<string>();
        Sources.TryGetValue(workbook, out var source);
        // An .xlsm or .xlsb's Excel 4.0 macro sheets are kept as parts of the file it came from, not
        // as sheets, so this format leaves them out.
        foreach (var (name, _) in XlsxFileAdapter.GetSourceMacroSheets(workbook))
            warnings.Add($"[macro-sheet]: The Excel 4.0 macro sheet '{name}' was left out: FreeX does not write it to the " +
                "Excel 97-2003 format yet. Save as .xlsm or .xlsb to keep it.");

        // Nothing changed since the file was opened (or last saved): write it back byte-for-byte,
        // like the .xlsx adapter does, so an open-and-save leaves the file untouched.
        // Objects the writer does not write (a sparkline added, a validation changed) are named,
        // even when the save writes the file back as it was.
        var changedKinds = source is null
            ? []
            : ChangedUnmodeledFeatures(source.UnmodeledFeatureFingerprint, ComputeUnmodeledFeatureFingerprint(workbook),
                NewChartSheets(workbook, source.UnmodeledFeatureFingerprint));
        // Pictures, shapes and text boxes are written (LegacyXlsFileAdapter.DrawingObjects), and
        // the writer names any it could not write.
        var changedObjects = changedKinds.Except(WrittenObjectKinds).ToList();
        var drawingChanged = changedKinds.Count != changedObjects.Count;
        var currentModelFingerprint = source is null ? null : TryCreateModelFingerprint(workbook);
        // A save to another folder rewrites the paths of linked workbooks, so it is not a copy.
        var rebaseLinks = workbook.ExternalLinks.Count > 0 && ExternalLinkPathRebase.Folders(workbook) is not null;
        // A row inserted where no cell has anything leaves the model as it was, but a formula FreeX
        // cannot read may refer past it: the copy would keep its old positions. After an undo, the
        // file last saved may have such formulas as values where they can be kept again.
        var unreadFormulasMoved = source is not null && source.UnreadFormulas.BySheet.Count > 0 &&
            source.UnreadFormulas.SourceHoldsThem != source.UnreadFormulas.KeptIn(workbook);
        if (!rebaseLinks && !drawingChanged && !unreadFormulasMoved && source?.ModelFingerprint is not null &&
            string.Equals(source.ModelFingerprint, currentModelFingerprint, StringComparison.Ordinal))
        {
            stream.Write(source.Bytes);
            List<string> copyWarnings = changedObjects.Count == 0 ? [] : [UnmodeledFeatureEditsWarning(changedObjects)];
            if (Excel95SaveWarning(workbook) is { } excel95)
                copyWarnings.Add(excel95);
            return copyWarnings.Count == 0 ? XlsxSaveResult.Clean : new XlsxSaveResult(copyWarnings.AsReadOnly());
        }

        IReadOnlySet<int> moduleSheetIndexes = new HashSet<int>();
        using var hssf = source is null
            ? new HSSFWorkbook()
            : OpenHssfWorkbook(source.Bytes, out moduleSheetIndexes);
        var moduleSheets = moduleSheetIndexes
            .Where(index => index < hssf.NumberOfSheets)
            .Select(index => (HSSFSheet)hssf.GetSheetAt(index))
            .ToList();
        // A new workbook's sheets have lists of their own; only sheets read from a file share one.
        if (source is not null)
            NpoiSharedValues.Isolate(hssf);

        var writer = new BiffWorkbookWriter(hssf, workbook, source, moduleSheets);
        writer.Write();
        warnings.AddRange(writer.Warnings);
        if (!WriteModuleSheetsAsModules(moduleSheets.Where(sheet => hssf.GetSheetIndex(sheet) >= 0)))
            throw new NotSupportedException(ModuleSheetsNotWrittenMessage);

        // Charts are put into the file after NPOI writes it, which an encrypted file does not allow.
        if (hssf.Workbook.FindFirstRecordBySid(NPOI.HSSF.Record.PasswordRecord.sid) is NPOI.HSSF.Record.PasswordRecord { Password: not 0 })
            writer.RemovePendingCharts();

        if (changedObjects.Count > 0)
            warnings.Add(UnmodeledFeatureEditsWarning(changedObjects));
        if (source is not null && writer.ChartSheetsNotWritten.Count > 0)
        {
            warnings.Add("[xls-save]: The chart on " + JoinKinds(writer.ChartSheetsNotWritten.Select(name => $"chart sheet '{name}'").ToList()) +
                         " could not be written in the Excel 97-2003 format, so the sheet is saved empty. Save as .xlsx or .xlsm to keep it.");
        }
        else if (source is null && UnwrittenObjectsWarning(workbook, writer.PendingCharts.Count + writer.PendingChartSheets.Count, writer.FormControlsWritten) is { } unwritten)
        {
            warnings.Add(unwritten);
        }

        if (source is null && workbook.HasVbaProjectPackage)
            warnings.Add(MacrosNotCarriedWarning);

        if (writer.MacrosNotWritten.Count > 0)
        {
            warnings.Add("[xls-save]: The Excel 97-2003 format could not take the macro assigned to " +
                         (writer.MacrosNotWritten.Count == 1 ? "a form control" : $"{writer.MacrosNotWritten.Count} form controls") +
                         $" ({string.Join(", ", writer.MacrosNotWritten.Distinct(StringComparer.Ordinal).Take(10))}), so clicking " +
                         (writer.MacrosNotWritten.Count == 1 ? "it" : "them") + " runs nothing. Save as .xlsm to keep the assignments.");
        }

        if (Excel95SaveWarning(workbook) is { } excel95Warning)
            warnings.Add(excel95Warning);

        // The Excel 97-2003 format has no threaded comments; Excel leaves them out of an .xls too.
        foreach (var sheet in workbook.Sheets.Where(sheet => sheet.ThreadedComments.Count > 0))
        {
            var count = sheet.ThreadedComments.Count;
            var cells = string.Join(", ", sheet.ThreadedComments.Keys.OrderBy(a => a.Row).ThenBy(a => a.Col)
                .Take(10).Select(a => a.ToA1()));
            warnings.Add($"[{sheet.Name}]: The Excel 97-2003 format has no threaded comments, so " +
                         (count == 1 ? $"the threaded comment in {cells} is" : $"{count} threaded comments ({cells}) are") +
                         " left out. Save as .xlsx to keep them.");
        }

        // Excel then calculates every formula when it opens the file, a kept one's included.
        WriteRecalculationId(hssf, workbook, writer.StoredFormulasAsValues || writer.KeptUnreadFormulas);

        byte[] written;
        byte[] sourceBytes;
        using (var buffer = new MemoryStream())
        {
            // Excel encrypts a file whose workbook structure is protected with a password, using
            // its default password, and reads the notes of such a file unencrypted as garbled text.
            // NPOI reads that encryption but writes the file plain, so it is written encrypted
            // again, as Excel writes it.
            var encrypt = hssf.Workbook.FindFirstRecordBySid(NPOI.HSSF.Record.PasswordRecord.sid) is NPOI.HSSF.Record.PasswordRecord { Password: not 0 };

            // NPOI writes only RC4 CryptoAPI encryption, not the older RC4 encryption Excel writes,
            // so the source file's own encryption is replaced. Excel reads both.
            if (hssf.Workbook.FindFirstRecordBySid(NPOI.HSSF.Record.FilePassRecord.sid) is { } filePass)
                hssf.Workbook.GetWorkbookRecordList().Remove(filePass);

            if (source is not null && hssf.Directory.HasEntry(EncryptedPropertiesStream))
                hssf.Directory.GetEntry(EncryptedPropertiesStream).Delete();

            if (encrypt)
                hssf.Workbook.GetWorkbookRecordList().Add(1, PlainPropertiesFilePass());
            var previousPassword = NPOI.HSSF.Record.Crypto.Biff8EncryptionKey.CurrentUserPassword;
            NPOI.HSSF.Record.Crypto.Biff8EncryptionKey.CurrentUserPassword = encrypt ? ExcelDefaultPassword : null;
            try
            {
                hssf.Write(buffer, leaveOpen: true);
                written = InsertChartSubstreams(buffer.ToArray(), writer.PendingCharts, writer.PendingChartSheets);

                // The file a later save starts from keeps the linked workbooks' paths as the opened
                // file has them (see RestoreExternalBookPaths).
                sourceBytes = written;
                if (writer.RebasedExternalBookPaths)
                {
                    writer.RestoreExternalBookPaths();
                    using var unrebased = new MemoryStream();
                    hssf.Write(unrebased, leaveOpen: true);
                    sourceBytes = unrebased.ToArray();
                }
            }
            finally
            {
                NPOI.HSSF.Record.Crypto.Biff8EncryptionKey.CurrentUserPassword = previousPassword;
            }
        }

        stream.Write(written);

        // The written file becomes the new source, so a later save starts from what is on disk now
        // (sheet indexes follow model order, styles keep the xf indexes chosen in this save) instead
        // of re-applying the originally opened file's sheet map.
        if (source is not null)
        {
            Sources.AddOrUpdate(
                workbook,
                new LegacyXlsSource(
                    sourceBytes,
                    workbook.Sheets.Select(sheet => sheet.Id).ToList(),
                    MergeStyleMaps(source.SourceXfIndexByStyleId, writer.XfIndexByStyleId),
                    source.UnmodeledFeatureFingerprint,
                    warnings.Count == 0 ? currentModelFingerprint : null,
                    source.NotesFingerprint,
                    source.UnreadFormulas with { SourceHoldsThem = source.UnreadFormulas.KeptIn(workbook) }));
        }

        foreach (var (model, shape) in writer.WrittenDrawingObjects)
            RememberDrawingObject(model, shape.ShapeId);

        return warnings.Count == 0 ? XlsxSaveResult.Clean : new XlsxSaveResult(warnings.AsReadOnly());
    }

    private static void RegisterSource(
        Workbook workbook,
        byte[] bytes,
        IReadOnlyList<SheetId> sheetIdsBySourceIndex,
        IReadOnlyDictionary<short, StyleId> styleCache,
        UnreadFormulaCells unreadFormulas)
    {
        var xfByStyleId = new Dictionary<StyleId, short>();
        foreach (var (xfIndex, styleId) in styleCache.OrderBy(pair => pair.Key))
            xfByStyleId.TryAdd(styleId, xfIndex);

        Sources.AddOrUpdate(
            workbook,
            new LegacyXlsSource(
                bytes,
                sheetIdsBySourceIndex,
                xfByStyleId,
                ComputeUnmodeledFeatureFingerprint(workbook),
                TryCreateModelFingerprint(workbook),
                workbook.Sheets.ToDictionary(sheet => sheet.Id, NotesFingerprint),
                unreadFormulas));
    }

    // A sheet's notes as the model has them, to tell whether they changed since the file was
    // opened: on a sheet with a chart the save keeps the notes the file has (see WriteSheet).
    private static string NotesFingerprint(Sheet sheet) =>
        string.Join("\n", sheet.Comments
            .OrderBy(pair => pair.Key.Row).ThenBy(pair => pair.Key.Col)
            .Select(pair => string.Join("\t",
                pair.Key.ToA1(),
                pair.Value,
                sheet.CommentAuthors.GetValueOrDefault(pair.Key) ?? "",
                sheet.ShownComments.Contains(pair.Key) ? "shown" : "")));

    private static string? TryCreateModelFingerprint(Workbook workbook)
    {
        var cellCount = 0;
        foreach (var sheet in workbook.Sheets)
        {
            cellCount += sheet.CellCount + sheet.StyleOnlyCellCount;
            if (cellCount > ModelFingerprintCellLimit)
                return null;
        }

        return XlsxFileAdapter.CreateSourceModelFingerprint(workbook);
    }

    /// <summary>True when the workbook was loaded through the values-only fallback reader.</summary>
    // An Excel 5.0/95 workbook is saved in the Excel 97-2003 format, without what FreeX could not
    // read from it.
    private static string? Excel95SaveWarning(Workbook workbook) =>
        Biff5Sources.TryGetValue(workbook, out var biff5)
            ? "[excel-95]: This workbook was opened from the Excel 5.0/95 format and is saved in the Excel 97-2003 format, which Excel 5.0 and 95 cannot open" +
              (Excel95LeftOut(biff5) is not { Count: > 0 } leftOut ? "." : $". It is saved without: {string.Join("; ", leftOut)}.")
            : null;

    internal static bool IsValuesOnly(Workbook workbook) => ValuesOnlyWorkbooks.TryGetValue(workbook, out _);

    private static void MarkValuesOnly(Workbook workbook) =>
        ValuesOnlyWorkbooks.AddOrUpdate(workbook, new object());

    private static Dictionary<StyleId, short> MergeStyleMaps(
        IReadOnlyDictionary<StyleId, short> previous,
        IReadOnlyDictionary<StyleId, short> written)
    {
        var merged = new Dictionary<StyleId, short>(previous);
        foreach (var (styleId, xfIndex) in written)
            merged[styleId] = xfIndex;
        return merged;
    }

    // These records are preserved from the source, not written from the model. Compare their
    // contents so edits to an existing rule or drawing also produce the warning.
    private static IReadOnlyDictionary<SheetId, string> ComputeUnmodeledFeatureFingerprint(Workbook workbook) =>
        NativeJsonAdapter.CreateLegacyUnmodeledFeatureFingerprint(workbook);

    // Compared sheet by sheet: a deleted sheet takes its conditional formats, charts and pictures
    // with it, as in Excel, so only a sheet that is still there (or a new sheet that has any) can
    // have changes the file does not hold. Returns the kinds that changed, in a fixed order.
    // A chart sheet added in FreeX (a copy of one) is written with its chart (PendingChartSheet),
    // so its chart is not a change the file cannot hold.
    private static HashSet<SheetId> NewChartSheets(Workbook workbook, IReadOnlyDictionary<SheetId, string> loaded) =>
        workbook.Sheets.Where(sheet => sheet.IsChartsheet && !loaded.ContainsKey(sheet.Id)).Select(sheet => sheet.Id).ToHashSet();

    private static List<string> ChangedUnmodeledFeatures(
        IReadOnlyDictionary<SheetId, string> loaded,
        IReadOnlyDictionary<SheetId, string> current,
        IReadOnlySet<SheetId>? writtenChartSheets = null)
    {
        var empty = KindHashes(NativeJsonAdapter.EmptyLegacyUnmodeledFeatureFingerprint);
        var changed = new List<string>();
        foreach (var (sheetId, fingerprint) in current)
        {
            var before = loaded.TryGetValue(sheetId, out var loadedFingerprint) ? KindHashes(loadedFingerprint) : empty;
            foreach (var (kind, hash) in KindHashes(fingerprint))
            {
                if (kind == "charts" && writtenChartSheets?.Contains(sheetId) == true)
                    continue;
                if (!changed.Contains(kind) && (!before.TryGetValue(kind, out var previous) || previous != hash))
                    changed.Add(kind);
            }
        }
        return KindOrder.Where(changed.Contains).ToList();
    }

    private static readonly string[] WrittenObjectKinds = ["pictures", "shapes", "text boxes"];

    // Data validations are written (LegacyXlsDataValidations), so their changes are not named.
    private const string ValidationKind = "data validations";

    private static readonly string[] KindOrder =
    [
        "pictures", "shapes", "text boxes", "charts",
        "form controls", "pivot tables", "sparklines", "embedded objects"
    ];

    private static Dictionary<string, string> KindHashes(string fingerprint) =>
        fingerprint.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .Where(part => part.Length == 2)
            .ToDictionary(part => part[0], part => part[1]);

    private static string UnmodeledFeatureEditsWarning(IReadOnlyList<string> kinds) =>
        $"[xls-save]: The {JoinKinds(kinds)} were changed in FreeX. Saving to the Excel 97-2003 format " +
        "does not write those changes yet, so the file keeps the versions it was opened with. " +
        "Save as .xlsx or .xlsm to keep them.";

    // A workbook that did not come from an .xls is written from the model, and the writer does not
    // write these kinds of objects yet: name each one with its count, so the loss is not silent.
    private static string? UnwrittenObjectsWarning(Workbook workbook, int chartsWritten, int formControlsWritten)
    {
        var counts = new (int Count, string One, string Many)[]
        {
            (workbook.Sheets.Sum(sheet => sheet.Charts.Count) - chartsWritten, "chart", "charts"),
            (workbook.Sheets.Sum(sheet => sheet.FormControls.Count) - formControlsWritten, "form control", "form controls"),
            (workbook.Sheets.Sum(sheet => sheet.PivotTables.Count), "pivot table", "pivot tables"),
            (workbook.Sheets.Sum(sheet => sheet.Sparklines.Count), "sparkline", "sparklines"),
            (workbook.Sheets.Sum(sheet => sheet.OleObjects.Count), "embedded object", "embedded objects"),
        };
        var parts = counts.Where(kind => kind.Count > 0)
            .Select(kind => kind.Count.ToString(CultureInfo.InvariantCulture) + " " + (kind.Count == 1 ? kind.One : kind.Many))
            .ToList();
        if (parts.Count == 0)
            return null;
        var those = counts.Sum(kind => kind.Count) == 1 ? "it was" : "they were";
        // Excel drops sparklines from an .xls too; the others it keeps.
        var sparklines = workbook.Sheets.Any(sheet => sheet.Sparklines.Count > 0) ? " The format has no sparklines." : "";
        return $"[xls-save]: Saving to the Excel 97-2003 format does not write this workbook's {JoinKinds(parts)} yet, " +
            $"so {those} left out.{sparklines} Save as .xlsx or .xlsm to keep them.";
    }

    private static string JoinKinds(IReadOnlyList<string> kinds) =>
        kinds.Count switch
        {
            1 => kinds[0],
            2 => kinds[0] + " and " + kinds[1],
            _ => string.Join(", ", kinds.Take(kinds.Count - 1)) + " and " + kinds[^1]
        };

    private sealed partial class BiffWorkbookWriter
    {
        private readonly HSSFWorkbook _hssf;
        private readonly Workbook _workbook;
        private readonly LegacyXlsSource? _source;
        private readonly Dictionary<StyleId, short> _xfIndexByStyleId = new();
        private readonly Dictionary<string, short> _paletteIndexByColor = new(StringComparer.Ordinal);
        private Stack<short>? _freePaletteSlots;
        private int _cellsOutsideGrid;
        private int _breaksOutsideGrid;
        private int _breaksOverLimit;
        private int _formulasStoredAsValues;

        /// <summary>True when a formula .xls cannot hold was written as its value.</summary>
        public bool StoredFormulasAsValues => _formulasStoredAsValues > 0;

        // A kept formula's cached value is the one the file had: FreeX cannot calculate it again
        // after an edit to a cell it uses.
        public bool KeptUnreadFormulas { get; private set; }
        private int _textTruncated;
        private int _stylesOverLimit;
        private int _runFontsOverLimit;
        private int _tablesNotSaved;
        private int _dataTablesNotSaved;
        private int _validationsOnOtherSheets;
        private int _validationsNotSaved;
        private int _validationTextsShortened;
        private int _cachedLinkValuesNotSaved;
        private IReadOnlyDictionary<SheetId, string>? _currentFeatureFingerprint;
        private readonly HashSet<uint> _tableIds = [];
        private int _tableFiltersDropped;
        private int _sheetFiltersDropped;

        // Rich text (formatting runs inside one cell) of the sheet being written, captured before
        // its cells are cleared. FreeX does not model runs, so a cell whose text is unchanged gets
        // its original runs back instead of being flattened to plain text.
        private Dictionary<(int Row, int Col), HSSFRichTextString> _sourceRichText = new();

        public BiffWorkbookWriter(HSSFWorkbook hssf, Workbook workbook, LegacyXlsSource? source, IReadOnlyCollection<HSSFSheet>? moduleSheets = null)
        {
            _hssf = hssf;
            _workbook = workbook;
            _source = source;
            _moduleSheets = moduleSheets ?? [];
        }

        // Excel 5 modules kept from the file. They have no cells, layout or protection of their
        // own to write, so the writer leaves their records as they are.
        private readonly IReadOnlyCollection<HSSFSheet> _moduleSheets;

        private bool IsModule(ISheet target) => _moduleSheets.Count > 0 && _moduleSheets.Contains(target);

        public List<string> Warnings { get; } = [];

        public IReadOnlyDictionary<StyleId, short> XfIndexByStyleId => _xfIndexByStyleId;

        public void Write()
        {
            if (_source is not null)
                LegacyXlsDataTables.RemoveForSave(_hssf);
            var targetSheets = ReconcileSheets();
            if (_source is null)
                ApplyDefaultFont();

            LinkExternalWorkbooks();

            // Names first: cell formulas are parsed as they are written, and a formula that uses a
            // name the file does not have yet was saved empty.
            WriteDefinedNames();
            WritePrintNames();
            for (var index = 0; index < targetSheets.Count; index++)
            {
                // A chart sheet from the file is written back as the file has it: it has no cells,
                // and its chart is not written from the model yet. An Excel 5 module likewise.
                if (IsModule(targetSheets[index]) || IsHssfChartSheet(targetSheets[index]))
                    continue;
                WriteSheet(_workbook.Sheets[index], (HSSFSheet)targetSheets[index]);
                WriteCharts(_workbook.Sheets[index], (HSSFSheet)targetSheets[index]);
                WriteDataValidations(_workbook.Sheets[index], (HSSFSheet)targetSheets[index], index);
                WriteConditionalFormats(_workbook.Sheets[index], (HSSFSheet)targetSheets[index], index);
                WriteAutoFilter(_workbook.Sheets[index], (HSSFSheet)targetSheets[index], index);
            }

            if (_tableIds.Count > 0)
            {
                foreach (var target in targetSheets)
                    LegacyXlsStructuredTables.SetNextId((HSSFSheet)target, _tableIds.Max() + 1);
            }

            RemoveDeletedNames();
            ClearUndefinedFunctionFlags();
            WriteExternalBookPaths();
            RebaseExternalBookPaths();
            WriteWorkbookProtection();
            for (var index = 0; index < targetSheets.Count; index++)
            {
                if (IsModule(targetSheets[index]) || IsHssfChartSheet(targetSheets[index]))
                    continue;
                WriteSheetProtection(_workbook.Sheets[index], (HSSFSheet)targetSheets[index]);
                WriteTabColor(_workbook.Sheets[index], (HSSFSheet)targetSheets[index]);
                WriteAllowEditRanges(_workbook.Sheets[index], (HSSFSheet)targetSheets[index]);
                WriteProtectionOptions(_workbook.Sheets[index], (HSSFSheet)targetSheets[index]);
            }

            WriteWorkbookWindow();
            WriteCalculationOptions();
            WriteWorkbookView();
            WriteFileSharing();
            PlacePalette();
            CollectWarnings();
        }

        // Makes the BIFF workbook's sheet list match the model: drops sheets deleted in FreeX, adds
        // new ones, and applies order, names and visibility. Kept sheets keep their records, so
        // their charts, comments and VBA code-name links survive.
        private List<ISheet> ReconcileSheets()
        {
            var modelSheets = _workbook.Sheets;
            var sourceIndexById = new Dictionary<SheetId, int>();
            if (_source is not null)
            {
                for (var index = 0; index < _source.SheetIdsBySourceIndex.Count && index < _hssf.NumberOfSheets; index++)
                    sourceIndexById[_source.SheetIdsBySourceIndex[index]] = index;
            }

            var keptSourceIndexes = modelSheets
                .Where(sheet => sourceIndexById.ContainsKey(sheet.Id))
                .Select(sheet => sourceIndexById[sheet.Id])
                .ToHashSet();

            for (var index = _hssf.NumberOfSheets - 1; index >= 0; index--)
            {
                if (!keptSourceIndexes.Contains(index))
                {
                    // Excel deletes the names local to a deleted sheet (its filter range, print area
                    // and titles, and the user's names of that sheet); left as they are they would
                    // lose their sheet and show in the file at #REF!. Removing a NAME record shifts
                    // the index of every later name, which the conditional formats, validations and
                    // charts kept from the file refer to names by, so only a name with no name after
                    // it is removed. One with names after it keeps its place as a hidden name no
                    // formula uses, under a name of its own so that it clashes with no other.
                    for (var nameIndex = _hssf.NumberOfNames - 1; nameIndex >= 0; nameIndex--)
                    {
                        if (_hssf.GetNameAt(nameIndex).SheetIndex != index)
                            continue;
                        if (nameIndex == _hssf.NumberOfNames - 1)
                        {
                            _hssf.RemoveName(nameIndex);
                            continue;
                        }

                        _hssf.GetNameAt(nameIndex).RefersToFormula = "#NAME?";
                        var record = _hssf.Workbook.GetNameRecord(nameIndex);
                        record.OptionFlag = (short)((record.OptionFlag & ~0x20) | 0x01); // not built in; hidden
                        record.NameText = UnusedNameText();
                    }

                    _hssf.RemoveSheetAt(index);
                }
            }

            // Place holders left by earlier saves go once no name follows them, so that deleting
            // sheets save after save does not pile them up.
            while (_hssf.NumberOfNames > 0 &&
                _hssf.Workbook.GetNameRecord(_hssf.NumberOfNames - 1) is { IsHiddenName: true } last &&
                last.NameText?.StartsWith(RemovedNamePrefix, StringComparison.Ordinal) == true)
            {
                _hssf.RemoveName(_hssf.NumberOfNames - 1);
            }

            // Give every remaining sheet a temporary unique name so renames that swap names, and
            // new sheets that reuse a deleted sheet's name, never collide midway. BIFF formulas
            // refer to sheets by index, not by name, so this does not disturb them.
            var sheetBySourceIndex = new Dictionary<int, ISheet>();
            var survivingSourceIndexes = keptSourceIndexes.OrderBy(index => index).ToList();
            for (var position = 0; position < survivingSourceIndexes.Count; position++)
            {
                var sheet = _hssf.GetSheetAt(position);
                _hssf.SetSheetName(position, TemporarySheetName(position));
                sheetBySourceIndex[survivingSourceIndexes[position]] = sheet;
            }

            var ordered = new List<ISheet>(modelSheets.Count);
            for (var index = 0; index < modelSheets.Count; index++)
            {
                var modelSheet = modelSheets[index];
                ordered.Add(sourceIndexById.TryGetValue(modelSheet.Id, out var sourceIndex) && sheetBySourceIndex.TryGetValue(sourceIndex, out var kept)
                    ? kept
                    : _hssf.CreateSheet(TemporarySheetName(survivingSourceIndexes.Count + index)));
            }

            for (var index = 0; index < ordered.Count; index++)
                _hssf.SetSheetOrder(ordered[index].SheetName, index);

            for (var index = 0; index < modelSheets.Count; index++)
            {
                var modelSheet = modelSheets[index];
                _hssf.SetSheetName(index, ToBiffSheetName(modelSheet.Name, index));
                _hssf.SetSheetVisibility(index, modelSheet.IsVeryHidden
                    ? SheetVisibility.VeryHidden
                    : modelSheet.IsHidden ? SheetVisibility.Hidden : SheetVisibility.Visible);
            }

            return Enumerable.Range(0, modelSheets.Count).Select(_hssf.GetSheetAt).ToList();
        }

        private static string TemporarySheetName(int index) => $"~fxtmp{index}";

        private static string ToBiffSheetName(string name, int index)
        {
            var trimmed = string.IsNullOrWhiteSpace(name) ? $"Sheet{index + 1}" : name;
            return trimmed.Length > 31 ? trimmed[..31] : trimmed;
        }

        // The workbook's Protect Workbook state, which an opened file used to keep from the source
        // whatever was protected, changed or unprotected in FreeX.
        private void WriteWorkbookProtection()
        {
            var records = _hssf.Workbook;
            var lockWindows = IsWindowsLocked(_workbook);
            var password = (_workbook.IsStructureProtected || lockWindows)
                ? LegacyPasswordVerifier(_workbook.StructureProtectionPassword, "The workbook")
                : 0;

            if (records.FindFirstRecordBySid(NPOI.HSSF.Record.ProtectRecord.sid) is NPOI.HSSF.Record.ProtectRecord protect)
                protect.Protect = _workbook.IsStructureProtected;
            if (records.FindFirstRecordBySid(NPOI.HSSF.Record.WindowProtectRecord.sid) is NPOI.HSSF.Record.WindowProtectRecord windows)
                windows.Protect = lockWindows;
            if (records.FindFirstRecordBySid(NPOI.HSSF.Record.PasswordRecord.sid) is NPOI.HSSF.Record.PasswordRecord passwordRecord)
                passwordRecord.Password = password;
        }

        // The sheet's Protect Sheet state. Only a sheet whose protection differs from its source
        // records is rewritten, so the records of an unchanged sheet stay as the file had them.
        private void WriteSheetProtection(Sheet sheet, HSSFSheet target)
        {
            var block = target.Sheet.ProtectionBlock;
            var protectObjects = sheet.IsProtected && !sheet.ProtectionPermissions.Contains(SheetProtectionPermission.EditObjects);
            var protectScenarios = sheet.IsProtected && !sheet.ProtectionPermissions.Contains(SheetProtectionPermission.EditScenarios);
            var password = sheet.IsProtected ? LegacyPasswordVerifier(sheet.ProtectionPassword, $"[{sheet.Name}]: The sheet") : 0;
            var current = block.IsSheetProtected || block.IsObjectProtected || block.IsScenarioProtected;
            if (current == sheet.IsProtected &&
                (!sheet.IsProtected ||
                 (block.IsSheetProtected && block.IsObjectProtected == protectObjects &&
                  block.IsScenarioProtected == protectScenarios && (block.PasswordHash & 0xFFFF) == password)))
            {
                return;
            }

            // NPOI turns object and scenario protection on but never off, so the block is cleared first.
            block.ProtectSheet(null, false, false);
            if (!sheet.IsProtected)
                return;

            block.ProtectSheet("", protectObjects, protectScenarios);
            block.GetPasswordRecord().Password = password;
        }

        // The 16-bit verifier .xls keeps for a password. A password the model holds only as a modern
        // (ISO 29500) hash has no such verifier, so the protection is written without it, with a warning.
        private int LegacyPasswordVerifier(string? stored, string owner)
        {
            if (string.IsNullOrEmpty(stored))
                return 0;

            if (ProtectionPasswordHelper.IsLegacyPasswordHash(stored))
                return int.Parse(stored, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

            Warnings.Add($"{owner}'s protection password could not be saved in the Excel 97-2003 format, so it is protected without a password.");
            return 0;
        }

        private static bool IsWindowsLocked(Workbook workbook)
        {
            var raw = workbook.ProtectionMetadata?.Get("workbookProtection");
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            try
            {
                var value = System.Xml.Linq.XElement.Parse(raw).Attribute("lockWindows")?.Value;
                return value is "1" or "true";
            }
            catch (System.Xml.XmlException)
            {
                return false;
            }
        }

        private void WriteWorkbookView()
        {
            if (_hssf.NumberOfSheets == 0)
                return;

            var active = _workbook.ActiveSheetIndex is int index && index >= 0 && index < _hssf.NumberOfSheets ? index : 0;
            for (var sheetIndex = 0; sheetIndex < _hssf.NumberOfSheets; sheetIndex++)
                _hssf.GetSheetAt(sheetIndex).IsSelected = sheetIndex == active;
            _hssf.SetActiveSheet(active);
            if (_hssf.FirstVisibleTab > active)
                _hssf.FirstVisibleTab = active;
        }

        // Writes the model's defined names, workbook and sheet scoped, ranges and formulas. A name
        // added in FreeX is created; one whose target changed (a range moved by an insert, a name
        // over deleted cells turned into #REF!) gets its new target. A name FreeX does not load
        // (built-in, reserved, a function name) is left alone. A name deleted in FreeX is hidden
        // and pointed at #NAME?: removing its NAME record would shift, or for the last one leave
        // dangling, the indexes the formulas kept from the file refer to names by. Excel's Name
        // Manager does not list a hidden name and FreeX does not load one at #NAME?, so it is gone
        // from both, and a formula that used it shows #NAME?, as after a delete in Excel.
        private void WriteDefinedNames()
        {
            var existing = new Dictionary<(string Name, int Sheet), IName>(DefinedNameKeyComparer.Instance);
            for (var index = 0; index < _hssf.NumberOfNames; index++)
            {
                var name = _hssf.GetNameAt(index);
                if (name is not null && !string.IsNullOrEmpty(name.NameName))
                    existing.TryAdd((name.NameName, ScopeIndex(name.SheetIndex)), name);
            }

            var pending = new List<Func<string?>>();
            foreach (var (name, range) in _workbook.NamedRanges)
                pending.Add(() => WriteDefinedName(existing, name, -1, range, null));
            foreach (var ((name, sheetId), range) in _workbook.ScopedNamedRanges)
                pending.Add(() => WriteDefinedName(existing, name, SheetIndexOf(sheetId), range, null));
            foreach (var (name, formula) in _workbook.NamedFormulas)
                pending.Add(() => WriteDefinedName(existing, name, -1, null, formula));
            foreach (var ((name, sheetId), formula) in _workbook.ScopedNamedFormulas)
                pending.Add(() => WriteDefinedName(existing, name, SheetIndexOf(sheetId), null, formula));

            // A name's formula can use a name written after it (Total = Subtotal*2), which the
            // formula parser only accepts once that name exists: write what fails again while
            // each round writes more.
            var warnings = new List<string>();
            while (pending.Count > 0)
            {
                var failed = new List<Func<string?>>();
                warnings.Clear();
                foreach (var write in pending)
                {
                    if (write() is { } warning)
                    {
                        failed.Add(write);
                        warnings.Add(warning);
                    }
                }
                if (failed.Count == pending.Count)
                    break;
                pending = failed;
            }
            Warnings.AddRange(warnings);
        }

        private NPOI.HSSF.Record.NameRecord? FindNameRecord(IName name)
        {
            for (var index = 0; index < _hssf.NumberOfNames; index++)
            {
                if (ReferenceEquals(_hssf.GetNameAt(index), name))
                    return _hssf.Workbook.GetNameRecord(index);
            }

            return null;
        }

        // After the cells: a formula FreeX writes that still uses the name is written against it.
        private void RemoveDeletedNames()
        {
            if (_source is null)
                return;

            var existing = new Dictionary<(string Name, int Sheet), IName>(DefinedNameKeyComparer.Instance);
            for (var index = 0; index < _hssf.NumberOfNames; index++)
            {
                if (_hssf.GetNameAt(index) is { } name && !string.IsNullOrEmpty(name.NameName))
                    existing.TryAdd((name.NameName, ScopeIndex(name.SheetIndex)), name);
            }

            var kept = new HashSet<(string Name, int Sheet)>(DefinedNameKeyComparer.Instance);
            foreach (var name in _workbook.NamedRanges.Keys)
                kept.Add((name, -1));
            foreach (var (name, sheetId) in _workbook.ScopedNamedRanges.Keys)
                kept.Add((name, SheetIndexOf(sheetId)));
            foreach (var name in _workbook.NamedFormulas.Keys)
                kept.Add((name, -1));
            foreach (var (name, sheetId) in _workbook.ScopedNamedFormulas.Keys)
                kept.Add((name, SheetIndexOf(sheetId)));

            for (var index = _hssf.NumberOfNames - 1; index >= 0; index--)
            {
                if (_hssf.GetNameAt(index) is not { } name ||
                    !existing.TryGetValue((name.NameName, ScopeIndex(name.SheetIndex)), out var original) ||
                    !ReferenceEquals(original, name) ||
                    kept.Contains((name.NameName, ScopeIndex(name.SheetIndex))) ||
                    !LegacyXlsFileAdapter.IsLoadedDefinedName(_workbook, name))
                {
                    continue;
                }

                name.RefersToFormula = "#NAME?";
                _hssf.Workbook.GetNameRecord(index).IsHiddenName = true;
            }
        }

        // Writes one name; returns the warning when it could not be written, null otherwise.
        private string? WriteDefinedName(
            Dictionary<(string Name, int Sheet), IName> existing, string name, int scope, GridRange? range, string? formula)
        {
            if (IsExcelReservedDefinedName(name) || scope < -1)
                return null;

            // Function names made for a formula that cannot be written are removed with it.
            var namesBeforeFormula = _hssf.NumberOfNames;
            string refersTo;
            if (range is { } target)
            {
                var sheet = _workbook.GetSheet(target.Start.Sheet);
                if (sheet is null || target.End.Row > BiffMaxRows || target.End.Col > BiffMaxColumns)
                    return null;
                refersTo = $"{QuoteSheetName(sheet.Name)}!{ToAbsoluteA1(target)}";
            }
            else
            {
                refersTo = ToBiffFormula(formula ?? "").Trim();
                if (refersTo.Length == 0)
                    return null;
            }

            if (existing.TryGetValue((name, scope), out var definedName))
            {
                if (definedName.IsFunctionName || IsUnchanged(definedName, range, refersTo))
                    return null;
                var previous = definedName.RefersToFormula;
                var namesBefore = namesBeforeFormula;
                try
                {
                    definedName.RefersToFormula = refersTo;
                    ExcelNamedCallArguments.UseReferenceClass(NameRecordField.GetValue(definedName) as NPOI.HSSF.Record.NameRecord);
                    // A name deleted in an earlier FreeX save and defined again is shown again.
                    if (FindNameRecord(definedName) is { IsHiddenName: true } record &&
                        string.Equals(NormalizeFormula(previous ?? "").Trim(), "#NAME?", StringComparison.Ordinal))
                    {
                        record.IsHiddenName = false;
                    }
                }
                catch (Exception exception) when (IsNameWriteFailure(exception))
                {
                    RemoveNamesFrom(namesBefore);
                    definedName.RefersToFormula = previous;
                    return $"[names]: The defined name \"{name}\" could not be updated in the Excel 97-2003 format.";
                }
                return null;
            }

            var countBefore = namesBeforeFormula;
            try
            {
                var created = _hssf.CreateName();
                if (scope >= 0)
                    created.SheetIndex = scope;
                created.NameName = name;
                created.RefersToFormula = refersTo;
                ExcelNamedCallArguments.UseReferenceClass(NameRecordField.GetValue(created) as NPOI.HSSF.Record.NameRecord);
            }
            catch (Exception exception) when (IsNameWriteFailure(exception))
            {
                RemoveNamesFrom(countBefore);
                return $"[names]: The defined name \"{name}\" could not be written to the Excel 97-2003 format.";
            }
            return null;
        }

        // A sheet whose rules are as the file has them keeps its records; see LegacyXlsDataValidations.
        private void WriteDataValidations(Sheet sheet, HSSFSheet target, int index)
        {
            if (_source is not null && ValidationsAsLoaded(sheet.Id))
                return;
            var (otherSheet, notSaved, shortened) = LegacyXlsDataValidations.Write(_hssf, index, sheet, target, ToBiffFormula);
            _validationsOnOtherSheets += otherSheet;
            _validationsNotSaved += notSaved;
            _validationTextsShortened += shortened;
        }

        private bool ValidationsAsLoaded(SheetId sheetId)
        {
            _currentFeatureFingerprint ??= ComputeUnmodeledFeatureFingerprint(_workbook);
            return _source!.UnmodeledFeatureFingerprint.TryGetValue(sheetId, out var loaded) &&
                   _currentFeatureFingerprint.TryGetValue(sheetId, out var current) &&
                   KindHashes(loaded).GetValueOrDefault(ValidationKind) == KindHashes(current).GetValueOrDefault(ValidationKind);
        }

        // The sheet AutoFilter: its range was never written, and its criteria were neither read nor
        // written, so a filter made in FreeX, or an .xlsx filter saved as .xls, was lost, and a
        // filter removed in FreeX came back.
        private void WriteAutoFilter(Sheet sheet, HSSFSheet target, int index)
        {
            try
            {
                Warnings.AddRange(LegacyXlsAutoFilters.Write(sheet, _hssf, target, index, BiffMaxRows, BiffMaxColumns));
                if (sheet.AutoFilter is null)
                    ClearBuiltInNames(index, IsAutoFilterDefinedName);
            }
            catch (Exception exception) when (IsNameWriteFailure(exception))
            {
                Warnings.Add($"[{sheet.Name}]: The filter could not be written to the Excel 97-2003 format.");
            }
        }

        // Print areas and print titles are the built-in Print_Area and Print_Titles names. They
        // were never written, so an insert above them, or setting them in FreeX, was lost. A sheet
        // whose areas and titles are as the file has them keeps its records untouched.
        private void WritePrintNames()
        {
            for (var index = 0; index < _workbook.Sheets.Count && index < _hssf.NumberOfSheets; index++)
            {
                var sheet = _workbook.Sheets[index];
                var target = _hssf.GetSheetAt(index);
                try
                {
                    WritePrintArea(sheet, index);
                    WritePrintTitles(sheet, target, index);
                }
                catch (Exception exception) when (IsNameWriteFailure(exception))
                {
                    Warnings.Add($"[{sheet.Name}]: The print area or print titles could not be written to the Excel 97-2003 format.");
                }
            }
        }

        private void WritePrintArea(Sheet sheet, int index)
        {
            var areas = sheet.PrintAreas
                .Where(area => area.End.Row <= BiffMaxRows && area.End.Col <= BiffMaxColumns)
                .ToList();
            var current = new List<GridRange>();
            if (_hssf.GetPrintArea(index) is { Length: > 0 } text)
            {
                foreach (var reference in SplitFormulaReferences(NormalizeFormula(text)))
                {
                    if (TryParseNamedRangeRefersTo(_workbook, reference, out var area))
                        current.Add(area);
                }
            }

            if (current.SequenceEqual(areas))
                return;
            if (areas.Count == 0)
                ClearBuiltInNames(index, IsPrintAreaDefinedName);
            else
                _hssf.SetPrintArea(index, string.Join(",", areas.Select(ToAbsoluteA1)));
        }

        private void WritePrintTitles(Sheet sheet, ISheet target, int index)
        {
            var rows = sheet.PrintTitleRows is { } r && r.End <= BiffMaxRows ? r : (WorksheetRepeatRange?)null;
            var columns = sheet.PrintTitleColumns is { } c && c.End <= BiffMaxColumns ? c : (WorksheetRepeatRange?)null;
            var currentRows = target.RepeatingRows is { } cr ? new WorksheetRepeatRange((uint)cr.FirstRow + 1, (uint)cr.LastRow + 1) : (WorksheetRepeatRange?)null;
            var currentColumns = target.RepeatingColumns is { } cc ? new WorksheetRepeatRange((uint)cc.FirstColumn + 1, (uint)cc.LastColumn + 1) : (WorksheetRepeatRange?)null;
            if (rows == currentRows && columns == currentColumns)
                return;

            if (rows is null && columns is null)
            {
                ClearBuiltInNames(index, IsPrintTitlesDefinedName);
                return;
            }

            // NPOI's setters write rows as $A$1:$IV$1 and, setting both, add a second
            // Print_Titles record. Make sure the sheet has one, then write it as Excel does:
            // columns, then rows.
            var titles = BuiltInNames(index, IsPrintTitlesDefinedName);
            if (titles.Count == 0)
            {
                target.RepeatingRows = new CellRangeAddress(0, 0, -1, -1);
                titles = BuiltInNames(index, IsPrintTitlesDefinedName);
            }
            if (titles.Count == 0)
                throw new InvalidOperationException("No Print_Titles record.");

            var sheetName = QuoteSheetName(sheet.Name);
            var parts = new List<string>();
            if (columns is { } col)
                parts.Add($"{sheetName}!${ColumnLetters(col.Start)}:${ColumnLetters(col.End)}");
            if (rows is { } row)
                parts.Add($"{sheetName}!${row.Start}:${row.End}");
            titles[0].RefersToFormula = string.Join(",", parts);
        }

        private List<IName> BuiltInNames(int sheetIndex, Func<string?, bool> isName)
        {
            var names = new List<IName>();
            for (var nameIndex = 0; nameIndex < _hssf.NumberOfNames; nameIndex++)
            {
                if (_hssf.GetNameAt(nameIndex) is { } name && name.SheetIndex == sheetIndex && isName(name.NameName))
                    names.Add(name);
            }
            return names;
        }

        // Clears a sheet's Print_Area or Print_Titles. NPOI's RemovePrintArea and null title
        // setters leave records behind. Removing a NAME record would shift every later name's
        // index, which the cell formulas, conditional formats, validations and charts kept from the
        // file refer to names by, so only a record with no name after it is removed. One with
        // names after it stays where it is, pointing at #REF!, which Excel reads as no print area
        // or titles.
        private void ClearBuiltInNames(int sheetIndex, Func<string?, bool> isName)
        {
            for (var nameIndex = _hssf.NumberOfNames - 1; nameIndex >= 0; nameIndex--)
            {
                if (_hssf.GetNameAt(nameIndex) is not { } name || name.SheetIndex != sheetIndex || !isName(name.NameName))
                    continue;
                if (nameIndex == _hssf.NumberOfNames - 1)
                    _hssf.RemoveName(nameIndex);
                else
                    name.RefersToFormula = "#NAME?";
            }
        }

        private const string RemovedNamePrefix = "_FreeXRemoved";

        // A name no NAME record uses, for a record kept only to hold its place in the table.
        private string UnusedNameText()
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < _hssf.NumberOfNames; index++)
                used.Add(_hssf.Workbook.GetNameRecord(index).NameText ?? "");
            for (var number = 1; ; number++)
            {
                var text = RemovedNamePrefix + number.ToString(CultureInfo.InvariantCulture);
                if (!used.Contains(text))
                    return text;
            }
        }

        // Removes the NAME records added since the count was taken: a name that failed to write
        // (and any function names its formula added, as LET does) is taken out again. They are the
        // last records, so no other name moves.
        private void RemoveNamesFrom(int count)
        {
            for (var nameIndex = _hssf.NumberOfNames - 1; nameIndex >= count; nameIndex--)
                _hssf.RemoveName(nameIndex);
        }

        private static string ColumnLetters(uint column) => CellReference.ConvertNumToColString((int)column - 1);

        // A name keeps its record when the model still has what the file had: the same range, or
        // the same formula text as the loader read it.
        private bool IsUnchanged(IName definedName, GridRange? range, string refersTo) =>
            range is { } target
                ? TryParseNamedRangeRefersTo(_workbook, definedName.RefersToFormula, out var current) && current == target
                : string.Equals(NormalizeFormula(definedName.RefersToFormula ?? "").Trim(), refersTo, StringComparison.Ordinal);

        private static bool IsNameWriteFailure(Exception exception) =>
            exception is ArgumentException or InvalidOperationException or NPOI.SS.Formula.FormulaParseException
                // NPOI's link table throws this for a name in a linked workbook ([1]!Total), which a
                // workbook name cannot be written with.
                or NPOI.Util.RuntimeException
            || IsNpoiNullReference(exception);

        private int SheetIndexOf(SheetId sheetId)
        {
            for (var index = 0; index < _workbook.Sheets.Count; index++)
            {
                if (_workbook.Sheets[index].Id == sheetId)
                    return index;
            }
            return -2;
        }

        private static int ScopeIndex(int sheetIndex) => sheetIndex < 0 ? -1 : sheetIndex;

        private sealed class DefinedNameKeyComparer : IEqualityComparer<(string Name, int Sheet)>
        {
            public static readonly DefinedNameKeyComparer Instance = new();

            public bool Equals((string Name, int Sheet) x, (string Name, int Sheet) y) =>
                x.Sheet == y.Sheet && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

            public int GetHashCode((string Name, int Sheet) key) =>
                HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(key.Name), key.Sheet);
        }

        private static string QuoteSheetName(string name) =>
            name.All(character => char.IsLetterOrDigit(character) || character == '_') && !char.IsDigit(name[0])
                ? name
                : $"'{name.Replace("'", "''", StringComparison.Ordinal)}'";

        private static string ToAbsoluteA1(GridRange range)
        {
            var start = new CellReference((int)range.Start.Row - 1, (int)range.Start.Col - 1, true, true).FormatAsString();
            var end = new CellReference((int)range.End.Row - 1, (int)range.End.Col - 1, true, true).FormatAsString();
            return start == end ? start : $"{start}:{end}";
        }

        private void WriteSheet(Sheet modelSheet, HSSFSheet target)
        {
            _sourceRichText = CaptureRichText(target);
            // On a sheet with an embedded chart the drawing, notes included, is written as the file
            // has it: NPOI cannot rewrite such a drawing without breaking the file (see
            // HasEmbeddedChartStream). Changed notes are named instead.
            var drawingKept = HasEmbeddedChartStream(target);
            var annotations = CaptureLegacyAnnotations(target, drawingKept);
            _sourceRowHeights = CaptureRowHeights(target);
            _sourceUnreadFormulas = CaptureUnreadFormulas(modelSheet);
            ClearCellsAndRows(target);
            ReplaceMergedRegions(modelSheet, target);
            var (outsideGrid, overLimit) = ReplacePageBreaks(modelSheet, target);
            _breaksOutsideGrid += outsideGrid;
            _breaksOverLimit += overLimit;
            WritePageSetup(modelSheet, target);
            WriteColumns(modelSheet, target);
            WriteRows(modelSheet, target);
            WriteStyleOnlyCells(modelSheet, target);
            WriteCells(modelSheet, target);
            _dataTablesNotSaved += LegacyXlsDataTables.Write(modelSheet, target, ToBiffSerial);
            WriteLegacyAnnotations(modelSheet, target, annotations, Warnings, CommentString);
            WriteDrawingObjects(modelSheet, target, drawingKept);
            // The controls of an .xls are kept as the file has them; others are written here.
            if (_source is null)
                WriteFormControls(modelSheet, target);
            if (drawingKept &&
                (_source?.NotesFingerprint.TryGetValue(modelSheet.Id, out var loadedNotes) != true ||
                 loadedNotes != NotesFingerprint(modelSheet)))
            {
                Warnings.Add($"[xls-save]: The notes on sheet '{modelSheet.Name}' were changed in FreeX. " +
                             "The sheet has a chart, and saving to the Excel 97-2003 format does not yet " +
                             "change the notes of such a sheet, so the file keeps the notes it was opened " +
                             "with. Save as .xlsx or .xlsm to keep the changes.");
            }
            WriteSheetView(modelSheet, target);
            _tablesNotSaved += LegacyXlsStructuredTables.Write(_workbook, modelSheet, target, _tableIds, out var filtersDropped);
            _tableFiltersDropped += filtersDropped;
            if (HasUnsavedSheetFilter(modelSheet, target))
                _sheetFiltersDropped++;
        }

        private static Dictionary<(int Row, int Col), HSSFRichTextString> CaptureRichText(HSSFSheet target)
        {
            var richText = new Dictionary<(int Row, int Col), HSSFRichTextString>();
            for (var rowIndex = target.FirstRowNum; rowIndex <= target.LastRowNum; rowIndex++)
            {
                if (target.GetRow(rowIndex) is not { } row)
                    continue;
                foreach (var cell in row.Cells)
                {
                    if (cell.CellType == CellType.String &&
                        cell.RichStringCellValue is HSSFRichTextString { NumFormattingRuns: > 0 } rich)
                    {
                        richText[(rowIndex, cell.ColumnIndex)] = rich;
                    }
                }
            }

            return richText;
        }

        // The file's own row heights, in points, before the rows are cleared: a height the model
        // still has, to the pixel, is written back as the file had it.
        private Dictionary<uint, float> _sourceRowHeights = [];

        private Dictionary<(uint Row, uint Col), (NPOI.SS.Formula.PTG.Ptg[] Tokens, ScalarValue Value)> _sourceUnreadFormulas = [];

        // The formulas FreeX could not read when the file was opened (see UnreadFormulaCells), for
        // the cells on this sheet, while nothing could have moved what they refer to.
        private Dictionary<(uint Row, uint Col), (NPOI.SS.Formula.PTG.Ptg[] Tokens, ScalarValue Value)> CaptureUnreadFormulas(
            Sheet modelSheet)
        {
            var kept = new Dictionary<(uint Row, uint Col), (NPOI.SS.Formula.PTG.Ptg[] Tokens, ScalarValue Value)>();
            if (_source is null ||
                !_source.UnreadFormulas.BySheet.TryGetValue(modelSheet.Id, out var cells) ||
                !KeepsUnreadFormulas())
                return kept;

            // The tokens are those the file had when it was opened: a save that wrote values in their
            // place (say, before an undo) does not lose them for the next one.
            foreach (var ((row, col), unread) in cells)
                kept[(row, col)] = (unread.Tokens, unread.Value);

            return kept;
        }

        private bool? _keepsUnreadFormulas;

        // A kept formula's references are the file's own row and column positions (and sheet
        // indexes), and nothing adjusts them. So it is written only while the workbook's sheets are
        // the file's own in its order, and every edit since the file was opened that could have
        // inserted, deleted, moved or sorted cells, on any sheet, has been undone. Plain cell
        // edits (values, formulas, clearing, formats) leave the cells where they were.
        private bool KeepsUnreadFormulas() => _keepsUnreadFormulas ??=
            _source is not null && _source.UnreadFormulas.KeptIn(_workbook);

        // Writes the cell's formula as the opened file had it, when FreeX could not read it and the
        // cell still holds the value it showed then.
        private bool TryWriteUnreadFormula(ICell cell, uint row, uint col, Cell modelCell)
        {
            if (modelCell.HasFormula ||
                !_sourceUnreadFormulas.TryGetValue((row, col), out var kept) ||
                !Equals(kept.Value, modelCell.Value))
                return false;
            try
            {
                cell.SetCellFormula("0");
                if (((HSSFCell)cell).CellValueRecord is not NPOI.HSSF.Record.Aggregates.FormulaRecordAggregate formula)
                    return false;
                formula.SetParsedExpression(kept.Tokens);
            }
            catch (Exception exception) when (IsFormulaWriteFailure(exception))
            {
                cell.SetBlank();
                return false;
            }

            WriteCachedFormulaValue(cell, modelCell.Value);
            KeptUnreadFormulas = true;
            return true;
        }

        private static Dictionary<uint, float> CaptureRowHeights(HSSFSheet target)
        {
            var heights = new Dictionary<uint, float>();
            for (var rowIndex = target.FirstRowNum; rowIndex <= target.LastRowNum; rowIndex++)
            {
                if (target.GetRow(rowIndex) is { } row)
                    heights[(uint)rowIndex + 1] = row.HeightInPoints;
            }
            return heights;
        }

        private static void ClearCellsAndRows(HSSFSheet target)
        {
            var rows = new List<IRow>();
            for (var rowIndex = target.FirstRowNum; rowIndex <= target.LastRowNum; rowIndex++)
            {
                if (target.GetRow(rowIndex) is { } row)
                    rows.Add(row);
            }

            // Array formulas must be removed as a group before their cells can be removed.
            foreach (var row in rows)
            {
                foreach (var cell in row.Cells.ToList())
                {
                    if (!cell.IsPartOfArrayFormulaGroup)
                        continue;
                    try
                    {
                        target.RemoveArrayFormula(cell);
                    }
                    catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                    {
                        // Already removed with an earlier member of the same group.
                    }
                }
            }

            // Removing cells one at a time lets NPOI unlink shared formulas safely before the row goes.
            foreach (var row in rows)
            {
                foreach (var cell in row.Cells.ToList())
                    row.RemoveCell(cell);
                target.RemoveRow(row);
            }
        }

        // The sheet's manual page breaks are the model's: one added, moved or removed in FreeX is
        // saved so, not the ones the file was opened with. A break set inside a print area spans
        // only its columns (or rows) in Excel; that span, kept as the break's min and max as .xlsx
        // keeps it, is written back rather than the whole sheet. Returns the breaks past the
        // format's last row or column, which cannot be written.
        private static (int OutsideGrid, int OverLimit) ReplacePageBreaks(Sheet modelSheet, HSSFSheet target)
        {
            foreach (var rowBreak in target.RowBreaks.ToArray())
                target.RemoveRowBreak(rowBreak);
            foreach (var columnBreak in target.ColumnBreaks.ToArray())
                target.RemoveColumnBreak(columnBreak);

            // Checked in Excel: an .xls with 1,027 row breaks does not open; 1,026 does.
            var pageSettings = target.Sheet.PageSettings;
            foreach (var row in modelSheet.RowPageBreaks.Where(row => row is >= 2 and <= BiffMaxRows).Order().Take(BiffMaxPageBreaks))
            {
                var (from, to) = PageBreakSpan(modelSheet.RowPageBreaksMetadata, row, BiffMaxColumns - 1);
                pageSettings.SetRowBreak(PageBreakToNpoi(row), (short)from, (short)to);
            }

            foreach (var column in modelSheet.ColumnPageBreaks.Where(column => column is >= 2 and <= BiffMaxColumns).Order().Take(BiffMaxPageBreaks))
            {
                var (from, to) = PageBreakSpan(modelSheet.ColumnPageBreaksMetadata, column, BiffMaxRows - 1);
                pageSettings.SetColumnBreak(PageBreakToNpoi(column), from, to);
            }

            return (
                modelSheet.RowPageBreaks.Count(row => row > BiffMaxRows) +
                modelSheet.ColumnPageBreaks.Count(column => column > BiffMaxColumns),
                Math.Max(0, modelSheet.RowPageBreaks.Count(row => row is >= 2 and <= BiffMaxRows) - BiffMaxPageBreaks) +
                Math.Max(0, modelSheet.ColumnPageBreaks.Count(column => column is >= 2 and <= BiffMaxColumns) - BiffMaxPageBreaks));
        }

        private const int BiffMaxPageBreaks = 1026;

        // The zero-based first and last column (or row) a break spans; the whole sheet unless the
        // break keeps a min or max.
        private static (int From, int To) PageBreakSpan(WorksheetPageBreaksMetadataModel? metadata, uint modelBreak, int last)
        {
            if (metadata?.BreakNativeAttributes.TryGetValue(modelBreak, out var attributes) is not true)
                return (0, last);

            var from = attributes.TryGetValue("min", out var minText) &&
                       int.TryParse(minText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var min)
                ? Math.Clamp(min, 0, last)
                : 0;
            var to = attributes.TryGetValue("max", out var maxText) &&
                     int.TryParse(maxText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var max)
                ? Math.Clamp(max, from, last)
                : last;
            return (from, to);
        }

        private static void ReplaceMergedRegions(Sheet modelSheet, HSSFSheet target)
        {
            for (var index = target.NumMergedRegions - 1; index >= 0; index--)
                target.RemoveMergedRegion(index);

            foreach (var region in modelSheet.MergedRegions)
            {
                if (region.End.Row > BiffMaxRows || region.End.Col > BiffMaxColumns)
                    continue;
                var address = new CellRangeAddress(
                    (int)region.Start.Row - 1,
                    (int)region.End.Row - 1,
                    (int)region.Start.Col - 1,
                    (int)region.End.Col - 1);
                if (address.NumberOfCells > 1)
                    target.AddMergedRegion(address);
            }
        }

        // COLINFO stores a width as .xlsx does (1/256 of a character, with the cell padding
        // included), so 20 is stored as 20.71; written as 20 it showed as 19.36 in Excel.
        private const short StandardWidthSid = 0x99;

        internal static int ToBiffColumnWidth(double width) =>
            Math.Clamp((int)Math.Round(ExcelColumnWidthConverter.ColumnWidthToFileWidth(width) * 256), 0, 255 * 256);

        // DEFCOLWIDTH is a whole number of characters without the padding, which Excel widens to a
        // multiple of 8 px: 8 is the familiar 8.43.
        internal static int ToBiffDefaultColumnWidth(double width) =>
            LegacyXlsFileAdapter.WholeDefaultColumnWidth(width) ??
            Math.Clamp((int)Math.Round((ExcelColumnWidthConverter.ColumnWidthToPixels(width) - 5) / 7.0), 1, 255);

        // DEFCOLWIDTH holds whole characters without the padding; any other default (12, say) goes
        // in a STANDARDWIDTH record, as Excel writes it, which Excel and the loader read first.
        // Without it a default of 12 came back as 13, with every column given its own width.
        private void WriteDefaultColumnWidth(HSSFSheet target, double width)
        {
            var whole = ToBiffDefaultColumnWidth(width);
            var isWhole = Math.Abs(LegacyXlsFileAdapter.FromBiffDefaultColumnWidth(whole) - width) <= 0.005;
            var records = target.Sheet.Records;
            var existing = target.Sheet.FindFirstRecordBySid(StandardWidthSid) is NPOI.HSSF.Record.UnknownRecord record
                ? UnknownRecordRawDataField?.GetValue(record) as byte[]
                : null;
            if (_source is not null && existing is null && isWhole &&
                Math.Abs(LegacyXlsFileAdapter.FromBiffDefaultColumnWidth(target.DefaultColumnWidth) - width) <= 0.005)
            {
                return; // as the source file has it
            }

            target.DefaultColumnWidth = whole;
            var units = ToBiffColumnWidth(width);
            if (existing is { Length: >= 2 })
            {
                // A source file's record (NPOI keeps it, unparsed, where the file had it).
                (existing[0], existing[1]) = ((byte)(units & 0xFF), (byte)(units >> 8));
                return;
            }

            if (isWhole)
                return;

            // After the column widths, before DIMENSIONS, where Excel puts it.
            var at = records.FindIndex(record => record is NPOI.HSSF.Record.Aggregates.ColumnInfoRecordsAggregate);
            if (at < 0)
                at = records.FindIndex(record => record is NPOI.HSSF.Record.DefaultColWidthRecord);
            records.Insert(at + 1, new NPOI.HSSF.Record.UnknownRecord(StandardWidthSid, [(byte)(units & 0xFF), (byte)(units >> 8)]));
        }

        private static double? NaturalDefaultRowHeightPoints(Sheet sheet) =>
            XlsxLoadedSheetLayout.TryGetNaturalDefaultRowHeight(sheet) ??
            (sheet.SheetFormatMetadata is not null && Math.Abs(sheet.DefaultRowHeight - 19) < 0.01 &&
                !XmlNativeBagSerializer.Deserialize(sheet.SheetFormatMetadata.Get("sheetFormatPr")).NativeAttributes
                    .TryGetValue("customHeight", out _)
                ? 14.5 : null);

        private void WriteColumns(Sheet modelSheet, HSSFSheet target)
        {
            if (modelSheet.DefaultColumnWidth > 0)
                WriteDefaultColumnWidth(target, modelSheet.DefaultColumnWidth);
            // FreeX keeps row heights in whole pixels: a height from the file that rounds to the same
            // pixels is kept as the file has it (14.5 pt, not 14.25), so rows and the drawings
            // anchored on them do not move.
            // A natural default (Excel's height for the Normal font, 14.5pt for Aptos Narrow 11 or
            // 12.5pt for Arial 10) is written as Excel wrote it, not as whole pixels (14.25pt).
            if (NaturalDefaultRowHeightPoints(modelSheet) is { } naturalPoints)
                target.DefaultRowHeightInPoints = (float)naturalPoints;
            else if (modelSheet.DefaultRowHeight > 0 &&
                PointsToPixels(target.DefaultRowHeightInPoints) != modelSheet.DefaultRowHeight)
            {
                target.DefaultRowHeightInPoints = (float)PixelsToPoints(modelSheet.DefaultRowHeight);
            }

            // A column with no width of its own is drawn at the sheet's default; one that had a
            // width and lost it in FreeX is set back to it.
            var defaultWidth = ToBiffColumnWidth(modelSheet.DefaultColumnWidth);
            for (var columnIndex = 0; columnIndex < BiffMaxColumns; columnIndex++)
            {
                var columnNumber = (uint)columnIndex + 1;
                if (modelSheet.ColumnWidths.TryGetValue(columnNumber, out var width) && width > 0)
                {
                    var units = ToBiffColumnWidth(width);
                    if (target.GetColumnWidth(columnIndex) != units)
                        target.SetColumnWidth(columnIndex, units);
                }
                else if (target.Sheet.ColumnInfos.FindColumnInfo(columnIndex) is not null &&
                         target.GetColumnWidth(columnIndex) != defaultWidth)
                {
                    target.SetColumnWidth(columnIndex, defaultWidth);
                }

                // A column hidden by a collapsed outline group is a hidden column in the file, as for rows.
                var hidden = modelSheet.HiddenCols.Contains(columnNumber) || modelSheet.GroupHiddenCols.Contains(columnNumber);
                if (target.IsColumnHidden(columnIndex) != hidden)
                    target.SetColumnHidden(columnIndex, hidden);

                // Outline levels and the collapsed mark on a group's summary column, so that Excel shows
                // the group with its + button. A column the model has no level for is ungrouped.
                var columnLevel = modelSheet.ColOutlineLevels.TryGetValue(columnNumber, out var colLevel)
                    ? Math.Clamp(colLevel, 0, 7)
                    : 0;
                var columnCollapsed = modelSheet.CollapsedAnchorCols.Contains(columnNumber);
                if (target.Sheet.ColumnInfos.FindColumnInfo(columnIndex) is { } columnInfo
                        ? columnInfo.OutlineLevel != columnLevel || columnInfo.IsCollapsed != columnCollapsed
                        : columnLevel > 0 || columnCollapsed)
                {
                    target.Sheet.ColumnInfos.SetColumn(columnIndex, null, null, columnLevel, null, columnCollapsed);
                }

                if (modelSheet.ColumnStyles.TryGetValue(columnNumber, out var columnStyleId) &&
                    columnStyleId != StyleId.Default &&
                    ResolveStyle(columnStyleId) is { } columnStyle)
                {
                    target.SetDefaultColumnStyle(columnIndex, columnStyle);
                }
            }
        }

        // Rows hidden by a sheet filter (not a table's: LegacyXlsStructuredTables saves or warns about
        // those) on a sheet with no filter range to write. A sheet with a range gets its filter written
        // by WriteAutoFilter, which warns itself about criteria the format cannot hold.
        private static bool HasUnsavedSheetFilter(Sheet modelSheet, HSSFSheet target)
        {
            if (modelSheet.AutoFilter?.Reference is { Length: > 0 })
                return false;
            return modelSheet.FilterHiddenRows.Any(row => row is > 0 and <= BiffMaxRows &&
                !modelSheet.StructuredTables.Any(table =>
                    row >= table.Range.Start.Row && row <= table.Range.End.Row));
        }

        private void WriteRows(Sheet modelSheet, HSSFSheet target)
        {
            // Where a group's summary row and column sit. The model keeps no value when they are
            // Excel's defaults (below and right); NPOI's new sheet has them above and left.
            var summaryBelow = modelSheet.OutlineSummaryBelow ?? true;
            if (target.RowSumsBelow != summaryBelow)
                target.RowSumsBelow = summaryBelow;
            var summaryRight = modelSheet.OutlineSummaryRight ?? true;
            if (target.RowSumsRight != summaryRight)
                target.RowSumsRight = summaryRight;
            var showOutlineSymbols = modelSheet.ShowOutlineSymbols ?? true;
            if (target.DisplayGuts != showOutlineSymbols)
                target.DisplayGuts = showOutlineSymbols;

            var rowNumbers = new SortedSet<uint>(modelSheet.RowHeights.Keys);
            rowNumbers.UnionWith(modelSheet.HiddenRows);
            rowNumbers.UnionWith(modelSheet.FilterHiddenRows);
            rowNumbers.UnionWith(modelSheet.GroupHiddenRows);
            rowNumbers.UnionWith(modelSheet.RowOutlineLevels.Keys);
            rowNumbers.UnionWith(modelSheet.CollapsedAnchorRows);
            rowNumbers.UnionWith(modelSheet.RowStyles.Keys);

            foreach (var rowNumber in rowNumbers)
            {
                if (rowNumber is 0 or > BiffMaxRows)
                    continue;
                var row = GetOrCreateRow(target, rowNumber);
                ApplyRowProperties(modelSheet, row, rowNumber);
            }
        }

        private void ApplyRowProperties(Sheet modelSheet, IRow row, uint rowNumber)
        {
            if (modelSheet.RowHeights.TryGetValue(rowNumber, out var heightPixels) && heightPixels > 0)
            {
                row.HeightInPoints =
                    _sourceRowHeights.TryGetValue(rowNumber, out var filePoints) && PointsToPixels(filePoints) == heightPixels
                        ? filePoints
                        : (float)PixelsToPoints(heightPixels);
                // A fitted row is written without fUnsynced, as Excel writes one, so it keeps
                // growing and shrinking with its content.
                if (row is HSSFRow { RowRecord: var rowRecord } && modelSheet.AutoFitRowHeights.Contains(rowNumber))
                    rowRecord.BadFontHeight = false;
            }
            // A row hidden by a filter or by a collapsed outline group is a hidden row in the file, as
            // the .xlsx and .xlsb writers save it and as Excel writes it.
            row.ZeroHeight = modelSheet.HiddenRows.Contains(rowNumber) ||
                modelSheet.FilterHiddenRows.Contains(rowNumber) ||
                modelSheet.GroupHiddenRows.Contains(rowNumber);
            if (modelSheet.RowOutlineLevels.TryGetValue(rowNumber, out var level) && row is HSSFRow hssfRow)
                hssfRow.RowRecord.OutlineLevel = (short)Math.Clamp(level, 0, 7);
            // The summary row of a collapsed group carries the collapsed mark, so Excel shows its +
            // button.
            if (row is HSSFRow anchorRow)
                anchorRow.RowRecord.Colapsed = modelSheet.CollapsedAnchorRows.Contains(rowNumber);
            if (modelSheet.RowStyles.TryGetValue(rowNumber, out var styleId) &&
                styleId != StyleId.Default &&
                ResolveStyle(styleId) is { } rowStyle)
            {
                row.RowStyle = rowStyle;
            }
        }

        private static IRow GetOrCreateRow(HSSFSheet target, uint rowNumber) =>
            target.GetRow((int)rowNumber - 1) ?? target.CreateRow((int)rowNumber - 1);

        private void WriteStyleOnlyCells(Sheet modelSheet, HSSFSheet target)
        {
            foreach (var ((row, col), styleId) in modelSheet.GetStyleOnlyEntries())
            {
                if (styleId == StyleId.Default || modelSheet.GetCell(row, col) is not null)
                    continue;
                if (row > BiffMaxRows || col > BiffMaxColumns)
                {
                    _cellsOutsideGrid++;
                    continue;
                }

                var cell = GetOrCreateRow(target, row).CreateCell((int)col - 1, CellType.Blank);
                if (ResolveStyle(styleId) is { } style)
                    cell.CellStyle = style;
            }
        }

        private void WriteCells(Sheet modelSheet, HSSFSheet target)
        {
            var arrayMembers = new HashSet<(uint Row, uint Col)>();
            foreach (var (address, modelCell) in modelSheet.EnumerateCells().OrderBy(pair => pair.Address))
            {
                if (address.Row > BiffMaxRows || address.Col > BiffMaxColumns)
                {
                    if (modelCell.HasFormula || modelCell.Value is not BlankValue)
                        _cellsOutsideGrid++;
                    continue;
                }

                if (arrayMembers.Contains((address.Row, address.Col)))
                    continue;

                if (modelCell.HasFormula && modelCell.LegacyArrayRows > 0 && modelCell.LegacyArrayCols > 0 &&
                    TryWriteArrayFormula(modelSheet, target, address, modelCell, modelCell.LegacyArrayRows, modelCell.LegacyArrayCols, arrayMembers))
                {
                    continue;
                }

                // A formula that spills is stored as Excel stores it in an .xls: an array formula over
                // the cells it fills. As a one-cell formula Excel takes only its first value, and
                // evaluates a range inside it, as in FILTER(B1:B3,B1:B3>1), for its own row only.
                // A dynamic formula read from an .xlsx and not yet recalculated has the cells it
                // filled from the file.
                if (modelCell.HasFormula && SpillExtent(modelSheet, address, modelCell) is var (spillRows, spillCols) &&
                    spillRows * (ulong)spillCols > 1 &&
                    TryWriteArrayFormula(modelSheet, target, address, modelCell, spillRows, spillCols, arrayMembers))
                {
                    continue;
                }

                // A dynamic formula that fills one cell is still evaluated as an array by Excel 365:
                // =SUM(IF(A1:A3>1,A1:A3)) sums the cells over 1. As a plain .xls formula Excel would
                // take A1:A3 for its own row only, so Excel's own save writes it as a one-cell array
                // formula; =A1+B1 and =SUM(A1:A3), which give the same either way, stay plain.
                if (modelCell.HasFormula && modelCell.ArrayMode == FormulaArrayMode.Dynamic &&
                    IsArrayEvaluated(modelCell.FormulaText!, _hssf.GetSheetIndex(target)) &&
                    TryWriteArrayFormula(modelSheet, target, address, modelCell, 1, 1, arrayMembers))
                {
                    continue;
                }

                var cell = GetOrCreateRow(target, address.Row).CreateCell((int)address.Col - 1);
                var keptFormula = false;
                if (modelCell.HasFormula)
                    WriteFormula(cell, modelCell.FormulaText!, modelCell.Value, modelCell.ArrayMode == FormulaArrayMode.Implicit);
                else if (!(keptFormula = TryWriteUnreadFormula(cell, address.Row, address.Col, modelCell)))
                    WriteValue(cell, modelCell.Value);

                if (modelCell.StyleId != StyleId.Default && ResolveStyle(modelCell.StyleId) is { } style)
                    cell.CellStyle = style;
                if (!modelCell.HasFormula && !keptFormula)
                    WriteRichTextRuns(modelSheet, address, modelCell, cell);
            }

            // Dynamic-array results have no BIFF8 form; keep what the user sees as plain values.
            foreach (var address in modelSheet.EnumerateSpillTargetCells())
            {
                if (address.Row > BiffMaxRows || address.Col > BiffMaxColumns ||
                    arrayMembers.Contains((address.Row, address.Col)) ||
                    modelSheet.GetCell(address) is { HasFormula: true })
                {
                    continue;
                }

                var row = GetOrCreateRow(target, address.Row);
                var cell = row.GetCell((int)address.Col - 1) ?? row.CreateCell((int)address.Col - 1);
                WriteValue(cell, modelSheet.GetValue(address));
            }
        }

        // The cells a formula fills: as last recalculated, or for a dynamic formula read from a
        // file and not recalculated since, as the file had them. Null for a one-cell formula.
        private static (uint Rows, uint Cols)? SpillExtent(Sheet modelSheet, CellAddress address, Cell modelCell)
        {
            if (modelSheet.TryGetSpillExtent(address, out var rows, out var cols))
                return (rows, cols);
            if (modelCell.ArrayMode == FormulaArrayMode.Dynamic &&
                modelSheet.TryGetArrayExtent(address, out var anchor, out rows, out cols) && anchor == address)
            {
                return (rows, cols);
            }

            return null;
        }

        // Whether Excel evaluates the dynamic formula as an array: see ExcelValueParameters.NeedsArray.
        // False when it cannot be parsed; it is then written as before, or kept as its value.
        private bool IsArrayEvaluated(string formulaText, int sheetIndex)
        {
            var namesBefore = _hssf.NumberOfNames;
            try
            {
                var text = PrepareLinkedNames(formulaText) is { } linked ? linked.Text : formulaText;
                var tokens = NPOI.HSSF.Model.HSSFFormulaParser.Parse(ToBiffFormula(text), _hssf, NPOI.SS.Formula.FormulaType.Cell, sheetIndex);
                return ExcelValueParameters.NeedsArray(tokens, CalledFunctionName, MayBeRange);
            }
            catch (Exception exception) when (IsFormulaWriteFailure(exception))
            {
                return false;
            }
            finally
            {
                // The formula is written next, which makes the function names it needs again.
                RemoveNamesFrom(namesBefore);
            }
        }

        // A name in another workbook, or the stand-in for one, may be a range; a name of this
        // workbook is one unless it is a single cell.
        private bool MayBeRange(NPOI.SS.Formula.PTG.Ptg token)
        {
            switch (token)
            {
                case NPOI.SS.Formula.PTG.NamePtg name:
                    var refersTo = name.Index < _hssf.NumberOfNames ? _hssf.GetNameAt(name.Index).RefersToFormula : null;
                    return refersTo is null || !SingleCellName.IsMatch(refersTo);
                case NPOI.SS.Formula.PTG.Ref3DPtg { Column: PlaceholderColumn, IsRowRelative: false, IsColRelative: false } placeholder:
                    return placeholder.Row > PlaceholderLastRow - 256;
                case NPOI.SS.Formula.PTG.Ref3DPtg:
                    return false;
                default:
                    return true;
            }
        }

        private static readonly System.Text.RegularExpressions.Regex SingleCellName = new(
            @"^(?:'(?:[^']|'')+'|[^'!:(),]+)!\$?[A-Za-z]{1,3}\$?\d+$",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        private bool TryWriteArrayFormula(
            Sheet modelSheet,
            HSSFSheet target,
            CellAddress anchor,
            Cell modelCell,
            uint rows,
            uint cols,
            HashSet<(uint Row, uint Col)> arrayMembers)
        {
            var lastRow = anchor.Row + rows - 1;
            var lastCol = anchor.Col + cols - 1;
            if (lastRow > BiffMaxRows || lastCol > BiffMaxColumns)
                return false;

            for (var row = anchor.Row; row <= lastRow; row++)
            {
                var targetRow = GetOrCreateRow(target, row);
                for (var col = anchor.Col; col <= lastCol; col++)
                {
                    if (targetRow.GetCell((int)col - 1) is null)
                        targetRow.CreateCell((int)col - 1);
                }
            }

            var range = new CellRangeAddress((int)anchor.Row - 1, (int)lastRow - 1, (int)anchor.Col - 1, (int)lastCol - 1);
            var namesBefore = _hssf.NumberOfNames;
            try
            {
                var anchorCell = (HSSFCell)target.GetRow((int)anchor.Row - 1).GetCell((int)anchor.Col - 1);
                if (PrepareLinkedNames(modelCell.FormulaText!) is { } linked)
                {
                    // A name in a linked workbook is written as in an ordinary formula, through a
                    // stand-in cell the parser can read, then given the classes of an array.
                    target.SetArrayFormula(ToBiffFormula(linked.Text), range);
                    ExcelArrayFormulaClasses.Replace(anchorCell, StripAddedParentheses);
                    if (!ExcelArrayFormulaClasses.Update(anchorCell, tokens => SwapLinkedNames(tokens, linked.Swaps)))
                        throw new InvalidOperationException("The array formula's linked names could not be written.");
                }
                else
                {
                    target.SetArrayFormula(ToBiffFormula(modelCell.FormulaText!), range);
                    ExcelArrayFormulaClasses.Replace(anchorCell, StripAddedParentheses);
                }

                ExcelArrayFormulaClasses.Apply(anchorCell, _hssf);
                ExcelArrayFormulaClasses.Update(anchorCell, ExcelIntersectionArguments.UseReferenceOperands);
            }
            catch (Exception exception) when (IsFormulaWriteFailure(exception))
            {
                RemoveNamesFrom(namesBefore);
                // Written as an ordinary formula it would give another result in Excel (each
                // range taken for its own row only), so the array keeps the values it shows.
                _formulasStoredAsValues++;
                var written = target.GetRow((int)anchor.Row - 1).GetCell((int)anchor.Col - 1);
                if (written.IsPartOfArrayFormulaGroup)
                    target.RemoveArrayFormula(written);
                for (var row = anchor.Row; row <= lastRow; row++)
                {
                    var targetRow = target.GetRow((int)row - 1);
                    for (var col = anchor.Col; col <= lastCol; col++)
                    {
                        arrayMembers.Add((row, col));
                        var cell = targetRow.GetCell((int)col - 1);
                        WriteValue(cell, row == anchor.Row && col == anchor.Col ? modelCell.Value : modelSheet.GetValue(row, col));
                        var styleId = row == anchor.Row && col == anchor.Col
                            ? modelCell.StyleId
                            : modelSheet.GetCell(row, col)?.StyleId ?? StyleId.Default;
                        if (styleId != StyleId.Default && ResolveStyle(styleId) is { } style)
                            cell.CellStyle = style;
                    }
                }

                return true;
            }

            for (var row = anchor.Row; row <= lastRow; row++)
            {
                var targetRow = target.GetRow((int)row - 1);
                for (var col = anchor.Col; col <= lastCol; col++)
                {
                    arrayMembers.Add((row, col));
                    var cell = targetRow.GetCell((int)col - 1);
                    var value = row == anchor.Row && col == anchor.Col ? modelCell.Value : modelSheet.GetValue(row, col);
                    WriteCachedFormulaValue(cell, value);
                    var styleId = row == anchor.Row && col == anchor.Col
                        ? modelCell.StyleId
                        : modelSheet.GetCell(row, col)?.StyleId ?? StyleId.Default;
                    if (styleId != StyleId.Default && ResolveStyle(styleId) is { } style)
                        cell.CellStyle = style;
                }
            }

            return true;
        }

        private void WriteFormula(ICell cell, string formulaText, ScalarValue cachedValue, bool implicitIntersection)
        {
            var namesBefore = _hssf.NumberOfNames;
            try
            {
                if (!TryWriteLinkedNameFormula(cell, formulaText))
                {
                    SetFormulaAddingUndefinedNames(cell, ToBiffFormula(formulaText));
                    if (((HSSFCell)cell).CellValueRecord is NPOI.HSSF.Record.Aggregates.FormulaRecordAggregate formula)
                    {
                        var parsed = formula.FormulaTokens;
                        var tokens = StripAddedParentheses(parsed);
                        // A formula read as a plain one keeps Excel's implicit intersection; one
                        // written in FreeX is a dynamic formula, which Excel evaluates whole.
                        if (ExcelNamedCallArguments.UseReferenceClass(tokens) |
                            (implicitIntersection && ExcelValueParameters.UseValueClass(tokens, CalledFunctionName)) |
                            ExcelIntersectionArguments.UseReferenceOperands(tokens) |
                            !ReferenceEquals(tokens, parsed))
                            formula.SetParsedExpression(tokens);
                    }
                }
            }
            catch (Exception exception) when (IsFormulaWriteFailure(exception))
            {
                // The function names made for it are not needed.
                RemoveNamesFrom(namesBefore);
                // The formula uses something BIFF8 cannot store (a newer function, a structured
                // reference, a too-long formula...). Keep the value the user sees instead.
                _formulasStoredAsValues++;
                WriteValue(cell, cachedValue);
                return;
            }

            WriteCachedFormulaValue(cell, cachedValue);
        }

        // A formula on a name the workbook doesn't define, such as one whose name was deleted, is
        // kept by Excel: it writes an empty NAME record for the name, and the formula shows #NAME?.
        // NPOI refuses such a formula, so the empty names are made here and the formula written.
        private void SetFormulaAddingUndefinedNames(ICell cell, string formula)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    cell.SetCellFormula(formula);
                    return;
                }
                catch (NPOI.SS.Formula.FormulaParseException exception) when (attempt < 32 &&
                    UndefinedNameIn(exception.Message) is { } name && _hssf.GetName(name) is null && !IsWorkbookName(name))
                {
                    // The parser takes a name only with a definition; it is emptied once every
                    // formula is written (ClearUndefinedFunctionFlags).
                    var created = (HSSFName)_hssf.CreateName();
                    created.NameName = name;
                    created.RefersToFormula = $"'{_hssf.GetSheetName(0).Replace("'", "''", StringComparison.Ordinal)}'!$A$1";
                    _undefinedReferenceNames.Add(name);
                }
            }
        }

        private readonly HashSet<string> _undefinedReferenceNames = new(StringComparer.OrdinalIgnoreCase);

        // NPOI: "Specified named range 'Delta' does not exist in the current workbook."
        private string? UndefinedNameIn(string message)
        {
            const string prefix = "Specified named range '";
            var start = message.IndexOf(prefix, StringComparison.Ordinal);
            if (start < 0)
                return null;
            start += prefix.Length;
            var end = message.IndexOf('\'', start);
            if (end <= start)
                return null;
            var name = message[start..end];
            return _workbook.ValidateNamedRangeName(name) is null ? name : null;
        }

        // The name a by-name call's first token refers to, such as _xlfn.DECIMAL.
        private string? CalledFunctionName(NPOI.SS.Formula.PTG.Ptg token)
        {
            _renderingBook ??= HSSFEvaluationWorkbook.Create(_hssf);
            return token switch
            {
                NPOI.SS.Formula.PTG.NameXPtg nameX => _renderingBook.ResolveNameXText(nameX),
                NPOI.SS.Formula.PTG.NamePtg name => _renderingBook.GetNameText(name),
                _ => null,
            };
        }

        private HSSFEvaluationWorkbook? _renderingBook;

        private static bool IsFormulaWriteFailure(Exception exception) =>
            exception is ArgumentException or InvalidOperationException
                or NotImplementedException or NotSupportedException or IndexOutOfRangeException
                or NPOI.SS.Formula.FormulaParseException
                // NPOI's link table throws this for a reference to a workbook it has no link for.
                or NPOI.Util.RuntimeException
            || IsNpoiNullReference(exception);

        // NPOI's parser throws this for a name in a linked workbook ([1]!Total), whose sheet it
        // looks up without checking there is one. Only a null reference raised inside NPOI counts:
        // one in FreeX's own code is a bug and must still fail the save.
        private static bool IsNpoiNullReference(Exception exception) =>
            exception is NullReferenceException &&
            exception.TargetSite?.DeclaringType?.Namespace is { } ns &&
            (ns == "NPOI" || ns.StartsWith("NPOI.", StringComparison.Ordinal));

        // A span of a linked workbook's sheets, '[Book.xlsx]Jan:Mar'!A1, in the form NPOI's parser
        // reads: '[Book.xlsx]Jan':Mar!A1.
        private static readonly System.Text.RegularExpressions.Regex LinkedSheetSpanReference = new(
            @"'(\[(?:[^'\]]|'')+\](?:[^':]|'')*):((?:[^']|'')+)'!",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        private static string ToNpoiSheetSpans(string formula) =>
            LinkedSheetSpanReference.Replace(formula, match =>
            {
                var last = match.Groups[2].Value;
                var plain = last.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '.') && !char.IsDigit(last[0]);
                return "'" + match.Groups[1].Value + "':" + (plain ? last : "'" + last + "'") + "!";
            });

        // A name in a linked workbook ([1]!Total, '[1]Data2'!Local), as the model shows it.
        private static readonly System.Text.RegularExpressions.Regex LinkedNameReference = new(
            @"(?:'\[(\d+)\]((?:[^']|'')*)'|\[(\d+)\]([^!'\[\]()\s,:]*))!([A-Za-z_\\][\w.\\]*)",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        private const int PlaceholderColumn = 255;
        private const int PlaceholderLastRow = 65535;

        // A formula that already uses the last column could have a cell mistaken for a placeholder.
        private static readonly System.Text.RegularExpressions.Regex PlaceholderColumnReference = new(
            @"(?<![A-Za-z_\\.])\$?IV\$?\d",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // NPOI's parser cannot write a name in a linked workbook. When the file already has that
        // name (an EXTERNNAME, as in an .xls from Excel), the formula is parsed with a cell reference
        // in its place, and that reference is swapped for the NameX token that names it. False when the formula
        // has no such name or the file lacks one it uses.
        private bool TryWriteLinkedNameFormula(ICell cell, string formulaText)
        {
            if (PrepareLinkedNames(formulaText) is not { } linked)
                return false;

            cell.SetCellFormula(ToBiffFormula(linked.Text));
            if (cell is not HSSFCell { CellValueRecord: NPOI.HSSF.Record.Aggregates.FormulaRecordAggregate formula })
                return false;

            var tokens = StripAddedParentheses(formula.FormulaTokens);
            if (!SwapLinkedNames(tokens, linked.Swaps))
            {
                // The formula keeps its value, with the warning.
                cell.SetCellType(NPOI.SS.UserModel.CellType.Blank);
                throw new InvalidOperationException("A name in a linked workbook could not be written.");
            }

            // Ranges and linked names passed to a function called by name (_xlfn.SUMIFS) are
            // references, as in any other formula.
            ExcelNamedCallArguments.UseReferenceClass(tokens);
            ExcelIntersectionArguments.UseReferenceOperands(tokens);
            formula.SetParsedExpression(tokens);
            return true;
        }

        // The formula with each name in a linked workbook ([1]!Total) replaced by a reference to a
        // cell at the foot of the last column, which NPOI's parser can read, and the names those
        // cells stand for; null when the formula uses none, or one the file has no entry for.
        private (string Text, List<(int Row, int ExternSheet, int Name)> Swaps)? PrepareLinkedNames(string formulaText)
        {
            if (!formulaText.Contains('[') || _workbook.ExternalLinks.Count == 0 ||
                PlaceholderColumnReference.IsMatch(formulaText))
            {
                return null;
            }

            var swaps = new List<(int Row, int ExternSheet, int Name)>();
            var missing = false;
            var text = LinkedNameReference.Replace(formulaText, match =>
            {
                if (formulaText.AsSpan(0, match.Index).Count('"') % 2 != 0)
                    return match.Value;

                var number = int.Parse(match.Groups[match.Groups[1].Success ? 1 : 3].Value, CultureInfo.InvariantCulture);
                var name = match.Groups[5].Value;
                if (number < 1 || number > _workbook.ExternalLinks.Count ||
                    !_workbook.ExternalLinks[number - 1].DefinedNames.Any(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    return match.Value;
                }

                if (FindLinkedName(number, name) is not { } found)
                {
                    missing = true;
                    return match.Value;
                }

                // The stand-in cell makes the parser give the token the class its place calls for:
                // value at the top of the formula, reference as a range argument (SUM, VLOOKUP,
                // INDEX), array where one is wanted.
                // It names a sheet, so its token is as long as the name's: the jumps IF and CHOOSE
                // write over their arguments still land where they should once it is swapped.
                var row = PlaceholderLastRow - swaps.Count;
                swaps.Add((row, found.ExternSheet, found.Name));
                return "'" + _hssf.GetSheetName(0).Replace("'", "''") + "'!$IV$" + (row + 1).ToString(CultureInfo.InvariantCulture);
            });
            return missing || swaps.Count == 0 ? null : (text, swaps);
        }

        // Puts each linked name back in place of the cell that stood in for it, with the class the
        // parser chose: value (0x59, as Excel writes a name on its own; a reference-class token
        // there gives #VALUE! in Excel for a name that belongs to one of the linked sheets),
        // reference (0x39) for a range argument.
        private static bool SwapLinkedNames(NPOI.SS.Formula.PTG.Ptg[] tokens, List<(int Row, int ExternSheet, int Name)> swaps)
        {
            var swapped = new HashSet<int>();
            for (var index = 0; index < tokens.Length; index++)
            {
                if (tokens[index] is NPOI.SS.Formula.PTG.Ref3DPtg { Column: PlaceholderColumn, IsRowRelative: false, IsColRelative: false } placeholder &&
                    swaps.FindIndex(item => item.Row == placeholder.Row) is >= 0 and var found)
                {
                    var nameX = new NPOI.SS.Formula.PTG.NameXPtg(swaps[found].ExternSheet, swaps[found].Name);
                    nameX.PtgClass = placeholder.PtgClass;
                    tokens[index] = nameX;
                    swapped.Add(found);
                }
            }

            // False when a stand-in was read as part of something else (one end of a range,
            // $IV$65536:$B$2), which would be saved as a reference to that cell.
            return swapped.Count == swaps.Count;
        }

        // The EXTERNSHEET entry and EXTERNNAME index of a name in the model's linked workbook
        // number <paramref name="number"/>, from the file's link table.
        private (int ExternSheet, int Name)? FindLinkedName(int number, string name)
        {
            var link = _workbook.ExternalLinks[number - 1];
            _fileBookNames ??= BuildFileBookNames();
            if (!_externalBookNames.TryGetValue(number, out var book) &&
                (link.TargetUri is null || !_fileBookNames.TryGetValue(link.TargetUri, out book)))
            {
                return null;
            }

            // Excel names a linked workbook's name through the EXTERNSHEET entry for the whole
            // workbook (first sheet -2); through an entry for one of its sheets, a name that belongs
            // to a sheet gives #VALUE!. A file without that entry uses the workbook's first one.
            var links = _hssf.Workbook;
            int? chosen = null;
            for (var externSheet = 0; externSheet < 4096; externSheet++)
            {
                NPOI.SS.Formula.ExternalSheet? sheet;
                int first;
                try
                {
                    sheet = links.GetExternalSheet(externSheet);
                    first = links.GetFirstSheetIndexFromExternSheetIndex(externSheet);
                }
                catch (Exception exception) when (exception is ArgumentException or IndexOutOfRangeException or NPOI.Util.RuntimeException)
                {
                    // Past the last EXTERNSHEET entry.
                    break;
                }

                if (sheet is null || !string.Equals(sheet.WorkbookName, book, StringComparison.OrdinalIgnoreCase))
                    continue;

                chosen ??= externSheet;
                if (first == -2)
                {
                    chosen = externSheet;
                    break;
                }
            }

            if (chosen is not { } entry)
                return null;

            for (var index = 0; links.GetExternalName(entry, index) is { } externalName; index++)
            {
                if (string.Equals(externalName.Name, name, StringComparison.OrdinalIgnoreCase))
                    return (entry, index);
            }

            return null;
        }

        // External workbook links, by the 1-based index the model's formulas use ([1]Sheet1!A1).
        private readonly Dictionary<int, string> _externalBookNames = [];

        // SUPBOOK records this save added, with the encoded path and sheet names they must hold.
        private readonly List<(NPOI.HSSF.Record.SupBookRecord Record, string Path, string[] SheetNames, ExternalLinkModel Link)> _addedExternalBooks = [];

        // The EXTERNNAME records of each SUPBOOK this save added, written after it.
        private readonly Dictionary<NPOI.HSSF.Record.SupBookRecord, List<NPOI.HSSF.Record.ExternalNameRecord>> _addedExternalNames = [];

        // Gives every external workbook the model links to a SUPBOOK record, so formulas that use
        // it can be written. A file opened from .xls has its SUPBOOK records already; an .xlsx
        // file's links are added here, with the sheet names the link cached.
        private void LinkExternalWorkbooks()
        {
            for (var index = 0; index < _workbook.ExternalLinks.Count; index++)
            {
                var link = _workbook.ExternalLinks[index];
                // A link read from the .xls already has its SUPBOOK record; a formula entered since
                // ([1]Sheet1!A1) is written through it, by the name NPOI knows it by.
                if (link.PackagePart == XlsExternalBookPart)
                {
                    _fileBookNames ??= BuildFileBookNames();
                    if (link.TargetUri is not null && _fileBookNames.TryGetValue(link.TargetUri, out var fileBook))
                        _externalBookNames[index + 1] = fileBook;
                    continue;
                }

                if (EncodedBookPath(link.TargetUri) is not { } encodedPath)
                    continue;

                if (FindExternalBook(encodedPath) is not { } bookName)
                {
                    string[] sheetNames = link.SheetNames.Count > 0 ? [.. link.SheetNames] : ["Sheet1"];
                    using var standIn = new HSSFWorkbook();
                    foreach (var sheetName in sheetNames)
                        standIn.CreateSheet(sheetName);
                    _hssf.Workbook.LinkExternalWorkbook(encodedPath, standIn);
                    bookName = FindExternalBook(encodedPath);
                    if (FindExternalBookRecord(encodedPath) is { } added)
                    {
                        _addedExternalBooks.Add((added, encodedPath, sheetNames, link));
                        // The linked workbook's names, for formulas that use them ('Book.xlsx'!Total).
                        var names = LegacyXlsExternalNames.Create(link);
                        if (names.Count > 0 && LegacyXlsExternalNames.Register(_hssf, added, names))
                            _addedExternalNames[added] = names;
                    }
                }

                if (bookName is not null)
                    _externalBookNames[index + 1] = bookName;
            }

            // NPOI's link table starts with an internal SUPBOOK that counts the sheets the workbook
            // had when it was made, which Excel refuses when it differs from the sheets it has.
            foreach (var record in _hssf.Workbook.Records)
            {
                if (record is NPOI.HSSF.Record.SupBookRecord { IsInternalReferences: true } internalBook)
                    internalBook.NumberOfSheets = (short)_hssf.NumberOfSheets;
            }
        }

        // The name formulas use for the external workbook whose SUPBOOK record holds this path.
        // A linked workbook's path as the model shows it, by the name NPOI's parser knows its
        // SUPBOOK record by. Built on first use.
        private Dictionary<string, string>? _fileBookNames;

        private static readonly System.Text.RegularExpressions.Regex QuotedExternalReference = new(
            @"'\[((?:[^\[\]']|'')+)\]((?:[^']|'')*)'!",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        // NPOI's parser does not undo the doubled apostrophes of a quoted workbook name, and the
        // loader shows some paths differently from NPOI ("C:\\Data" for "C:Data", a web address
        // without its length). References to linked workbooks the file already has are written
        // with the name NPOI knows.
        private string WithFileBookNames(string formula)
        {
            _fileBookNames ??= BuildFileBookNames();
            if (_fileBookNames.Count == 0)
                return formula;

            var strings = new List<(int Start, int End)>();
            for (int index = 0, start = -1; index < formula.Length; index++)
            {
                if (formula[index] != '"')
                    continue;

                if (start < 0)
                {
                    start = index;
                }
                else
                {
                    strings.Add((start, index));
                    start = -1;
                }
            }

            return QuotedExternalReference.Replace(formula, match =>
            {
                if (strings.Any(span => match.Index > span.Start && match.Index < span.End))
                    return match.Value;

                var book = match.Groups[1].Value.Replace("''", "'");
                var sheet = match.Groups[2].Value.Replace("''", "'");
                if (!_fileBookNames.TryGetValue(book, out var name))
                    return match.Value;

                if (!name.Contains('\'') && !sheet.Contains('\''))
                    return $"'[{name}]{sheet}'!";

                // NPOI reads the book name in a quoted reference up to its closing bracket, so an
                // apostrophe in it stays single there.
                return sheet.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '.')
                    ? $"[{name}]{sheet}!"
                    : $"'[{name}]{sheet.Replace("'", "''")}'!";
            });
        }

        private Dictionary<string, string> BuildFileBookNames()
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var record in _hssf.Workbook.Records)
            {
                if (record is not NPOI.HSSF.Record.SupBookRecord { IsExternalReferences: true } supBook || supBook.URL is not { Length: > 0 } url)
                    continue;

                names.TryAdd(url, url);
                var shown = NormalizeFormula("'[" + url + "]S'!A1");
                if (shown.StartsWith("'[", StringComparison.Ordinal) && shown.EndsWith("]S'!A1", StringComparison.Ordinal))
                    names.TryAdd(shown[2..^6], url);
            }

            return names;
        }

        private string? FindExternalBook(string encodedPath) => FindExternalBookRecord(encodedPath)?.URL;

        private NPOI.HSSF.Record.SupBookRecord? FindExternalBookRecord(string encodedPath)
        {
            var decoded = NPOI.HSSF.Record.SupBookRecord.CreateExternalReferences(encodedPath, ["Sheet1"]).URL;
            foreach (var record in _hssf.Workbook.Records)
            {
                // A record read from a file gives its path decoded; one NPOI linked, as it was given.
                if (record is NPOI.HSSF.Record.SupBookRecord { IsExternalReferences: true } supBook &&
                    (string.Equals(supBook.URL, decoded, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(supBook.URL, encodedPath, StringComparison.OrdinalIgnoreCase)))
                {
                    return supBook;
                }
            }

            return null;
        }

        // NPOI writes the path of a workbook it links with a leading NUL, which Excel refuses as a
        // damaged file, so each SUPBOOK record this save added is replaced with one that holds the
        // path as Excel writes it. NPOI's link table keeps its own copy for parsing formulas. The
        // link's cached cell values follow it as CRNCOUNT and CRN records, so the formulas that use
        // the workbook keep their values when Excel recalculates without it.
        private void WriteExternalBookPaths()
        {
            var records = _hssf.Workbook.GetWorkbookRecordList();
            foreach (var (added, path, sheetNames, link) in _addedExternalBooks)
            {
                var index = records.Records.IndexOf(added);
                if (index < 0)
                    continue;

                records.Remove(index);
                records.Add(index, NPOI.HSSF.Record.SupBookRecord.CreateExternalReferences(path, sheetNames));
                if (_addedExternalNames.TryGetValue(added, out var names))
                {
                    foreach (var name in names)
                        records.Add(++index, name);
                }

                foreach (var cached in CachedValueRecords(link, sheetNames.Length, ref _cachedLinkValuesNotSaved))
                    records.Add(++index, cached);
            }
        }

        // A linked workbook kept by a path relative to this workbook's folder is given the path
        // that names the same file from the folder the workbook is saved to, as Excel's Save As
        // does (see ExternalLinkPathRebase). The cached values that follow the record stay.
        // The SUPBOOK records a save to another folder replaced, with the records they replaced.
        private readonly List<(NPOI.HSSF.Record.SupBookRecord Rebased, NPOI.HSSF.Record.SupBookRecord Original)> _rebasedBooks = [];

        /// <summary>True when this save wrote linked workbooks' paths for another folder.</summary>
        public bool RebasedExternalBookPaths => _rebasedBooks.Count > 0;

        /// <summary>
        /// Puts back the paths as the opened file keeps them. The workbook's formulas name its linked
        /// workbooks by those paths, relative to the opened file, so the file a later save starts
        /// from keeps them too; each save writes them for its own folder.
        /// </summary>
        public void RestoreExternalBookPaths()
        {
            var records = _hssf.Workbook.GetWorkbookRecordList();
            foreach (var (rebased, original) in _rebasedBooks)
            {
                var index = records.Records.IndexOf(rebased);
                if (index < 0)
                    continue;
                records.Remove(index);
                records.Add(index, original);
            }

            _rebasedBooks.Clear();
        }

        private void RebaseExternalBookPaths()
        {
            if (ExternalLinkPathRebase.Folders(_workbook) is not { } folders)
                return;

            var records = _hssf.Workbook.GetWorkbookRecordList();
            for (var index = 0; index < records.Records.Count; index++)
            {
                if (records.Records[index] is not NPOI.HSSF.Record.SupBookRecord { IsExternalReferences: true } book ||
                    DecodedBookPath(book.URL) is not { } stored ||
                    ExternalLinkPathRebase.ResolveRelative(stored, folders.From) is not { } fullPath ||
                    EncodedBookPath(ExternalLinkPathRebase.XlsPath(fullPath, folders.To)) is not { } encoded)
                {
                    continue;
                }

                var rebased = NPOI.HSSF.Record.SupBookRecord.CreateExternalReferences(encoded, book.SheetNames);
                records.Remove(index);
                records.Add(index, rebased);
                _rebasedBooks.Add((rebased, book));
            }
        }

        // A SUPBOOK path as a file path: NPOI gives a path it read decoded, and one it was given
        // (this save's added links) encoded, as MS-XLS VirtualPath: 0x01 then 0x01 and a drive
        // letter, 0x01 '@' for a UNC share or 0x02 for the drive's root; 0x03 between folders and
        // 0x04 for a parent folder.
        private static string? DecodedBookPath(string? url)
        {
            if (string.IsNullOrEmpty(url))
                return null;
            if (url[0] != '\u0001')
                return url;

            var path = new StringBuilder();
            var index = 1;
            if (index < url.Length && url[index] == '\u0005')
                return null; // a web address
            if (index + 1 < url.Length && url[index] == '\u0001')
            {
                if (url[index + 1] == '@')
                    path.Append(@"\\");
                else
                    path.Append(url[index + 1]).Append(@":\");
                index += 2;
            }
            else if (index < url.Length && url[index] == '\u0002')
            {
                path.Append('\\');
                index++;
            }

            for (; index < url.Length; index++)
            {
                path.Append(url[index] switch
                {
                    '\u0003' => @"\",
                    '\u0004' => @"..\",
                    var ch => ch.ToString(),
                });
            }

            return path.ToString();
        }

        // The cached values of each sheet of a linked workbook: an XCT record with the number of
        // CRN records, then one CRN for each run of neighbouring cells in a row, as Excel writes
        // them. One CRN for each cell (as before) overflowed the XCT's 16-bit count past 65,535
        // cells, which left the count wrong and the rest of the file unreadable. The count is read as
        // a signed number when the file is opened again (NPOI), so a sheet that still needs more
        // than 32,767 runs keeps the first ones; the rest are counted for the warning.
        private const int MaxCachedRuns = short.MaxValue;

        private static List<NPOI.HSSF.Record.Record> CachedValueRecords(ExternalLinkModel link, int sheetCount, ref int notSaved)
        {
            var records = new List<NPOI.HSSF.Record.Record>();
            foreach (var sheet in link.CachedSheetData.Where(data => data.SheetId >= 0 && data.SheetId < sheetCount))
            {
                var cells = sheet.Values
                    .Where(entry => entry.Key.Row is >= 1 and <= BiffMaxRows && entry.Key.Col is >= 1 and <= BiffMaxColumns)
                    .Select(entry => (entry.Key, Data: CachedValueBytes(entry.Value)))
                    .Where(entry => entry.Data is not null)
                    .OrderBy(entry => entry.Key.Row).ThenBy(entry => entry.Key.Col)
                    .ToList();
                if (cells.Count == 0)
                    continue;

                var runs = CachedValueRuns(cells!);
                if (runs.Count > MaxCachedRuns)
                {
                    notSaved += runs.Skip(MaxCachedRuns).Sum(run => run.Count);
                    runs.RemoveRange(MaxCachedRuns, runs.Count - MaxCachedRuns);
                }

                var count = new byte[4];
                BitConverter.TryWriteBytes(count.AsSpan(0, 2), (ushort)runs.Count);
                BitConverter.TryWriteBytes(count.AsSpan(2, 2), (ushort)sheet.SheetId);
                records.Add(ReadRecord(NPOI.HSSF.Record.CRNCountRecord.sid, count));

                foreach (var run in runs)
                {
                    var crn = new byte[4 + run.Sum(cell => cell.Data.Length)];
                    crn[0] = (byte)(run[^1].Key.Col - 1);
                    crn[1] = (byte)(run[0].Key.Col - 1);
                    BitConverter.TryWriteBytes(crn.AsSpan(2, 2), (ushort)(run[0].Key.Row - 1));
                    var position = 4;
                    foreach (var cell in run)
                    {
                        cell.Data.CopyTo(crn, position);
                        position += cell.Data.Length;
                    }
                    records.Add(ReadRecord(NPOI.HSSF.Record.CRNRecord.sid, crn));
                }
            }
            return records;
        }

        // Cells in row order split into runs of neighbouring cells of one row, each small enough
        // for one record (8,224 bytes of data).
        private static List<List<((uint Row, uint Col) Key, byte[] Data)>> CachedValueRuns(
            List<((uint Row, uint Col) Key, byte[] Data)> cells)
        {
            const int MaxRecordData = 8224;
            var runs = new List<List<((uint Row, uint Col) Key, byte[] Data)>>();
            List<((uint Row, uint Col) Key, byte[] Data)>? current = null;
            var size = 0;
            foreach (var cell in cells)
            {
                if (current is null || current[^1].Key.Row != cell.Key.Row ||
                    current[^1].Key.Col + 1 != cell.Key.Col || size + cell.Data.Length > MaxRecordData)
                {
                    current = [];
                    runs.Add(current);
                    size = 4;
                }
                current.Add(cell);
                size += cell.Data.Length;
            }
            return runs;
        }

        // One cached value as a SerAr: a type byte, then 8 bytes, or a short string.
        private static byte[]? CachedValueBytes(ScalarValue value)
        {
            var data = new byte[9];
            switch (value)
            {
                case NumberValue number:
                    data[0] = 0x01;
                    BitConverter.TryWriteBytes(data.AsSpan(1), number.Value);
                    return data;
                case DateTimeValue date:
                    data[0] = 0x01;
                    BitConverter.TryWriteBytes(data.AsSpan(1), date.Value);
                    return data;
                case BoolValue boolean:
                    data[0] = 0x04;
                    data[1] = boolean.Value ? (byte)1 : (byte)0;
                    return data;
                case ErrorValue error when FormulaErrorCode(error.Code) is { } code:
                    data[0] = 0x10;
                    data[1] = code;
                    return data;
                case TextValue { Value.Length: <= 255 } text:
                    var chars = Encoding.Unicode.GetBytes(text.Value);
                    var stringData = new byte[4 + chars.Length];
                    stringData[0] = 0x02;
                    BitConverter.TryWriteBytes(stringData.AsSpan(1, 2), (ushort)text.Value.Length);
                    stringData[3] = 0x01;
                    chars.CopyTo(stringData, 4);
                    return stringData;
                default:
                    return null;
            }
        }

        private static byte? FormulaErrorCode(string code) => code switch
        {
            "#NULL!" => 0x00,
            "#DIV/0!" => 0x07,
            "#VALUE!" => 0x0F,
            "#REF!" => 0x17,
            "#NAME?" => 0x1D,
            "#NUM!" => 0x24,
            "#N/A" => 0x2A,
            _ => null,
        };

        // NPOI's CRN records have no setters, so they are read from the bytes Excel would write.
        private static NPOI.HSSF.Record.Record ReadRecord(short sid, byte[] data)
        {
            var bytes = new byte[4 + data.Length];
            BitConverter.TryWriteBytes(bytes.AsSpan(0, 2), sid);
            BitConverter.TryWriteBytes(bytes.AsSpan(2, 2), (ushort)data.Length);
            data.CopyTo(bytes, 4);
            var input = new NPOI.HSSF.Record.RecordInputStream(new MemoryStream(bytes));
            input.NextRecord();
            return sid == NPOI.HSSF.Record.CRNCountRecord.sid
                ? new NPOI.HSSF.Record.CRNCountRecord(input)
                : new NPOI.HSSF.Record.CRNRecord(input);
        }

        // A link target as the encoded path a SUPBOOK record keeps (MS-XLS VirtualPath): 0x01 marks
        // an encoded path, 0x01 plus a drive letter (or @ and a server) a volume, 0x03 a folder
        // separator and 0x04 a parent folder. A web address is 0x05, its length and the address,
        // as Excel writes it. A path Excel cannot hold this way is left out.
        private static string? EncodedBookPath(string? targetUri)
        {
            if (string.IsNullOrWhiteSpace(targetUri))
                return null;

            if (Uri.TryCreate(targetUri, UriKind.Absolute, out var web) &&
                (web.Scheme == Uri.UriSchemeHttp || web.Scheme == Uri.UriSchemeHttps || web.Scheme == Uri.UriSchemeFtp))
            {
                var address = Uri.UnescapeDataString(targetUri);
                return address.Length is > 0 and <= 255 ? "\u0001\u0005" + (char)address.Length + address : null;
            }

            var path = Uri.TryCreate(targetUri, UriKind.Absolute, out var uri)
                ? uri.IsFile ? uri.LocalPath : null
                : Uri.UnescapeDataString(targetUri).Replace('/', '\\');
            if (string.IsNullOrEmpty(path))
                return null;

            var encoded = new StringBuilder("\u0001");
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                encoded.Append("\u0001@");
                path = path[2..];
            }
            else if (path.Length >= 2 && path[1] == ':' && char.IsLetter(path[0]))
            {
                encoded.Append('\u0001').Append(path[0]);
                path = path[2..].TrimStart('\\');
            }
            else if (path.StartsWith('\\'))
            {
                // From the root of the workbook's own drive (MS-XLS VirtualPath 0x02).
                encoded.Append('\u0002');
            }

            foreach (var part in path.Split('\\'))
            {
                if (part == "..")
                    encoded.Append('\u0004');
                else if (part is not ("" or "."))
                    encoded.Append(part).Append('\u0003');
            }

            if (encoded[^1] == '\u0003')
                encoded.Length--;
            return encoded.ToString();
        }

        // The formula as NPOI parses it: no leading "=", and [n] external workbook indexes as the
        // workbook names the SUPBOOK records hold.
        // Excel calls a prefixed function through a hidden NAME of the workbook (flags: hidden,
        // function, macro, procedure, as Excel writes them). Without one NPOI stores the call as an
        // add-in function, which Excel shows as @@_xlfn.DAYS(...) and #NAME?.
        private static readonly System.Reflection.FieldInfo NameRecordField =
            typeof(HSSFName).GetField("_definedNameRec", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        // Names made so NPOI parses a call to a function Excel does not have (=MYUDF(B1:B3)); their
        // function flag is cleared before the file is written, as Excel writes them.
        private readonly HashSet<string> _undefinedFunctionNames = new(StringComparer.OrdinalIgnoreCase);

        // A call to a function neither Excel nor the workbook defines (a user-defined function of a
        // workbook or add-in that is not there) is stored as Excel stores it: a name with no formula,
        // called with PtgFuncVar 255. NPOI's parser makes such a call a name only when the name is a
        // function's, so it is marked as one until the cells are written. Without it the save kept
        // the formula's value (#NAME?).
        private void AddUndefinedFunctionNames(string formula)
        {
            foreach (var name in ExcelFunctionPrefixes.CalledNames(formula))
            {
                if (name.StartsWith("_xl", StringComparison.OrdinalIgnoreCase) ||
                    NPOI.SS.Formula.Function.FunctionMetadataRegistry.GetFunctionByName(name.ToUpperInvariant()) is not null ||
                    NPOI.SS.Formula.Atp.AnalysisToolPak.IsATPFunction(name) ||
                    IsWorkbookName(name))
                {
                    continue;
                }

                if (_hssf.GetName(name) is HSSFName existing)
                {
                    // Only an empty name, as Excel writes for such a call; a name with a formula is
                    // the user's, and the formula keeps its value as before.
                    if (NameRecordField.GetValue(existing) is NPOI.HSSF.Record.NameRecord { NameDefinition.Length: 0 } record &&
                        !record.IsFunctionName)
                    {
                        record.OptionFlag |= 0x0002;
                        _undefinedFunctionNames.Add(name);
                    }

                    continue;
                }

                var created = (HSSFName)_hssf.CreateName();
                created.NameName = name;
                if (NameRecordField.GetValue(created) is NPOI.HSSF.Record.NameRecord createdRecord)
                {
                    createdRecord.OptionFlag = 0x0002;
                    _undefinedFunctionNames.Add(name);
                }
                else
                {
                    created.SetFunction(true);
                }
            }
        }

        private bool IsWorkbookName(string name) =>
            _workbook.NamedRanges.ContainsKey(name) || _workbook.NamedFormulas.ContainsKey(name) ||
            _workbook.ScopedNamedRanges.Keys.Any(key => string.Equals(key.Name, name, StringComparison.OrdinalIgnoreCase)) ||
            _workbook.ScopedNamedFormulas.Keys.Any(key => string.Equals(key.Name, name, StringComparison.OrdinalIgnoreCase));

        // Clears the function flag AddUndefinedFunctionNames set, as Excel writes these names.
        private void ClearUndefinedFunctionFlags()
        {
            foreach (var name in _undefinedReferenceNames)
            {
                if (_hssf.GetName(name) is HSSFName definedName &&
                    NameRecordField.GetValue(definedName) is NPOI.HSSF.Record.NameRecord record)
                {
                    record.NameDefinition = [];
                }
            }

            foreach (var name in _undefinedFunctionNames)
            {
                if (_hssf.GetName(name) is HSSFName definedName &&
                    NameRecordField.GetValue(definedName) is NPOI.HSSF.Record.NameRecord { NameDefinition.Length: 0 } record)
                {
                    record.OptionFlag = (short)(record.OptionFlag & ~0x0002);
                }
            }
        }

        private void AddFunctionNames(string formula)
        {
            foreach (var name in ExcelFunctionPrefixes.PrefixedCalls(formula))
            {
                if (_hssf.GetName(name) is not null)
                    continue;
                var created = (HSSFName)_hssf.CreateName();
                created.NameName = name;
                if (NameRecordField.GetValue(created) is NPOI.HSSF.Record.NameRecord record)
                    record.OptionFlag = 0x000B;
                else
                    created.SetFunction(true);
            }
        }

        // The grouping parentheses the last ToBiffFormula added around an intersection passed to a
        // function (see ExcelIntersectionArguments), for StripAddedParentheses to take out again.
        private IReadOnlyList<int> _addedParentheses = [];

        private string ToBiffFormula(string formula) =>
            ExcelIntersectionArguments.Wrap(ToBiffFormulaText(formula), out _addedParentheses);

        private NPOI.SS.Formula.PTG.Ptg[] StripAddedParentheses(NPOI.SS.Formula.PTG.Ptg[] tokens) =>
            ExcelIntersectionArguments.Strip(tokens, _addedParentheses);

        private string ToBiffFormulaText(string formula)
        {
            // Functions newer than the format are stored as names with Excel's prefix
            // (_xlfn.CONCAT); a bare name is an unknown function to Excel, which shows #NAME?.
            formula = ExcelFunctionPrefixes.AddToBiff8Calls(NormalizeFormula(formula));
            AddFunctionNames(formula);
            AddUndefinedFunctionNames(formula);
            if (formula.Contains("'[", StringComparison.Ordinal))
                formula = ToNpoiSheetSpans(WithFileBookNames(formula));
            if (_externalBookNames.Count == 0 || !formula.Contains('['))
                return formula;

            var result = new StringBuilder(formula.Length);
            var inString = false;
            for (var position = 0; position < formula.Length; position++)
            {
                var ch = formula[position];
                if (ch == '"')
                    inString = !inString;

                if (!inString && ch == '[' && IsExternalIndexStart(formula, position) &&
                    formula.IndexOf(']', position) is var end and > 0 &&
                    int.TryParse(formula.AsSpan(position + 1, end - position - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var bookIndex) &&
                    _externalBookNames.TryGetValue(bookIndex, out var bookName))
                {
                    result.Append('[').Append(bookName).Append(']');
                    position = end;
                    continue;
                }

                result.Append(ch);
            }

            return result.ToString();
        }

        // An external index follows an operator, a bracket, a comma, a quote or the start, never a
        // name (Table1[1] is a structured reference).
        private static bool IsExternalIndexStart(string formula, int position) =>
            position == 0 || !(char.IsLetterOrDigit(formula[position - 1]) || formula[position - 1] is '_' or '.' or ']' or '\\');

        private void WriteCachedFormulaValue(ICell cell, ScalarValue value)
        {
            switch (value)
            {
                case NumberValue number:
                    cell.SetCellValue(number.Value);
                    break;
                case DateTimeValue date:
                    cell.SetCellValue(ToBiffSerial(date));
                    break;
                case BoolValue boolean:
                    cell.SetCellValue(boolean.Value);
                    break;
                case TextValue text:
                    cell.SetCellValue(TruncateText(text.Value));
                    break;
                case ErrorValue error:
                    cell.SetCellErrorValue(ToBiffErrorCode(error));
                    break;
            }
        }

        private void WriteValue(ICell cell, ScalarValue value)
        {
            switch (value)
            {
                case NumberValue number when double.IsFinite(number.Value):
                    cell.SetCellValue(number.Value);
                    break;
                case NumberValue:
                    cell.SetCellErrorValue(FormulaError.NUM.Code);
                    break;
                case DateTimeValue date:
                    cell.SetCellValue(ToBiffSerial(date));
                    break;
                case BoolValue boolean:
                    cell.SetCellValue(boolean.Value);
                    break;
                case TextValue text when _sourceRichText.TryGetValue((cell.RowIndex, cell.ColumnIndex), out var rich) &&
                    string.Equals(rich.String, text.Value, StringComparison.Ordinal):
                    cell.SetCellValue(rich);
                    break;
                case TextValue text:
                    cell.SetCellValue(TruncateText(text.Value));
                    break;
                case ErrorValue error:
                    cell.SetCellErrorValue(ToBiffErrorCode(error));
                    break;
                default:
                    cell.SetBlank();
                    break;
            }
        }

        // A model date is a serial in the workbook's own date system. A file that came from BIFF8
        // keeps its date system, so the serial is written as-is; a fresh BIFF8 file uses the 1900
        // system, so a 1904-system serial is shifted.
        private double ToBiffSerial(DateTimeValue date) =>
            _source is null && _workbook.Uses1904DateSystem ? date.Value + Date1904EpochOADate : date.Value;

        private string TruncateText(string text)
        {
            if (text.Length <= BiffMaxTextLength)
                return text;
            _textTruncated++;
            return text[..BiffMaxTextLength];
        }

        private static byte ToBiffErrorCode(ErrorValue error)
        {
            try
            {
                return FormulaError.ForString(error.Code).Code;
            }
            catch (ArgumentException)
            {
                return FormulaError.NA.Code;
            }
        }

        private ICellStyle? ResolveStyle(StyleId styleId)
        {
            if (_xfIndexByStyleId.TryGetValue(styleId, out var cachedIndex))
                return _hssf.GetCellStyleAt(cachedIndex);

            if (_source?.SourceXfIndexByStyleId.TryGetValue(styleId, out var sourceIndex) == true &&
                sourceIndex < _hssf.NumCellStyles)
            {
                _xfIndexByStyleId[styleId] = sourceIndex;
                return _hssf.GetCellStyleAt(sourceIndex);
            }

            ModelCellStyle modelStyle;
            try
            {
                modelStyle = _workbook.GetStyle(styleId);
            }
            catch (Exception exception) when (exception is ArgumentException or KeyNotFoundException or IndexOutOfRangeException)
            {
                return null;
            }

            HSSFCellStyle created;
            try
            {
                created = (HSSFCellStyle)_hssf.CreateCellStyle();
            }
            catch (InvalidOperationException)
            {
                // BIFF8 allows about 4,000 cell formats per file.
                _stylesOverLimit++;
                return null;
            }

            ApplyStyle(modelStyle, created);
            _xfIndexByStyleId[styleId] = created.Index;
            return created;
        }

        private void ApplyStyle(ModelCellStyle style, HSSFCellStyle target)
        {
            var theme = _workbook.Theme;
            target.DataFormat = _hssf.CreateDataFormat().GetFormat(string.IsNullOrEmpty(style.NumberFormat) ? "General" : style.NumberFormat);
            target.Alignment = ToNpoiHorizontalAlignment(style.HorizontalAlignment);
            target.VerticalAlignment = ToNpoiVerticalAlignment(style.VerticalAlignment);
            target.WrapText = style.WrapText;
            target.ShrinkToFit = style.ShrinkToFit;
            target.Indention = (short)Math.Clamp(style.IndentLevel, 0, 15);
            target.Rotation = ToBiffRotation(style.TextRotation);
            target.IsLocked = style.Locked;
            target.IsHidden = style.Hidden;

            var fillColor = style.ResolveFillColor(theme);
            var pattern = ToNpoiFillPattern(style.FillPatternStyle, fillColor.HasValue);
            target.FillPattern = pattern;
            if (pattern != FillPattern.NoFill)
            {
                if (pattern == FillPattern.SolidForeground)
                {
                    target.FillForegroundColor = PaletteIndex(fillColor ?? CellColor.White);
                }
                else
                {
                    target.FillForegroundColor = PaletteIndex(style.ResolveFillPatternColor(theme) ?? CellColor.Black);
                    target.FillBackgroundColor = PaletteIndex(fillColor ?? CellColor.White);
                }
            }

            ApplyBorder(style.BorderTop, theme, value => target.BorderTop = value, value => target.TopBorderColor = value);
            ApplyBorder(style.BorderRight, theme, value => target.BorderRight = value, value => target.RightBorderColor = value);
            ApplyBorder(style.BorderBottom, theme, value => target.BorderBottom = value, value => target.BottomBorderColor = value);
            ApplyBorder(style.BorderLeft, theme, value => target.BorderLeft = value, value => target.LeftBorderColor = value);
            ApplyDiagonalBorders(style, theme, target);

            target.SetFont(ResolveFont(style, theme));
        }

        private void ApplyBorder(CellBorder border, WorkbookTheme theme, Action<NPOI.SS.UserModel.BorderStyle> setStyle, Action<short> setColor)
        {
            var npoiStyle = ToNpoiBorderStyle(border.Style);
            setStyle(npoiStyle);
            if (npoiStyle != NPOI.SS.UserModel.BorderStyle.None)
                setColor(PaletteIndex(border.ResolveColor(theme)));
        }

        // BIFF keeps one diagonal line style and color, drawn down, up or both ways (Backward is
        // the down diagonal, from the top-left corner). When both are set, the down one's wins.
        private void ApplyDiagonalBorders(ModelCellStyle style, WorkbookTheme theme, ICellStyle target)
        {
            var down = style.BorderDiagonalDown.Style != ModelBorderStyle.None;
            var up = style.BorderDiagonalUp.Style != ModelBorderStyle.None;
            if (!down && !up)
                return;

            var border = down ? style.BorderDiagonalDown : style.BorderDiagonalUp;
            target.BorderDiagonal = down && up ? BorderDiagonal.Both : down ? BorderDiagonal.Backward : BorderDiagonal.Forward;
            target.BorderDiagonalLineStyle = ToNpoiBorderStyle(border.Style);
            target.BorderDiagonalColor = PaletteIndex(border.ResolveColor(theme));
        }

        // A new .xls starts with NPOI's Arial 10 as its Normal font, which every unformatted cell
        // (and the unformatted part of a rich text cell) is drawn in. The workbook's own default
        // font goes there instead, as Excel writes it; fonts 1-3 are its built-in variants.
        private void ApplyDefaultFont()
        {
            var style = _workbook.GetStyle(StyleId.Default);
            var name = style.ResolveEffectiveFontName(_workbook.Theme);
            var height = (short)Math.Clamp((int)Math.Round(style.FontSize * 20), 20, 409 * 20);
            for (short index = 0; index < Math.Min((short)4, _hssf.NumberOfFonts); index++)
            {
                var font = _hssf.GetFontAt(index);
                font.FontName = name;
                font.FontHeight = height;
            }
        }

        // A text cell's formatting runs (a word in red or bold), when the source file's own runs did
        // not already go in: without this a new .xls (an .xlsx saved as .xls) lost them. Each run's
        // font is the cell's own with the run's properties over it, as Excel draws it.
        private void WriteRichTextRuns(Sheet modelSheet, CellAddress address, Cell modelCell, ICell cell)
        {
            if (modelCell.Value is not TextValue text || cell.CellType != CellType.String)
                return;

            modelSheet.RichTextRuns.TryGetValue(address, out var runs);
            // The source file's runs went back in when the text is unchanged. They stay only while
            // the model still has the same runs: ones changed or cleared in FreeX replace them.
            if (cell.RichStringCellValue is HSSFRichTextString { NumFormattingRuns: > 0 } sourceRich)
            {
                var sourceRuns = ReadRichTextRuns(_hssf, sourceRich);
                if (runs is null ? sourceRuns is null : sourceRuns is not null && runs.SequenceEqual(sourceRuns))
                    return;
                cell.SetCellValue(TruncateText(text.Value));
            }

            if (runs is null || runs.Count == 0 ||
                !string.Equals(string.Concat(runs.Select(run => run.Text)), text.Value, StringComparison.Ordinal) ||
                text.Value.Length > BiffMaxTextLength)
            {
                return;
            }

            var theme = _workbook.Theme;
            var baseStyle = _workbook.GetStyle(modelCell.StyleId);
            var rich = new HSSFRichTextString(text.Value);
            var start = 0;
            foreach (var run in runs)
            {
                var end = start + run.Text.Length;
                if (end > start && HasFontProperties(run))
                {
                    var runStyle = RunStyle(baseStyle, run, theme);
                    if (FindFont(runStyle, theme) is { } font)
                        rich.ApplyFont(start, end, font);
                    else if (_hssf.NumberOfFonts < MaxRunFonts)
                        rich.ApplyFont(start, end, ResolveFont(runStyle, theme));
                    else
                        _runFontsOverLimit++;
                }

                start = end;
            }

            if (rich.NumFormattingRuns > 0)
                cell.SetCellValue(rich);
        }

        private static bool HasFontProperties(CellTextRun run) =>
            run.Bold is not null || run.Italic is not null || run.Underline is not null || run.Strikethrough is not null ||
            run.FontName is not null || run.FontSize is not null || run.FontColor is not null ||
            run.VertAlign != CellTextRunVertAlign.None || run.DoubleUnderline is not null || run.AccountingUnderline is not null;

        private readonly Dictionary<Sheet, Dictionary<CellAddress, IReadOnlyList<CellTextRun>>> _resolvedCommentRuns = [];

        // A note's text with its formatting runs (see Sheet.CommentRuns); runs fill in from Excel's
        // note font, Tahoma 9.
        private HSSFRichTextString CommentString(Sheet modelSheet, CellAddress address, string text)
        {
            var rich = new HSSFRichTextString(text);
            if (!_resolvedCommentRuns.TryGetValue(modelSheet, out var sheetRuns))
                _resolvedCommentRuns[modelSheet] = sheetRuns = modelSheet.ResolveCommentRuns();
            if (sheetRuns.GetValueOrDefault(address) is not { } runs)
                return rich;

            var theme = _workbook.Theme;
            var baseStyle = _workbook.GetStyle(StyleId.Default).Clone();
            baseStyle.FontName = "Tahoma";
            baseStyle.FontScheme = CellFontScheme.None;
            baseStyle.FontSize = 9;
            baseStyle.FontThemeColor = null;
            baseStyle.FontColor = new CellColor(0, 0, 0);
            var start = 0;
            foreach (var run in runs)
            {
                var end = start + run.Text.Length;
                if (end > start && HasFontProperties(run))
                {
                    var runStyle = RunStyle(baseStyle, run, theme);
                    if (FindFont(runStyle, theme) is { } font)
                        rich.ApplyFont(start, end, font);
                    else if (_hssf.NumberOfFonts < MaxRunFonts)
                        rich.ApplyFont(start, end, ResolveFont(runStyle, theme));
                    else
                        _runFontsOverLimit++;
                }

                start = end;
            }

            return rich;
        }

        private ModelCellStyle RunStyle(ModelCellStyle baseStyle, CellTextRun run, WorkbookTheme theme)
        {
            var style = baseStyle.Clone();
            if (run.Bold is { } bold) style.Bold = bold;
            if (run.Italic is { } italic) style.Italic = italic;
            if (run.Underline is { } underline) style.Underline = underline;
            if (run.DoubleUnderline is { } doubleUnderline) style.DoubleUnderline = doubleUnderline && style.Underline;
            if (run.AccountingUnderline is { } accountingUnderline) style.AccountingUnderline = accountingUnderline && style.Underline;
            if (run.Strikethrough is { } strikethrough) style.Strikethrough = strikethrough;
            if (run.FontName is { } fontName)
            {
                style.FontName = fontName;
                style.FontScheme = CellFontScheme.None;
            }

            if (run.FontSize is { } fontSize) style.FontSize = fontSize;
            if (run.FontColor is { Kind: not CellRunColorKind.Auto } color)
            {
                style.FontColor = color.Resolve(theme, _workbook.IndexedColors);
                style.FontThemeColor = null;
            }

            if (run.VertAlign != CellTextRunVertAlign.None)
            {
                style.Superscript = run.VertAlign == CellTextRunVertAlign.Superscript;
                style.Subscript = run.VertAlign == CellTextRunVertAlign.Subscript;
            }

            return style;
        }

        // Checked in Excel: a file with 1,100 FONT records opens, but text using a font past about
        // the 1,024th is shown in the default font. 700 are shown as written. A run that would need
        // a new font past this count keeps the cell's font, and the save warns.
        internal const int MaxRunFonts = 1000;

        private static FontUnderlineType UnderlineType(ModelCellStyle style) =>
            !style.Underline ? FontUnderlineType.None
            : style.AccountingUnderline ? style.DoubleUnderline ? FontUnderlineType.DoubleAccounting : FontUnderlineType.SingleAccounting
            : style.DoubleUnderline ? FontUnderlineType.Double : FontUnderlineType.Single;

        private IFont? FindFont(ModelCellStyle style, WorkbookTheme theme)
        {
            var name = style.ResolveEffectiveFontName(theme);
            var height = (short)Math.Clamp((int)Math.Round(style.FontSize * 20), 20, 409 * 20);
            var underline = UnderlineType(style);
            var typeOffset = style.Superscript
                ? FontSuperScript.Super
                : style.Subscript ? FontSuperScript.Sub : FontSuperScript.None;
            return _hssf.FindFont(style.Bold, PaletteIndex(style.ResolveFontColor(theme)), height, name, style.Italic, style.Strikethrough, typeOffset, underline);
        }

        private IFont ResolveFont(ModelCellStyle style, WorkbookTheme theme)
        {
            var name = style.ResolveEffectiveFontName(theme);
            var height = (short)Math.Clamp((int)Math.Round(style.FontSize * 20), 20, 409 * 20);
            var color = PaletteIndex(style.ResolveFontColor(theme));
            var underline = UnderlineType(style);
            var typeOffset = style.Superscript
                ? FontSuperScript.Super
                : style.Subscript ? FontSuperScript.Sub : FontSuperScript.None;

            var existing = _hssf.FindFont(style.Bold, color, height, name, style.Italic, style.Strikethrough, typeOffset, underline);
            if (existing is not null)
                return existing;

            var font = _hssf.CreateFont();
            font.FontName = name;
            font.FontHeight = height;
            font.IsBold = style.Bold;
            font.IsItalic = style.Italic;
            font.IsStrikeout = style.Strikethrough;
            font.Underline = underline;
            font.TypeOffset = typeOffset;
            font.Color = color;
            return font;
        }

        // BIFF8 stores colors as indexes into a 56-entry palette (indexes 8-63). Reuse an exact
        // match; otherwise redefine a palette slot that no cell format or font in the file uses
        // (the same thing Excel does for custom colors); otherwise use the nearest existing color.
        private short PaletteIndex(CellColor color)
        {
            if (color == CellColor.Black)
                return HSSFColor.Black.Index;

            var key = $"{color.R:X2}{color.G:X2}{color.B:X2}";
            if (_paletteIndexByColor.TryGetValue(key, out var cached))
                return cached;

            var palette = _hssf.GetCustomPalette();
            var match = palette.FindColor(color.R, color.G, color.B);
            short index;
            if (match is not null)
            {
                index = match.Indexed;
            }
            else if (TryTakeFreePaletteSlot(out var freeSlot))
            {
                palette.SetColorAtIndex(freeSlot, color.R, color.G, color.B);
                index = freeSlot;
            }
            else
            {
                index = palette.FindSimilarColor(color.R, color.G, color.B)?.Indexed ?? HSSFColor.Automatic.Index;
            }

            _paletteIndexByColor[key] = index;
            return index;
        }

        private bool TryTakeFreePaletteSlot(out short slot)
        {
            if (_freePaletteSlots is null)
            {
                var used = new HashSet<short> { HSSFColor.Black.Index, HSSFColor.White.Index };
                for (short styleIndex = 0; styleIndex < _hssf.NumCellStyles; styleIndex++)
                {
                    var style = _hssf.GetCellStyleAt(styleIndex);
                    used.Add(style.FillForegroundColor);
                    used.Add(style.FillBackgroundColor);
                    used.Add(style.TopBorderColor);
                    used.Add(style.BottomBorderColor);
                    used.Add(style.LeftBorderColor);
                    used.Add(style.RightBorderColor);
                }

                for (short fontIndex = 0; fontIndex < _hssf.NumberOfFonts; fontIndex++)
                {
                    if (_hssf.GetFontAt(fontIndex) is { } font)
                        used.Add(font.Color);
                }

                // Take high slots first: the low ones hold the basic colors most files rely on.
                _freePaletteSlots = new Stack<short>(
                    Enumerable.Range(8, 56).Select(value => (short)value).Where(value => !used.Contains(value)));
            }

            return _freePaletteSlots.TryPop(out slot);
        }

        private void CollectWarnings()
        {
            if (_cellsOutsideGrid > 0 || _breaksOutsideGrid > 0)
            {
                var cells = _cellsOutsideGrid > 0 ? $"{_cellsOutsideGrid:N0} cell{(_cellsOutsideGrid == 1 ? "" : "s")}" : null;
                var breaks = _breaksOutsideGrid > 0 ? $"{_breaksOutsideGrid:N0} page break{(_breaksOutsideGrid == 1 ? "" : "s")}" : null;
                var what = cells is not null && breaks is not null ? $"{cells} and {breaks}" : cells ?? breaks;
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: {what} beyond row 65,536 or column IV could not be saved in the Excel 97-2003 format."));
            }

            if (_cachedLinkValuesNotSaved > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: {_cachedLinkValuesNotSaved:N0} value{(_cachedLinkValuesNotSaved == 1 ? "" : "s")} kept from a linked workbook could not be saved in the Excel 97-2003 format; the formulas that use {(_cachedLinkValuesNotSaved == 1 ? "it" : "them")} show the values again once the links are updated."));
            }

            if (_breaksOverLimit > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: A sheet can have 1,026 page breaks each way in the Excel 97-2003 format; {_breaksOverLimit:N0} more {(_breaksOverLimit == 1 ? "was" : "were")} not saved."));
            }

            if (_formulasStoredAsValues > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[formulas]: {_formulasStoredAsValues:N0} formula{(_formulasStoredAsValues == 1 ? " uses" : "s use")} features the Excel 97-2003 format cannot store, so {(_formulasStoredAsValues == 1 ? "its value was" : "their values were")} saved instead."));
            }

            if (_textTruncated > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: {_textTruncated:N0} cell{(_textTruncated == 1 ? "" : "s")} had text longer than 32,767 characters and {(_textTruncated == 1 ? "was" : "were")} shortened."));
            }

            if (_dataTablesNotSaved > 0)
                Warnings.Add(string.Create(CultureInfo.InvariantCulture, $"[xls-limits]: {_dataTablesNotSaved:N0} What-If data table{(_dataTablesNotSaved == 1 ? " is" : "s are")} beyond row 65,536 or column IV; {(_dataTablesNotSaved == 1 ? "its" : "their")} results were saved as values."));
            if (_tablesNotSaved > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: {_tablesNotSaved:N0} table{(_tablesNotSaved == 1 ? " is" : "s are")} beyond row 65,536 or column IV, or {(_tablesNotSaved == 1 ? "has" : "have")} column names the Excel 97-2003 format cannot hold; the cells were saved without the table."));
            }

            if (_validationsOnOtherSheets > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: {_validationsOnOtherSheets:N0} data validation rule{(_validationsOnOtherSheets == 1 ? " refers" : "s refer")} to another sheet, which the Excel 97-2003 format cannot hold; {(_validationsOnOtherSheets == 1 ? "it was" : "they were")} not saved. A defined name for the cells keeps such a rule."));
            }

            if (_validationsNotSaved > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: {_validationsNotSaved:N0} data validation rule{(_validationsNotSaved == 1 ? " is" : "s are")} beyond row 65,536 or column IV, or {(_validationsNotSaved == 1 ? "has" : "have")} a list or formula the Excel 97-2003 format cannot hold; {(_validationsNotSaved == 1 ? "it was" : "they were")} not saved."));
            }

            if (_validationTextsShortened > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: {_validationTextsShortened:N0} data validation rule{(_validationTextsShortened == 1 ? " has" : "s have")} a title or message longer than the Excel 97-2003 format holds (32 characters for a title, 255 for an input message, 225 for an error message); the text was shortened."));
            }

            AddConditionalFormatWarnings();

            if (_tableFiltersDropped > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: {_tableFiltersDropped:N0} table filter{(_tableFiltersDropped == 1 ? "" : "s")} use criteria the Excel 97-2003 format cannot hold (such as date groups or icons). The rows {(_tableFiltersDropped == 1 ? "it" : "they")} hid stay hidden, with no filter showing why."));
            }

            if (_sheetFiltersDropped > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: FreeX cannot yet save a sheet filter in the Excel 97-2003 format; the filter on {_sheetFiltersDropped:N0} sheet{(_sheetFiltersDropped == 1 ? " was" : "s were")} not saved. The rows it hid stay hidden, with no filter showing why."));
            }

            if (_runFontsOverLimit > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: The workbook uses more fonts than Excel shows in the Excel 97-2003 format; {_runFontsOverLimit:N0} formatted run{(_runFontsOverLimit == 1 ? " was" : "s were")} saved in the cell's font."));
            }

            if (_stylesOverLimit > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: The workbook uses more cell formats than the Excel 97-2003 format allows; {_stylesOverLimit:N0} format{(_stylesOverLimit == 1 ? " was" : "s were")} replaced with the default format."));
            }
        }

        private static double PixelsToPoints(double pixels) => pixels * 72.0 / 96.0;

        private static short ToBiffRotation(int rotation) =>
            rotation switch
            {
                255 => 255,
                < 0 => (short)Math.Clamp(90 - rotation, 91, 180),
                _ => (short)Math.Clamp(rotation, 0, 90)
            };

        private static NPOI.SS.UserModel.HorizontalAlignment ToNpoiHorizontalAlignment(ModelHorizontalAlignment alignment) =>
            alignment switch
            {
                ModelHorizontalAlignment.Left => NPOI.SS.UserModel.HorizontalAlignment.Left,
                ModelHorizontalAlignment.Center => NPOI.SS.UserModel.HorizontalAlignment.Center,
                ModelHorizontalAlignment.Right => NPOI.SS.UserModel.HorizontalAlignment.Right,
                ModelHorizontalAlignment.Justify => NPOI.SS.UserModel.HorizontalAlignment.Justify,
                ModelHorizontalAlignment.Distributed => NPOI.SS.UserModel.HorizontalAlignment.Distributed,
                ModelHorizontalAlignment.Fill => NPOI.SS.UserModel.HorizontalAlignment.Fill,
                ModelHorizontalAlignment.CenterAcrossSelection => NPOI.SS.UserModel.HorizontalAlignment.CenterSelection,
                _ => NPOI.SS.UserModel.HorizontalAlignment.General
            };

        private static NPOI.SS.UserModel.VerticalAlignment ToNpoiVerticalAlignment(ModelVerticalAlignment alignment) =>
            alignment switch
            {
                ModelVerticalAlignment.Top => NPOI.SS.UserModel.VerticalAlignment.Top,
                ModelVerticalAlignment.Center => NPOI.SS.UserModel.VerticalAlignment.Center,
                ModelVerticalAlignment.Justify => NPOI.SS.UserModel.VerticalAlignment.Justify,
                ModelVerticalAlignment.Distributed => NPOI.SS.UserModel.VerticalAlignment.Distributed,
                _ => NPOI.SS.UserModel.VerticalAlignment.Bottom
            };

        private static NPOI.SS.UserModel.BorderStyle ToNpoiBorderStyle(ModelBorderStyle style) =>
            style switch
            {
                ModelBorderStyle.Thin => NPOI.SS.UserModel.BorderStyle.Thin,
                ModelBorderStyle.Medium => NPOI.SS.UserModel.BorderStyle.Medium,
                ModelBorderStyle.Thick => NPOI.SS.UserModel.BorderStyle.Thick,
                ModelBorderStyle.Dashed => NPOI.SS.UserModel.BorderStyle.Dashed,
                ModelBorderStyle.Dotted => NPOI.SS.UserModel.BorderStyle.Dotted,
                ModelBorderStyle.Double => NPOI.SS.UserModel.BorderStyle.Double,
                ModelBorderStyle.None => NPOI.SS.UserModel.BorderStyle.None,
                _ => NPOI.SS.UserModel.BorderStyle.Thin
            };

        private static FillPattern ToNpoiFillPattern(CellFillPatternStyle pattern, bool hasFillColor) =>
            pattern == CellFillPatternStyle.None
                ? hasFillColor ? FillPattern.SolidForeground : FillPattern.NoFill
                : (FillPattern)Math.Max(0, Array.IndexOf(BiffFillPatterns, pattern));
    }
}

public sealed partial class NativeJsonAdapter
{
    // Use the native model projections rather than serializing the entire workbook. Cell edits
    // must not trigger the warning, and drawing payloads must be compared by content.
    internal static IReadOnlyDictionary<SheetId, string> CreateLegacyUnmodeledFeatureFingerprint(Workbook workbook) =>
        workbook.Sheets.ToDictionary(sheet => sheet.Id, sheet => CreateLegacyUnmodeledFeatureFingerprint(workbook, sheet));

    // The fingerprint of a sheet with none of these features.
    internal static string EmptyLegacyUnmodeledFeatureFingerprint { get; } =
        CreateLegacyUnmodeledFeatureFingerprint(new Workbook("empty"), new Workbook("empty").AddSheet("Sheet1"));

    // One hash for each kind of object, "kind=hash;...", so a save can name the kinds that changed.
    private static string CreateLegacyUnmodeledFeatureFingerprint(Workbook workbook, Sheet sheet) =>
        string.Join(";", LegacyUnmodeledFeatureContents(workbook, sheet)
            .Select(kind => kind.Name + "=" + HashOf(kind.Content)));

    internal static IEnumerable<(string Name, object Content)> LegacyUnmodeledFeatureContents(Workbook workbook, Sheet sheet)
    {
        yield return ("conditional formats", sheet.ConditionalFormats.Select(FromConditionalFormat));
        yield return ("data validations", sheet.DataValidations.Select(validation => ToDataValidationDto(validation, sheet.Id)));
        yield return ("pictures", sheet.Pictures.Select(NativeJsonVisualDtoMapper.FromPicture));
        yield return ("shapes", sheet.DrawingShapes.Select(NativeJsonVisualDtoMapper.FromDrawingShape));
        yield return ("text boxes", sheet.TextBoxes.Select(NativeJsonVisualDtoMapper.FromTextBox));
        yield return ("charts", sheet.Charts.Select(chart => ToChartDto(workbook, sheet.Id, chart)));
        yield return ("form controls", sheet.FormControls.Select(ToFormControlDto));
        yield return ("pivot tables", sheet.PivotTables.Count);
        yield return ("sparklines", sheet.Sparklines.Count);
        yield return ("embedded objects", sheet.OleObjects.Count);
    }

    private static string HashOf(object content)
    {
        using var sha = SHA256.Create();
        using (var stream = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write))
        {
            JsonSerializer.Serialize(stream, content, SaveOptions);
            stream.FlushFinalBlock();
        }
        return Convert.ToHexString(sha.Hash!)[..16];
    }
}
