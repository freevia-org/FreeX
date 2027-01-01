using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Commits a pane edit to the owning slot, preserving linked sections and undo identity.</summary>
public sealed class CommitHeaderFooterPaneCommand(
    IReadOnlyList<Section> sections, int sectionIndex, HeaderFooterSlotKind slot, HeaderFooter value) : IDocumentCommand
{
    private int _owner = -1;
    private HeaderFooter? _previous;
    public string Label => "Edit header/footer";
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.BodyText;
    public bool HasEffect(IDocumentCommandContext context) =>
        value is not null && (HeaderFooterSectionLinkPlanner.Describe(sections, sectionIndex, slot).Content is not null
            || !value.IsEmpty || value.Table is not null || value.WatermarkOptions is not null);

    public void Apply(IDocumentCommandContext context)
    {
        _previous = HeaderFooterSectionLinkPlanner.Describe(sections, sectionIndex, slot).Content;
        _owner = HeaderFooterSectionLinkPlanner.CommitSlotContent(sections, sectionIndex, slot, value);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_owner >= 0)
            HeaderFooterDialogPlanner.SetSlot(sections[_owner].HeadersFooters, slot, _previous);
    }
}

/// <summary>Materializes a virtual header or footer slot as an undoable edit.</summary>
public sealed class SetHeaderFooterSlotCommand(
    SectionHeadersFooters store, HeaderFooterSlotKind slot, HeaderFooter value) : IDocumentCommand
{
    private HeaderFooter? _previous;
    public string Label => "Create header/footer";
    public void Apply(IDocumentCommandContext context)
    {
        _previous = HeaderFooterDialogPlanner.GetSlot(store, slot);
        HeaderFooterDialogPlanner.SetSlot(store, slot, value);
    }
    public void Revert(IDocumentCommandContext context) =>
        HeaderFooterDialogPlanner.SetSlot(store, slot, _previous);
}

/// <summary>Edits one header/footer paragraph while retaining its prior formatting and boundaries for undo.</summary>
public sealed class EditHeaderFooterModelParagraphCommand(
    SectionHeadersFooters store, HeaderFooterSlotKind slot, int index, Action<Paragraph> edit) : IDocumentCommand
{
    private List<Run>? _runs;
    private ParagraphFormatting? _formatting;
    private string? _style;
    private ParagraphFormatRevision? _formatRevision;
    private PreservedNumbering? _numbering;
    private List<BookmarkBoundary>? _bookmarks;
    private List<PermissionBoundary>? _permissions;
    private RevisionKind _markRevision;
    private string? _markAuthor;
    private string? _markDate;
    public string Label => "Edit header/footer";
    public void Apply(IDocumentCommandContext context)
    {
        if (HeaderFooterDialogPlanner.GetSlot(store, slot) is not { } story || index < 0 || index >= story.Paragraphs.Count)
            return;
        var paragraph = story.Paragraphs[index];
        _runs = [.. paragraph.Runs];
        _formatting = paragraph.Formatting;
        _style = paragraph.StyleId;
        _formatRevision = paragraph.ParagraphFormatRevision;
        _numbering = paragraph.PreservedNumbering;
        _bookmarks = [.. paragraph.BookmarkBoundaries];
        _permissions = [.. paragraph.PermissionBoundaries];
        _markRevision = paragraph.MarkRevision;
        _markAuthor = paragraph.MarkRevisionAuthor;
        _markDate = paragraph.MarkRevisionDateXml;
        edit(paragraph);
        if (TrackedFormattingRevisionFactory.ShouldTrack(context.Document)
            && paragraph.Formatting != _formatting && paragraph.ParagraphFormatRevision is null)
            paragraph.ParagraphFormatRevision = TrackedFormattingRevisionFactory.ForParagraph(
                _formatting, context.RevisionAuthor, _numbering);
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (_runs is null || HeaderFooterDialogPlanner.GetSlot(store, slot) is not { } story
            || index < 0 || index >= story.Paragraphs.Count)
            return;
        var paragraph = story.Paragraphs[index];
        paragraph.Runs.Clear();
        paragraph.Runs.AddRange(_runs);
        paragraph.Formatting = _formatting!;
        paragraph.StyleId = _style;
        paragraph.ParagraphFormatRevision = _formatRevision;
        paragraph.PreservedNumbering = _numbering;
        paragraph.BookmarkBoundaries.Clear();
        if (_bookmarks is not null) paragraph.BookmarkBoundaries.AddRange(_bookmarks);
        paragraph.PermissionBoundaries.Clear();
        if (_permissions is not null) paragraph.PermissionBoundaries.AddRange(_permissions);
        paragraph.MarkRevision = _markRevision;
        paragraph.MarkRevisionAuthor = _markAuthor;
        paragraph.MarkRevisionDateXml = _markDate;
    }
}
