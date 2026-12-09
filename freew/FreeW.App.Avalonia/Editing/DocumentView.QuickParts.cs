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
        var insertion = _editingSession.CaptureQuickPartBodyInsertion(range);
        return insertion is null || !MatchesClipboardSelectionStamp(stamp) ? null : new(this, stamp, insertion);
    }
    public bool TryInsertQuickPart(QuickPartInsertionInvocation invocation, QuickPartRichContent content)
    {
        ArgumentNullException.ThrowIfNull(invocation); ArgumentNullException.ThrowIfNull(content);
        if (!ReferenceEquals(invocation.Owner, this) || !MatchesClipboardSelectionStamp(invocation.Stamp)
            || !TryQuickPartBodyRange(out _) || IsEditingLocked) return false;
        var session = _editingSession;
        var prepared = session.PrepareQuickPartBodyInsertion(invocation.Insertion, content, out _);
        if (prepared is null || !ReferenceEquals(session, _editingSession)
            || !MatchesClipboardSelectionStamp(invocation.Stamp)) return false;
        return RunTextGesture("Insert Quick Part", () =>
        {
            if (!ReferenceEquals(session, _editingSession) || !MatchesClipboardSelectionStamp(invocation.Stamp)
                || !session.TryCommitQuickPartBodyInsertion(prepared,
                    () => ReferenceEquals(session, _editingSession) && MatchesClipboardSelectionStamp(invocation.Stamp), out var result)) return false;
            // Apply owns success. The gesture defers public observers until selection is recorded.
            _caret = new(result.Caret.BlockIndex, result.Caret.Offset); _selectionAnchor = _caret;
            ClearPendingFontFormatting(); InvalidateLayoutAndVisual();
            return true;
        });
    }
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
        internal QuickPartInsertionInvocation(DocumentView owner, object stamp, QuickPartBodyInsertion insertion)
        { Owner = owner; Stamp = stamp; Insertion = insertion; }
    }
}
