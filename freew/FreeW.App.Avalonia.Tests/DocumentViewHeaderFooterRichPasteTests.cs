using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHeaderFooterRichPasteTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Typing_in_linked_layout_table_preserves_cells_and_undo(bool footer)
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
            var table = Table.Create(1, 3);
            table.Rows[0].Cells[0] = new TableCell("Left");
            table.Rows[0].Cells[1] = new TableCell("Middle");
            table.Rows[0].Cells[2] = new TableCell("Right");
            var story = new HeaderFooter { Table = table };
            foreach (var cell in table.Rows[0].Cells)
                story.Paragraphs.AddRange(cell.Paragraphs);
            if (footer) first.HeadersFooters.Footer = story;
            else first.HeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 3000));
            view.EditHeaderFooterSlot(footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header);
            view.MoveHeaderFooterSection(-1);
            Assert.True(view.ActiveHeaderFooterSectionSlot.IsLinkedToPrevious);
            view.InsertText("!");
            Assert.Same(table, story.Table);
            Assert.Equal(new[] { "!Left", "Middle", "Right" }, table.Rows[0].Cells.Select(c => c.PlainText));
            Assert.Same(table.Rows[0].Cells[1].Paragraphs[0], story.Paragraphs[1]);
            Assert.Null(footer ? second.HeadersFooters.Footer : second.HeadersFooters.Header);
            view.Undo();
            Assert.Equal("Left", table.Rows[0].Cells[0].PlainText);
            view.Redo();
            Assert.Equal("!Left", table.Rows[0].Cells[0].PlainText);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rich_paste_materializes_only_the_linked_owner_and_undo_restores_absence(bool footer)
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
            if (footer) doc.FinalSectionHeadersFooters.Footer = new HeaderFooter("Final");
            else doc.FinalSectionHeadersFooters.Header = new HeaderFooter("Final");
            var source = TextDocument.CreateEmpty();
            source.Blocks.Clear();
            var firstSource = new Paragraph
            {
                Formatting = ParagraphFormatting.Default with { Alignment = TextAlignment.Center }
            };
            firstSource.Runs.Add(new Run("Bold", RunFormatting.Default with { Bold = true }));
            source.Blocks.Add(firstSource);
            source.Blocks.Add(new Paragraph("Second"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.EditHeaderFooterSlot(footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header);
            view.MoveHeaderFooterSection(-1);
            Assert.Equal(1, view.ActiveHeaderFooterSectionSlot.SectionIndex);

            Assert.True(view.PasteKeepSourceFormatting(source));
            var owner = footer ? first.HeadersFooters.Footer : first.HeadersFooters.Header;
            Assert.NotNull(owner);
            Assert.Null(footer ? second.HeadersFooters.Footer : second.HeadersFooters.Header);
            Assert.Equal(new[] { "Bold", "Second" }, owner!.Paragraphs.Select(p => p.PlainText));
            Assert.Equal(TextAlignment.Center, owner.Paragraphs[0].Formatting.Alignment);
            Assert.Contains(owner.Paragraphs[0].Runs, run => run.Text == "Bold" && run.Formatting.Bold);
            Assert.Equal("First body", body.PlainText);
            Assert.Equal("Bold", firstSource.PlainText);
            view.Undo();
            Assert.Null(footer ? first.HeadersFooters.Footer : first.HeadersFooters.Header);
            Assert.Null(footer ? second.HeadersFooters.Footer : second.HeadersFooters.Header);
            Assert.False(view.CanUndo);
            view.Redo();
            owner = footer ? first.HeadersFooters.Footer : first.HeadersFooters.Header;
            Assert.Equal(new[] { "Bold", "Second" }, owner!.Paragraphs.Select(p => p.PlainText));
        }));
    }

    [Fact]
    public async Task Unsupported_rich_paste_does_not_materialize_or_modify_body()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Section(new PageSettings(), SectionBreakKind.NextPage);
            var body = new Paragraph("Body") { SectionBreak = first };
            doc.Blocks.Add(body);
            doc.Blocks.Add(new Paragraph("Final"));
            doc.FinalSectionHeadersFooters.Header = new HeaderFooter("Final header");
            var source = TextDocument.CreateEmpty();
            source.Blocks.Add(Table.Create(1, 1));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
            view.MoveHeaderFooterSection(-1);

            Assert.False(view.PasteKeepSourceFormatting(source));
            var sectionSource = TextDocument.CreateEmpty();
            sectionSource.Blocks.Clear();
            sectionSource.Blocks.Add(new Paragraph("Section") { SectionBreak = new Section(new PageSettings()) });
            Assert.False(view.PasteKeepSourceFormatting(sectionSource));
            Assert.Null(first.HeadersFooters.Header);
            Assert.Equal("Body", body.PlainText);
            Assert.False(view.CanUndo);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rich_paste_in_layout_table_stays_in_the_active_cell(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var table = Table.Create(1, 3);
            table.Rows[0].Cells[0] = new TableCell("Left");
            table.Rows[0].Cells[1] = new TableCell("AlphaOmega");
            table.Rows[0].Cells[2] = new TableCell("Right");
            var story = new HeaderFooter { Table = table };
            foreach (var cell in table.Rows[0].Cells)
                story.Paragraphs.AddRange(cell.Paragraphs);
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;
            var source = TextDocument.CreateEmpty();
            source.Blocks.Clear();
            var first = new Paragraph();
            first.Runs.Add(new Run("Bold", RunFormatting.Default with { Bold = true }));
            source.Blocks.Add(first);
            source.Blocks.Add(new Paragraph("Second"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInHeaderFooter(footer, 1, 5);

            Assert.True(view.PasteKeepSourceFormatting(source));
            Assert.Equal("Left", table.Rows[0].Cells[0].PlainText);
            Assert.Equal("Right", table.Rows[0].Cells[2].PlainText);
            var middle = table.Rows[0].Cells[1].Paragraphs;
            Assert.Equal(new[] { "AlphaBold", "SecondOmega" }, middle.Select(p => p.PlainText));
            Assert.Contains(middle[0].Runs, run => run.Text == "Bold" && run.Formatting.Bold);
            Assert.Same(middle[1], story.Paragraphs[2]);
            Assert.Equal(6, view.HeaderFooterCaretInfo!.Value.Offset);
            view.Undo();
            Assert.Equal("AlphaOmega", Assert.Single(table.Rows[0].Cells[1].Paragraphs).PlainText);
            view.Redo();
            Assert.Equal(new[] { "AlphaBold", "SecondOmega" },
                table.Rows[0].Cells[1].Paragraphs.Select(p => p.PlainText));
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rich_paste_preserves_runs_and_splits_at_story_caret(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            if (footer) doc.FinalSectionHeadersFooters.Footer = new HeaderFooter("AlphaOmega");
            else doc.FinalSectionHeadersFooters.Header = new HeaderFooter("AlphaOmega");
            var source = TextDocument.CreateEmpty();
            source.Blocks.Clear();
            var first = new Paragraph();
            first.Runs.Add(new Run("Bold", RunFormatting.Default with { Bold = true }));
            source.Blocks.Add(first);
            source.Blocks.Add(new Paragraph("Second"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInHeaderFooter(footer, 0, 5);

            Assert.True(view.PasteKeepSourceFormatting(source));
            var story = (footer ? doc.FinalSectionHeadersFooters.Footer : doc.FinalSectionHeadersFooters.Header)!;
            Assert.Equal(new[] { "AlphaBold", "SecondOmega" }, story.Paragraphs.Select(p => p.PlainText));
            Assert.Contains(story.Paragraphs[0].Runs, run => run.Text == "Bold" && run.Formatting.Bold);
            Assert.Equal(6, view.HeaderFooterCaretInfo!.Value.Offset);
            view.Undo();
            Assert.Equal("AlphaOmega", story.PlainText);
            view.Redo();
            Assert.Equal(new[] { "AlphaBold", "SecondOmega" }, story.Paragraphs.Select(p => p.PlainText));
        });
        Assert.True(ran);
    }
}
