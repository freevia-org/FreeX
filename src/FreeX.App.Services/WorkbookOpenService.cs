using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public sealed class WorkbookOpenService
{
    private readonly Action<Workbook> _recalculateAllFormulas;
    private readonly Func<Stream, XlsxFeatureReport> _inspectXlsx;
    private readonly bool _hasCustomInspectXlsx;
    private readonly long _maxFileBytes;

    public WorkbookOpenService(
        Action<Workbook>? recalculateAllFormulas = null,
        Func<Stream, XlsxFeatureReport>? inspectXlsx = null,
        long maxFileBytes = WorkbookOpenSizeGuard.DefaultMaxFileBytes)
    {
        // The default used to be a no-op, so every host that did not pass its own delegate (the
        // Avalonia/macOS window, StartupWorkbookLoader, WorkbookFileWorkflow) opened formats that
        // carry no cached results -- CSV/TSV/text, where "=B2*C2" arrives as bare formula text --
        // with every formula cell blank until the user edited something. Excel calculates those
        // on open, so the default now does too, on a throwaway engine: the session that adopts
        // the workbook rebuilds its own dependency graph anyway (WorkbookSessionFactory.Create).
        _recalculateAllFormulas = recalculateAllFormulas ?? RecalculateWithFreshEngine;
        _inspectXlsx = inspectXlsx ?? XlsxFeatureInspector.Inspect;
        _hasCustomInspectXlsx = inspectXlsx is not null;
        _maxFileBytes = maxFileBytes;
    }

    public async Task<WorkbookOpenResult> LoadAsync(
        string path,
        IFileAdapter adapter,
        string extension,
        FileFormatDescriptor format,
        IProgress<WorkbookOpenProgressUpdate>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(format);
        cancellationToken.ThrowIfCancellationRequested();

        var openedFileInfo = new FileInfo(path);
        var fileBytes = openedFileInfo.Length;
        WorkbookOpenSizeGuard.EnsureFileWithinLimit(fileBytes, _maxFileBytes);
        // Snapshot the write time before any parsing so a later save can detect the file having
        // changed on disk since this open -- see WorkbookOpenResult.SourceLastWriteTimeUtc.
        var sourceLastWriteTimeUtc = openedFileInfo.LastWriteTimeUtc;
        ReportProgress(progress, WorkbookOpenPhase.Reading, TimeSpan.Zero, 8);

        XlsxFeatureReport? featureReport = null;
        var isOpenXmlExcelPackage = IsOpenXmlExcelPackageExtension(extension);
        var inspectFeaturesDuringLoad = isOpenXmlExcelPackage && adapter is XlsxFileAdapter && !_hasCustomInspectXlsx;
        if (isOpenXmlExcelPackage && !inspectFeaturesDuringLoad)
        {
            featureReport = await WorkbookProgressStageRunner.RunStageAsync(
                progress,
                WorkbookOpenPhase.Inspecting,
                8,
                16,
                WorkbookProgressStageRunner.EstimateStageDuration(fileBytes, secondsPerMegabyte: 0.5, floorSeconds: 0.4),
                cancellationToken,
                () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var fileStream = OpenFileStream(path);
                    return _inspectXlsx(fileStream);
                },
                CreateProgressUpdate,
                // R119-appservices-open-cancel-eager: safe to opt in -- this only ever touches a
                // private FileStream nothing else can reach, unlike WorkbookSaveService's Writing
                // stage which serializes the live, possibly shared Workbook (see
                // WorkbookProgressStageRunner.RunWorkAsync's doc comment for the full rationale).
                // Object reachability is not the whole story though: the abandoned work runs to
                // completion, so its FileStream keeps an OS-level share lock on the path after
                // Cancel has visibly returned. Overwriting or deleting that same file immediately
                // afterwards can therefore fail with IOException until the read finishes. The save
                // paths already report that as a normal I/O failure rather than crashing, so this
                // is a responsiveness trade-off, not a correctness hole -- but it is the reason a
                // cancelled open of a very large workbook can briefly block replacing it.
                observeCancellationEagerly: true).ConfigureAwait(false);
        }

        IReadOnlyList<string> loadWarnings = [];
        var parseStartPercent = inspectFeaturesDuringLoad ? 8 : 16;
        var workbook = await WorkbookProgressStageRunner.RunStageAsync(
            progress,
            WorkbookOpenPhase.Parsing,
            parseStartPercent,
            90,
            WorkbookProgressStageRunner.EstimateStageDuration(fileBytes, secondsPerMegabyte: 1.4, floorSeconds: 0.5),
            cancellationToken,
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var fileStream = OpenFileStream(path);
                if (adapter is XlsxFileAdapter xlsxAdapter)
                {
                    var result = xlsxAdapter.LoadWithWarnings(fileStream, inspectFeaturesDuringLoad);
                    cancellationToken.ThrowIfCancellationRequested();
                    loadWarnings = result.Warnings;
                    featureReport ??= result.FeatureReport;
                    return result.Workbook;
                }

                // R92-io-legacy-format-read-5-1/5-2/5-3: a legacy .xls/.xlsb open never gets an
                // XlsxFeatureReport (isOpenXmlExcelPackage above is false for these extensions), so
                // this Warnings list is the ONLY open-time signal the shell has for lossy legacy
                // features (values-only BIFF12/parse-failure fallback, undroppable VBA macros,
                // dropped embedded charts). ShowXlsxLoadWarningsIfNeeded already displays
                // loadWarnings unconditionally regardless of extension, so populating it here is
                // enough to wire the warning through to the user.
                if (adapter is XlsbFileAdapter xlsbAdapter)
                {
                    var xlsbResult = xlsbAdapter.LoadWithWarnings(fileStream, inspectFeaturesDuringLoad);
                    cancellationToken.ThrowIfCancellationRequested();
                    loadWarnings = xlsbResult.Warnings;
                    featureReport ??= xlsbResult.FeatureReport;
                    return xlsbResult.Workbook;
                }

                if (adapter is LegacyXlsFileAdapter legacyAdapter)
                {
                    var legacyResult = legacyAdapter.LoadWithWarnings(fileStream);
                    cancellationToken.ThrowIfCancellationRequested();
                    loadWarnings = legacyResult.Warnings;
                    return legacyResult.Workbook;
                }

                // R156-remediation-p4: unlike the row/col readers in the fallback branch below, these
                // three readers can drop a data-carrying record whose address is explicitly out of
                // range WITHOUT the loaded sheet's used range ever reaching the boundary -- SlkFileAdapter
                // and SpreadsheetXmlFileAdapter skip a record addressed past the limit rather than
                // clamping to it (SpreadsheetML's own ss:Index can jump straight past the limit on a
                // sparse sheet), and NativeJsonAdapter's TryGetCellAddress rejects an out-of-range
                // address before it ever becomes a CellAddress. The DetectGridLimitTruncationWarnings
                // heuristic below is therefore blind to a sparse source file in any of these three
                // formats, so each reports its own truncation directly via LoadWithWarnings instead.
                if (adapter is SlkFileAdapter slkAdapter)
                {
                    var slkResult = slkAdapter.LoadWithWarnings(fileStream);
                    cancellationToken.ThrowIfCancellationRequested();
                    loadWarnings = slkResult.Warnings;
                    return slkResult.Workbook;
                }
                if (adapter is SpreadsheetXmlFileAdapter spreadsheetXmlAdapter)
                {
                    var spreadsheetXmlResult = spreadsheetXmlAdapter.LoadWithWarnings(fileStream);
                    cancellationToken.ThrowIfCancellationRequested();
                    loadWarnings = spreadsheetXmlResult.Warnings;
                    return spreadsheetXmlResult.Workbook;
                }
                if (adapter is NativeJsonAdapter nativeJsonAdapter)
                {
                    var nativeJsonResult = nativeJsonAdapter.LoadWithWarnings(fileStream);
                    cancellationToken.ThrowIfCancellationRequested();
                    loadWarnings = nativeJsonResult.Warnings;
                    return nativeJsonResult.Workbook;
                }

                // Delimited readers cap their field storage at the grid boundary. Ask the
                // reader about discarded records directly, including sparse rows/columns.
                XlsxLoadResult? delimitedResult = adapter switch
                {
                    CsvFileAdapter csv => csv.LoadWithWarnings(fileStream),
                    CsvUtf8FileAdapter csvUtf8 => csvUtf8.LoadWithWarnings(fileStream),
                    DelimitedTextFileAdapter text => text.LoadWithWarnings(fileStream),
                    _ => null
                };
                if (delimitedResult is not null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    loadWarnings = delimitedResult.Warnings;
                    return delimitedResult.Workbook;
                }

                var loadedWorkbook = adapter.Load(fileStream);
                cancellationToken.ThrowIfCancellationRequested();
                // R156-appservices-open-fallback-grid-limit: every other importable format (CSV/TSV,
                // fixed-width PRN, Data Interchange DIF, dBase DBF, ODS, HTML/PDF table paste, ...)
                // lands here with no LoadWithWarnings counterpart the way XlsxFileAdapter/
                // LegacyXlsFileAdapter/SlkFileAdapter/SpreadsheetXmlFileAdapter/NativeJsonAdapter have
                // above -- their readers just stop writing cells once a row/column index passes
                // CellAddress.MaxRow/MaxCol (e.g. DelimitedTextWorkbookReader.Load's
                // "if (row > CellAddress.MaxRow) break;", mirrored in PrnFileAdapter/DbfFileAdapter/
                // DifFileAdapter/OdsFileAdapter.Read). A source file bigger than the grid therefore
                // previously opened "successfully" with zero signal that anything was dropped, and a
                // later Save over the original file would then unrecoverably lose that data. Every one
                // of those readers breaks exactly AT the boundary, so a sheet whose used range still
                // reaches FreeX's very last supported row/column is the same signal real Excel itself
                // uses to show its own "not all data was loaded" warning on this same gesture -- detect
                // it here (format-agnostically, since none of those readers expose a warning channel of
                // their own) instead of duplicating this check per-adapter.
                loadWarnings = DetectGridLimitTruncationWarnings(loadedWorkbook);
                return loadedWorkbook;
            },
            CreateProgressUpdate,
            // R119-appservices-open-cancel-eager: see the Inspecting stage above -- this parse only
            // ever builds a fresh, not-yet-published Workbook over a private FileStream.
            observeCancellationEagerly: true).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        // Links to other workbooks are kept relative to this file; a save to another folder
        // rewrites them from here (see Workbook.ExternalLinkBasePath).
        workbook.ExternalLinkBasePath = Path.GetFullPath(path);
        WorkbookOpenNormalizer.ApplyTextWorkbookSheetName(workbook, extension, Path.GetFileNameWithoutExtension(path));
        WorkbookOpenNormalizer.ApplyAutoRowHeightsForLargerFonts(workbook);

        // Excel applies pivot table AND structured table styles (PivotStyleLight16, TableStyleMedium2,
        // ...) dynamically rather than baking them into per-cell styles, so a pivot/table loaded from
        // xlsx has correct values but no header/banding formatting.  Materialize the styles onto the
        // loaded cells so they look like Excel.  This runs on the load's background thread.  When the
        // recalc branch below runs it rebases the patch-save snapshot (which captures the styling);
        // otherwise rebase here so the materialized styling persists through a later save instead of
        // being replaced by the original source bytes (the rebase keeps the SAVED file's tables part +
        // styles unchanged because the source package, not the materialized model, is what is written).
        var materializedDynamicStyles = adapter is XlsxFileAdapter &&
            (PivotTableRefreshService.ApplyLoadedPivotStyles(workbook) |
             StructuredTableStyleService.ApplyLoadedTableStyles(workbook));
        // Tables in an Excel 97-2003 file are drawn by their style too: Excel leaves their cells
        // unformatted (see LegacyXlsStructuredTables).
        if (adapter is LegacyXlsFileAdapter)
            StructuredTableStyleService.ApplyLoadedTableStyles(workbook);

        if (WorkbookFormulaScanner.HasFormulas(workbook) &&
            ShouldRecalculateLoadedFormulas(workbook, adapter, isOpenXmlExcelPackage))
        {
            await WorkbookProgressStageRunner.RunStageAsync(
                progress,
                WorkbookOpenPhase.Calculating,
                90,
                98,
                WorkbookProgressStageRunner.EstimateStageDuration(fileBytes, secondsPerMegabyte: 0.9, floorSeconds: 0.4),
                cancellationToken,
                () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    _recalculateAllFormulas(workbook);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (adapter is XlsxFileAdapter xlsxAdapter)
                        xlsxAdapter.RebaseLoadedPackageSnapshot(workbook);
                    return true;
                },
                CreateProgressUpdate,
                // R119-appservices-open-cancel-eager: `workbook` here is the same not-yet-published
                // instance built by the Parsing stage above -- nothing else can reach it until
                // LoadAsync returns, so eagerly observing cancellation is safe.
                observeCancellationEagerly: true).ConfigureAwait(false);
        }
        else
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Trusted cached values are kept as-is here. Real Excel still refreshes volatile
            // functions (NOW/TODAY/RAND/OFFSET/INDIRECT/...) on an Automatic-mode open even though
            // it does not force a full recalculation of the rest of the workbook, but that scoped
            // pass needs an accurate, already-built dependency graph to catch volatility hidden
            // behind a defined name (e.g. =SUM(SalesRange) where SalesRange=OFFSET(...)) -- so it
            // is left to the session engine that opens this workbook next
            // (WorkbookSessionFactory.Create runs it right after RebuildFormulaDependencies)
            // instead of duplicated here against a second, throwaway graph.
            if (materializedDynamicStyles && adapter is XlsxFileAdapter dynamicStyleAdapter)
                dynamicStyleAdapter.RebaseLoadedPackageSnapshot(workbook);
            ReportProgress(progress, WorkbookOpenPhase.Calculating, TimeSpan.Zero, 98);
        }
        cancellationToken.ThrowIfCancellationRequested();

        return new WorkbookOpenResult(
            workbook,
            featureReport,
            Path.GetFileNameWithoutExtension(path),
            format.OpensAsTemplate,
            loadWarnings,
            sourceLastWriteTimeUtc);
    }

    private static void ReportProgress(
        IProgress<WorkbookOpenProgressUpdate>? progress,
        WorkbookOpenPhase phase,
        TimeSpan elapsed,
        double? percent)
    {
        progress?.Report(new WorkbookOpenProgressUpdate(phase, elapsed, percent));
    }

    private static WorkbookOpenProgressUpdate CreateProgressUpdate(
        WorkbookOpenPhase phase,
        TimeSpan elapsed,
        double? percent) =>
        new(phase, elapsed, percent);

    private static FileStream OpenFileStream(string path)
    {
        return new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 1024 * 128,
            useAsync: true);
    }

    /// <summary>
    /// Detects the one signal available to the generic (non-xlsx/xls) load path: a sheet whose used
    /// range still reaches FreeX's outer row/column limit after every fallback reader silently stops
    /// writing cells at that exact boundary (see the call site above). Returns one warning per
    /// affected sheet, worded like the xlsx/xls load-warning strings already shown by
    /// ShowXlsxLoadWarningsIfNeeded so the message reads consistently regardless of source format.
    /// </summary>
    private static IReadOnlyList<string> DetectGridLimitTruncationWarnings(Workbook workbook)
    {
        List<string>? warnings = null;
        foreach (var sheet in workbook.Sheets)
        {
            var usedRange = sheet.GetUsedRange();
            if (usedRange is not { } range)
                continue;

            var hitRowLimit = range.End.Row >= CellAddress.MaxRow;
            var hitColLimit = range.End.Col >= CellAddress.MaxCol;
            if (!hitRowLimit && !hitColLimit)
                continue;

            warnings ??= [];
            warnings.Add(hitRowLimit && hitColLimit
                ? $"[grid-limit] Sheet '{sheet.Name}': the source file may contain more rows and columns than this sheet's {CellAddress.MaxRow:N0}-row, {CellAddress.MaxCol:N0}-column limit; anything beyond that limit was not loaded."
                : hitRowLimit
                    ? $"[grid-limit] Sheet '{sheet.Name}': the source file may contain more than {CellAddress.MaxRow:N0} rows; rows beyond that limit were not loaded."
                    : $"[grid-limit] Sheet '{sheet.Name}': the source file may contain more than {CellAddress.MaxCol:N0} columns; columns beyond that limit were not loaded.");
        }

        return warnings ?? (IReadOnlyList<string>)[];
    }

    private static void RecalculateWithFreshEngine(Workbook workbook) =>
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

    private static bool IsOpenXmlExcelPackageExtension(string extension) =>
        extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".xlsm", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".xltx", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".xltm", StringComparison.OrdinalIgnoreCase);

    private static bool ShouldRecalculateLoadedFormulas(
        Workbook workbook,
        IFileAdapter adapter,
        bool isOpenXmlExcelPackage)
    {
        // Both the OOXML package (.xlsx/.xlsm/.xltx/.xltm) and legacy BIFF (.xls/.xlsb) loaders
        // parse the source file's own "please fully recalculate" signal (calcPr fullCalcOnLoad /
        // forceFullCalc for OOXML, the BIFF recalc-id record's ForceFormulaRecalculation for
        // legacy) into these same workbook/sheet flags -- real Excel trusts a file's cached
        // formula values unless that flag says otherwise, for either container format.
        var hasTrustedCachedValues = (isOpenXmlExcelPackage && adapter is XlsxFileAdapter) ||
                                      adapter is LegacyXlsFileAdapter or XlsbFileAdapter;
        if (!hasTrustedCachedValues)
            return true;

        // Real Excel trusts a file's cached formula values on an Automatic-mode open and does not
        // force a full workbook recalculation merely because the workbook happens to contain a
        // volatile function (NOW/TODAY/RAND/OFFSET/INDIRECT/...) somewhere -- it only marks the
        // volatile cells themselves (and their dependents) dirty for the next calculation pass.
        // That narrower pass is left to whichever session engine opens this workbook next
        // (WorkbookSessionFactory.Create), which runs it against its own already-built
        // dependency graph right after RebuildFormulaDependencies instead of this load path
        // building a second, throwaway graph just to answer the question.
        // In manual calculation the saved values stay until the user calculates, as Excel keeps
        // them, even when the file asks for a full calculation (as every .xls FreeX 0.9.2 and
        // earlier saved does).
        if (workbook.CalculationMode == WorkbookCalculationMode.Manual)
            return false;

        return workbook.FullCalculationOnLoad ||
               workbook.ForceFullCalculation ||
               workbook.Sheets.Any(sheet => sheet.FullCalculationOnLoad);
    }
}
