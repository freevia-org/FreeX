using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public sealed record HeaderFooterTextDeletePlan(
    int FirstParagraphIndex,
    int RemoveCount,
    IReadOnlyList<Paragraph> ReplacementParagraphs,
    HeaderFooterTextPosition Caret)
{
    public HeaderFooterParagraphAddress? Address { get; internal init; }
    internal HeaderFooterDeleteSource? Source { get; init; }
}

/// <summary>
/// Builds renderer-neutral model edits for header/footer text. The plan replaces a contiguous paragraph
/// span, which lets either renderer route it through its own undo service without duplicating selection,
/// field-boundary, or paragraph-merge behavior.
/// </summary>
public static class HeaderFooterTextEditPlanner
{
    public static HeaderFooterTextDeletePlan? PlanDelete(
        HeaderFooter story,
        HeaderFooterTextRange selection)
    {
        ArgumentNullException.ThrowIfNull(story);
        var normalized = HeaderFooterTextSelectionPlanner.Normalize(story, selection.End, selection.Start);
        if (normalized is null || story.Paragraphs.Count == 0)
            return null;

        selection = normalized.Value;
        if (story.HasOrderedBlocks && !story.CanSpliceParagraphs(selection.Start.ParagraphIndex,
                selection.End.ParagraphIndex - selection.Start.ParagraphIndex + 1)) return null;
        var startParagraph = story.Paragraphs[selection.Start.ParagraphIndex];
        var endParagraph = story.Paragraphs[selection.End.ParagraphIndex];
        if (selection.Start.ParagraphIndex == selection.End.ParagraphIndex)
        {
            // Selection deletion has always expanded partial fields to their whole atomic run.
            // Keep that explicit intent while sharing lossless run/bookmark rebuilding.
            var edit = StoryParagraphRunEditPlanner.PlanReplace(startParagraph,
                selection.Start.Offset, selection.End.Offset, [],
                StoryParagraphAtomicEditPolicy.ExpandSelection);
            if (edit is null)
                return null;
            var paragraph = (Paragraph)DocumentMerge.CloneBlock(startParagraph);
            edit.ApplyTo(paragraph);
            return Attach(new HeaderFooterTextDeletePlan(selection.Start.ParagraphIndex, 1, [paragraph],
                new HeaderFooterTextPosition(selection.Start.ParagraphIndex, edit.CaretOffset)), story, selection);
        }
        if (story.HasOrderedBlocks) return PlanOrderedDelete(story, selection);
        var startAtoms = ToAtoms(startParagraph);
        var endAtoms = ReferenceEquals(startParagraph, endParagraph) ? startAtoms : ToAtoms(endParagraph);
        var startAtomIndex = AtomIndexForStart(startAtoms, selection.Start.Offset);
        var endAtomIndex = AtomIndexForEnd(endAtoms, selection.End.Offset);
        var caretOffset = startAtoms.Take(startAtomIndex).Sum(atom => atom.ModelLength);

        var replacement = (Paragraph)DocumentMerge.CloneBlock(startParagraph);
        var replacementAtoms = startAtoms.Take(startAtomIndex)
            .Concat(endAtoms.Skip(endAtomIndex))
            .ToList();
        SetAtoms(replacement, replacementAtoms);

        return new HeaderFooterTextDeletePlan(
            selection.Start.ParagraphIndex,
            selection.End.ParagraphIndex - selection.Start.ParagraphIndex + 1,
            [replacement],
            new HeaderFooterTextPosition(selection.Start.ParagraphIndex, caretOffset));
    }

    private static HeaderFooterTextDeletePlan Attach(HeaderFooterTextDeletePlan plan, HeaderFooter story, HeaderFooterTextRange range) =>
        !story.HasOrderedBlocks ? plan : plan with
        {
            Address = story.ResolveParagraph(range.Start.ParagraphIndex),
            Source = HeaderFooterDeleteSource.Capture(story, range)
        };

    private static HeaderFooterTextDeletePlan PlanOrderedDelete(HeaderFooter story, HeaderFooterTextRange range)
    {
        Paragraph? merged = null; var caret = range.Start.Offset;
        for (var index = range.Start.ParagraphIndex; index <= range.End.ParagraphIndex; index++)
        {
            var source = story.Paragraphs[index];
            var start = index == range.Start.ParagraphIndex ? range.Start.Offset : 0;
            var end = index == range.End.ParagraphIndex ? range.End.Offset : source.PlainText.Length;
            var fragment = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
            var runEdit = index < range.End.ParagraphIndex && start == 0 && end == source.PlainText.Length && source.Runs.Count > 0
                ? StoryParagraphRunEditPlanner.PlanReplaceRuns(source, 0, source.Runs.Count, [])
                : StoryParagraphRunEditPlanner.PlanReplace(source, start, end, [], StoryParagraphAtomicEditPolicy.ExpandSelection);
            if (runEdit is { } edit)
            {
                edit.ApplyTo(fragment);
                if (index == range.Start.ParagraphIndex) caret = edit.CaretOffset;
            }
            if (merged is null) { merged = fragment; continue; }
            var runShift = merged.Runs.Count;
            merged.Runs.AddRange(fragment.Runs);
            foreach (var name in fragment.BookmarkNames)
                if (!merged.BookmarkNames.Contains(name, StringComparer.Ordinal)) merged.BookmarkNames.Add(name);
            merged.BookmarkBoundaries.AddRange(fragment.BookmarkBoundaries.Select(boundary => boundary with { RunIndex = runShift + boundary.RunIndex }));
        }
        return Attach(new(range.Start.ParagraphIndex, range.End.ParagraphIndex - range.Start.ParagraphIndex + 1,
            [merged!], new(range.Start.ParagraphIndex, caret)), story, range);
    }

    private static List<Atom> ToAtoms(Paragraph paragraph)
    {
        var atoms = new List<Atom>();
        foreach (var run in paragraph.Runs)
        {
            if (IsAtomic(run))
            {
                atoms.Add(new Atom(run, run.Text, Atomic: true));
                continue;
            }

            foreach (var character in run.Text)
                atoms.Add(new Atom(run, character.ToString(), Atomic: false));
        }
        return atoms;
    }

    private static bool IsAtomic(Run run) =>
        run.FieldKind != RunFieldKind.None
        || run.ComplexField is not null
        || run.Image is not null
        || run.Equation is not null
        || run.Shape is not null
        || run.WordArt is not null
        || run.Chart is not null
        || run.EmbeddedObject is not null
        || run.SmartArt is not null
        || run.PreservedDrawing is not null
        || run.DrawingGroup is not null;

    private static int AtomIndexForStart(IReadOnlyList<Atom> atoms, int modelOffset)
    {
        var position = 0;
        for (var index = 0; index < atoms.Count; index++)
        {
            if (modelOffset <= position)
                return index;
            var next = position + atoms[index].ModelLength;
            if (modelOffset < next)
                return index;
            position = next;
        }
        return atoms.Count;
    }

    private static int AtomIndexForEnd(IReadOnlyList<Atom> atoms, int modelOffset)
    {
        var position = 0;
        for (var index = 0; index < atoms.Count; index++)
        {
            if (modelOffset <= position)
                return index;
            var next = position + atoms[index].ModelLength;
            if (modelOffset < next)
                return atoms[index].Atomic ? index + 1 : index;
            position = next;
        }
        return atoms.Count;
    }

    private static void SetAtoms(Paragraph paragraph, IReadOnlyList<Atom> atoms)
    {
        paragraph.Runs.Clear();
        for (var index = 0; index < atoms.Count;)
        {
            var atom = atoms[index];
            if (atom.Atomic)
            {
                paragraph.Runs.Add(RevisionEditPlanner.CloneRunWithText(atom.Source, atom.Text));
                index++;
                continue;
            }

            var source = atom.Source;
            var start = index;
            while (index < atoms.Count
                   && !atoms[index].Atomic
                   && ReferenceEquals(atoms[index].Source, source))
            {
                index++;
            }

            paragraph.Runs.Add(RevisionEditPlanner.CloneRunWithText(
                source,
                string.Concat(atoms.Skip(start).Take(index - start).Select(item => item.Text))));
        }
    }

    private readonly record struct Atom(Run Source, string Text, bool Atomic)
    {
        public int ModelLength => Atomic ? Source.Text.Length : 1;
    }
}

// Plan-time source evidence is separate from Core's structural owner/generation contract. A command
// validates every span before constructing/publishing any replacement, then rebuilds detached payloads
// from current source once. It never applies a run plan to a live source paragraph during preparation.
internal sealed class HeaderFooterDeleteSource
{
    private readonly HeaderFooter _story;
    private readonly ParagraphState[] _paragraphs;
    private readonly int _startOffset;
    private readonly int _endOffset;
    internal HeaderFooterParagraphAddress Address { get; }
    internal int InitialFirstIndex { get; }
    internal int Count => _paragraphs.Length;
    private HeaderFooterDeleteSource(HeaderFooter story, HeaderFooterTextRange range)
    {
        _story = story; InitialFirstIndex = range.Start.ParagraphIndex; Address = story.ResolveParagraph(InitialFirstIndex);
        _startOffset = range.Start.Offset; _endOffset = range.End.Offset;
        _paragraphs = story.Paragraphs.Skip(InitialFirstIndex).Take(range.End.ParagraphIndex - InitialFirstIndex + 1).Select(paragraph => new ParagraphState(paragraph)).ToArray();
    }
    internal static HeaderFooterDeleteSource Capture(HeaderFooter story, HeaderFooterTextRange range) => new(story, range);
    internal HeaderFooterTextRange Validate(HeaderFooter story)
    {
        if (!ReferenceEquals(story, _story) || !story.TryGetFlatIndex(Address, out var first))
            throw new HeaderFooterIntegrityException("StalePlan", "The ordered text segment's source owner changed after planning.");
        if (!story.CanSpliceParagraphs(first, Count)) Stale();
        for (var index = 0; index < Count; index++)
            if (!ReferenceEquals(story.Paragraphs[first + index], _paragraphs[index].Paragraph) || !_paragraphs[index].Matches()) Stale();
        return new(new(first, _startOffset), new(first + Count - 1, _endOffset));
    }
    internal HeaderFooterTextDeletePlan Rebuild(HeaderFooter story) =>
        HeaderFooterTextEditPlanner.PlanDelete(story, Validate(story))
        ?? throw new HeaderFooterIntegrityException("StalePlan", "The ordered text segment no longer has a valid edit.");
    private static void Stale() => throw new HeaderFooterIntegrityException("StalePlan", "The ordered text segment's source or owner changed after planning.");

    private sealed class ParagraphState(Paragraph paragraph)
    {
        internal Paragraph Paragraph { get; } = paragraph;
        private readonly object?[] _values = Values(paragraph);
        private readonly string[] _names = paragraph.BookmarkNames.ToArray();
        private readonly BookmarkBoundary[] _bookmarks = paragraph.BookmarkBoundaries.ToArray();
        private readonly RunState[] _runs = paragraph.Runs.Select(run => new RunState(run)).ToArray();
        internal bool Matches() => _values.SequenceEqual(Values(Paragraph)) && _names.SequenceEqual(Paragraph.BookmarkNames, StringComparer.Ordinal)
            && _bookmarks.SequenceEqual(Paragraph.BookmarkBoundaries) && _runs.Length == Paragraph.Runs.Count
            && _runs.Select((run, index) => run.Matches(Paragraph.Runs[index])).All(match => match);
        private static object?[] Values(Paragraph p) =>
        [p.Formatting, p.StyleId, p.MarkFormatting, p.MarkRevision, p.MarkRevisionAuthor, p.MarkRevisionDateXml, p.ParagraphFormatRevision,
            p.DropCap, p.FrameHorizontalAlignment, p.Frame, p.LegacyTextBoxFrame, p.SectionBreak, p.SpanningFieldStart, p.SpanningFieldOwner, p.EndsSpanningField, p.PreservedNumbering];
    }
    private sealed class RunState(Run run)
    {
        private readonly Run _source = run;
        private readonly object?[] _values = Values(run);
        private readonly object?[] _references = References(run);
        internal bool Matches(Run current) => ReferenceEquals(_source, current) && _values.SequenceEqual(Values(current))
            && _references.Zip(References(current)).All(pair => ReferenceEquals(pair.First, pair.Second));
        private static object?[] Values(Run r) =>
        [r.Text, r.Formatting, r.StyleId, r.HyperlinkUrl, r.HyperlinkAnchor, r.HyperlinkTooltip, r.FieldKind, r.FieldLocked, r.FieldCodeVisible,
            r.FootnoteId, r.EndnoteId, r.CommentId, r.IsCommentReference, r.IsPageBreak, r.IsColumnBreak, r.Revision, r.RevisionAuthor, r.RevisionDateXml, r.NestedRevision, r.MoveRevisionId, r.FormatRevision];
        private static object?[] References(Run r) =>
        [r.Image, r.Equation, r.Shape, r.WordArt, r.SmartArt, r.Chart, r.EmbeddedObject, r.Ruby, r.PreservedDrawing, r.PreservedDrawingPreview,
            r.DrawingGroup, r.SubDocument, r.Control, r.Citation, r.CrossReference, r.ComplexField, r.TableFormula];
    }
}
