using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Free.Shared.AppServices;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record PresentationClipboardSelectionSnapshot(
    int SlideIndex,
    IReadOnlyList<uint> SelectedShapeIds);

public sealed record PresentationClipboardWriteRequest(
    EditingSession Editor,
    PresentationClipboardContent? Content,
    PresentationClipboardSelectionSnapshot SourceSelection);

public sealed record PresentationClipboardPasteRequest(
    EditingSession Editor,
    int SlideIndex);

public sealed class PresentationClipboardPlatformIdentityStrategy
{
    private readonly Func<IPlatformClipboard, PresentationClipboardContent?, string?> _resolve;

    private PresentationClipboardPlatformIdentityStrategy(
        Func<IPlatformClipboard, PresentationClipboardContent?, string?> resolve) =>
        _resolve = resolve;

    public static PresentationClipboardPlatformIdentityStrategy ChangeIdentity { get; } =
        new(static (clipboard, _) => clipboard.TryGetChangeIdentity());

    public static PresentationClipboardPlatformIdentityStrategy ContentIdentity(
        Func<byte[]?, byte[]?>? normalizePng = null) =>
        new((_, content) => content is null
            ? null
            : PresentationClipboardContentIdentity.Compute(content, normalizePng));

    internal string? Resolve(
        IPlatformClipboard clipboard,
        PresentationClipboardContent? content) =>
        _resolve(clipboard, content);
}

/// <summary>
/// Owns renderer-neutral clipboard command orchestration over the shared platform boundary.
/// Hosts provide only selection rendering, native format projection, identity, and sync/queue policy.
/// </summary>
public sealed class PresentationPlatformClipboardSession
{
    private readonly IPlatformClipboard _clipboard;
    private readonly Func<Presentation, Slide, IReadOnlyList<SlideShape>, byte[]> _renderPng;
    private readonly Func<PresentationClipboardContent, PlatformClipboardContent> _toPlatformContent;
    private readonly PresentationClipboardPlatformIdentityStrategy _identityStrategy;
    private readonly PresentationClipboardOwnershipTracker _ownership = new();

    public PresentationPlatformClipboardSession(
        IPlatformClipboard clipboard,
        Func<Presentation, Slide, IReadOnlyList<SlideShape>, byte[]> renderPng,
        Func<PresentationClipboardContent, PlatformClipboardContent> toPlatformContent,
        PresentationClipboardPlatformIdentityStrategy identityStrategy)
    {
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        _renderPng = renderPng ?? throw new ArgumentNullException(nameof(renderPng));
        _toPlatformContent = toPlatformContent ?? throw new ArgumentNullException(nameof(toPlatformContent));
        _identityStrategy = identityStrategy ?? throw new ArgumentNullException(nameof(identityStrategy));
    }

    public string? LastWriteFailureMessage { get; private set; }

    public bool OwnCopyHasCurrentPlatformIdentity =>
        _ownership.HasCurrentPlatformIdentity(_identityStrategy.Resolve(_clipboard, null));

    public PresentationClipboardWriteRequest PrepareWrite(EditingSession editor) =>
        PresentationClipboardWorkflow.PrepareWrite(
            editor,
            _renderPng,
            Guid.NewGuid().ToString("N"));

    public PresentationClipboardPasteRequest PreparePaste(EditingSession editor) =>
        PresentationClipboardWorkflow.PreparePaste(editor);

    public Task<bool> CopyAsync(
        EditingSession editor,
        CancellationToken cancellationToken = default) =>
        ExecuteCopyAsync(PrepareWrite(editor), cancellationToken);

    public async Task<bool> ExecuteCopyAsync(
        PresentationClipboardWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        PresentationClipboardWorkflow.CommitCopy(request);
        return await WriteAsync(request, cancellationToken);
    }

    public Task<bool> CutAsync(
        EditingSession editor,
        CancellationToken cancellationToken = default) =>
        ExecuteCutAsync(PrepareWrite(editor), cancellationToken);

    public async Task<bool> ExecuteCutAsync(
        PresentationClipboardWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var written = await WriteAsync(request, cancellationToken);
        // A failed native write must not remove content from the presentation.
        if (written)
            PresentationClipboardWorkflow.CommitCut(request);
        return written;
    }

    public async Task<bool> WriteAsync(
        PresentationClipboardWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Content is null)
        {
            LastWriteFailureMessage = null;
            return false;
        }

        var result = await _clipboard.WriteAsync(
            _toPlatformContent(request.Content),
            cancellationToken);
        if (result.IsSuccess)
        {
            _ownership.RecordSuccessfulWrite(
                request.Content,
                _identityStrategy.Resolve(_clipboard, request.Content));
            LastWriteFailureMessage = null;
            return true;
        }

        _ownership.Invalidate();
        LastWriteFailureMessage = result.ErrorMessage;
        return false;
    }

    public Task<PresentationClipboardPasteSource> PasteAsync(
        EditingSession editor,
        bool preferSystemClipboard = true,
        CancellationToken cancellationToken = default) =>
        ExecutePasteAsync(
            PreparePaste(editor),
            preferSystemClipboard,
            cancellationToken);

    public async Task<PresentationClipboardPasteSource> ExecutePasteAsync(
        PresentationClipboardPasteRequest request,
        bool preferSystemClipboard = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var read = await _clipboard.ReadAsync(
            PresentationClipboardPlatformMapper.ReadRequest,
            cancellationToken);
        var content = read.Status == PlatformClipboardReadStatus.Success
            ? PresentationClipboardPlatformMapper.FromPlatformContent(read.Value)
            : new PresentationClipboardContent();
        var identity = _identityStrategy.Resolve(_clipboard, content);
        var ownCopy = read.Status == PlatformClipboardReadStatus.Success
            && _ownership.IsCurrent(content, identity, request.Editor.CanPaste);
        if (!ownCopy)
            _ownership.Invalidate();

        return PresentationClipboardWorkflow.ApplyPaste(
            request,
            content,
            ownCopy,
            preferSystemClipboard);
    }
}

/// <summary>
/// Owns renderer-neutral copy, cut, and paste transitions. Desktop hosts retain only native
/// clipboard access and selection rendering.
/// </summary>
public static class PresentationClipboardWorkflow
{
    public static PresentationClipboardWriteRequest PrepareWrite(
        EditingSession editor,
        Func<Presentation, Slide, IReadOnlyList<SlideShape>, byte[]> renderPng,
        string ownerToken)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(renderPng);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerToken);

        var sourceSelection = CaptureSelection(editor);
        return new PresentationClipboardWriteRequest(
            editor,
            PresentationClipboardContentFactory.CreateSelection(editor, renderPng, ownerToken),
            sourceSelection);
    }

    public static PresentationClipboardWriteRequest PrepareInternalWrite(EditingSession editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        return new PresentationClipboardWriteRequest(editor, null, CaptureSelection(editor));
    }

    public static PresentationClipboardPasteRequest PreparePaste(EditingSession editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        return new PresentationClipboardPasteRequest(editor, editor.CurrentSlideIndex);
    }

    public static void CommitCopy(PresentationClipboardWriteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var liveSelection = CaptureSelection(request.Editor);
        RestoreSelection(request.Editor, request.SourceSelection);
        request.Editor.CopySelectedShapes();
        RestoreSelection(request.Editor, liveSelection);
    }

    public static void CommitCut(
        PresentationClipboardWriteRequest request,
        Action? beforeDelete = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        RestoreSelection(request.Editor, request.SourceSelection);
        request.Editor.CopySelectedShapes();
        beforeDelete?.Invoke();
        request.Editor.DeleteSelected();
    }

    public static PresentationClipboardPasteSource ApplyPaste(
        PresentationClipboardPasteRequest request,
        PresentationClipboardContent content,
        bool ownCopyIsCurrent,
        bool preferSystemClipboard = true)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(content);

        var editor = request.Editor;
        if (editor.CurrentSlideIndex != request.SlideIndex)
            editor.SelectSlide(request.SlideIndex);

        var source = !preferSystemClipboard && editor.CanPaste
            ? PresentationClipboardPasteSource.Internal
            : DecideSource(content, editor.CanPaste, ownCopyIsCurrent);

        if (source == PresentationClipboardPasteSource.NativeSelection)
        {
            try
            {
                var shapes = PresentationClipboardSelectionCodec.Deserialize(content.SelectionBytes!);
                if (shapes.Count > 0)
                {
                    editor.PasteExternalShapes(shapes);
                    return source;
                }
            }
            catch
            {
                // Continue through the interoperable image, rich-text, XAML, and text formats.
            }

            source = DecideSource(content with { SelectionBytes = null }, editor.CanPaste, false);
        }

        if (source == PresentationClipboardPasteSource.RichText)
        {
            var payload = InCanvasRichClipboardPlanner.Deserialize(content.RichTextBytes)
                ?? ExternalRichTextClipboardPlanner.TryParseRtf(content.RtfBytes);
            if (payload is not null)
            {
                ApplyRichPayload(editor, payload);
                return source;
            }

            source = DecideSource(
                content with { SelectionBytes = null, RichTextBytes = null, RtfBytes = null },
                editor.CanPaste,
                false);
        }

        if (source == PresentationClipboardPasteSource.XamlPackage)
        {
            var payload = ExternalXamlClipboardPlanner.TryParseXamlPackage(content.XamlPackageBytes);
            if (payload is not null)
            {
                ApplyRichPayload(editor, payload);
                return source;
            }

            source = DecideSource(
                content with
                {
                    SelectionBytes = null,
                    RichTextBytes = null,
                    XamlPackageBytes = null,
                    RtfBytes = null,
                },
                editor.CanPaste,
                false);
        }

        switch (source)
        {
            case PresentationClipboardPasteSource.Image:
            {
                // r150-remediation: Ctrl+V of an OS-clipboard image is the THIRD gesture that
                // inserts a picture, alongside Insert > Pictures and drag-and-drop. Those two go
                // through SlideObjectInsertionPlanner.CreatePicturePayload, which sniffs the
                // image's native pixel size and aspect-fits it into the default box; this one
                // passed no size at all, so EditingSession.InsertPicture fell through to
                // DefaultShapeBounds() and stretched every pasted image to a fixed 3in x 2in
                // (1.5:1) rectangle regardless of its real proportions. Route it through the same
                // payload builder so all three gestures agree.
                var payload = SlideObjectInsertionPlanner.CreatePicturePayload(content.PngBytes!, ".png");
                editor.InsertPicture(payload.Bytes, payload.ContentType, payload.WidthEmu, payload.HeightEmu);
                break;
            }
            case PresentationClipboardPasteSource.Text:
            {
                // freep-tables F1: a tab-delimited text payload that arrives ALONGSIDE an image --
                // which is what FreeX puts on the clipboard for a cell-range copy -- is table data,
                // not prose, and without this the image flavour won and the range pasted as a flat
                // picture. Try the same ClipboardTablePlanner pipeline InsertTableFromClipboard uses
                // for rich payloads before falling back to a plain text box.
                //
                // r168: the image requirement added in r167 is gone. It was the wrong question --
                // FreeX omits the picture flavour for a range over 2000 cells, so an ordinary
                // data-table copy arrived as text alone and pasted as a flat tab-riddled box, which
                // is the very defect this branch exists to prevent. HasTabularText now asks about the
                // TEXT's shape instead, which excludes tab-indented prose without depending on how
                // the payload happens to be packaged.
                if (content.HasTabularText
                    && editor.InsertTableFromClipboard(BuildPlainTextBody(content.Text!)) is not null)
                {
                    break;
                }

                editor.InsertTextBox(content.Text!);
                break;
            }
            case PresentationClipboardPasteSource.Internal:
                editor.Paste();
                break;
        }

        return source;
    }

    private static PresentationClipboardPasteSource DecideSource(
        PresentationClipboardContent content,
        bool internalHasData,
        bool ownCopyIsCurrent) =>
        PresentationClipboardPastePlanner.Decide(
            content.HasSelection,
            content.HasImage,
            content.HasText,
            internalHasData,
            ownCopyIsCurrent,
            content.HasRichText,
            content.HasXamlPackage,
            content.HasTabularText);

    // freep-tables F1: projects a standalone tab-delimited text payload into the same
    // one-paragraph-per-line, tabs-embedded-in-run-text shape that ClipboardTablePlanner
    // already parses out of rich clipboard payloads (see ClipboardTablePlanner.SplitCells).
    private static TextBody BuildPlainTextBody(string text)
    {
        var body = new TextBody();
        // r169: the same quote-aware row split HasTabularText uses, so a wrapped cell stays one row
        // here too. Detecting a table and then building it from torn rows would trade one wrong
        // answer for another.
        foreach (var line in PresentationClipboardContent.SplitTabularRows(text))
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run { Text = line });
            body.Paragraphs.Add(paragraph);
        }

        return body;
    }

    /// <summary>
    /// Returns <paramref name="payload"/> with any slide-jump target the destination deck cannot
    /// resolve cleared, or the payload unchanged when there is nothing to resolve. The payload
    /// itself is never mutated -- it can still be pasted again, including back into the deck it
    /// was copied from.
    /// </summary>
    private static InCanvasRichClipboardPayload ResolveSlideJumps(
        EditingSession editor,
        InCanvasRichClipboardPayload payload)
    {
        if (editor.Presentation is not { } presentation)
            return payload;

        var body = InCanvasRichClipboardPlanner.ResolveSlideJumps(
            payload.Body,
            presentation.Slides.Select(slide => slide.Id).ToArray());
        return ReferenceEquals(body, payload.Body) ? payload : payload with { Body = body };
    }

    private static void ApplyRichPayload(
        EditingSession editor,
        InCanvasRichClipboardPayload payload)
    {
        var images = payload.GetImagePayloads();
        var objects = payload.GetObjectPayloads();
        foreach (var image in images)
            editor.InsertPicture(image.Bytes, image.ContentType, image.WidthEmu, image.HeightEmu);
        foreach (var obj in objects)
            editor.InsertEmbeddedObject(obj.Bytes, obj.FileName, obj.ClassName);

        // The payload can come from another open presentation, whose internal slide jumps name
        // slides this deck does not have. Resolve them against this deck the same way the
        // in-canvas editors do, so a paste onto the canvas and a paste into a text box agree.
        var resolvedPayload = ResolveSlideJumps(editor, payload);
        var slideBody = images.Count > 0 || objects.Count > 0
            ? InCanvasRichClipboardPlanner.CloneBodyForSlideFallback(resolvedPayload.Body)
            : resolvedPayload.Body;
        var table = resolvedPayload.ContainsTable
            ? editor.InsertTableFromClipboard(
                slideBody,
                resolvedPayload.TableColumnWidthsEmu,
                resolvedPayload.TableCellStyles)
            : null;
        if (table is null
            && !string.IsNullOrWhiteSpace(InCanvasTextEditPlanner.ExtractPlainText(slideBody)))
        {
            editor.InsertTextBox(slideBody);
        }
    }

    private static PresentationClipboardSelectionSnapshot CaptureSelection(EditingSession editor) =>
        new(editor.CurrentSlideIndex, editor.SelectedShapeIds.ToArray());

    private static void RestoreSelection(
        EditingSession editor,
        PresentationClipboardSelectionSnapshot selection)
    {
        if (editor.CurrentSlideIndex != selection.SlideIndex)
            editor.SelectSlide(selection.SlideIndex);
        else
            editor.ClearSelection();

        foreach (var shapeId in selection.SelectedShapeIds)
        {
            if (editor.CurrentSlide is { } slide
                && SlideShapeTraversal.FindById(slide, shapeId) is not null)
            {
                editor.Select(shapeId, addToSelection: true);
            }
        }
    }
}

public static class PresentationClipboardContentIdentity
{
    public static string Compute(
        PresentationClipboardContent content,
        Func<byte[]?, byte[]?>? normalizePng = null)
    {
        ArgumentNullException.ThrowIfNull(content);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendBytes(hash, content.SelectionBytes);
        AppendBytes(
            hash,
            normalizePng is null ? content.PngBytes : normalizePng(content.PngBytes));
        AppendBytes(hash, content.Text is null ? null : Encoding.UTF8.GetBytes(content.Text));
        AppendBytes(hash, content.OwnerToken is null
            ? null
            : Encoding.UTF8.GetBytes(content.OwnerToken));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void AppendBytes(IncrementalHash hash, byte[]? bytes)
    {
        Span<byte> length = stackalloc byte[4];
        if (bytes is null)
        {
            BinaryPrimitives.WriteInt32LittleEndian(length, -1);
            hash.AppendData(length);
            return;
        }

        BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
        hash.AppendData(length);
        hash.AppendData(bytes);
    }
}

public sealed class PresentationClipboardOwnershipTracker
{
    private string? _ownerToken;
    private string? _platformIdentity;

    public void RecordSuccessfulWrite(
        PresentationClipboardContent content,
        string? platformIdentity)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (string.IsNullOrEmpty(content.OwnerToken) || string.IsNullOrEmpty(platformIdentity))
        {
            Invalidate();
            return;
        }

        _ownerToken = content.OwnerToken;
        _platformIdentity = platformIdentity;
    }

    public bool HasCurrentPlatformIdentity(string? platformIdentity) =>
        !string.IsNullOrEmpty(_ownerToken)
        && !string.IsNullOrEmpty(_platformIdentity)
        && string.Equals(_platformIdentity, platformIdentity, StringComparison.Ordinal);

    public bool IsCurrent(
        PresentationClipboardContent content,
        string? platformIdentity,
        bool internalHasData)
    {
        ArgumentNullException.ThrowIfNull(content);
        return internalHasData
            && HasCurrentPlatformIdentity(platformIdentity)
            && string.Equals(content.OwnerToken, _ownerToken, StringComparison.Ordinal);
    }

    public void Invalidate()
    {
        _ownerToken = null;
        _platformIdentity = null;
    }
}

public sealed class PresentationClipboardOperationQueue
{
    public Task Completion { get; private set; } = Task.CompletedTask;

    public Task Enqueue(Func<Task> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        Completion = RunAsync(Completion, operation);
        return Completion;
    }

    private static async Task RunAsync(Task preceding, Func<Task> operation)
    {
        try
        {
            await preceding;
        }
        catch
        {
            // One failed native operation must not prevent later clipboard commands.
        }

        await operation();
    }
}
