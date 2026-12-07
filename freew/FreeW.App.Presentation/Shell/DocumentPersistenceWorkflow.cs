using Free.Shared.IO;
using Free.Shared.Opc;
using Free.Shared.Shell;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Shell;

/// <summary>
/// Renderer-neutral FreeW document persistence over the file adapter catalog.
/// Hosts still own native pickers and status/error presentation; this workflow owns adapter resolution,
/// template/open-as-copy path decisions, save target planning, and atomic document writes.
/// </summary>
public sealed class DocumentPersistenceWorkflow
{
    public const string DefaultSaveExtension = ".docx";
    public const string DefaultFallbackDisplayName = "Document";
    private const string PdfImportMimeType = "application/pdf";

    private readonly IReadOnlyList<IDocumentFileAdapter> _adapters;
    private readonly IReadOnlyList<IDocumentFileAdapter> _pdfImportAdapters;

    public DocumentPersistenceWorkflow(
        IReadOnlyList<IDocumentFileAdapter>? adapters = null,
        IReadOnlyList<IDocumentFileAdapter>? pdfImportAdapters = null)
    {
        _adapters = adapters ?? DocumentFileAdapterCatalog.CreateDefaultAdapters();
        _pdfImportAdapters = pdfImportAdapters ?? DocumentFileAdapterCatalog.CreatePdfImportAdapters();
    }

    public IReadOnlyList<IDocumentFileAdapter> Adapters => _adapters;

    /// <summary>
    /// Host callback that asks the user for the password of an "Encrypt with Password" document
    /// (null return = canceled). When no host wires this, opening such a document fails with
    /// <see cref="DocumentPasswordRequiredException"/>'s truthful message.
    /// </summary>
    public Func<DocumentPasswordRequest, string?>? RequestPassword { get; set; }

    public IReadOnlyList<IDocumentFileAdapter> PdfImportAdapters => _pdfImportAdapters;

    public IReadOnlyList<FileFormatDescriptor> SaveFormats =>
        _adapters.SelectMany(adapter => adapter.Formats).Where(format => format.CanSave).ToArray();

    public IReadOnlyList<DocumentFormatCapabilityRow> BuildFormatCapabilityRows(bool includeXpsExport = true) =>
        DocumentFormatCapabilityPlanner.BuildCapabilities(
            _adapters.SelectMany(adapter => adapter.Formats),
            _pdfImportAdapters.SelectMany(adapter => adapter.Formats),
            DocumentFormatCapabilityPlanner.BuildFixedLayoutExportFormats(includeXpsExport));

    public bool CanOpenPath(string path) =>
        DocumentFileFormatResolver.FindOpenAdapter(
            _adapters,
            FilePathPolicy.GetExtensionOrEmpty(path),
            out _) is not null;

    public bool TryGetSaveFormat(string extension, out FileFormatDescriptor? format) =>
        DocumentFileFormatResolver.FindSaveAdapter(_adapters, extension, out format) is not null;

    public bool TryGetSaveFormat(int filterIndex, out FileFormatDescriptor? format)
    {
        format = SaveFormats.ElementAtOrDefault(filterIndex - 1);
        return format is not null;
    }

    public FileOpenDialogPlan BuildOpenDialogPlan(string allSupportedName = DocumentFileDialogRequestPlanner.AllSupportedDocumentsName) =>
        DocumentFileDialogRequestPlanner.BuildOpenDialogPlan(_adapters, allSupportedName);

    public FileOpenDialogPlan BuildPdfImportDialogPlan(string allSupportedName = "PDF documents") =>
        DocumentFileDialogRequestPlanner.BuildOpenDialogPlan(_pdfImportAdapters, allSupportedName);

    public FileOpenPickerPlan BuildPdfImportPickerPlan()
    {
        var plan = DocumentFileDialogRequestPlanner.BuildOpenPickerPlan(_pdfImportAdapters);
        // The command already scopes the picker to PDF, so omit the redundant aggregate row.
        return new FileOpenPickerPlan(
            plan.FileTypes
                .Skip(1)
                .Select(type => type with { MimeTypes = [PdfImportMimeType] })
                .ToArray());
    }

    public FileSaveDialogPlan BuildSaveDialogPlan(
        string? currentPath,
        string? currentFileName,
        string? suggestedFileName = null,
        string? preferredExtension = null,
        string fallbackDisplayName = DefaultFallbackDisplayName)
    {
        var defaultExtension = ResolveSaveExtension(currentPath, preferredExtension);
        return DocumentFileDialogRequestPlanner.BuildSaveDialogPlanFromSourceName(
            _adapters,
            string.IsNullOrWhiteSpace(suggestedFileName) ? currentFileName : suggestedFileName,
            fallbackDisplayName,
            defaultExtension);
    }

    public FileSavePickerPlan BuildSavePickerPlan(
        string? currentPath,
        string? currentFileName,
        string fallbackDisplayName,
        string? preferredExtension = null)
    {
        var defaultExtension = ResolveSaveExtension(currentPath, preferredExtension);
        return DocumentFileDialogRequestPlanner.BuildSavePickerPlan(
            _adapters,
            currentFileName,
            fallbackDisplayName,
            defaultExtension,
            preferredExtension);
    }

    /// <summary>
    /// Plans a picker whose result contains a path but no selected filter index. Explicit format
    /// commands offer that exact format; otherwise only the canonical writer per extension is shown.
    /// </summary>
    public FileSavePickerPlan BuildSavePickerPlan(
        string? currentPath,
        string? currentFileName,
        string fallbackDisplayName,
        string? preferredExtension,
        int preferredFilterIndex)
    {
        var selected = SaveFormats.ElementAtOrDefault(preferredFilterIndex - 1);
        var formats = selected is not null
            ? new[] { selected }
            : SaveFormats.DistinctBy(
                format => DocumentFileFormatResolver.NormalizeExtension(format.Extension),
                StringComparer.OrdinalIgnoreCase).ToArray();
        var extension = selected?.Extension ?? ResolveSaveExtension(currentPath, preferredExtension);
        return FileDialogRequestPlanner.BuildSavePickerPlan(
            FileFormatDialogDescriptorAdapter.ToSaveDialogDescriptors(formats),
            currentFileName,
            fallbackDisplayName,
            extension,
            extension);
    }

    /// <summary>
    /// Opens <paramref name="path"/>. A template format (.dotx/.dotm/.dot/.ott) opens as a brand-new
    /// untitled document by default -- Word's File &gt; New / double-click behaviour -- and as the
    /// template file itself when <paramref name="templateMode"/> is
    /// <see cref="DocumentTemplateOpenMode.EditTemplate"/> (Word's File &gt; Open behaviour).
    /// </summary>
    public DocumentOpenResult Open(
        string path,
        DocumentTemplateOpenMode templateMode = DocumentTemplateOpenMode.NewDocument)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var extension = FilePathPolicy.GetExtensionOrEmpty(path);
        var adapter = DocumentFileFormatResolver.FindOpenAdapter(_adapters, extension, out var format)
            ?? throw new InvalidOperationException($"FreeW has no reader for \"{extension}\" files.");

        // r174-freew-persistence-readonly-open: FreeX's WorkbookReadOnlySession.IsFileWriteRestricted
        // (round 149) checks the OS read-only attribute (plus a write-probe fallback for read-only
        // shares/volumes/ACLs) at Open time specifically because leaving this unchecked meant a
        // read-only .docx opened fully editable with zero indication until the first Save failed.
        // FreeW had no equivalent check at all -- port the same check here so callers can surface it
        // up front instead of only discovering it when AtomicFileWriter.ReplaceTarget throws in Save.
        // Must run BEFORE the read-only File.OpenRead below: that call's stream stays open for the
        // rest of this method (a using declaration), and it is opened with the default FileShare.Read
        // -- a write-probe attempted while that handle is still open would always hit a self-inflicted
        // sharing violation and silently report "not read-only" even for a genuinely restricted file.
        var isFileSystemReadOnly = IsFileWriteRestricted(path);

        using var stream = File.OpenRead(path);
        var document = DocumentPasswordOpenPolicy.Load(adapter, stream, Path.GetFileName(path), RequestPassword);
        LinkedImagePreviewResolver.ResolveLocalPreviews(document, path);
        var opensAsTemplate = format?.OpensAsTemplate == true
            && templateMode == DocumentTemplateOpenMode.NewDocument;
        var savedPath = opensAsTemplate ? null : path;
        // r137-freew-persistence-external-modification: capture the write time we observed at open
        // so a later Save can detect a second writer (another FreeW/Word instance, a sync client, a
        // colleague on a shared path) changing the file in between -- see Save's own comment and
        // DocumentExternallyModifiedException. A template open starts life as a brand-new, not-yet-
        // saved document (SavedPath is already null for the same reason), so there is no "source"
        // file to compare a future save against here.
        var sourceLastWriteTimeUtc = opensAsTemplate ? (DateTime?)null : File.GetLastWriteTimeUtc(path);
        // Same template exception as above: a template open never targets this file for a future
        // save, so its write-restriction state is irrelevant even though it was already computed.
        isFileSystemReadOnly = opensAsTemplate ? false : isFileSystemReadOnly;
        return new DocumentOpenResult(document, savedPath, opensAsTemplate, adapter, format, sourceLastWriteTimeUtc, isFileSystemReadOnly);
    }

    /// <summary>
    /// Best-effort check of whether <paramref name="filePath"/> can currently be written back to.
    /// Delegates to the shared <see cref="FileWriteRestrictionProbe"/> so FreeW, FreeX
    /// (<c>WorkbookReadOnlySession</c>, round 149) and FreeP classify a read-only source file
    /// identically -- see that type for the attribute-then-write-probe rationale, and for why this
    /// must run before the caller opens its own read handle.
    /// </summary>
    private static bool IsFileWriteRestricted(string filePath) =>
        FileWriteRestrictionProbe.IsWriteRestricted(filePath);

    public DocumentSnapshotOpenResult OpenSnapshot(string snapshotPath, string? originalPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotPath);

        using var stream = File.OpenRead(snapshotPath);
        // An encrypted document's recovery copy is encrypted with the same password (see
        // FreeWAutosaveSession.WriteSnapshot), so recovery asks for it like any other open.
        var document = DocumentPasswordOpenPolicy.Load(
            DocxSnapshotCodec.FileAdapter,
            stream,
            Path.GetFileName(string.IsNullOrEmpty(originalPath) ? snapshotPath : originalPath),
            RequestPassword);
        LinkedImagePreviewResolver.ResolveLocalPreviews(document, originalPath ?? snapshotPath);
        // r174 remediation: recovery adopts originalPath as the save target (the caller wires it
        // straight into MarkDirtyWithPath), so the same write-restriction check Open performs
        // belongs here too. Without it, recovering after a crash onto a read-only original opened
        // fully editable with no indication -- the very defect this round fixed for Open, reached
        // through the recovery door instead.
        return new DocumentSnapshotOpenResult(
            document,
            originalPath,
            IsFileSystemReadOnly: originalPath is { Length: > 0 } target && IsFileWriteRestricted(target));
    }

    public DocumentImportResult ImportPdfText(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var extension = FilePathPolicy.GetExtensionOrEmpty(path);
        var adapter = DocumentFileFormatResolver.FindOpenAdapter(_pdfImportAdapters, extension, out var format)
            ?? throw new InvalidOperationException(
                $"FreeW can import text only from \".pdf\" files, not \"{extension}\".");

        using var stream = File.OpenRead(path);
        return new DocumentImportResult(adapter.Load(stream), adapter, format);
    }

    public bool TryResolveCurrentSaveTarget(string path, out DocumentSaveTarget target) =>
        TryResolveSaveTarget(path, filterIndex: 0, out target);

    public bool TryResolveCurrentSaveTarget(string path, TextDocument document, out DocumentSaveTarget target)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Preserved.SourceDocxConformance == OoxmlDocumentConformance.Strict
            && string.Equals(FilePathPolicy.GetExtensionOrEmpty(path), ".docx", StringComparison.OrdinalIgnoreCase))
        {
            var strict = _adapters.OfType<DocxFileAdapter>()
                .FirstOrDefault(adapter => adapter.Conformance == OoxmlDocumentConformance.Strict);
            if (strict is not null)
            {
                target = new DocumentSaveTarget(path, strict, strict.Formats.Single());
                return true;
            }
            target = null!;
            return false;
        }
        return TryResolveCurrentSaveTarget(path, out target);
    }

    public int GetSourceSaveFilterIndex(TextDocument document, string? preferredExtension = null)
    {
        if (!string.IsNullOrEmpty(preferredExtension)
            && !string.Equals(DocumentFileFormatResolver.NormalizeExtension(preferredExtension), ".docx", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (document.Preserved.SourceDocxConformance != OoxmlDocumentConformance.Strict
            || !TryResolveCurrentSaveTarget("Document.docx", document, out var target))
            return 0;
        return SaveFormats.ToList().IndexOf(target.Format!) + 1;
    }

    public FileSavePickerPlan BuildSavePickerPlan(string? currentPath, string? currentFileName,
        string fallbackDisplayName, string? preferredExtension, int preferredFilterIndex, int defaultFilterIndex)
    {
        if (preferredFilterIndex > 0 || defaultFilterIndex <= 0)
            return BuildSavePickerPlan(currentPath, currentFileName, fallbackDisplayName, preferredExtension, preferredFilterIndex);
        var sourceDefault = SaveFormats.ElementAtOrDefault(defaultFilterIndex - 1);
        if (sourceDefault is null)
            return BuildSavePickerPlan(currentPath, currentFileName, fallbackDisplayName, preferredExtension, preferredFilterIndex);
        var formats = SaveFormats.DistinctBy(format => DocumentFileFormatResolver.NormalizeExtension(format.Extension),
            StringComparer.OrdinalIgnoreCase).Select(format =>
                string.Equals(format.Extension, sourceDefault.Extension, StringComparison.OrdinalIgnoreCase) ? sourceDefault : format).ToArray();
        var extension = ResolveSaveExtension(currentPath, preferredExtension);
        return FileDialogRequestPlanner.BuildSavePickerPlan(FileFormatDialogDescriptorAdapter.ToSaveDialogDescriptors(formats),
            currentFileName, fallbackDisplayName, extension, extension);
    }

    public bool TryResolveSaveTarget(string path, int filterIndex, out DocumentSaveTarget target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var chosenExtension = FilePathPolicy.GetExtensionOrEmpty(path);
        var adapter = FileDialogSaveSelectionResolver.ResolveAdapter(
            _adapters,
            static candidate => candidate.Formats,
            static (adapters, extension) => DocumentFileFormatResolver.FindSaveAdapter(adapters, extension, out _),
            chosenExtension,
            filterIndex);
        if (adapter is null)
        {
            target = null!;
            return false;
        }

        var selectedFormat = SaveFormats.ElementAtOrDefault(filterIndex - 1);
        var format = selectedFormat is not null && AdapterOwnsFormat(adapter, selectedFormat)
            ? selectedFormat
            : DocumentFileFormatResolver.FindSaveAdapter(_adapters, chosenExtension, out var fallbackFormat) is not null
                ? fallbackFormat
                : null;
        target = new DocumentSaveTarget(path, adapter, format);
        return true;
    }

    public DocumentSaveCompatibilityPlan BuildSaveCompatibilityPlan(TextDocument document, DocumentSaveTarget target) =>
        DocumentSaveCompatibilityPlanner.Build(document, target);

    public void Save(TextDocument document, DocumentSaveTarget target, DateTime? expectedLastWriteTimeUtc = null,
        bool retainSaveMetadata = true)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(target);

        ExternalFileWriteConflictPolicy.ThrowIfChangedSince(
            target.Path,
            expectedLastWriteTimeUtc,
            static conflictingPath => new DocumentExternallyModifiedException(conflictingPath));

        var directory = Path.GetDirectoryName(Path.GetFullPath(target.Path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        using var saveStamp = DocumentPropertiesSaveStampTransaction.Begin(
            document.Properties,
            ReviewAuthorIdentityPlanner.DefaultAuthor);
        using var temporaryFile = AtomicFileWriter.CreateTempLease(target.Path);
        using (var stream = temporaryFile.OpenWrite())
            target.Adapter.Save(document, stream);

        AtomicFileWriter.ReplaceTarget(temporaryFile.Path, target.Path);
        temporaryFile.Commit();
        // A copy receives fresh package metadata, but it does not become the open document's
        // saved version. Dispose restores its original metadata before the success receipt.
        if (retainSaveMetadata)
            saveStamp.Commit();
    }

    private static string ResolveSaveExtension(string? currentPath, string? preferredExtension)
    {
        var normalizedPreferred = DocumentFileFormatResolver.NormalizeExtension(preferredExtension ?? string.Empty);
        if (normalizedPreferred.Length > 0)
            return normalizedPreferred;

        return FilePathPolicy.TryGetExtension(currentPath, out var currentExtension)
            ? currentExtension
            : DefaultSaveExtension;
    }

    private static bool AdapterOwnsFormat(IDocumentFileAdapter adapter, FileFormatDescriptor selectedFormat) =>
        adapter.Formats.Any(format =>
            format.CanSave &&
            string.Equals(format.FormatName, selectedFormat.FormatName, StringComparison.Ordinal) &&
            string.Equals(
                DocumentFileFormatResolver.NormalizeExtension(format.Extension),
                DocumentFileFormatResolver.NormalizeExtension(selectedFormat.Extension),
                StringComparison.OrdinalIgnoreCase));
}

/// <summary>How a template-format file (one whose format <c>OpensAsTemplate</c>) is opened.</summary>
public enum DocumentTemplateOpenMode
{
    /// <summary>Create a new untitled document based on the template (File &gt; New, double-click).</summary>
    NewDocument,

    /// <summary>Open the template file itself for editing (File &gt; Open).</summary>
    EditTemplate,
}

public sealed record DocumentOpenResult(
    TextDocument Document,
    string? SavedPath,
    bool OpenedAsTemplate,
    IDocumentFileAdapter Adapter,
    FileFormatDescriptor? Format,
    DateTime? SourceLastWriteTimeUtc = null,
    // r174-freew-persistence-readonly-open: true when the OS reports the source file cannot
    // currently be written back to (read-only attribute, read-only share/volume, or a denied ACL) --
    // see DocumentPersistenceWorkflow.IsFileWriteRestricted. Hosts can use this to warn the user up
    // front the same way FreeX's WorkbookReadOnlySession does, instead of only discovering it when a
    // later Save throws UnauthorizedAccessException.
    bool IsFileSystemReadOnly = false);

public sealed record DocumentSnapshotOpenResult(
    TextDocument Document,
    string? TargetPath,
    bool IsFileSystemReadOnly = false);

public sealed record DocumentImportResult(
    TextDocument Document,
    IDocumentFileAdapter Adapter,
    FileFormatDescriptor? Format);

public sealed record DocumentSaveTarget(
    string Path,
    IDocumentFileAdapter Adapter,
    FileFormatDescriptor? Format);

/// <summary>
/// Thrown by <see cref="DocumentPersistenceWorkflow.Save"/> when the caller passed the file's write
/// time from open (<c>expectedLastWriteTimeUtc</c>, sourced from
/// <see cref="DocumentOpenResult.SourceLastWriteTimeUtc"/>) and the target file on disk has since
/// been modified by someone else -- a second FreeW/Word instance, or a colleague on a shared path.
/// Hosts should catch this the same way FreeX's hosts catch
/// <c>WorkbookExternallyModifiedException</c> and prompt the user (overwrite anyway / reload /
/// save-as) instead of silently clobbering the other writer's changes.
/// </summary>
public sealed class DocumentExternallyModifiedException(string path)
    : Exception($"'{path}' was modified by another program since it was opened.")
{
    public string Path { get; } = path;
}
