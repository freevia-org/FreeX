using FreeX.Core.IO;
using FreeX.Core.Model;
using System.Linq;

namespace FreeX.App.Services;

public sealed class WorkbookSaveService
{
    private const int BufferSize = 1024 * 128;

    // r158-appservices-save-orphaned-temp-cleanup: how old an unclaimed `.tmp` sibling has to be
    // before CleanupOrphanedTemporaryFiles will remove it. Must comfortably exceed how long a
    // real save can stay in the Writing stage (see EstimateWorkbookByteSize/RunStageAsync --
    // even the largest workbooks observed in practice finish in low minutes) so the sweep can
    // never mistake a slow, still-in-flight save (this process's own upcoming one, or a second
    // instance/colleague saving the same path concurrently) for an orphan; it only exists to
    // eventually reclaim files a crash genuinely abandoned.
    private static readonly TimeSpan OrphanedTemporaryFileMaxAge = TimeSpan.FromHours(1);

    private readonly IWorkbookSaveFileOperations _fileOperations;
    private readonly IWorkbookSaveTransactionFactory? _transactionFactory;

    public WorkbookSaveService()
        : this(DefaultWorkbookSaveFileOperations.Instance, null)
    {
    }

    public WorkbookSaveService(IWorkbookSaveTransactionFactory transactionFactory)
        : this(DefaultWorkbookSaveFileOperations.Instance,
            transactionFactory ?? throw new ArgumentNullException(nameof(transactionFactory)))
    {
    }

    internal WorkbookSaveService(IWorkbookSaveFileOperations fileOperations)
        : this(fileOperations, null)
    {
    }

    internal WorkbookSaveService(
        IWorkbookSaveFileOperations fileOperations,
        IWorkbookSaveTransactionFactory? transactionFactory)
    {
        _fileOperations = fileOperations ?? throw new ArgumentNullException(nameof(fileOperations));
        _transactionFactory = transactionFactory;
    }

    public async Task<IReadOnlyList<string>> SaveAsync(
        string path,
        IFileAdapter adapter,
        Workbook workbook,
        IProgress<WorkbookSaveProgressUpdate>? progress = null,
        CancellationToken cancellationToken = default,
        DateTime? expectedLastWriteTimeUtc = null,
        Func<IReadOnlyList<string>, Task<bool>>? confirmLegacyFormatLosses = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(workbook);
        cancellationToken.ThrowIfCancellationRequested();

        using var transaction = _transactionFactory?.Create(path);

        // Self-heal any orphaned fallback backup left next to `path` by a previous save that
        // was interrupted (power loss, OS crash, forced task-kill) inside
        // ReplaceExistingFileWithFallback's vacate-then-place window -- see the recovery method
        // for why this must run before anything else in this call.
        if (transaction is null)
            RecoverOrphanedFallbackBackup(path);

        // r158-appservices-save-orphaned-temp-cleanup: sweep any `.tmp` siblings left by a
        // previous save of this same path that never reached the `finally` below (killed mid-
        // Writing by a crash, forced task-kill, or power loss) -- see the method for why this is
        // safe. Must run before CreateTemporaryPath below allocates THIS call's own tempPath, so
        // it can never see (and therefore can never race) its own in-flight file.
        if (transaction is null)
            CleanupOrphanedTemporaryFiles(path);

        ExternalFileWriteConflictPolicy.ThrowIfChangedSince(
            path,
            expectedLastWriteTimeUtc,
            static conflictingPath => new WorkbookExternallyModifiedException(conflictingPath),
            _fileOperations.FileExists,
            _fileOperations.GetLastWriteTimeUtc);

        ReportProgress(progress, WorkbookSavePhase.Preparing, TimeSpan.Zero, 1);
        var tempPath = transaction?.TemporaryPath ?? CreateTemporaryPath(path, ".tmp");
        ArgumentException.ThrowIfNullOrWhiteSpace(tempPath);
        if (transaction is not null &&
            PlatformPathIdentityComparer.Current.Equals(Path.GetFullPath(tempPath), Path.GetFullPath(path)))
            throw new InvalidOperationException("A save transaction must stage output separately from the destination.");
        var estimatedBytes = EstimateWorkbookByteSize(workbook);
        IReadOnlyList<string> saveWarnings = [];

        try
        {
            // R119-appservices-save-cancel-blocking: this deliberately does NOT pass
            // observeCancellationEagerly: true. Unlike WorkbookOpenService (which parses into a
            // fresh, not-yet-published Workbook), this stage serializes the LIVE Workbook -- possibly
            // shared with other "New Window" sibling views of the same document -- and the host
            // disables all user input for the stage's duration for exactly that reason (see
            // MainWindow.Backstage.cs's AdjustSaveGate / "torn snapshot" comment). Returning to the
            // caller (and re-enabling input) while adapter.Save/SaveWithWarnings is still reading that
            // object on another thread would let the UI resume mutating it mid-enumeration. See
            // WorkbookProgressStageRunner.RunWorkAsync's doc comment for the full rationale.
            saveWarnings = await WorkbookProgressStageRunner.RunStageAsync(
                progress,
                WorkbookSavePhase.Writing,
                1,
                99,
                WorkbookProgressStageRunner.EstimateStageDuration(estimatedBytes, secondsPerMegabyte: 1.0, floorSeconds: 0.4),
                cancellationToken,
                () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var file = _fileOperations.CreateTemporaryFileStream(tempPath, BufferSize);
                    // R123-appservices-save-warnings-xlsm-xltm-xltx: check the CAPABILITY
                    // (IWarningCollectingFileAdapter), not the concrete XlsxFileAdapter type.
                    // XlsmFileAdapter/XltmFileAdapter/XltxFileAdapter all compose an internal
                    // XlsxFileAdapter and drive the SAME per-item save-warning pipeline
                    // (SaveCoreUnlocked) -- a dropped comment/hyperlink/merged-region/named-range/
                    // data-validation item is exactly as real on a .xlsm/.xltm/.xltx save as it is
                    // on a .xlsx save, and this single choke point is what makes every adapter
                    // built on that shared pipeline surface it, without every call site (WPF host,
                    // Avalonia shell, ...) needing to special-case each concrete adapter type.
                    IReadOnlyList<string> writtenWarnings;
                    // Excel files keep table cells unformatted and let the table style draw them;
                    // take FreeX's painted table look off the cells while writing one.
                    using var tableStyleScope = KeepsTableStylesDynamic(path)
                        ? FreeX.Core.Commands.StructuredTableStyleSaveScope.StripPaintedTableStyles(workbook)
                        : null;
                    // The Excel 97-2003 format has no structured references: Excel saves them as
                    // the cells they name, as Convert to Range does.
                    using var structuredReferenceScope = IsLegacyExcelFormat(path)
                        ? FreeX.Core.Commands.StructuredReferenceSaveScope.LowerForLegacyFormat(workbook)
                        : null;
                    // Links kept relative to the opened file are written for the folder saved to.
                    using var linkPathScope = ExternalLinkSavePathScope.Begin(workbook, path);
                    if (adapter is IWarningCollectingFileAdapter warningAdapter)
                    {
                        var result = warningAdapter.SaveWithWarnings(workbook, file);
                        cancellationToken.ThrowIfCancellationRequested();
                        writtenWarnings = result.Warnings;
                    }
                    else
                    {
                        adapter.Save(workbook, file);
                        cancellationToken.ThrowIfCancellationRequested();
                        writtenWarnings = [];
                    }

                    // r292: a single-sheet format keeps the first worksheet and drops the rest.
                    // That is inherent to the format, not a bug -- but Excel warns before doing it
                    // and FreeX did not, so the other sheets were simply missing the next time the
                    // file was opened. Reported at the SAME chokepoint, and through the same
                    // warnings channel, that the per-item XLSX warnings above already use, so no
                    // call site needs to learn about it (see IWarningCollectingFileAdapter's note).
                    //
                    // r394: but only when the user has not ALREADY been asked about exactly this.
                    // LossyFormatFeatureLossPlanner gates the plain/single-sheet targets on a
                    // pre-save "Possible Data Loss ... only the current worksheet's data will be
                    // saved ... Keep this format?" confirmation, on the same Sheets.Count > 1
                    // condition this warning reports, and BOTH shells call it. Reporting it again
                    // afterwards told the user their sheets were dropped immediately after they
                    // agreed to drop them -- Excel asks once and then saves silently. The warning
                    // still fires for the formats that planner documents as NOT gated (.xml,
                    // .html/.mht, .pdf), where it remains the only notice the user gets.
                    if (!LossyFormatFeatureLossPlanner.RequiresFeatureLossConfirmation(workbook, Path.GetExtension(path)) &&
                        SingleSheetSaveWarningPlanner.DescribeDiscardedSheets(adapter, workbook) is { } sheetLoss)
                    {
                        writtenWarnings = [sheetLoss, .. writtenWarnings];
                    }

                    // r137-appservices-save-flush-to-disk: the plain (parameterless) Flush() above
                    // -- and the implicit flush that FileStream.Dispose performs via the `using` when
                    // this lambda returns -- only pushes OUR .NET-buffered bytes into the OS's page
                    // cache; it does NOT force the OS to write those dirty pages to the physical
                    // storage medium. ReplaceTargetFile below performs an atomic rename of `tempPath`
                    // over `path`, and that rename is only atomic with respect to the DIRECTORY ENTRY
                    // -- if the machine loses power or the process is killed between the rename and
                    // the OS lazily writing those cached pages out, the renamed file can still be
                    // sitting on zeros or a partial/torn write on disk, destroying both the new
                    // content AND (because we already renamed over it) the previous good save.
                    // Flush(flushToDisk: true) issues the platform's durable-write primitive
                    // (FlushFileBuffers on Windows, fsync on Linux/macOS) so every byte is physically
                    // committed before we ever attempt the rename.
                    file.Flush(flushToDisk: true);
                    return writtenWarnings;
                },
                CreateProgressUpdate).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            // Excel's Compatibility Checker: what an Excel 97-2003 save loses is shown before the
            // file is replaced, with the writer's own list from this save, and Cancel leaves the
            // file on disk as it was. Losses the user already agreed to are not asked again, and
            // are not reported a second time after the save.
            if (confirmLegacyFormatLosses is not null && LegacyFormatSaveLossGate.Applies(path) && saveWarnings.Count > 0)
            {
                var unacknowledged = LegacyFormatSaveLossGate.Unacknowledged(workbook, path, saveWarnings);
                if (unacknowledged.Count > 0)
                {
                    if (!await confirmLegacyFormatLosses(unacknowledged).ConfigureAwait(false))
                        throw new WorkbookSaveDeclinedException();
                    LegacyFormatSaveLossGate.Acknowledge(workbook, path, unacknowledged);
                }

                saveWarnings = [];
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (transaction is null)
            {
                ReplaceTargetFile(tempPath, path);
            }
            else
            {
                transaction.Commit(() =>
                {
                    // Coordination can wait for another writer. Recheck both cancellation and
                    // the observed version after access is granted, before publishing any bytes.
                    cancellationToken.ThrowIfCancellationRequested();
                    ExternalFileWriteConflictPolicy.ThrowIfChangedSince(
                        path,
                        expectedLastWriteTimeUtc,
                        static conflictingPath => new WorkbookExternallyModifiedException(conflictingPath),
                        _fileOperations.FileExists,
                        _fileOperations.GetLastWriteTimeUtc);
                });
            }
        }
        finally
        {
            if (transaction is null && _fileOperations.FileExists(tempPath))
                _fileOperations.DeleteFile(tempPath);
        }

        ReportProgress(progress, WorkbookSavePhase.Completed, TimeSpan.Zero, 100);
        return saveWarnings;
    }

    private void ReplaceTargetFile(string tempPath, string path)
    {
        if (_fileOperations.FileExists(path))
        {
            try
            {
                _fileOperations.ReplaceFile(tempPath, path);
            }
            catch (Exception ex) when (IsUnsupportedReplaceFailure(ex))
            {
                ReplaceExistingFileWithFallback(tempPath, path);
            }
        }
        else
        {
            _fileOperations.MoveFile(tempPath, path, overwrite: false);
        }
    }

    private void ReplaceExistingFileWithFallback(string tempPath, string path)
    {
        var backupPath = CreateTemporaryPath(path, ".bak");

        // Vacate `path` first by renaming the live file out of the way. This is a plain,
        // non-destructive rename -- if it throws, `path` still holds the untouched original and
        // there is nothing to clean up. Critically, this means the step below never overwrites
        // live data: it always moves `tempPath` into a `path` that has already been vacated, so a
        // partial/interrupted move (the failure mode File.Move can hit on filesystems that lack
        // atomic same-volume rename-with-replace, e.g. FAT32/exFAT, many SMB/NAS shares, or cloud
        // sync placeholder filesystems) can never leave `path` holding truncated live data -- at
        // worst it leaves `path` simply missing, which RestoreFallbackBackup always repairs.
        _fileOperations.MoveFile(path, backupPath, overwrite: false);

        try
        {
            _fileOperations.MoveFile(tempPath, path, overwrite: false);
        }
        catch
        {
            try
            {
                RestoreFallbackBackup(path, backupPath);
            }
            catch
            {
                // Best effort: keep the original save failure below rather than masking it with a
                // restore failure. The backup at backupPath is deliberately left in place so the
                // user's last good save is not lost even if the automatic restore could not run.
            }

            throw;
        }

        _fileOperations.DeleteFile(backupPath);
    }

    // r115-services-workbooksave-orphaned-fallback-backup: ReplaceExistingFileWithFallback's
    // vacate-then-place sequence (see its comments) is safe against corrupting `path`, but it is
    // NOT atomic: if the process dies after the vacate move (line: MoveFile(path, backupPath))
    // completes but before the placement move (MoveFile(tempPath, path)) starts or finishes,
    // `path` no longer exists anywhere -- the user's file has vanished from Explorer/Finder --
    // while its last-known-good content survives under a hidden, GUID-suffixed `.bak` sibling
    // that nothing ever scans for. Without this, that backup sits there forever, undiscoverable,
    // and the very next save simply treats the missing `path` as a brand-new file (via the
    // "target does not exist" branch of ReplaceTargetFile), silently orphaning the backup instead
    // of ever reconciling it.
    //
    // This runs at the top of every SaveAsync call (the "next save" for this path) and:
    //   - if `path` is missing and a matching backup survives next to it, restores the newest
    //     one to `path` before doing anything else, so the save (and the file) recovers exactly
    //     as if the crash never interrupted the previous save;
    //   - if `path` already exists, any matching backup here is stale (either unrelated to a
    //     fallback at all, or left over because the process died between a successful placement
    //     move and the trailing DeleteFile(backupPath) cleanup) and is discarded without ever
    //     touching `path` itself.
    private void RecoverOrphanedFallbackBackup(string path)
    {
        var directory = GetBackupSearchDirectory(path);
        var pattern = GetBackupSearchPattern(path);

        List<string> backups;
        try
        {
            backups = _fileOperations.EnumerateFiles(directory, pattern).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort recovery scan: if the directory can't be enumerated right now (e.g. a
            // transient cloud-sync/network hiccup) just proceed with the save unchanged rather
            // than blocking it on a diagnostic scan.
            return;
        }

        if (backups.Count == 0)
            return;

        if (_fileOperations.FileExists(path))
        {
            foreach (var stale in backups)
            {
                if (_fileOperations.FileExists(stale))
                    _fileOperations.DeleteFile(stale);
            }

            return;
        }

        var restore = backups
            .Select(candidate => (Path: candidate, WriteTimeUtc: SafeGetLastWriteTimeUtc(candidate)))
            .OrderByDescending(candidate => candidate.WriteTimeUtc)
            .First()
            .Path;

        _fileOperations.MoveFile(restore, path, overwrite: false);

        foreach (var other in backups)
        {
            if (!string.Equals(other, restore, StringComparison.OrdinalIgnoreCase) &&
                _fileOperations.FileExists(other))
                _fileOperations.DeleteFile(other);
        }
    }

    // r158-appservices-save-orphaned-temp-cleanup: the `finally` block in SaveAsync deletes
    // `tempPath` once the save it belongs to completes, but that only runs if this process is
    // still alive to reach it. If the process is killed (crash, forced task-kill, power loss)
    // while the Writing stage is in flight, the `.tmp` sibling is left on disk forever -- nothing
    // else in FreeX ever looks for it again; RecoverOrphanedFallbackBackup above only scans for
    // `.bak`. This sweeps `.tmp` siblings of `path` left by a previous, no-longer-running save of
    // the SAME path before this call allocates its own tempPath.
    //
    // Deleting a file that is genuinely still open elsewhere (a real concurrent save of the same
    // path, still mid-Writing) is guarded two ways: the age check below skips anything younger
    // than OrphanedTemporaryFileMaxAge, and CreateTemporaryFileStream always opens with
    // FileShare.None, so on Windows an attempt to delete a file another live process still has
    // open throws and is swallowed here, leaving that file for a later sweep. Never throws or
    // blocks the save on a failed sweep -- this is best-effort cleanup, not correctness-critical.
    private void CleanupOrphanedTemporaryFiles(string path)
    {
        var directory = GetBackupSearchDirectory(path);
        var pattern = GetTemporarySearchPattern(path);

        List<string> candidates;
        try
        {
            candidates = _fileOperations.EnumerateFiles(directory, pattern).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort sweep: if the directory can't be enumerated right now (e.g. a transient
            // cloud-sync/network hiccup) just proceed with the save unchanged.
            return;
        }

        if (candidates.Count == 0)
            return;

        var cutoffUtc = DateTime.UtcNow - OrphanedTemporaryFileMaxAge;
        foreach (var candidate in candidates)
        {
            try
            {
                if (!_fileOperations.FileExists(candidate))
                    continue;

                if (_fileOperations.GetLastWriteTimeUtc(candidate) > cutoffUtc)
                    continue;

                _fileOperations.DeleteFile(candidate);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still open by whatever process created it, or another sweep already won;
                // either way it's safe to leave for a later pass.
            }
        }
    }

    private DateTime SafeGetLastWriteTimeUtc(string path)
    {
        try
        {
            return _fileOperations.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    private static bool IsLegacyExcelFormat(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".xls" or ".xlt";

    private static bool KeepsTableStylesDynamic(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".xlsx" or ".xlsm" or ".xltx" or ".xltm" or ".xlsb" or ".xls" or ".xlt";

    private static string GetBackupSearchDirectory(string path)
    {
        var directory = Path.GetDirectoryName(path);
        return string.IsNullOrWhiteSpace(directory) ? Path.GetTempPath() : directory;
    }

    private static string GetBackupSearchPattern(string path) =>
        $".{Path.GetFileName(path)}.*.bak";

    private static string GetTemporarySearchPattern(string path) =>
        $".{Path.GetFileName(path)}.*.tmp";

    private void RestoreFallbackBackup(string path, string backupPath)
    {
        // The move into `path` failed partway through (or never started). Because `path` was
        // vacated up front, it holds either nothing or, at worst, a partially-written copy of the
        // new content -- never live data -- so it is always safe to discard whatever is there and
        // restore the backup unconditionally.
        if (_fileOperations.FileExists(path))
            _fileOperations.DeleteFile(path);

        _fileOperations.MoveFile(backupPath, path, overwrite: false);
    }

    private static string CreateTemporaryPath(string path, string extension)
    {
        var directory = Path.GetDirectoryName(path);
        return Path.Combine(
            string.IsNullOrWhiteSpace(directory) ? Path.GetTempPath() : directory,
            $".{Path.GetFileName(path)}.{Guid.NewGuid():N}{extension}");
    }

    private static bool IsUnsupportedReplaceFailure(Exception exception)
    {
        if (exception is PlatformNotSupportedException or NotSupportedException)
            return true;

        if (exception is IOException ioException)
        {
            var errorCode = ioException.HResult & 0xFFFF;
            return errorCode is 38 or 45 or 50 or 95;
        }

        return false;
    }

    private static void ReportProgress(
        IProgress<WorkbookSaveProgressUpdate>? progress,
        WorkbookSavePhase phase,
        TimeSpan elapsed,
        double? percent)
    {
        progress?.Report(new WorkbookSaveProgressUpdate(phase, elapsed, percent));
    }

    private static WorkbookSaveProgressUpdate CreateProgressUpdate(
        WorkbookSavePhase phase,
        TimeSpan elapsed,
        double? percent) =>
        new(phase, elapsed, percent);

    // Rough estimate of the serialized package size from the populated cell count (CellCount is O(1)
    // per sheet).  Used only to size the progress bar's expected duration; ~6 bytes/cell tracks the
    // compressed-xlsx density of large dense workbooks closely enough for a linear-feeling bar.
    private static long EstimateWorkbookByteSize(Workbook workbook)
    {
        long cells = 0;
        foreach (var sheet in workbook.Sheets)
            cells += sheet.CellCount;
        return Math.Max(64L * 1024, cells * 6);
    }

    private sealed class DefaultWorkbookSaveFileOperations : IWorkbookSaveFileOperations
    {
        public static readonly DefaultWorkbookSaveFileOperations Instance = new();

        private DefaultWorkbookSaveFileOperations()
        {
        }

        public bool FileExists(string path) => File.Exists(path);

        public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

        public FileStream CreateTemporaryFileStream(string path, int bufferSize) =>
            new(
                path,
                FileMode.Create,
                FileAccess.ReadWrite,
                FileShare.None,
                bufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

        public void ReplaceFile(string sourcePath, string destinationPath) =>
            File.Replace(sourcePath, destinationPath, null, ignoreMetadataErrors: true);

        public void MoveFile(string sourcePath, string destinationPath, bool overwrite)
        {
            if (overwrite)
                File.Move(sourcePath, destinationPath, overwrite: true);
            else
                File.Move(sourcePath, destinationPath);
        }

        public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
            File.Copy(sourcePath, destinationPath, overwrite);

        public void DeleteFile(string path) => File.Delete(path);

        public IEnumerable<string> EnumerateFiles(string directory, string searchPattern) =>
            Directory.Exists(directory)
                ? Directory.EnumerateFiles(directory, searchPattern)
                : [];
    }
}

internal interface IWorkbookSaveFileOperations
{
    bool FileExists(string path);

    DateTime GetLastWriteTimeUtc(string path);

    /// <summary>
    /// Opens the save pipeline's temporary output file. Exposed as a seam (rather than
    /// <see cref="WorkbookSaveService"/> calling <c>new FileStream(...)</c> directly) purely so
    /// tests can substitute a stream that observes whether the caller durably flushed it
    /// (<c>Flush(flushToDisk: true)</c>) before the atomic rename -- production always returns a
    /// real <see cref="FileStream"/> opened the same way it always has.
    /// </summary>
    FileStream CreateTemporaryFileStream(string path, int bufferSize);

    void ReplaceFile(string sourcePath, string destinationPath);

    void MoveFile(string sourcePath, string destinationPath, bool overwrite);

    void CopyFile(string sourcePath, string destinationPath, bool overwrite);

    void DeleteFile(string path);

    /// <summary>
    /// Lists files in <paramref name="directory"/> matching <paramref name="searchPattern"/>.
    /// Used only by <see cref="WorkbookSaveService"/>'s orphaned-fallback-backup recovery scan;
    /// implementations should return an empty sequence rather than throw when the directory does
    /// not exist.
    /// </summary>
    IEnumerable<string> EnumerateFiles(string directory, string searchPattern);
}

/// <summary>
/// Thrown by <see cref="WorkbookSaveService.SaveAsync"/> when the caller passed the file's write
/// time from open (<c>expectedLastWriteTimeUtc</c>, sourced from
/// <see cref="WorkbookOpenResult.SourceLastWriteTimeUtc"/>) and the target file on disk has since
/// been modified by someone else -- a second FreeX/Excel instance, or a colleague on a shared
/// path. Hosts should catch this the same way they catch <see cref="OperationCanceledException"/>
/// around the save call and prompt the user (overwrite anyway / reload / save-as) instead of
/// silently clobbering the other writer's changes.
/// </summary>
public sealed class WorkbookExternallyModifiedException(string path)
    : Exception($"'{path}' was modified by another program since it was opened.")
{
    public string Path { get; } = path;
}

/// <summary>Tells the writers the path a save writes, for the paths of links to other workbooks
/// (see <see cref="Workbook.ExternalLinkSavePath"/>), and clears it afterwards.</summary>
internal sealed class ExternalLinkSavePathScope : IDisposable
{
    private readonly Workbook _workbook;
    private readonly string? _previous;

    private ExternalLinkSavePathScope(Workbook workbook, string path)
    {
        _workbook = workbook;
        _previous = workbook.ExternalLinkSavePath;
        workbook.ExternalLinkSavePath = Path.GetFullPath(path);
    }

    public static ExternalLinkSavePathScope Begin(Workbook workbook, string path) => new(workbook, path);

    public void Dispose() => _workbook.ExternalLinkSavePath = _previous;
}
