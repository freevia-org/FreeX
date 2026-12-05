using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record BodySelectionParagraph(BodyNestedParagraph Target, string RawText);
    private sealed record BodySelectionWitness(BodyNestedCaret Anchor, BodyNestedCaret Active,
        IReadOnlyList<BodySelectionParagraph> Paragraphs, IReadOnlyDictionary<Paragraph, int> Indexes,
        IReadOnlyList<Table> Children, IReadOnlyList<int> RawHints, int Start, int End);
    private BodySelectionWitness? _bodySelectionWitness;

    private static bool SameBodyCell(BodyNestedParagraph first, BodyNestedParagraph last) =>
        first.Block == last.Block && ReferenceEquals(first.Table, last.Table) && ReferenceEquals(first.Cell, last.Cell)
        && first.Row == last.Row && first.Column == last.Column && first.Ancestors.SequenceEqual(last.Ancestors);

    private BodySelectionWitness? CaptureBodySelectionWitness()
    {
        if (_bodyNestedAnchor is not { } anchor || _bodyNestedCaret is not { } caret
            || !BodyNestedCurrent(anchor.Target) || !BodyNestedCurrent(caret.Target) || !SameBodyCell(anchor.Target, caret.Target)) return null;
        var forward = anchor.Target.ParagraphIndex < caret.Target.ParagraphIndex
            || anchor.Target.ParagraphIndex == caret.Target.ParagraphIndex && anchor.Offset <= caret.Offset;
        var first = forward ? anchor : caret; var last = forward ? caret : anchor;
        var count = last.Target.ParagraphIndex - first.Target.ParagraphIndex + 1;
        if (!BodyTableCellOrder.TryMapParagraphSpliceHints(first.Target.Cell, first.Target.ParagraphIndex, count, count, out _)) return null;
        var sources = new List<BodySelectionParagraph>(); var indexes = new Dictionary<Paragraph, int>(ReferenceEqualityComparer.Instance);
        for (var index = first.Target.ParagraphIndex; index <= last.Target.ParagraphIndex; index++)
        {
            var target = CaptureBodyNestedParagraph(first.Target.Block, first.Target.Table, first.Target.Cell,
                first.Target.Row, first.Target.Column, index, first.Target.Ancestors);
            if (!BodyNestedCurrent(target) || !indexes.TryAdd(target.Source, sources.Count)) return null;
            sources.Add(new(target, target.Source.PlainText));
        }
        if (!ReferenceEquals(sources[0].Target.Source, first.Target.Source)
            || !ReferenceEquals(sources[^1].Target.Source, last.Target.Source)) return null;
        return new(anchor, caret, sources.AsReadOnly(), indexes, first.Target.Cell.NestedTables.ToArray(),
            first.Target.Cell.NestedTableParagraphOffsets.ToArray(), first.Offset, last.Offset);
    }

    private bool BodySelectionWitnessCurrent(BodySelectionWitness witness) =>
        _bodyNestedAnchor is { } anchor && _bodyNestedCaret is { } caret
        && ReferenceEquals(anchor.Target.Source, witness.Anchor.Target.Source) && anchor.Offset == witness.Anchor.Offset
        && ReferenceEquals(caret.Target.Source, witness.Active.Target.Source) && caret.Offset == witness.Active.Offset
        && witness.Paragraphs[0].Target.Cell.NestedTables.SequenceEqual(witness.Children)
        && witness.Paragraphs[0].Target.Cell.NestedTableParagraphOffsets.SequenceEqual(witness.RawHints)
        && witness.Paragraphs.All(item => BodyNestedCurrent(item.Target) && item.Target.Source.PlainText == item.RawText);

    private bool TryGetBodySelection(out BodySelectionWitness witness)
    {
        witness = null!;
        if (_bodySelectionWitness is not { } current || !BodySelectionWitnessCurrent(current)
            || current.Paragraphs.Count == 1 && current.Start == current.End) return false;
        witness = current; return true;
    }

    private bool TryBodyNestedSelectedDisplayRange(BodyNestedParagraph target, bool ownersCurrent, out int from, out int to)
    {
        from = to = 0;
        if (!ownersCurrent || _bodySelectionWitness is not { } selection || !selection.Indexes.TryGetValue(target.Source, out var index)) return false;
        from = index == 0 ? selection.Start : 0;
        to = index == selection.Paragraphs.Count - 1 ? selection.End : KeyboardParagraphText(BodyNestedKeyboardParagraph(target)).Length;
        return to > from;
    }

    private bool TryBodySelectionFormattingRanges(out IReadOnlyList<DocumentFormattingTextRange> ranges)
    {
        ranges = [];
        if (!TryGetBodySelection(out var selection)) return false;
        var result = new List<DocumentFormattingTextRange>();
        for (var index = 0; index < selection.Paragraphs.Count; index++)
        {
            var target = selection.Paragraphs[index].Target; var address = BodyNestedKeyboardParagraph(target);
            var from = index == 0 ? selection.Start : 0;
            var to = index == selection.Paragraphs.Count - 1 ? selection.End : KeyboardParagraphText(address).Length;
            if (!TryMapCellFindBoundary(address, from, false, out var rawFrom)
                || !TryMapCellFindBoundary(address, to, false, out var rawTo)) return false;
            result.Add(new(target.Source, rawFrom, rawTo, IncludesParagraphMark: index < selection.Paragraphs.Count - 1));
        }
        ranges = result.AsReadOnly(); return true;
    }
}
