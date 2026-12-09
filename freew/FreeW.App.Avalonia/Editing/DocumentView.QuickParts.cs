using FreeW.Core.Model;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    /// <summary>Captures immutable rich BODY content before a naming dialog. Unsupported owners
    /// remain explicit; this route never flattens fields, tables or another story into BODY text.</summary>
    public QuickPartRichCaptureResult CaptureQuickPartSelection()
    {
        if (TryCaptureQuickPartBlocks(out var blockResult)) return blockResult;
        if (!TryQuickPartBodyRange(out var range, out var sourceStart, out var sourceEnd))
            return new(QuickPartRichCaptureStatus.Unsupported, null,
                [new(QuickPartRichIssueKind.UnsupportedStructure, "body-selection-required")]);
        if (range.IsCollapsed && (sourceStart is null || sourceStart == sourceEnd))
            return new(QuickPartRichCaptureStatus.InvalidSelection, null,
                [new(QuickPartRichIssueKind.InvalidData, "empty-selection")]);
        var normalized = range.Normalize();
        if (sourceStart is not null)
        {
            var selections = new List<QuickPartParagraphSelection>();
            for (var block = normalized.Start.BlockIndex; block <= normalized.End.BlockIndex; block++)
            {
                var paragraph = (Paragraph)_doc.Blocks[block];
                var from = block == normalized.Start.BlockIndex ? sourceStart.Value : QuickPartParagraphBoundary(paragraph, false);
                var to = block == normalized.End.BlockIndex ? sourceEnd!.Value : QuickPartParagraphBoundary(paragraph, true);
                selections.Add(new(paragraph, QuickPartRawOffset(paragraph, from), QuickPartRawOffset(paragraph, to),
                    block < normalized.End.BlockIndex) { SourceStart = from, SourceEnd = to });
            }
            return QuickPartRichCapture.Capture(_doc, selections);
        }
        var ranges = GetSelectionRichSnapshot().Ranges;
        if (ranges.Count != normalized.End.BlockIndex - normalized.Start.BlockIndex + 1)
            return new(QuickPartRichCaptureStatus.Unsupported, null,
                [new(QuickPartRichIssueKind.UnsupportedStructure, "non-paragraph-selection")]);
        return QuickPartRichCapture.Capture(_doc, ranges.Select(item =>
            new QuickPartParagraphSelection(item.Paragraph, item.StartOffset, item.EndOffset, item.IncludesParagraphMark)).ToArray());
    }

    private bool TryCaptureQuickPartBlocks(out QuickPartRichCaptureResult result)
    {
        result = new(QuickPartRichCaptureStatus.Unsupported, null,
            [new(QuickPartRichIssueKind.UnsupportedStructure, "physical-block-selection-required")]);
        if (CurrentBodyBlockSelection() is { } wholeBlocks)
        {
            var wholeBlockCapture = QuickPartRichCapture.CaptureBlocks(_doc,
                wholeBlocks.Blocks.Select(block => new QuickPartBlockSelection(block)).ToArray());
            if (ReferenceEquals(wholeBlocks, CurrentBodyBlockSelection())) result = wholeBlockCapture;
            return true;
        }
        if (!IsQuickPartBodyDomain || NormalizedSelection() is not { } range) return false;
        var first = range.Start.Block; var last = range.End.Block;
        if (first < 0 || last >= _doc.Blocks.Count || last < first
            || !_doc.Blocks.Skip(first).Take(last - first + 1).Any(block => block is Table)) return false;
        // A table's BODY text length is zero, so a table-only numeric caret cannot prove its
        // selected before/after sides. The bounded public route requires paragraph endpoints.
        if (_doc.Blocks[first] is not Paragraph || _doc.Blocks[last] is not Paragraph) return true;
        var document = _doc; var stamp = CaptureClipboardSelectionStamp();
        var blocks = new List<QuickPartBlockSelection>();
        for (var index = first; index <= last; index++)
        {
            var block = document.Blocks[index];
            if (block is Table) { blocks.Add(new(block)); continue; }
            if (block is not Paragraph paragraph) return true;
            var from = QuickPartParagraphBoundary(paragraph, false); var to = QuickPartParagraphBoundary(paragraph, true);
            if (index == first && !TryQuickPartSourcePoint(index, range.Start.Offset, out from, wholeParagraphStart: range.Start.Offset == 0)
                || index == last && !TryQuickPartSourcePoint(index, range.End.Offset, out to)) return true;
            blocks.Add(new(block, new(paragraph, QuickPartRawOffset(paragraph, from), QuickPartRawOffset(paragraph, to), index < last)
                { SourceStart = from, SourceEnd = to }));
        }
        var captured = QuickPartRichCapture.CaptureBlocks(document, blocks);
        if (!ReferenceEquals(document, _doc) || !MatchesClipboardSelectionStamp(stamp)) return true;
        result = captured; return true;
    }

    /// <summary>Captured BEFORE the insert dialog/organizer awaits. No late current selection is borrowed.</summary>
    public QuickPartInsertionInvocation? CaptureQuickPartInsertion()
    {
        if (!TryQuickPartBodyRange(out var range, out var sourceStart, out var sourceEnd) || IsEditingLocked || _textGestureActive) return null;
        var stamp = CaptureClipboardSelectionStamp();
        var normalized = range.Normalize();
        QuickPartBodyInsertTarget? sourceBeforeTyping;
        var captured = sourceStart is { } first
            ? QuickPartBodyInsertTarget.TryCapture(_doc, normalized.Start.BlockIndex, first,
                normalized.End.BlockIndex, sourceEnd!.Value, out sourceBeforeTyping, out _)
            : QuickPartBodyInsertTarget.TryCapture(_doc, normalized.Start.BlockIndex, normalized.Start.Offset,
                normalized.End.BlockIndex, normalized.End.Offset, out sourceBeforeTyping, out _);
        if (!captured) return null;
        // Both typography and pending-policy identities precede the dialog and bound-state reads.
        // A missing plain context does not remove this invocation's independent rich capability.
        var typing = CaptureQuickPartPlainTyping(range, sourceStart is not null ? NormalizedSelection() is null : null);
        var insertion = sourceStart is { } startPoint
            ? _editingSession.CaptureQuickPartBodyInsertion(normalized.Start.BlockIndex, startPoint,
                normalized.End.BlockIndex, sourceEnd!.Value)
            : _editingSession.CaptureQuickPartBodyInsertion(range);
        return insertion is null || !MatchesClipboardSelectionStamp(stamp) || !sourceBeforeTyping!.IsCurrent
            || typing is not null && !QuickPartPlainTypingIsCurrent(typing) ? null : new(this, stamp, insertion, typing);
    }
    public bool TryInsertQuickPart(QuickPartInsertionInvocation invocation, QuickPartRichContent content) =>
        TryInsertQuickPartCore(invocation, content, requirePlainTyping: false);

    /// <summary>Inserts plain library text using the original BODY range and frozen typing policy.
    /// A refusal never falls back to sequential insertion or a late current caret.</summary>
    public bool TryInsertQuickPartPlain(QuickPartInsertionInvocation invocation, string text)
    {
        ArgumentNullException.ThrowIfNull(invocation); ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0 || !ReferenceEquals(invocation.Owner, this)
            || invocation.PlainTyping is not QuickPartPlainTyping typing || !QuickPartPlainTypingIsCurrent(typing)
            || !typing.Context.TryCreateContent(text, out var content, out _)) return false;
        return TryInsertQuickPartCore(invocation, content!, requirePlainTyping: true);
    }

    private bool TryInsertQuickPartCore(QuickPartInsertionInvocation invocation, QuickPartRichContent content,
        bool requirePlainTyping)
    {
        ArgumentNullException.ThrowIfNull(invocation); ArgumentNullException.ThrowIfNull(content);
        if (!ReferenceEquals(invocation.Owner, this) || !MatchesClipboardSelectionStamp(invocation.Stamp)
            || !TryQuickPartBodyRange(out _) || IsEditingLocked
            || requirePlainTyping && (invocation.PlainTyping is not QuickPartPlainTyping initial || !QuickPartPlainTypingIsCurrent(initial))) return false;
        var session = _editingSession;
        var prepared = session.PrepareQuickPartBodyInsertion(invocation.Insertion, content, out _);
        if (prepared is null || !ReferenceEquals(session, _editingSession)
            || !MatchesClipboardSelectionStamp(invocation.Stamp)
            || requirePlainTyping && !QuickPartPlainTypingIsCurrent(invocation.PlainTyping!)) return false;
        return RunTextGesture("Insert Quick Part", () =>
        {
            if (!ReferenceEquals(session, _editingSession) || !MatchesClipboardSelectionStamp(invocation.Stamp)
                || requirePlainTyping && !QuickPartPlainTypingIsCurrent(invocation.PlainTyping!)
                || !session.TryCommitQuickPartBodyInsertion(prepared,
                    () => ReferenceEquals(session, _editingSession) && MatchesClipboardSelectionStamp(invocation.Stamp)
                        && (!requirePlainTyping || QuickPartPlainTypingIsCurrent(invocation.PlainTyping!)), out var result)) return false;
            // Apply owns success. The gesture defers public observers until selection is recorded.
            if (result.CaretPoint is { } point && _doc.Blocks.ElementAtOrDefault(result.Caret.BlockIndex) is Paragraph caretParagraph
                && caretParagraph.Runs.Any(run => run.FieldKind != RunFieldKind.None))
            {
                if (!TryQuickPartDisplayPoint(result.Caret.BlockIndex, point, out var displayOffset))
                    throw new InvalidOperationException("The accepted Quick Part caret has no current display boundary.");
                _caret = new(result.Caret.BlockIndex, displayOffset);
            }
            else _caret = new(result.Caret.BlockIndex, result.Caret.Offset);
            _selectionAnchor = _caret;
            ClearPendingFontFormatting(); InvalidateLayoutAndVisual();
            return true;
        });
    }
    private QuickPartPlainTyping? CaptureQuickPartPlainTyping(DocumentTextRange range, bool? collapsedOverride = null)
    {
        var start = range.Normalize().Start;
        var collapsed = collapsedOverride ?? range.IsCollapsed;
        if (_doc.Blocks.ElementAtOrDefault(start.BlockIndex) is not Paragraph paragraph) return null;
        // Avoid retiring stale pending intent during this read-only capture. Such a plain context
        // is unavailable; the existing ordinary editor remains responsible for intent retirement.
        if (_pendingNamedStyle is { } stale && !PendingNamedStyleIsCurrent(stale)) return null;
        var named = collapsed && _pendingNamedStyle is { } intent
            && ReferenceEquals(intent.Paragraph, paragraph) ? intent : null;
        var pending = PendingFontFormattingForCurrentCaret(paragraph, start.Offset);
        if (_pendingFontFormatting is not null && pending is null) return null;
        var seed = collapsed ? OrdinaryBodyCharacterStyleSeed(paragraph, start.Offset, pending) : null;
        var formatting = named?.Formatting ?? pending ?? seed?.Formatting ?? ActiveFormatting(paragraph, start.Offset);
        var styleId = named?.StyleId ?? seed?.StyleId;
        return QuickPartPlainInsertionContext.TryCapture(_doc, paragraph, formatting, styleId, out var context, out _,
                includeMissingBuiltInStyle: named is not null)
            ? new(context!, _pendingNamedStyle, _pendingFontFormatting, _pendingRunFmt) : null;
    }

    private bool QuickPartPlainTypingIsCurrent(object? value) => value is QuickPartPlainTyping typing
        && ReferenceEquals(typing.NamedStyle, _pendingNamedStyle)
        && ReferenceEquals(typing.FontFormatting, _pendingFontFormatting)
        && ReferenceEquals(typing.LegacyFormatting, _pendingRunFmt);

    private sealed record QuickPartPlainTyping(QuickPartPlainInsertionContext Context,
        PendingNamedStyleIntent? NamedStyle, PendingFontFormatting? FontFormatting, RunFormatting? LegacyFormatting);

    private bool IsQuickPartBodyDomain => !HasHeaderFooterShapeCaretDomain && !HasLiveNoteBinding && !HasNativeNoteCaret
        && _shapeCaret is null && _hfCaret is null && _cellCaret is null && _bodyNestedCaret is null
        && !CurrentFindNestedCueIsActive();

    private bool TryQuickPartBodyRange(out DocumentTextRange range) => TryQuickPartBodyRange(out range, out _, out _);
    private bool TryQuickPartBodyRange(out DocumentTextRange range,
        out StoryParagraphRangePoint? sourceStart, out StoryParagraphRangePoint? sourceEnd)
    {
        range = default; sourceStart = sourceEnd = null;
        if (!IsQuickPartBodyDomain) return false;
        var selection = NormalizedSelection();
        var start = selection?.Start ?? _caret; var end = selection?.End ?? _caret;
        if (start.Block < 0 || end.Block < start.Block || end.Block >= _doc.Blocks.Count
            || _doc.Blocks.Skip(start.Block).Take(end.Block - start.Block + 1).Any(block => block is not Paragraph)) return false;
        if (_doc.Blocks.Skip(start.Block).Take(end.Block - start.Block + 1).Cast<Paragraph>()
            .Any(p => p.Runs.Any(run => run.FieldKind != RunFieldKind.None)))
        {
            if (!TryQuickPartSourcePoint(start.Block, start.Offset, out var first,
                    wholeParagraphStart: start.Block < end.Block && start.Offset == 0)
                || !TryQuickPartSourcePoint(end.Block, end.Offset, out var last)) return false;
            sourceStart = first; sourceEnd = last;
            range = new(new(start.Block, QuickPartRawOffset((Paragraph)_doc.Blocks[start.Block], first)),
                new(end.Block, QuickPartRawOffset((Paragraph)_doc.Blocks[end.Block], last)));
            return true;
        }
        if (!TryMapBodyFindBoundary(start.Block, start.Offset, sourceToDisplay: false, out var from)
            || !TryMapBodyFindBoundary(end.Block, end.Offset, sourceToDisplay: false, out var to)) return false;
        range = new(new(start.Block, from), new(end.Block, to)); return true;
    }

    // These are actual paragraph/run projections, not field-cache character counts. Rebuild the
    // display values against the canonical paragraph/index while retaining the existing span owners.
    private IReadOnlyList<DocumentRunDisplaySpan> QuickPartBodyDisplaySpans(Paragraph paragraph, int block) =>
        BuildDisplaySelectionSpans(new(paragraph, block)).Select(span =>
        {
            var projection = ResolveRunDisplayProjection(paragraph, span.SourceRun, span.SourceRunIndex, block, false);
            return span with { DisplayText = projection.DisplayText, IsAtomic = projection.IsAtomic,
                DisplayToModelBoundaries = projection.DisplayToModelBoundaries };
        }).ToArray();

    private int QuickPartSelectAllDisplayEnd(int block, int fallback) =>
        _doc.Blocks.ElementAtOrDefault(block) is Paragraph paragraph && paragraph.Runs.Any(run => run.FieldKind != RunFieldKind.None)
            ? QuickPartBodyDisplaySpans(paragraph, block).Sum(span => span.DisplayText.Length) : fallback;

    private bool TrySelectAllQuickPartBodyText()
    {
        if (!IsQuickPartBodyDomain || !_doc.Paragraphs.Any(p => p.Runs.Any(run => run.FieldKind != RunFieldKind.None))) return false;
        // Keep the existing text-only Select All cohort, adding the supported simple-field nodes.
        var paragraphs = _doc.Blocks.Select((block, index) => (block, index)).Where(item => item.block is Paragraph p
            && p.Runs.All(run => run.Image is null && run.Equation is null && run.ComplexField is null
                && run.FootnoteId is null && run.EndnoteId is null && !IsFloatingDrawingRun(run))).ToArray();
        if (paragraphs.Length == 0) return false;
        _selectionAnchor = new(paragraphs[0].index, 0);
        var last = paragraphs[^1].index;
        _caret = new(last, QuickPartSelectAllDisplayEnd(last, BlockLength(last)));
        InvalidateVisual(); CaretMoved?.Invoke(); return true;
    }

    private bool TryQuickPartBodySelectedDisplayText(out string text)
    {
        text = string.Empty;
        if (!IsQuickPartBodyDomain || NormalizedSelection() is not { } range
            || range.Start.Block < 0 || range.End.Block >= _doc.Blocks.Count) return false;
        var blocks = _doc.Blocks.Skip(range.Start.Block).Take(range.End.Block - range.Start.Block + 1).ToArray();
        if (blocks.Any(block => block is not Paragraph)
            || !blocks.Cast<Paragraph>().Any(p => p.Runs.Any(run => run.FieldKind != RunFieldKind.None))) return false;
        var parts = new List<string>();
        for (var block = range.Start.Block; block <= range.End.Block; block++)
        {
            var display = string.Concat(QuickPartBodyDisplaySpans((Paragraph)_doc.Blocks[block], block).Select(span => span.DisplayText));
            var from = block == range.Start.Block ? range.Start.Offset : 0;
            var to = block == range.End.Block ? range.End.Offset : display.Length;
            if (from < 0 || to < from || to > display.Length) return true;
            parts.Add(display[from..to]);
        }
        text = string.Join('\n', parts); return true;
    }

    private static StoryParagraphRangePoint QuickPartParagraphBoundary(Paragraph paragraph, bool end)
    {
        if (paragraph.Runs.Count == 0) return new(null, 0, 0);
        var index = end ? paragraph.Runs.Count - 1 : 0; var run = paragraph.Runs[index];
        return new(run, index, end ? run.Text.Length : 0, end && StoryParagraphRunEditPlanner.IsAtomic(run));
    }
    private static int QuickPartRawOffset(Paragraph paragraph, StoryParagraphRangePoint point) =>
        paragraph.Runs.Take(point.RunIndex).Sum(run => run.Text.Length) + point.Offset;

    private bool TryQuickPartSourcePoint(int block, int offset, out StoryParagraphRangePoint point, bool wholeParagraphStart = false)
    {
        point = default;
        var paragraph = (Paragraph)_doc.Blocks[block]; var spans = QuickPartBodyDisplaySpans(paragraph, block);
        var text = string.Concat(spans.Select(span => span.DisplayText));
        if (offset < 0 || offset > text.Length || SplitsDisplaySelectionSurrogate(text, offset)) return false;
        // A selected paragraph mark owns the complete preceding paragraph. No collapsed display
        // offset, including an empty field result, invents before/after atomic affinity.
        if (wholeParagraphStart) { point = QuickPartParagraphBoundary(paragraph, false); return true; }
        StoryParagraphRangePoint? candidate = null; (int Index, int Offset)? boundary = null;
        var position = 0;
        foreach (var span in spans)
        {
            var run = span.SourceRun; var index = span.SourceRunIndex; var end = position + span.DisplayText.Length;
            if (index < 0 || index >= paragraph.Runs.Count || !ReferenceEquals(paragraph.Runs[index], run)
                || paragraph.Runs.Count(item => ReferenceEquals(item, run)) != 1) return false;
            if (offset >= position && offset <= end)
            {
                if (span.DisplayText.Length == 0 && (span.IsAtomic || run.Text.Length != 0)) return false;
                if (span.DisplayText.Length > 0)
                {
                    var local = offset - position;
                    if (span.IsAtomic && local != 0 && local != span.DisplayText.Length) return false;
                    var raw = span.IsAtomic ? local == 0 ? 0 : run.Text.Length
                        : span.DisplayToModelBoundaries?[local] ?? local;
                    if (raw < 0 || raw > run.Text.Length || SplitsDisplaySelectionSurrogate(run.Text, raw)
                        || !span.IsAtomic && span.DisplayToModelBoundaries is null && span.DisplayText.Length != run.Text.Length) return false;
                    var after = span.IsAtomic && local == span.DisplayText.Length;
                    var current = new StoryParagraphRangePoint(run, index, raw, after);
                    var cut = span.IsAtomic ? (index + (after ? 1 : 0), 0)
                        : raw == run.Text.Length ? (index + 1, 0) : (index, raw);
                    if (boundary is { } prior && prior != cut) return false;
                    candidate ??= current; boundary = cut;
                }
            }
            position = end;
        }
        if (spans.Count == 0 && offset == 0) { point = new(null, 0, 0); return true; }
        if (candidate is not { } result) return false;
        point = result; return true;
    }

    private bool TryQuickPartDisplayPoint(int block, StoryParagraphRangePoint point, out int offset)
    {
        offset = 0;
        if (_doc.Blocks.ElementAtOrDefault(block) is not Paragraph paragraph) return false;
        if (paragraph.Runs.Count == 0) return point.SourceRun is null && point.RunIndex == 0 && point.Offset == 0 && !point.AfterAtomic;
        if (point.RunIndex < 0 || point.RunIndex >= paragraph.Runs.Count
            || !ReferenceEquals(paragraph.Runs[point.RunIndex], point.SourceRun)
            || paragraph.Runs.Count(run => ReferenceEquals(run, point.SourceRun)) != 1) return false;
        foreach (var span in QuickPartBodyDisplaySpans(paragraph, block))
        {
            if (span.SourceRunIndex != point.RunIndex) { offset += span.DisplayText.Length; continue; }
            if (span.IsAtomic)
            {
                if (point.Offset != (point.AfterAtomic ? span.SourceRun.Text.Length : 0)) return false;
                if (point.AfterAtomic) offset += span.DisplayText.Length;
                return true;
            }
            if (point.AfterAtomic || point.Offset < 0 || point.Offset > span.SourceRun.Text.Length) return false;
            // An accepted exact source endpoint can locate the edge of hidden literal content;
            // a later display-only capture still cannot infer that hidden range or atomic affinity.
            if (span.DisplayText.Length == 0 && (point.Offset == 0 || point.Offset == span.SourceRun.Text.Length)) return true;
            if (!TryLiteralDisplayBoundary(span.SourceRun,
                    ResolveRunDisplayProjection(paragraph, span.SourceRun, span.SourceRunIndex, block, false), point.Offset, out var local)) return false;
            offset += local; return true;
        }
        return false;
    }

    public sealed class QuickPartInsertionInvocation
    {
        internal readonly DocumentView Owner;
        internal readonly object Stamp;
        internal readonly QuickPartBodyInsertion Insertion;
        internal readonly object? PlainTyping;
        internal QuickPartInsertionInvocation(DocumentView owner, object stamp, QuickPartBodyInsertion insertion,
            object? plainTyping)
        { Owner = owner; Stamp = stamp; Insertion = insertion; PlainTyping = plainTyping; }
    }
}
