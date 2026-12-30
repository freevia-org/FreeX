using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private static HeaderFooterSlotKind FindSlot(StoryHeaderFooterSlot slot) => slot switch
    {
        StoryHeaderFooterSlot.Header => HeaderFooterSlotKind.Header,
        StoryHeaderFooterSlot.Footer => HeaderFooterSlotKind.Footer,
        StoryHeaderFooterSlot.FirstHeader => HeaderFooterSlotKind.FirstHeader,
        StoryHeaderFooterSlot.FirstFooter => HeaderFooterSlotKind.FirstFooter,
        StoryHeaderFooterSlot.EvenHeader => HeaderFooterSlotKind.EvenHeader,
        _ => HeaderFooterSlotKind.EvenFooter
    };

    private bool IsExtraFindHeader(HfTarget target) => !target.UseFinalSectionStore
        || target.Slot is not (HeaderFooterSlotKind.Header or HeaderFooterSlotKind.Footer);

    private (HfTarget Target, Paragraph Paragraph)? FindExtraHeaderTarget(FindReplaceStoryMatch match)
    {
        if (match.Kind != DocumentStoryKind.HeaderFooter) return null;
        var index = match.StoryNumber - 1;
        if (index < 0 || index >= _doc.Sections.Count) return null;
        var store = _doc.Sections[index].HeadersFooters;
        var slot = FindSlot(match.Slot);
        var region = HeaderFooterDialogPlanner.GetSlot(store, slot);
        if (region is null) return null;
        for (var p = 0; p < region.Paragraphs.Count; p++)
            if (ReferenceEquals(region.Paragraphs[p], FindReplaceStoryParagraph(match.Address)))
                return (MakeHfTarget(store, slot, p), region.Paragraphs[p]);
        return null;
    }

    private Paragraph? FindReplaceStoryParagraph(StoryParagraphAddress address) =>
        DocumentStories.Resolve(_doc, address)?.Paragraph;

    private bool TryReplaceExtraHeader(FindReplaceReplaceRequest request, FindReplaceSearchRequest search)
    {
        if (_hfCaret is not { } caret || !IsExtraFindHeader(caret.Target)
            || NormalizedHfSelection() is not { } range
            || range.Start.ParagraphIndex != range.End.ParagraphIndex
            || GetHfParagraph(caret.Target) is not { } paragraph)
            return false;

        var story = DocumentStories.Enumerate(_doc).FirstOrDefault(s =>
            s.Kind == DocumentStoryKind.HeaderFooter && ReferenceEquals(s.Paragraph, paragraph));
        if (story is null) return false;
        var match = FindReplaceStoryPlanner.FindNext(_doc, search, new(story.Address, 0));
        while (match is not null && match.Address == story.Address)
        {
            var start = match.Start;
            var end = start + match.Length;
            if (FindReplaceBodyPlanner.HasObjectMarks(paragraph, search.ToCriteria()))
            {
                start = FindReplaceBodyPlanner.HaystackToPlain(_doc, paragraph, search.ToCriteria(), start);
                end = FindReplaceBodyPlanner.HaystackToPlain(_doc, paragraph, search.ToCriteria(), end);
            }
            if (start == range.Start.Offset && end == range.End.Offset)
            {
                var tracked = TrackChangesEnabled
                    ? new FindReplaceRevisionContext(RevisionAuthor, _editingSession.RevisionDateXmlForEdit()) : null;
                if (FindReplaceStoryPlanner.PlanReplacement(_doc, match, request, tracked) is { Command: { } command } replacement)
                {
                    MutationBus.Execute(command);
                    var offset = replacement.Resume().Offset;
                    if (FindReplaceBodyPlanner.HasObjectMarks(paragraph, search.ToCriteria()))
                        offset = FindReplaceBodyPlanner.HaystackToPlain(_doc, paragraph, search.ToCriteria(), offset);
                    PlaceCaretInHeaderFooter(caret.Target, Math.Min(offset, paragraph.PlainText.Length));
                }
                return true;
            }
            match = FindReplaceStoryPlanner.FindNext(_doc, search, match.End);
        }
        return false;
    }

    private bool TryFindExtraHeader(FindReplaceSearchRequest request, bool resume)
    {
        FindReplaceStoryPosition? from = null;
        if (resume && _hfCaret is { } caret)
        {
            var paragraph = GetHfParagraph(caret.Target);
            var end = _hfSelectionAnchor is { } anchor && SameHfStory(anchor.Target, caret.Target)
                ? Math.Max(anchor.Offset, caret.Offset) : caret.Offset;
            var story = DocumentStories.Enumerate(_doc).FirstOrDefault(s =>
                s.Kind == DocumentStoryKind.HeaderFooter && ReferenceEquals(s.Paragraph, paragraph));
            if (story is not null)
                from = new(story.Address, end);
        }
        while (FindReplaceStoryPlanner.FindNext(_doc, request, from) is { } match)
        {
            if (match.Kind != DocumentStoryKind.HeaderFooter) return false;
            if (FindExtraHeaderTarget(match) is { } found && IsExtraFindHeader(found.Target))
            {
                var start = match.Start;
                var end = start + match.Length;
                if (FindReplaceBodyPlanner.HasObjectMarks(found.Paragraph, request.ToCriteria()))
                {
                    start = FindReplaceBodyPlanner.HaystackToPlain(_doc, found.Paragraph, request.ToCriteria(), start);
                    end = FindReplaceBodyPlanner.HaystackToPlain(_doc, found.Paragraph, request.ToCriteria(), end);
                }
                PlaceCaretInHeaderFooter(found.Target, start);
                PlaceCaretInHeaderFooter(found.Target, end, extendSelection: true);
                Focus();
                InvalidateVisual();
                ScrollToCaretRequested?.Invoke();
                return true;
            }
            from = match.End;
        }
        return false;
    }
}
