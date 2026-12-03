using Free.Shared.Ribbon;
using FreeW.App.Presentation.ContextMenus;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Panes;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class NavigationPaneSessionTests
{
    [Fact]
    public void Query_projects_matching_subtrees_and_wraps_search_hits()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(Heading("Alpha"));
        var table = new Table();
        var row = new TableRow();
        var cell = new TableCell();
        cell.Paragraphs.Add(new Paragraph("needle in a cell"));
        row.Cells.Add(cell);
        table.Rows.Add(row);
        document.Blocks.Add(table);
        document.Blocks.Add(Heading("Other"));
        document.Blocks.Add(new Paragraph("plain body"));

        var session = new NavigationPaneSession(
            () => document,
            NoOpNavigationMutations());

        var queried = session.SetQuery("NEEDLE");

        queried.State.SearchHits.Should().Equal(1);
        queried.State.Headings.Select(heading => heading.Text).Should().Equal("Alpha");
        queried.State.SearchStatusText.Should().Be("1 of 1");
        queried.NavigateToBlockIndex.Should().Be(1);
        session.StepSearch(-1).NavigateToBlockIndex.Should().Be(1);
    }

    [Fact]
    public void Query_reuses_document_order_matches_across_nested_heading_subtrees()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(Heading("Alpha"));
        document.Blocks.Add(new Paragraph("needle in outer body"));
        document.Blocks.Add(new Paragraph("Needle nested") { StyleId = "Heading2" });
        var table = new Table();
        var row = new TableRow();
        row.Cells.Add(new TableCell("needle in a table"));
        table.Rows.Add(row);
        document.Blocks.Add(table);
        document.Blocks.Add(new Paragraph("needle in nested body"));
        document.Blocks.Add(new Paragraph("Quiet nested") { StyleId = "Heading2" });
        document.Blocks.Add(new Paragraph("unrelated body"));
        document.Blocks.Add(Heading("Later"));
        document.Blocks.Add(new Paragraph("needle after the boundary"));
        var session = new NavigationPaneSession(
            () => document,
            NoOpNavigationMutations());

        var queried = session.SetQuery("NEEDLE");

        queried.State.SearchHits.Should().Equal(1, 2, 3, 4, 8);
        queried.State.Headings.Select(heading => heading.Text)
            .Should().Equal("Alpha", "Needle nested", "Later");
        queried.State.SearchStatusText.Should().Be("1 of 5");
        queried.NavigateToBlockIndex.Should().Be(1);
        session.StepSearch(-1).NavigateToBlockIndex.Should().Be(8);
    }

    [Fact]
    public void Outline_command_uses_shared_selection_and_mutation_target()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(Heading("First"));
        document.Blocks.Add(Heading("Second"));
        (int Index, bool Up)? moved = null;
        var session = new NavigationPaneSession(
            () => document,
            new NavigationPaneMutationActions(
                (index, up) =>
                {
                    moved = (index, up);
                    return 1;
                },
                _ => { },
                _ => { },
                _ => { },
                _ => { },
                _ => false));
        session.Refresh();
        session.SelectHeading(0);

        var outcome = session.ExecuteOutlineCommand(
            new RibbonCommandId(FreeWContextMenuPlanner.OutlineMoveDown));

        moved.Should().Be((0, false));
        outcome.MutationApplied.Should().BeTrue();
        outcome.State.SelectedHeadingBlockIndex.Should().Be(1);
        outcome.NavigateToBlockIndex.Should().Be(1);
    }

    private static Paragraph Heading(string text) =>
        new(text) { StyleId = "Heading1" };

    private static NavigationPaneMutationActions NoOpNavigationMutations() =>
        new((index, _) => index, _ => { }, _ => { }, _ => { }, _ => { }, _ => false);
}

public sealed class SelectionPaneProjectionTests
{
    [Fact]
    public void Build_includes_only_floating_objects_and_orders_frontmost_first()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromImage(new InlineImage([], 24, 18)));
        paragraph.Runs.Add(Run.FromImage(new InlineImage([], 48, 36)
        {
            Wrapping = ImageWrapping.Square
        }));
        paragraph.Runs.Add(Run.FromShape(new Shape(ShapeKind.Rectangle, 60, 40)
        {
            Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square }
        }));
        document.Blocks.Add(paragraph);

        var items = SelectionPaneProjection.Build(document);

        items.Select(item => (item.Kind, item.Name, item.RunIndex)).Should().Equal(
            ("Shape", "Shape 1", 2),
            ("Picture", "Picture 1", 1));
    }
}

public sealed class ReviewingPaneSessionTests
{
    [Fact]
    public void Sort_selection_and_single_resolution_share_one_transition_model()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var first = new Paragraph();
        first.Runs.Add(new Run("insert")
        {
            Revision = RevisionKind.Inserted,
            RevisionAuthor = "Bob",
        });
        var second = new Paragraph();
        second.Runs.Add(new Run("delete")
        {
            Revision = RevisionKind.Deleted,
            RevisionAuthor = "Alice",
        });
        document.Blocks.Add(first);
        document.Blocks.Add(second);
        var session = SessionFor(document);

        session.Refresh();
        var sorted = session.SetSortOrder(ReviewRevisionSortOrder.Author);
        sorted.State.Entries.Select(entry => entry.Author).Should().Equal("Alice", "Bob");

        var selected = session.SelectIndex(0);
        selected.NavigateToRevision!.Author.Should().Be("Alice");
        var rejected = session.RejectSelected();

        rejected.MutationApplied.Should().BeTrue();
        rejected.State.Entries.Should().ContainSingle();
        rejected.State.SelectedRevision!.Author.Should().Be("Bob");
        rejected.State.CanResolveSelected.Should().BeTrue();
    }

    [Fact]
    public void Step_wraps_and_bulk_resolution_updates_enablement()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("one") { Revision = RevisionKind.Inserted });
        paragraph.Runs.Add(new Run("two") { Revision = RevisionKind.Deleted });
        document.Blocks.Add(paragraph);
        var session = SessionFor(document);

        session.Refresh();
        session.Step(-1).State.SelectedIndex.Should().Be(1);
        var resolved = session.AcceptAll();

        resolved.MutationApplied.Should().BeTrue();
        resolved.State.HasRevisions.Should().BeFalse();
        resolved.State.SelectedIndex.Should().Be(-1);
    }

    private static ReviewingPaneSession SessionFor(TextDocument document) =>
        new(
            () => ReviewingPaneSession.Enumerate(document),
            new ReviewingPaneMutationActions(
                entry => ReviewingPaneSession.Accept(document, entry),
                entry => ReviewingPaneSession.Reject(document, entry),
                () =>
                {
                    if (!TrackChanges.HasRevisions(document))
                        return false;
                    TrackChanges.AcceptAll(document);
                    return true;
                },
                () =>
                {
                    if (!TrackChanges.HasRevisions(document))
                        return false;
                    TrackChanges.RejectAll(document);
                    return true;
                }));
}

public sealed class DocumentNotesPaneSessionTests
{
    [Fact]
    public void Projection_selection_apply_and_delete_preserve_rich_wrapper_ownership()
    {
        var document = TextDocument.CreateEmpty();
        document.Footnotes[2] = new Footnote(2, "foot body");
        document.Endnotes[1] = new Endnote(1, "end body");
        var session = new DocumentNotesPaneSession(
            () => document,
            new DocumentNotesPaneMutationActions(
                (id, footnote, paragraphs) => Replace(document, id, footnote, paragraphs),
                (id, footnote) => footnote
                    ? document.Footnotes.Remove(id)
                    : document.Endnotes.Remove(id)));

        var shown = session.ShowAndSelect(footnote: false, id: 1);
        shown.State.Items.Select(item => item.Label).Should().Equal("Footnote 2", "Endnote 1");
        shown.State.SelectedNote!.Key.Should().Be(new DocumentNoteKey(false, 1));
        shown.State.EditorDocument!.Blocks.Clear();
        shown.State.EditorDocument.Blocks.Add(new Paragraph("edited end body"));
        document.Endnotes[1].PlainText.Should().Be("end body");

        var applied = session.Apply(shown.State.EditorDocument.Blocks);
        applied.MutationApplied.Should().BeTrue();
        document.Endnotes[1].PlainText.Should().Be("edited end body");

        var deleted = session.DeleteSelected();
        deleted.MutationApplied.Should().BeTrue();
        document.Endnotes.Should().BeEmpty();
        deleted.State.SelectedNote!.Key.Should().Be(new DocumentNoteKey(true, 2));
        deleted.State.CanApply.Should().BeTrue();
    }

    [Fact]
    public void Selector_filters_by_note_kind_and_keeps_the_selected_note_when_still_listed()
    {
        var document = TextDocument.CreateEmpty();
        document.Footnotes[1] = new Footnote(1, "foot one");
        document.Footnotes[2] = new Footnote(2, "foot two");
        document.Endnotes[1] = new Endnote(1, "end one");
        var session = new DocumentNotesPaneSession(
            () => document,
            new DocumentNotesPaneMutationActions((_, _, _) => true, (_, _) => true));

        session.ShowAndSelect(footnote: true, id: 2).State.Filter.Should().Be(DocumentNotesPaneFilter.All);

        var footnotes = session.SetFilter(DocumentNotesPaneFilter.Footnotes).State;
        footnotes.Items.Select(item => item.Key).Should().Equal(
            new DocumentNoteKey(true, 1),
            new DocumentNoteKey(true, 2));
        footnotes.SelectedNote!.Key.Should().Be(new DocumentNoteKey(true, 2), "the edited note stays selected");

        var endnotes = session.SetFilter(DocumentNotesPaneFilter.Endnotes).State;
        endnotes.Items.Select(item => item.Key).Should().Equal(new DocumentNoteKey(false, 1));
        endnotes.SelectedNote!.Key.Should().Be(new DocumentNoteKey(false, 1));
        endnotes.EditorDocument!.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("end one");

        session.Refresh().State.Filter.Should().Be(DocumentNotesPaneFilter.Endnotes);
    }

    [Fact]
    public void Opening_the_pane_at_a_note_the_selector_hides_switches_to_that_note_kind()
    {
        var document = TextDocument.CreateEmpty();
        document.Footnotes[3] = new Footnote(3, "foot three");
        document.Endnotes[1] = new Endnote(1, "end one");
        var session = new DocumentNotesPaneSession(
            () => document,
            new DocumentNotesPaneMutationActions((_, _, _) => true, (_, _) => true));
        session.SetFilter(DocumentNotesPaneFilter.Endnotes);

        var opened = session.ShowAndSelect(footnote: true, id: 3).State;

        opened.Filter.Should().Be(DocumentNotesPaneFilter.Footnotes);
        opened.SelectedNote!.Key.Should().Be(new DocumentNoteKey(true, 3));
        opened.EditorDocument!.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("foot three");
    }

    [Fact]
    public void A_newly_inserted_empty_note_opens_with_one_editable_paragraph_and_applies_rich_content()
    {
        var document = TextDocument.CreateEmpty();
        document.Footnotes[1] = new Footnote(1);
        IReadOnlyList<Paragraph>? written = null;
        var session = new DocumentNotesPaneSession(
            () => document,
            new DocumentNotesPaneMutationActions(
                (_, _, paragraphs) =>
                {
                    written = paragraphs;
                    return true;
                },
                (_, _) => true));

        var opened = session.ShowAndSelect(footnote: true, id: 1).State;
        opened.EditorDocument!.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>();

        var bold = new Paragraph();
        bold.Runs.Add(new Run("typed") { Formatting = RunFormatting.Default with { Bold = true } });
        session.Apply([bold, new Paragraph("second paragraph")]).MutationApplied.Should().BeTrue();

        written!.Select(paragraph => paragraph.PlainText).Should().Equal("typed", "second paragraph");
        written![0].Runs.Single().Formatting.Bold.Should().BeTrue();
        written[0].Should().NotBeSameAs(bold, "the pane hands the document a clone, not the editor's instance");
    }

    [Fact]
    public void Note_editor_retains_named_style_theme_and_embedded_font_context_without_source_aliasing()
    {
        var document = TextDocument.CreateEmpty();
        var style = new DocumentStyle { Id = "NoteFace", Name = "Note face", Run = RunFormatting.Default with
            { FontFamily = "Owned note font", FontSizePt = 22, ColorHex = "#235F91" } };
        document.Styles[style.Id] = style;
        document.EmbeddedFonts.Add(new EmbeddedFont("Owned note font", [1, 2, 3], [4, 5, 6]));
        document.Footnotes[1] = new Footnote(1);
        var source = new Paragraph { StyleId = style.Id, Runs = { new Run("target") } };
        document.Footnotes[1].Content.Add(source);
        var session = new DocumentNotesPaneSession(() => document,
            new DocumentNotesPaneMutationActions((_, _, _) => true, (_, _) => true));

        var wrapper = session.ShowAndSelect(true, 1).State.EditorDocument!;
        var paragraph = (Paragraph)wrapper.Blocks.Single();
        var resolved = DocumentRunFormattingResolver.Resolve(wrapper, paragraph, paragraph.Runs.Single());
        resolved.FontSizePt.Should().Be(22); resolved.FontFamily.Should().Be("Owned note font");
        resolved.ColorHex.Should().Be("#235F91");
        wrapper.Theme.Should().Be(document.Theme);
        wrapper.EmbeddedFonts.Should().Equal(document.EmbeddedFonts);
        paragraph.Should().NotBeSameAs(source); paragraph.Runs.Single().Should().NotBeSameAs(source.Runs.Single());
        wrapper.Styles.Remove(style.Id); document.Styles.Should().ContainKey(style.Id);
        paragraph.Runs[0].Text = "draft"; source.PlainText.Should().Be("target");
    }

    [Fact]
    public void Replacing_selected_note_with_same_id_refuses_draft_apply_and_delete()
    {
        var document = TextDocument.CreateEmpty(); document.Footnotes[1] = new Footnote(1, "original");
        var mutations = 0;
        var session = new DocumentNotesPaneSession(() => document,
            new DocumentNotesPaneMutationActions((_, _, _) => { mutations++; return true; },
                (_, _) => { mutations++; return true; }));
        var wrapper = session.ShowAndSelect(true, 1).State.EditorDocument!;
        document.Footnotes[1] = new Footnote(1, "replacement");

        session.Apply(wrapper.Blocks).MutationApplied.Should().BeFalse();
        session.DeleteSelected().MutationApplied.Should().BeFalse();
        mutations.Should().Be(0); document.Footnotes[1].PlainText.Should().Be("replacement");
    }

    [Fact]
    public void Replacing_source_document_refuses_old_draft_even_when_note_id_matches()
    {
        var document = TextDocument.CreateEmpty(); document.Endnotes[1] = new Endnote(1, "original");
        var mutations = 0;
        var session = new DocumentNotesPaneSession(() => document,
            new DocumentNotesPaneMutationActions((_, _, _) => { mutations++; return true; }, (_, _) => true));
        var wrapper = session.ShowAndSelect(false, 1).State.EditorDocument!;
        document = TextDocument.CreateEmpty(); document.Endnotes[1] = new Endnote(1, "new document");

        session.Apply(wrapper.Blocks).MutationApplied.Should().BeFalse(); mutations.Should().Be(0);
        document.Endnotes[1].PlainText.Should().Be("new document");
    }

    private static bool Replace(
        TextDocument document,
        int id,
        bool footnote,
        IReadOnlyList<Paragraph> paragraphs)
    {
        var content = footnote
            ? document.Footnotes.GetValueOrDefault(id)?.Content
            : document.Endnotes.GetValueOrDefault(id)?.Content;
        if (content is null)
            return false;
        content.Clear();
        foreach (var paragraph in paragraphs)
            content.Add((Paragraph)DocumentMerge.CloneBlock(paragraph));
        return true;
    }
}

public sealed class PaneSessionOwnershipSourceTests
{
    [Fact]
    public void Navigation_renderers_delegate_query_selection_and_outline_commands()
    {
        var (wpf, avaloniaNavigation, _, _) = Sources();

        wpf.Should().Contain("new NavigationPaneSession(");
        avaloniaNavigation.Should().Contain("new NavigationPaneSession(");
        wpf.Should().NotContain("_navSearchHits");
        wpf.Should().NotContain("FilterOutlineToMatches(");
        avaloniaNavigation.Should().NotContain("_searchHits");
        avaloniaNavigation.Should().NotContain("FilterToMatches(");
        avaloniaNavigation.Should().NotContain("switch (commandId.Value)");
    }

    [Fact]
    public void Reviewing_renderers_delegate_order_selection_and_mutation_targeting()
    {
        var (wpf, _, avaloniaReviewing, _) = Sources();

        wpf.Should().Contain("new ReviewingPaneSession(");
        avaloniaReviewing.Should().Contain("new ReviewingPaneSession(");
        wpf.Should().NotContain("RevisionSortComparer.Sort(");
        wpf.Should().NotContain("_reviewEntries");
        avaloniaReviewing.Should().NotContain("ReviewRevisionSortPlanner.Sort(");
        avaloniaReviewing.Should().NotContain("RevisionList.Accept(_editor");
        avaloniaReviewing.Should().NotContain("TrackChanges.AcceptAll(_editor");
    }

    [Fact]
    public void Notes_renderers_delegate_projection_wrapper_and_mutation_targeting()
    {
        var (wpf, _, _, avaloniaNotes) = Sources();

        wpf.Should().Contain("new DocumentNotesPaneSession(");
        avaloniaNotes.Should().Contain("new DocumentNotesPaneSession(");
        wpf.Should().NotContain("private sealed record NoteStub");
        wpf.Should().NotContain("_activeNote");
        wpf.Should().NotContain(".Footnotes.Values.OrderBy(");
        avaloniaNotes.Should().NotContain("private sealed record NoteItem");
        avaloniaNotes.Should().NotContain("DocumentMerge.CloneBlock(");
        avaloniaNotes.Should().NotContain(".Footnotes.Values.OrderBy(");
    }

    private static (string Wpf, string Navigation, string Reviewing, string Notes) Sources()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
        return (
            Read(root, "freew", "FreeW.App.Host", "MainWindow.cs"),
            Read(root, "freew", "FreeW.App.Avalonia", "NavigationPane.cs"),
            Read(root, "freew", "FreeW.App.Avalonia", "ReviewingPane.cs"),
            Read(root, "freew", "FreeW.App.Avalonia", "NotesPane.cs"));
    }

    private static string Read(string root, params string[] parts) =>
        File.ReadAllText(parts.Aggregate(root, Path.Combine));
}
