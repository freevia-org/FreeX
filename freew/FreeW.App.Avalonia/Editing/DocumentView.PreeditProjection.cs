using Avalonia;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Threading;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool _isPreeditDrawingSurface;
    private PreeditRenderOwner? _bodyPreedit;
    private PreeditCommit? _preeditCommit;
    private sealed record PreeditCommit(DocumentTextInputMethodClient Client, string Text, Func<bool> SourceIsCurrent);

    // This first projection uses the independently owned preview snapshot, once per composition,
    // rather than borrowing canonical runs or putting virtual offsets in the editor's caches.
    // Unsupported unrelated snapshot graphs decline capability. This is not a cheap general
    // paragraph-layout projection, nor AppKit selectedRange/replacementRange support.
    private sealed class PreeditRenderOwner(DocumentTextInputMethodClient client, DocumentView surface,
        Paragraph paragraph, TextInputMethodContext context, Func<bool> sourceIsCurrent,
        RunFormatting formatting, LinkInfo? link) : IDisposable
    {
        private readonly FreeW.Core.Model.Run[] _originalRuns = paragraph.Runs.ToArray();
        public DocumentTextInputMethodClient Client { get; } = client;
        public DocumentView Surface { get; } = surface;
        public Func<bool> SourceIsCurrent { get; } = sourceIsCurrent;
        public bool HasDraft { get; private set; }
        public string Draft { get; private set; } = string.Empty;
        public int Start { get; } = Math.Min(context.Selection.Start, context.Selection.End);
        public int End { get; } = Math.Max(context.Selection.Start, context.Selection.End);
        public int MarkStart { get; private set; } = Math.Min(context.Selection.Start, context.Selection.End);
        public int Block { get; } = context.BlockIndex;
        public bool IsCurrent(DocumentView owner) => ReferenceEquals(owner._textInputMethodClient, Client)
            && Client.HasContext && SourceIsCurrent();

        public void SetDraft(string text, int cursor)
        {
            var before = new List<FreeW.Core.Model.Run>();
            var after = new List<FreeW.Core.Model.Run>();
            var offset = 0;
            foreach (var run in _originalRuns)
            {
                AddFragment(before, run, run.Text[..Math.Clamp(Start - offset, 0, run.Text.Length)]);
                AddFragment(after, run, run.Text[Math.Clamp(End - offset, 0, run.Text.Length)..]);
                offset += run.Text.Length;
            }
            paragraph.Runs.Clear();
            paragraph.Runs.AddRange(before);
            if (text.Length > 0) paragraph.Runs.Add(new(text, formatting)
            { HyperlinkUrl = link?.Url, HyperlinkAnchor = link?.Anchor, HyperlinkTooltip = link?.Tooltip });
            paragraph.Runs.AddRange(after);
            if (paragraph.Runs.Count == 0) paragraph.Runs.Add(new(string.Empty, formatting));
            Surface._caret = new(Block, Start + cursor);
            Surface._selectionAnchor = Surface._caret;
            Surface._bodyCaretAffinity = null;
            Surface.InvalidateLayoutAndVisual();
            HasDraft = true; Draft = text; MarkStart = Start;
        }

        public void SetVirtual(StoryParagraphCompositionLedger.Snapshot snapshot)
        {
            var value = snapshot.ToParagraph(); paragraph.Runs.Clear(); paragraph.Runs.AddRange(value.Runs);
            Surface._caret = new(Block, snapshot.Selection.Start + snapshot.Selection.Length);
            Surface._selectionAnchor = new(Block, snapshot.Selection.Start);
            Surface._bodyCaretAffinity = null; Surface.InvalidateLayoutAndVisual();
            HasDraft = true; MarkStart = snapshot.Mark?.Start ?? snapshot.Selection.Start;
            Draft = snapshot.Mark is { } mark ? snapshot.Text.Substring(mark.Start, mark.Length) : string.Empty;
        }

        private static void AddFragment(List<FreeW.Core.Model.Run> runs, FreeW.Core.Model.Run source, string text)
        {
            if (text.Length == 0) return;
            var copy = DocumentModelCloner.CloneRun(source, RevisionClonePolicy.Preserve);
            copy.Text = text; runs.Add(copy);
        }

        public void Dispose() => Surface.Dispose();
    }

    private bool IsBodyPreeditContext(TextInputMethodContext context) => context.Story == TextInputStory.Body
        && !HasLiveNoteBinding && !HasNativeNoteCaret && _bodyNestedCaret is null
        && context.Paragraph is not null && context.BlockIndex >= 0
        && ReferenceEquals(_doc.Blocks.ElementAtOrDefault(context.BlockIndex), context.Paragraph);

    private PreeditRenderOwner? PrepareBodyPreedit(DocumentTextInputMethodClient client, TextInputMethodContext context)
    {
        if (!IsBodyPreeditContext(context) || context.Paragraph!.Runs.Any(run => run.StyleId is not null)
            || CaptureExternalMutationInvocation() is not { } invocation) return null;
        var source = context.Document;
        var paragraph = context.Paragraph!;
        // DOCX omits a plain empty text run while the canonical model still owns it. Only a
        // successfully admitted composition may restore that one run on its detached surface.
        var emptyComposition = paragraph.Runs.Count == 1 && paragraph.Runs[0].Text.Length == 0
            ? PrepareBodyComposition(context) : null;
        var blocks = source.Blocks.ToArray();
        var runs = paragraph.Runs.Select(run => (Run: run, run.Text, run.Formatting, run.StyleId,
            run.CommentId, run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip)).ToArray();
        var rawParagraph = paragraph.Formatting;
        var rawTabs = rawParagraph.TabStops.ToArray();
        var paragraphStyle = paragraph.StyleId;
        var styles = source.Styles.Select(pair => (pair.Key, Style: pair.Value, pair.Value.Run,
            pair.Value.Paragraph, Tabs: pair.Value.Paragraph.TabStops.ToArray())).ToArray();
        var defaultRun = source.DefaultRun;
        var defaultParagraph = source.DefaultParagraph;
        var defaultTabs = defaultParagraph.TabStops.ToArray();
        var theme = source.Theme;
        bool Current() => (emptyComposition is null || emptyComposition.IsCurrent)
            && IsExternalMutationInvocationCurrent(invocation)
            && client.SameBinding(context) && IsFocused && IsEffectivelyEnabled && !IsEditingLocked
            && TryGetTextInputMethodContext(out _) == context
            && source.Blocks.Count == blocks.Length
            && blocks.Select((block, index) => ReferenceEquals(source.Blocks[index], block)).All(value => value)
            && ReferenceEquals(source.Blocks.ElementAtOrDefault(context.BlockIndex), paragraph)
            && paragraph.StyleId == paragraphStyle && paragraph.Formatting == rawParagraph
            && paragraph.Formatting.TabStops.SequenceEqual(rawTabs)
            && paragraph.Runs.Count == runs.Length && runs.Select((item, index) =>
                ReferenceEquals(paragraph.Runs[index], item.Run) && item.Run.Text == item.Text
                && item.Run.Formatting == item.Formatting && item.Run.StyleId == item.StyleId
                && item.Run.CommentId == item.CommentId && item.Run.HyperlinkUrl == item.HyperlinkUrl
                && item.Run.HyperlinkAnchor == item.HyperlinkAnchor && item.Run.HyperlinkTooltip == item.HyperlinkTooltip).All(value => value)
            && source.Styles.Count == styles.Length && styles.All(item => source.Styles.TryGetValue(item.Key, out var style)
                && ReferenceEquals(style, item.Style) && style.Run == item.Run && style.Paragraph == item.Paragraph
                && style.Paragraph.TabStops.SequenceEqual(item.Tabs))
            && source.DefaultRun == defaultRun && source.DefaultParagraph == defaultParagraph
            && source.DefaultParagraph.TabStops.SequenceEqual(defaultTabs) && source.Theme == theme;
        if (!Current()) return null;
        DocumentView? surface = null;
        try
        {
            var snapshot = CreateDrawingPreviewSnapshot(source, out var mapping,
                emptyComposition is null ? null : paragraph);
            if (mapping.ParagraphCounterpart(paragraph) is not { } target || !Current()) return null;
            surface = new DocumentView(_customDictionary)
            { _isPreeditDrawingSurface = true, Focusable = false, IsHitTestVisible = false };
            surface.LoadDocument(snapshot);
            CopyDrawingPreviewPresentation(surface);
            if (!Current()) { surface.Dispose(); return null; }
            // Match InsertText's normalized bodyStart, including its strictly-inside-link rule.
            var insertionOffset = Math.Min(context.Selection.Start, context.Selection.End);
            var formatting = PendingFontFormattingForCurrentCaret(paragraph, insertionOffset)
                ?? ActiveFormatting(paragraph, insertionOffset);
            return new(client, surface, target, context, Current, formatting, ActiveLink(paragraph, insertionOffset));
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            surface?.Dispose(); return null;
        }
    }

    private void PrepareTextInputMethodPreeditClient()
    {
        if (_isPreeditDrawingSurface || _textInputMethodClient is not { Context: { } context } previous
            || !IsBodyPreeditContext(context)) return;
        // Styled literals can expose ordinary ranges without granting either legacy
        // marked text or prepared composition. Refresh creates a base client with
        // supportsPreedit:false if a previously promoted client must be retired.
        if (context.Paragraph!.Runs.Any(run => run.StyleId is not null))
        {
            if (previous.SupportsPreedit)
            { RetireTextInputMethodClient(); RefreshTextInputMethod(); }
            return;
        }
        if (previous.Preedit is { } prepared && prepared.IsCurrent(this)) return;
        ClearClientPreedit(previous);
        var eligible = PrepareBodyComposition(context) is not null;
        if (previous is BodyCompositionTextInputMethodClient && !eligible)
        { RetireTextInputMethodClient(); RefreshTextInputMethod(); return; }
        var candidate = previous.SupportsPreedit ? previous : eligible
            ? new BodyCompositionTextInputMethodClient(this, context)
            : new DocumentTextInputMethodClient(this, context, true);
        var projection = PrepareBodyPreedit(candidate, context);
        if (projection is null)
        {
            if (previous.SupportsPreedit)
            {
                RetireTextInputMethodClient();
                RefreshTextInputMethod();
            }
            return;
        }
        if (!ReferenceEquals(previous, candidate))
        {
            RetireTextInputMethodClient();
            if (_textInputMethodClient is not null || !projection.SourceIsCurrent())
            { projection.Dispose(); return; }
            _textInputMethodClient = candidate;
        }
        if (TryGetTextInputMethodContext(out var rectangle) != context)
        { projection.Dispose(); RetireTextInputMethodClient(); return; }
        candidate.Preedit = projection;
        candidate.Update(context, rectangle);
    }

    private bool HasActivePreedit(DocumentTextInputMethodClient client) => client.Preedit?.HasDraft == true;
    private bool PreeditSourceIsCurrent(DocumentTextInputMethodClient client) => client.Preedit?.IsCurrent(this) == true;

    private void ClearClientPreedit(DocumentTextInputMethodClient client)
    {
        if (client is BodyCompositionTextInputMethodClient composition) composition.ClearComposition();
        if (ReferenceEquals(_preeditCommit?.Client, client)) _preeditCommit = null;
        var previous = client.Preedit; client.Preedit = null;
        if (ReferenceEquals(previous, _bodyPreedit)) _bodyPreedit = null;
        if (previous is null) return;
        try { previous.Dispose(); }
        finally { InvalidateMeasure(); InvalidateVisual(); }
    }

    private void RetireTextInputMethodClient()
    {
        var previous = _textInputMethodClient; _textInputMethodClient = null;
        if (previous is null) return;
        ClearClientPreedit(previous);
        previous.Update(null, default);
    }

    private void RetireActivePreedit()
    {
        if (_textInputMethodClient is { } client && (HasActivePreedit(client) || _preeditCommit is not null))
            RetireTextInputMethodClient();
    }

    private void SetBodyPreedit(DocumentTextInputMethodClient client, string? text, int? cursor)
    {
        if (!ReferenceEquals(client, _textInputMethodClient) || !client.SupportsPreedit || client.Context is not { } context) return;
        if (TryGetTextInputMethodContext(out _) != context || !client.SameBinding(context))
        { RetireTextInputMethodClient(); RefreshTextInputMethod(); return; }
        if (text is null)
        {
            var commit = client.Preedit is { HasDraft: true } active && active.IsCurrent(this)
                ? new PreeditCommit(client, active.Draft, active.SourceIsCurrent) : null;
            ClearClientPreedit(client);
            _preeditCommit = commit;
            // null is also cancellation. Only an identical immediate final string can use this
            // receipt; later ordinary typing retains AutoCorrect. A changed candidate is ordinary
            // routed input because the current native protocol supplies no composition identifier.
            if (commit is not null) Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(_preeditCommit, commit)) _preeditCommit = null;
            });
            client.NotifyPreeditCursorChanged();
            return;
        }
        var position = cursor ?? text.Length;
        if (!IsTextInputMethodLiteralText(text) || !IsTextInputMethodBoundary(text, position))
        {
            // Invalid payload retires the draft, not this still-current ordinary surrounding-
            // text lease. Its public rectangle returns to the original canonical caret.
            ClearClientPreedit(client); client.NotifyPreeditCursorChanged(); return;
        }
        _preeditCommit = null;
        client.Preedit ??= PrepareBodyPreedit(client, context);
        if (client.Preedit is not { } projection || !projection.IsCurrent(this))
        { RetireTextInputMethodClient(); RefreshTextInputMethod(); return; }
        projection.SetDraft(text, position);
        if (!projection.IsCurrent(this)) { RetireTextInputMethodClient(); return; }
        _bodyPreedit = projection;
        InvalidateMeasure(); InvalidateVisual(); client.NotifyPreeditCursorChanged();
    }

    private bool TryCommitBodyPreedit(string text)
    {
        var client = _textInputMethodClient;
        var receipt = _preeditCommit;
        if (client?.Preedit is { HasDraft: true } active)
        {
            receipt = new(client, active.Draft, active.SourceIsCurrent);
            ClearClientPreedit(client);
        }
        _preeditCommit = null;
        if (receipt is null || receipt.Text != text) return false;
        if (!ReferenceEquals(receipt.Client, client) || !receipt.SourceIsCurrent()) return true;
        // The normal source command/caret/history pipeline owns the single committed gesture.
        InsertText(text);
        return true;
    }

    private PreeditRenderOwner? CurrentBodyPreedit()
    {
        if (_bodyPreedit is not { } projection) return null;
        if (projection.IsCurrent(this)) return projection;
        RetireTextInputMethodClient(); return null;
    }

    private void LayoutBodyPreedit(PreeditRenderOwner projection, Size size)
    {
        CopyDrawingPreviewPresentation(projection.Surface);
        projection.Surface.Measure(new Size(size.Width > 0 && double.IsFinite(size.Width) ? size.Width : FallbackWidth,
            double.PositiveInfinity));
        projection.Surface.Arrange(new Rect(new Size(
            size.Width > 0 && double.IsFinite(size.Width) ? size.Width : FallbackWidth,
            size.Height > 0 && double.IsFinite(size.Height) ? size.Height : projection.Surface.DesiredSize.Height)));
    }

    private bool TryMeasureBodyPreedit(Size available, out Size desired)
    {
        desired = default;
        if (CurrentBodyPreedit() is not { } projection) return false;
        LayoutBodyPreedit(projection, available);
        if (!projection.IsCurrent(this)) { RetireTextInputMethodClient(); return false; }
        desired = projection.Surface.DesiredSize; return true;
    }

    private bool TryGetPreeditCursor(DocumentTextInputMethodClient client, out Rect rect)
    {
        rect = default;
        if (CurrentBodyPreedit() is not { } projection || !ReferenceEquals(projection.Client, client)) return false;
        LayoutBodyPreedit(projection, Bounds.Size);
        return projection.IsCurrent(this) && projection.Surface.TryGetCaretRect(out rect);
    }

    private bool TryRenderBodyPreedit(DrawingContext context)
    {
        if (CurrentBodyPreedit() is not { } projection) return false;
        LayoutBodyPreedit(projection, Bounds.Size);
        var drawing = new DrawingGroup();
        using (var buffer = drawing.Open())
        {
            projection.Surface.Render(buffer);
            projection.Surface.DrawBodyPreeditUnderline(buffer, projection.Block, projection.MarkStart, projection.MarkStart + projection.Draft.Length);
            if (projection.Surface.TryGetCaretRect(out var caret)) buffer.FillRectangle(Brushes.Black, caret);
        }
        if (!projection.IsCurrent(this)) { RetireTextInputMethodClient(); return false; }
        drawing.Draw(context);
        if (!projection.IsCurrent(this)) RetireTextInputMethodClient();
        return true;
    }

    private void DrawBodyPreeditUnderline(DrawingContext context, int block, int start, int end)
    {
        var pen = new Pen(Brushes.Black, 1);
        foreach (var item in _bodyTextLines.Where(item => item.Block == block))
        {
            foreach (var rect in BodySourceBounds(item, start, end))
            {
                context.DrawLine(pen, new(rect.Left, rect.Bottom - 1), new(rect.Right, rect.Bottom - 1));
            }
        }
        foreach (var glyph in _placed.Where(glyph => glyph.Block == block && glyph.ShapedText is null
            && !glyph.Sentinel && glyph.Offset >= start && glyph.Offset < end))
            context.DrawLine(pen, new(glyph.X, glyph.Y + glyph.LineHeight - 1),
                new(glyph.X + glyph.W, glyph.Y + glyph.LineHeight - 1));
    }
}
