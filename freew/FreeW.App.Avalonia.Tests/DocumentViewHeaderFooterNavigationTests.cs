using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHeaderFooterNavigationTests
{
    [Fact]
    public async Task Page_field_insertion_caches_active_section_format_in_body_and_header()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.PageNumberStartAt = 12;
            var first = new Section(new PageSettings { PageNumberFormat = PageNumberFormat.LowerRoman, PageNumberStartAt = 4 }, SectionBreakKind.NextPage);
            first.HeadersFooters.Header = new HeaderFooter("Header");
            doc.Blocks.Add(new Paragraph("First") { SectionBreak = first });
            doc.Blocks.Add(new Paragraph("Final"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 3000));

            view.InsertField(RunFieldKind.PageNumber);
            var bodyField = ((Paragraph)doc.Blocks[0]).Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber);
            Assert.Equal("iv", bodyField.Text);
            view.Undo();

            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
            if (view.ActiveHeaderFooterSectionSlot.SectionIndex > 0)
                view.MoveHeaderFooterSection(-1);
            Assert.Equal(0, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            view.InsertField(RunFieldKind.PageNumber);
            var headerField = first.HeadersFooters.Header!.Paragraphs[0].Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber);
            Assert.Equal("iv", headerField.Text);
        }));
    }

    [Theory]
    [InlineData(HeaderFooterSlotKind.Header)]
    [InlineData(HeaderFooterSlotKind.Footer)]
    [InlineData(HeaderFooterSlotKind.FirstHeader)]
    [InlineData(HeaderFooterSlotKind.FirstFooter)]
    [InlineData(HeaderFooterSlotKind.EvenHeader)]
    [InlineData(HeaderFooterSlotKind.EvenFooter)]
    public async Task Navigation_keeps_logical_section_and_edits_the_linked_owner(HeaderFooterSlotKind slot)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.DifferentFirstPage = true;
            doc.Page.DifferentOddEvenPages = true;
            var first = new Section(new PageSettings { DifferentFirstPage = true, DifferentOddEvenPages = true }, SectionBreakKind.NextPage);
            var second = new Section(new PageSettings { DifferentFirstPage = true, DifferentOddEvenPages = true }, SectionBreakKind.NextPage);
            var inherited = new HeaderFooter("Inherited");
            HeaderFooterDialogPlanner.SetSlot(first.HeadersFooters, slot, inherited);
            HeaderFooterDialogPlanner.SetSlot(doc.FinalSectionHeadersFooters, slot, new HeaderFooter("Final"));
            static Paragraph Page(string text, Section? section = null) => new(text)
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true },
                SectionBreak = section
            };
            doc.Blocks.Add(new Paragraph("First body"));
            doc.Blocks.Add(Page("First page two"));
            doc.Blocks.Add(Page("First page three", first));
            doc.Blocks.Add(new Paragraph("Second body"));
            doc.Blocks.Add(Page("Second page two"));
            doc.Blocks.Add(Page("Second page three", second));
            doc.Blocks.Add(new Paragraph("Third body"));
            doc.Blocks.Add(Page("Third page two"));
            doc.Blocks.Add(Page("Third page three"));

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 5000));
            view.EditHeaderFooterSlot(slot);
            Assert.Equal(2, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            Assert.NotNull(view.HfCaretRectForTest);
            view.MoveHeaderFooterSection(-1);
            Assert.Equal(1, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            Assert.Equal(slot, view.ActiveHeaderFooterSectionSlot.Slot);
            Assert.True(view.ActiveHeaderFooterSectionSlot.IsLinkedToPrevious);
            Assert.Null(HeaderFooterDialogPlanner.GetSlot(second.HeadersFooters, slot));
            Assert.Equal(1, view.HeaderFooterCaretInfo!.Value.SectionIndex);
            Assert.NotNull(view.HfCaretRectForTest);

            // A pointer hit on the second section must retain its logical identity even
            // though the displayed slot is stored in the first section.
            var lines = view.HeaderFooterItemsFull.Where(item => item.Text == "Inherited").OrderBy(item => item.Y).ToArray();
            Assert.True(lines.Length >= 2);
            Assert.True(view.HitTestHeaderFooterForTest(new Point(lines[1].X + 5, lines[1].Y + 4)));
            Assert.Equal(1, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            view.InsertText("X");
            Assert.StartsWith("X", inherited.Paragraphs[0].PlainText);
            Assert.Null(HeaderFooterDialogPlanner.GetSlot(second.HeadersFooters, slot));
            view.MoveHeaderFooterSection(-1);
            Assert.Equal(0, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            view.MoveHeaderFooterSection(-1);
            Assert.Equal(0, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            view.MoveHeaderFooterSection(1);
            Assert.Equal(1, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            view.MoveHeaderFooterSection(1);
            Assert.Equal(2, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            view.MoveHeaderFooterSection(1);
            Assert.Equal(2, view.ActiveHeaderFooterSectionSlot.SectionIndex);
        }));
    }

    [Fact]
    public async Task Navigation_to_missing_slot_is_virtual_until_typing_and_undo_restores_linkage()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Section(new PageSettings(), SectionBreakKind.NextPage);
            var second = new Section(new PageSettings(), SectionBreakKind.NextPage);
            doc.Blocks.Add(new Paragraph("First") { SectionBreak = first });
            doc.Blocks.Add(new Paragraph("Second") { SectionBreak = second });
            doc.Blocks.Add(new Paragraph("Third"));
            doc.FinalSectionHeadersFooters.Header = new HeaderFooter("Final");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 3000));
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
            var changes = 0;
            view.DocumentChanged += () => changes++;

            view.MoveHeaderFooterSection(-1);

            Assert.Null(first.HeadersFooters.Header);
            Assert.Null(second.HeadersFooters.Header);
            Assert.False(view.CanUndo);
            Assert.Equal(0, changes);
            Assert.Equal(1, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            Assert.True(view.ActiveHeaderFooterSectionSlot.IsLinkedToPrevious);
            Assert.True(view.ActiveHeaderFooterSectionSlot.CanLinkToPrevious);
            Assert.Null(view.ActiveHeaderFooterSectionSlot.Content);
            Assert.NotNull(view.HfCaretRectForTest);

            view.InsertText("Typed");
            Assert.Equal("Typed", first.HeadersFooters.Header!.PlainText);
            Assert.Null(second.HeadersFooters.Header);
            Assert.True(view.ActiveHeaderFooterSectionSlot.IsLinkedToPrevious);
            Assert.True(view.CanUndo);

            view.Undo();
            Assert.Null(first.HeadersFooters.Header);
            Assert.Null(second.HeadersFooters.Header);
            Assert.False(view.CanUndo);
            Assert.True(view.CanRedo);
            view.Redo();
            Assert.Equal("Typed", first.HeadersFooters.Header!.PlainText);
            Assert.Null(second.HeadersFooters.Header);

            // The linked section continues to use the first section's definition.
            view.MoveHeaderFooterSection(-1);
            Assert.Equal(0, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            view.MoveHeaderFooterSection(1);
            Assert.Equal(1, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            Assert.Same(first.HeadersFooters.Header, view.ActiveHeaderFooterSectionSlot.Content);
        }));
    }

    [Fact]
    public async Task Formatting_virtual_header_is_undoable_and_never_targets_body()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Section(new PageSettings(), SectionBreakKind.NextPage);
            var second = new Section(new PageSettings(), SectionBreakKind.NextPage);
            var body = new Paragraph("First body") { SectionBreak = first };
            doc.Blocks.Add(body);
            doc.Blocks.Add(new Paragraph("Second body") { SectionBreak = second });
            doc.Blocks.Add(new Paragraph("Final body"));
            doc.FinalSectionHeadersFooters.Header = new HeaderFooter("Final header");
            var originalFormat = body.Formatting;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 3000));
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
            view.MoveHeaderFooterSection(-1);

            view.SetAlignment(TextAlignment.Center);
            Assert.Equal(TextAlignment.Center, first.HeadersFooters.Header!.Paragraphs[0].Formatting.Alignment);
            Assert.Null(second.HeadersFooters.Header);
            Assert.Equal(originalFormat, body.Formatting);
            Assert.True(view.CanUndo);
            view.Undo();
            Assert.Null(first.HeadersFooters.Header);
            Assert.Equal(originalFormat, body.Formatting);
            Assert.False(view.CanUndo);
            view.Redo();
            Assert.Equal(TextAlignment.Center, first.HeadersFooters.Header!.Paragraphs[0].Formatting.Alignment);
            view.Undo();

            view.ToggleBold();
            Assert.Null(first.HeadersFooters.Header);
            view.InsertText("Bold");
            Assert.True(first.HeadersFooters.Header!.Paragraphs[0].Runs[0].Formatting.Bold);
            Assert.Equal("First body", body.PlainText);
            view.Undo();
            Assert.Null(first.HeadersFooters.Header);
            Assert.Null(second.HeadersFooters.Header);
        }));
    }

    [Fact]
    public async Task Selected_header_runs_and_paragraph_spacing_format_without_touching_body()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var body = new Paragraph("Body");
            doc.Blocks.Add(body);
            var header = new HeaderFooter("Header");
            doc.FinalSectionHeadersFooters.Header = header;
            var bodyFormat = body.Formatting;
            var bodyRunFormat = body.Runs[0].Formatting;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 2000));
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
            view.SelectAllText();

            view.ToggleBold();
            Assert.True(header.Paragraphs[0].Runs[0].Formatting.Bold);
            Assert.Equal(bodyRunFormat, body.Runs[0].Formatting);
            view.Undo();
            Assert.False(header.Paragraphs[0].Runs[0].Formatting.Bold);
            view.SetSpaceBefore(12);
            Assert.Equal(12, header.Paragraphs[0].Formatting.SpaceBeforePt);
            Assert.Equal(bodyFormat, body.Formatting);
            view.Undo();
            Assert.NotEqual(12, header.Paragraphs[0].Formatting.SpaceBeforePt);
            Assert.Equal(bodyFormat, body.Formatting);
        }));
    }

    [Fact]
    public async Task Page_number_targets_requested_story_in_viewed_section_and_undo_restores_link()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Section(new PageSettings(), SectionBreakKind.NextPage);
            var second = new Section(new PageSettings(), SectionBreakKind.NextPage);
            first.HeadersFooters.Header = new HeaderFooter("First header");
            first.HeadersFooters.Footer = new HeaderFooter("First footer");
            second.HeadersFooters.Header = new HeaderFooter("Second header");
            second.HeadersFooters.Footer = new HeaderFooter("Second footer");
            var finalFooter = new HeaderFooter("Final footer");
            doc.FinalSectionHeadersFooters.Footer = finalFooter;
            var body = new Paragraph("First body") { SectionBreak = first };
            doc.Blocks.Add(body);
            doc.Blocks.Add(new Paragraph("Second body") { SectionBreak = second });
            doc.Blocks.Add(new Paragraph("Final body"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 3000));
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
            view.MoveHeaderFooterSection(-1);
            Assert.Equal(1, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            var oldFooter = second.HeadersFooters.Footer;

            view.InsertHeaderFooterPageNumber(true);
            Assert.True(HeaderFooterDialogPlanner.HasPageNumber(second.HeadersFooters.Footer));
            Assert.False(HeaderFooterDialogPlanner.HasPageNumber(first.HeadersFooters.Footer));
            Assert.Same(finalFooter, doc.FinalSectionHeadersFooters.Footer);
            Assert.Equal("First body", body.PlainText);
            view.Undo();
            Assert.Same(oldFooter, second.HeadersFooters.Footer);
            view.Redo();
            Assert.True(HeaderFooterDialogPlanner.HasPageNumber(second.HeadersFooters.Footer));

            // A linked footer is edited at its existing owner, preserving the link.
            view.Undo();
            second.HeadersFooters.Footer = null;
            var firstFooter = first.HeadersFooters.Footer;
            view.InsertHeaderFooterPageNumber(true);
            Assert.Null(second.HeadersFooters.Footer);
            Assert.True(HeaderFooterDialogPlanner.HasPageNumber(first.HeadersFooters.Footer));
            view.Undo();
            Assert.Same(firstFooter, first.HeadersFooters.Footer);
            Assert.Null(second.HeadersFooters.Footer);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Gallery_paragraphs_are_tracked_when_protection_requires_it(bool pageNumber)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Body"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            if (pageNumber) view.InsertPageNumberAtCaret();
            else view.InsertHorizontalRule();

            var inserted = Assert.IsType<Paragraph>(doc.Blocks[1]);
            Assert.Equal(RevisionKind.Inserted, inserted.MarkRevision);
            Assert.False(string.IsNullOrEmpty(inserted.MarkRevisionAuthor));
            Assert.False(string.IsNullOrEmpty(inserted.MarkRevisionDateXml));
            if (pageNumber)
                Assert.Equal(RevisionKind.Inserted, Assert.Single(inserted.Runs).Revision);
            view.Undo();
            Assert.Single(doc.Blocks);
            view.Redo();
            Assert.Equal(RevisionKind.Inserted, Assert.IsType<Paragraph>(doc.Blocks[1]).MarkRevision);
        }));
    }

    [Fact]
    public async Task Current_position_page_number_inserts_section_aware_paragraph_and_undoes()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var section = new PageSettings { PageNumberFormat = PageNumberFormat.LowerRoman, PageNumberStartAt = 4 };
            doc.Blocks.Add(new Paragraph("First"));
            doc.Blocks.Add(new Paragraph("Section end") { SectionBreak = new Section(section, SectionBreakKind.NextPage) });
            doc.Blocks.Add(new Paragraph("Final"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 3000));

            view.InsertPageNumberAtCaret();
            var inserted = Assert.IsType<Paragraph>(doc.Blocks[1]);
            var field = Assert.Single(inserted.Runs);
            Assert.Equal(RunFieldKind.PageNumber, field.FieldKind);
            Assert.Equal("iv", field.Text);
            Assert.Equal(4, doc.Blocks.Count);
            view.Undo();
            Assert.Equal(3, doc.Blocks.Count);
            view.Redo();
            Assert.Equal(4, doc.Blocks.Count);
        }));
    }

    [Fact]
    public async Task Unsupported_header_commands_do_not_mutate_body_or_final_slot()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Section(new PageSettings(), SectionBreakKind.NextPage);
            var body = new Paragraph("First body") { SectionBreak = first };
            doc.Blocks.Add(body);
            doc.Blocks.Add(new Paragraph("Final body"));
            var final = new HeaderFooter("Final header");
            doc.FinalSectionHeadersFooters.Header = final;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 3000));
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
            view.MoveHeaderFooterSection(-1);

            view.InsertTable(2, 2);
            view.InsertHorizontalRule();
            view.InsertPageNumberAtCaret();
            view.ApplyHeaderFooterText(false, "Wrong");
            view.SetProofingLanguage("fr-FR");
            view.InsertHeaderFooterDateTime();
            view.InsertHeaderFooterDocumentInfo();
            Assert.Equal(2, doc.Blocks.Count);
            Assert.Equal("First body", body.PlainText);
            Assert.Null(first.HeadersFooters.Header);
            Assert.Same(final, doc.FinalSectionHeadersFooters.Header);
            Assert.Equal("Final header", final.PlainText);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task Shape_in_virtual_header_targets_the_active_section_and_undoes()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Section(new PageSettings(), SectionBreakKind.NextPage);
            doc.Blocks.Add(new Paragraph("First body") { SectionBreak = first });
            doc.Blocks.Add(new Paragraph("Final body"));
            var final = new HeaderFooter("Final header");
            doc.FinalSectionHeadersFooters.Header = final;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 3000));
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
            view.MoveHeaderFooterSection(-1);
            view.InsertShape();
            Assert.NotNull(first.HeadersFooters.Header);
            Assert.Contains(first.HeadersFooters.Header!.Paragraphs.SelectMany(p => p.Runs), run => run.Shape is not null);
            Assert.Same(final, doc.FinalSectionHeadersFooters.Header);
            Assert.Equal("First body", ((Paragraph)doc.Blocks[0]).PlainText);
            view.Undo();
            Assert.Null(first.HeadersFooters.Header);
        }));
    }

    [Fact]
    public async Task Virtual_header_enter_is_one_undoable_edit()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Section(new PageSettings(), SectionBreakKind.NextPage);
            doc.Blocks.Add(new Paragraph("First") { SectionBreak = first });
            doc.Blocks.Add(new Paragraph("Second"));
            doc.FinalSectionHeadersFooters.Footer = new HeaderFooter("Final");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 3000));
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Footer);
            view.MoveHeaderFooterSection(-1);
            view.InsertParagraphBreakForTest();
            Assert.Equal(2, first.HeadersFooters.Footer!.Paragraphs.Count);
            view.Undo();
            Assert.Null(first.HeadersFooters.Footer);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task Navigation_keeps_section_when_destination_contains_only_a_table()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Section(new PageSettings(), SectionBreakKind.NextPage);
            first.HeadersFooters.Header = new HeaderFooter("First header");
            doc.FinalSectionHeadersFooters.Header = new HeaderFooter("Final header");
            doc.Blocks.Add(new Paragraph("First") { SectionBreak = first });
            doc.Blocks.Add(Table.Create(1, 1));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 3000));
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
            view.MoveHeaderFooterSection(-1);
            view.MoveHeaderFooterSection(1);
            view.CloseHeaderFooterEditing();
            Assert.Equal(1, view.ActiveHeaderFooterSectionSlot.SectionIndex);
        }));
    }

    [Fact]
    public async Task Navigation_falls_back_to_default_slot_when_destination_does_not_use_variants()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Section(new PageSettings(), SectionBreakKind.NextPage);
            doc.Page.DifferentFirstPage = true;
            doc.FirstFooter = new HeaderFooter("First footer");
            first.HeadersFooters.Footer = new HeaderFooter("Default footer");
            doc.Blocks.Add(new Paragraph("First") { SectionBreak = first });
            doc.Blocks.Add(new Paragraph("Last"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 3000));
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.FirstFooter);
            view.MoveHeaderFooterSection(-1);
            Assert.Equal(0, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            Assert.Equal(HeaderFooterSlotKind.Footer, view.ActiveHeaderFooterSectionSlot.Slot);
        }));
    }
}
