using Avalonia;
using Avalonia.Input;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record NestedTextDrag(NestedCaretStop Caret, int Anchor, int? AnchorParagraph,
        Point Origin, IPointer? Pointer, TextDocument Document, DocumentCommandBus Bus)
    {
        public bool Active { get; set; }
    }

    private NestedTextDrag? _nestedTextDrag;

    private NestedCaretStop? NestedTextHit(Point point) =>
        _nestedCaretStops.Where(stop => stop.Cell.Contains(point))
            .OrderBy(stop => stop.Cell.Width * stop.Cell.Height)
            .ThenBy(stop => Math.Abs(point.Y - (stop.Caret.Y + stop.Caret.Height / 2)))
            .ThenBy(stop => Math.Abs(point.X - stop.Caret.X)).FirstOrDefault();

    private bool TryArmNestedTextDrag(Point point, IPointer? pointer = null)
    {
        if (_nestedCaret is not { } caret || _nestedBlockAnchor is not null
            || NestedSelectionRanges() is not { Count: 1 } ranges
            || ranges[0].End <= ranges[0].Start
            || NestedTextHit(point) is not { } hit || hit.Block != caret.Block
            || hit.Address != caret.Address || hit.Offset < ranges[0].Start || hit.Offset >= ranges[0].End
            || !IsEditableCellParagraph(ranges[0].Paragraph) || !IsNestedTextParagraph(ranges[0].Paragraph))
            return false;
        _nestedTextDrag = new(caret, _nestedAnchor, _nestedAnchorParagraph, point, pointer, _doc, _bus);
        pointer?.Capture(this);
        return true;
    }

    private void UpdateNestedTextDrag(Point point, bool copy)
    {
        if (_nestedTextDrag is not { } drag) return;
        var dx = point.X - drag.Origin.X;
        var dy = point.Y - drag.Origin.Y;
        if (dx * dx + dy * dy >= 16) drag.Active = true;
        if (drag.Active) Cursor = new Cursor(copy ? StandardCursorType.Hand : StandardCursorType.SizeAll);
    }

    private void CancelNestedTextDrag()
    {
        if (_nestedTextDrag is null) return;
        _nestedTextDrag = null;
        Cursor = Cursor.Default;
    }

    private void CommitNestedTextDrag(Point point, bool copy)
    {
        if (_nestedTextDrag is not { } drag) return;
        _nestedTextDrag = null;
        drag.Pointer?.Capture(null);
        Cursor = Cursor.Default;
        if (!ReferenceEquals(_doc, drag.Document) || !ReferenceEquals(_bus, drag.Bus)
            || !ReferenceEquals(_nestedCaret, drag.Caret)) return;
        if (!drag.Active)
        {
            TryPlaceNestedCaret(drag.Origin, false);
            return;
        }
        if (IsEditingLocked || _bus.IsUndoGroupOpen || NestedTextHit(point) is not { } target
            || target.Block != drag.Caret.Block || target.Address != drag.Caret.Address
            || NestedSelectionRanges() is not { Count: 1 } ranges) return;
        var range = ranges[0];
        if (target.Offset >= range.Start && target.Offset <= range.End) return;
        if (!copy && TrackChangesEnabled && range.Paragraph.Runs.Any(r => r.Revision == RevisionKind.Deleted))
            return;
        var (document, selection) = GetSelectionRichSnapshot();
        var payload = FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(document, selection);
        if (payload is null) return;
        var oldLength = range.Paragraph.PlainText.Length;
        _bus.BeginUndoGroup();
        var completed = false;
        try
        {
            if (!copy)
            {
                if (!EditNestedText(string.Empty, delete: true) || HasNestedSelection()
                    || _nestedCaret is not { } current || !ReferenceEquals(current.Paragraph, range.Paragraph)) return;
            }
            if (_nestedCaret is null || ResolveNestedParagraph(drag.Caret) is not { } paragraph) return;
            var removed = oldLength - paragraph.PlainText.Length;
            if (removed < 0 || removed > range.End - range.Start) return;
            var offset = target.Offset > range.End ? target.Offset - removed : target.Offset;
            _nestedCaret = target with { Offset = offset };
            _nestedAnchor = offset;
            _nestedAnchorParagraph = null;
            completed = PasteKeepSourceFormatting(payload);
        }
        finally
        {
            if (completed) drag.Bus.CommitUndoGroup(copy ? "Copy Text" : "Move Text");
            else
            {
                drag.Bus.RollbackUndoGroup();
                _nestedCaret = drag.Caret;
                _nestedAnchor = drag.Anchor;
                _nestedAnchorParagraph = drag.AnchorParagraph;
                InvalidateLayoutAndVisual();
            }
        }
    }

    internal bool TryArmNestedTextDragForTest(Point point) => TryArmNestedTextDrag(point);
    internal void UpdateNestedTextDragForTest(Point point, bool copy) => UpdateNestedTextDrag(point, copy);
    internal void CommitNestedTextDragForTest(Point point, bool copy) => CommitNestedTextDrag(point, copy);
}
