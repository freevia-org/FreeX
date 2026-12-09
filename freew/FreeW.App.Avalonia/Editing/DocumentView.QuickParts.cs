using FreeW.Core.Model;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    /// <summary>Captures immutable rich BODY content before a naming dialog. Unsupported owners
    /// remain explicit; this route never flattens fields, tables or another story into BODY text.</summary>
    public QuickPartRichCaptureResult CaptureQuickPartSelection()
    {
        if (!TryQuickPartBodyRange(out var range))
            return new(QuickPartRichCaptureStatus.Unsupported, null,
                [new(QuickPartRichIssueKind.UnsupportedStructure, "body-selection-required")]);
        if (range.IsCollapsed)
            return new(QuickPartRichCaptureStatus.InvalidSelection, null,
                [new(QuickPartRichIssueKind.InvalidData, "empty-selection")]);
        var normalized = range.Normalize();
        var ranges = GetSelectionRichSnapshot().Ranges;
        if (ranges.Count != normalized.End.BlockIndex - normalized.Start.BlockIndex + 1)
            return new(QuickPartRichCaptureStatus.Unsupported, null,
                [new(QuickPartRichIssueKind.UnsupportedStructure, "non-paragraph-selection")]);
        return QuickPartRichCapture.Capture(_doc, ranges.Select(item =>
            new QuickPartParagraphSelection(item.Paragraph, item.StartOffset, item.EndOffset, item.IncludesParagraphMark)).ToArray());
    }

    /// <summary>Captured BEFORE the insert dialog/organizer awaits. No late current selection is borrowed.</summary>
    public QuickPartInsertionInvocation? CaptureQuickPartInsertion()
    {
        if (!TryQuickPartBodyRange(out var range) || IsEditingLocked || _textGestureActive) return null;
        var stamp = CaptureClipboardSelectionStamp();
        var normalized = range.Normalize();
        if (!QuickPartBodyInsertTarget.TryCapture(_doc, normalized.Start.BlockIndex, normalized.Start.Offset,
                normalized.End.BlockIndex, normalized.End.Offset, out var sourceBeforeTyping, out _)) return null;
        // Both typography and pending-policy identities precede the dialog and bound-state reads.
        // A missing plain context does not remove this invocation's independent rich capability.
        var typing = CaptureQuickPartPlainTyping(range);
        var insertion = _editingSession.CaptureQuickPartBodyInsertion(range);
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
            _caret = new(result.Caret.BlockIndex, result.Caret.Offset); _selectionAnchor = _caret;
            ClearPendingFontFormatting(); InvalidateLayoutAndVisual();
            return true;
        });
    }
    private QuickPartPlainTyping? CaptureQuickPartPlainTyping(DocumentTextRange range)
    {
        var start = range.Normalize().Start;
        if (_doc.Blocks.ElementAtOrDefault(start.BlockIndex) is not Paragraph paragraph) return null;
        // Avoid retiring stale pending intent during this read-only capture. Such a plain context
        // is unavailable; the existing ordinary editor remains responsible for intent retirement.
        if (_pendingNamedStyle is { } stale && !PendingNamedStyleIsCurrent(stale)) return null;
        var named = range.IsCollapsed && _pendingNamedStyle is { } intent
            && ReferenceEquals(intent.Paragraph, paragraph) ? intent : null;
        var pending = PendingFontFormattingForCurrentCaret(paragraph, start.Offset);
        if (_pendingFontFormatting is not null && pending is null) return null;
        var seed = range.IsCollapsed ? OrdinaryBodyCharacterStyleSeed(paragraph, start.Offset, pending) : null;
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

    private bool TryQuickPartBodyRange(out DocumentTextRange range)
    {
        range = default;
        if (HasHeaderFooterShapeCaretDomain || HasLiveNoteBinding || HasNativeNoteCaret
            || _shapeCaret is not null || _hfCaret is not null || _cellCaret is not null
            || _bodyNestedCaret is not null || CurrentFindNestedCueIsActive()) return false;
        var selection = NormalizedSelection();
        var start = selection?.Start ?? _caret; var end = selection?.End ?? _caret;
        if (start.Block < 0 || end.Block < start.Block || end.Block >= _doc.Blocks.Count
            || _doc.Blocks.Skip(start.Block).Take(end.Block - start.Block + 1).Any(block => block is not Paragraph)
            || !TryMapBodyFindBoundary(start.Block, start.Offset, sourceToDisplay: false, out var from)
            || !TryMapBodyFindBoundary(end.Block, end.Offset, sourceToDisplay: false, out var to)) return false;
        range = new(new(start.Block, from), new(end.Block, to)); return true;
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
