using Avalonia.Controls;
using Avalonia.Threading;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Synchronous owning-host intent only. This never enters command history and does not
    // authorize edits or require a writable/Available document merely to view a revision.
    internal sealed class NoteRevisionNavigationRequestedEventArgs : EventArgs
    {
        private readonly DocumentView _source;
        private readonly object _binding;
        private readonly OpenDocumentEditingSession? _session;
        private readonly DocumentEditingViewLease? _lease;
        private readonly DocumentView? _legacyOwner;

        internal NoteRevisionNavigationRequestedEventArgs(DocumentView source, RevisionNavigationTarget target)
        {
            _source = source; Target = target; _binding = source._caretBindingIdentity;
            _session = source._openDocumentSession; _lease = source._documentViewLease;
            _legacyOwner = source.CommandOwnerEditor;
        }

        internal RevisionNavigationTarget Target { get; }
        internal bool Handled { get; set; }
        internal bool IsCurrent => Dispatcher.UIThread.CheckAccess()
            && ReferenceEquals(_binding, _source._caretBindingIdentity)
            && ReferenceEquals(_session, _source._openDocumentSession)
            && ReferenceEquals(_lease, _source._documentViewLease)
            && ReferenceEquals(_legacyOwner, _source.CommandOwnerEditor)
            && !_source.HasLiveNoteBinding
            && (!_source.HasBoundHistory || _source.IsBoundHistoryCurrent)
            && ReferenceEquals(Target.Document, _source._doc)
            && Target.Note is not null && Target.IsCurrent(_source._doc);
    }

    internal event EventHandler<NoteRevisionNavigationRequestedEventArgs>? NoteRevisionNavigationRequested;

    private bool TryNavigateNoteRevision(RevisionNavigationTarget target)
    {
        var request = new NoteRevisionNavigationRequestedEventArgs(this, target);
        if (!request.IsCurrent) return false;
        NoteRevisionNavigationRequested?.Invoke(this, request);
        return request.Handled && request.IsCurrent;
    }

    // The host has opened the captured note in its own pane. Validate that exact live projection,
    // then use copied physical coordinates rather than searching for a paragraph reference.
    internal bool TryPlaceNoteRevisionCaret(RevisionNavigationTarget target, DocumentView owner)
    {
        var binding = _caretBindingIdentity;
        var session = _openDocumentSession;
        var lease = _documentViewLease;
        var projection = _doc;
        var window = TopLevel.GetTopLevel(this);
        bool Current() => Dispatcher.UIThread.CheckAccess()
            && window is not null && ReferenceEquals(TopLevel.GetTopLevel(this), window)
            && ReferenceEquals(binding, _caretBindingIdentity) && ReferenceEquals(session, _openDocumentSession)
            && ReferenceEquals(lease, _documentViewLease) && ReferenceEquals(projection, _doc)
            && IsLiveNoteBindingCurrent && ReferenceEquals(_liveNoteOwnerDocument, target.Document)
            && target.Note is { } note && _liveNoteId == note.Id && _liveNoteIsFootnote == note.IsFootnote
            && ReferenceEquals(owner.Document, target.Document)
            && (owner._hasOpenDocumentBinding
                ? ReferenceEquals(session, owner._openDocumentSession) && owner._documentViewLease?.IsCurrent == true
                : ReferenceEquals(_liveNoteOwnerEditor, owner))
            && target.IsCurrent(target.Document);
        if (!Current() || target.Note is not { } note || target.Shape is not null) return false;

        IReadOnlyList<Block> roots = note.IsFootnote
            ? note.Footnote!.OrderedBlocks ?? note.Footnote.Content.Cast<Block>().ToArray()
            : note.Endnote!.OrderedBlocks ?? note.Endnote.Content.Cast<Block>().ToArray();
        if (roots.Count != _doc.Blocks.Count) return false;
        for (var index = 0; index < roots.Count; index++)
            if (!ReferenceEquals(roots[index], _doc.Blocks[index])) return false;

        var block = note.LegacyParagraphIndex ?? target.RootIndex;
        if (block < 0 || block >= _doc.Blocks.Count) return false;
        KeyboardParagraph address;
        if (target.TablePath.Count == 0)
        {
            if (!ReferenceEquals(_doc.Blocks[block], target.Paragraph)) return false;
            address = new(target.Paragraph, block);
        }
        else
        {
            if (note.Address is not { IsCurrent: true } sourceAddress
                || !ReferenceEquals(sourceAddress.Paragraph, target.Paragraph)
                || !ReferenceEquals(_doc.Blocks[block], target.TablePath[0].Table)) return false;
            for (var index = 0; index < target.TablePath.Count; index++)
            {
                var step = target.TablePath[index];
                if (!ReferenceEquals(step.Table.Rows.ElementAtOrDefault(step.RowIndex), step.Row)
                    || !ReferenceEquals(step.Row.Cells.ElementAtOrDefault(step.CellIndex), step.Cell)
                    || step.Cell.VerticalMerge == VerticalMergeState.Continue) return false;
                if (index > 0 && (step.NestedTableIndex is not { } nested
                    || !ReferenceEquals(target.TablePath[index - 1].Cell.NestedTables.ElementAtOrDefault(nested), step.Table))) return false;
            }
            var leaf = target.TablePath[^1];
            if (!ReferenceEquals(leaf.Cell.Paragraphs.ElementAtOrDefault(target.ParagraphIndex), target.Paragraph)
                || !ReferenceEquals(sourceAddress.Container.Cell, leaf.Cell)) return false;
            address = IsRecursiveNoteTable(target.TablePath[0].Table)
                ? NoteKeyboardParagraph(new(sourceAddress, block, leaf.Table, leaf.Cell,
                    leaf.RowIndex, leaf.LogicalColumn, target.ParagraphIndex))
                : new(target.Paragraph, block, leaf.RowIndex, leaf.LogicalColumn, target.ParagraphIndex);
        }

        if (_laidOutWidth < 0) Relayout(FallbackWidth);
        if (!Current()) return false;
        var offset = 0;
        if (target.Paragraph.Runs.FirstOrDefault() is { Text.Length: 0 } leading
            && leading.NoteReferenceMark == (note.IsFootnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote))
        {
            var display = ResolveRunDisplayProjection(target.Paragraph, leading, 0, block, address.RowIndex >= 0);
            if (!display.IsHidden) offset = display.DisplayText.Length;
        }
        bool AtTarget() => Current() && TryResolveCollapsedDisplayCaret(out var actual, out var actualOffset)
            && ReferenceEquals(actual.Model, target.Paragraph) && actual.BlockIndex == address.BlockIndex
            && actual.RowIndex == address.RowIndex && actual.GridColumnIndex == address.GridColumnIndex
            && actual.ParagraphIndex == address.ParagraphIndex && actualOffset == offset;
        ClearBodyNestedCaret(); ClearNativeNoteCaret();
        _hfCaret = null; _hfSelectionAnchor = null; _shapeCaret = null;
        _cellCaret = null; _cellAnchor = null; _cellBlockAnchor = null; _cellBlockFocus = null;
        _cellLiteralAffinity = null; _pendingCellLiteralAffinity = null;
        _bodyCaretAffinity = null; _pendingBodyHitAffinity = null;
        _selectedFloating = null; _selectedInlineObject = null; _selectedFloatingGroupChild = null;
        _selectedFloatingObjects.Clear(); _findNested = null; FindNestedMatch = null;
        ClearPendingFontFormatting();
        PlaceDisplaySelectionCaret(address, offset);
        if (address.NoteTarget is null) { InvalidateVisual(); CaretMoved?.Invoke(); }
        if (!AtTarget()) return false;
        ScrollToCaretRequested?.Invoke();
        return AtTarget();
    }
}
