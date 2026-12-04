using System.Xml.Linq;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Panes;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class OrderedNotePanePayloadTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StagedEditorDeepClonesTheWholeGraphAndApplyPublishesTablesThroughTheOwner(bool footnote)
    {
        var f = Create(footnote, live: false); var originalRoots = f.Note.Roots.ToArray(); var originalTable = (Table)originalRoots[1];
        var draft = f.Pane.State.EditorDocument!; draft.Blocks.Should().HaveCount(3);
        var table = (Table)draft.Blocks[1]; table.Should().NotBeSameAs(originalTable);
        table.Rows[0].Cells[0].Paragraphs[0].Should().NotBeSameAs(originalTable.Rows[0].Cells[0].Paragraphs[0]);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Last().Text = "changed";
        originalTable.Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("cached-sourcecell");
        f.Pane.Apply(draft.Blocks).MutationApplied.Should().BeTrue();
        var applied = (Table)f.Note.Roots[1]; applied.Should().NotBeSameAs(table);
        applied.Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("cached-sourcechanged");
        applied.Rows[0].Cells[0].NestedTables.Should().ContainSingle();
        applied.Rows[0].Cells[0].Paragraphs[0].Runs[0].FieldKind.Should().Be(RunFieldKind.PageNumber);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Last().Text = "draft only";
        applied.Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("cached-sourcechanged");
        f.Session.Commands.Undo(); f.Note.Roots.Should().Equal(originalRoots); f.Session.Commands.Redo(); f.Note.Roots[1].Should().BeSameAs(applied);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStaleDraftCannotOverwriteAChangedSameOwnerNoteButAnUnrelatedBodyEditDoesNotStaleIt(bool noteChange)
    {
        var f = Create(true, live: false); var draft = f.Pane.State.EditorDocument!;
        ((Paragraph)draft.Blocks[0]).Runs[0].Text = "draft edit";
        if (noteChange) ((Paragraph)f.Note.Roots[0]).Runs[0].Text = "live edit";
        else ((Paragraph)f.Session.Document.Blocks[0]).Runs[0].Text = "unrelated body edit";
        f.Pane.Apply(draft.Blocks).MutationApplied.Should().Be(!noteChange);
        ((Paragraph)f.Note.Roots[0]).PlainText.Should().Be(noteChange ? "live edit" : "draft edit");
        ((Table)f.Note.Roots[1]).Rows[0].Cells[0].NestedTables.Should().ContainSingle();
    }

    [Fact]
    public void LiveProjectionSharesCanonicalRootsAndOpeningAnUnchangedDraftCreatesNoHistory()
    {
        var live = Create(false, live: true); live.Pane.State.EditorDocument!.Blocks.Should().Equal(live.Note.Roots);
        live.Pane.State.CanApply.Should().BeFalse();
        var staged = Create(true, live: false); staged.Pane.Apply(staged.Pane.State.EditorDocument!.Blocks).MutationApplied.Should().BeFalse();
        staged.Session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ParagraphOnlyPanePortRefusesTablePayloadInsteadOfFilteringIt()
    {
        var f = Create(true, live: false); var calls = 0;
        var pane = new DocumentNotesPaneSession(() => f.Session.Document, new((_, _, _) => { calls++; return true; }, (_, _) => false));
        pane.ShowAndSelect(true, 47); var draft = pane.State.EditorDocument!; ((Paragraph)draft.Blocks[0]).Runs[0].Text = "edit";
        pane.Apply(draft.Blocks).MutationApplied.Should().BeFalse(); calls.Should().Be(0); f.Note.Roots.Should().HaveCount(3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoteTableWrapperRetainsDetachedNumberingPageAndFieldContextWithoutBodyRoots(bool live)
    {
        var f = Create(true, live); var source = f.Session.Document;
        var table = (Table)f.Note.Roots[1]; table.TableStyleId = "PlainTable1";
        var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
        paragraph.PreservedNumbering = new PreservedNumbering(42, 0);
        source.Preserved.OriginalNumbering = XElement.Parse("""
            <w:numbering xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:abstractNum w:abstractNumId="7"><w:lvl w:ilvl="0"><w:start w:val="4"/>
                <w:numFmt w:val="upperRoman"/><w:lvlText w:val="%1)"/>
              </w:lvl></w:abstractNum><w:num w:numId="42"><w:abstractNumId w:val="7"/></w:num>
            </w:numbering>
            """);
        source.Properties.Title = "Note field title";
        source.Page.WidthPt = 500; source.Page.MarginLeftPt = 37; source.Page.DefaultTabStopPt = 31;
        source.Page.PageNumberStartAt = 12; source.Page.PageNumberFormat = PageNumberFormat.UpperRoman;
        source.Page.ColumnWidthsPt = [180, 190];
        source.Preserved.OriginalCustomProperties = XElement.Parse("<Properties><property name='noteValue'><value>context</value></property></Properties>");
        f.Pane.Refresh(); var wrapper = f.Pane.State.EditorDocument!;
        var wrappedTable = (Table)wrapper.Blocks[1]; var wrappedParagraph = wrappedTable.Rows[0].Cells[0].Paragraphs[0];
        wrapper.Blocks.Should().HaveCount(3); wrapper.Blocks.Should().NotContain(source.Blocks[0]);
        wrappedTable.TableStyleId.Should().Be("PlainTable1");
        DocumentTableStyle.FindById(wrappedTable.TableStyleId!)!.ResolveCellStyle(0, 1, true, true, wrappedTable.Formatting)
            .Should().Be(DocumentTableStyle.FindById(table.TableStyleId!)!.ResolveCellStyle(0, 1, true, true, table.Formatting));
        PreservedNumberingMarkerPlanner.BuildByParagraph(wrapper)[wrappedParagraph].Text.Should().Be("IV)");
        DocumentFieldDisplayPlanner.Resolve(RunFieldKind.Title, "stale", wrapper, new(DateTime.UnixEpoch)).Should().Be("Note field title");
        DocumentFieldDisplayPlanner.ResolveFirstPageNumberText(wrapper).Should().Be("XII");
        wrapper.Page.WidthPt.Should().Be(500); wrapper.Page.MarginLeftPt.Should().Be(37); wrapper.Page.DefaultTabStopPt.Should().Be(31);
        wrapper.Page.ColumnWidthsPt.Should().Equal(180, 190); wrapper.Page.ColumnWidthsPt.Should().NotBeSameAs(source.Page.ColumnWidthsPt);
        wrapper.Preserved.OriginalNumbering.Should().NotBeSameAs(source.Preserved.OriginalNumbering);
        wrapper.Preserved.OriginalCustomProperties.Should().NotBeSameAs(source.Preserved.OriginalCustomProperties);
        wrapper.Preserved.OriginalNumbering!.RemoveNodes(); wrapper.Preserved.OriginalCustomProperties!.RemoveNodes();
        wrapper.Properties.Title = "draft only"; wrapper.Page.ColumnWidthsPt![0] = 9;
        source.Properties.Title.Should().Be("Note field title"); source.Page.ColumnWidthsPt![0].Should().Be(180);
        source.Preserved.OriginalNumbering!.HasElements.Should().BeTrue(); source.Preserved.OriginalCustomProperties!.HasElements.Should().BeTrue();
        f.Session.Commands.CanUndo.Should().BeFalse();
    }

    private static Fixture Create(bool footnote, bool live)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY")); var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
        cell.Paragraphs[0].Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber }); cell.Paragraphs[0].Runs.Add(new Run("cell"));
        cell.NestedTables.Add(Table.Create(1, 1)); cell.NestedTableParagraphOffsets.Add(0);
        Block[] roots = [new Paragraph("before"), table, new Paragraph("after")];
        if (footnote) document.Footnotes[47] = Footnote.FromOrderedBlocks(47, roots); else document.Endnotes[47] = Endnote.FromOrderedBlocks(47, roots);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var pane = new DocumentNotesPaneSession(() => session.Document,
            new((id, kind, paragraphs) => { session.References.ReplaceNoteContent(id, kind, paragraphs); return true; }, (_, _) => false,
                (id, kind, blocks) => { session.References.ReplaceNoteBlocks(id, kind, blocks); return true; }), liveEditing: live);
        pane.ShowAndSelect(footnote, 47); return new(session, pane, NoteStoryOwner.Capture(document, 47, footnote));
    }
    private sealed record Fixture(DocumentEditingSession Session, DocumentNotesPaneSession Pane, NoteStoryOwner Note);
}
