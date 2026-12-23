using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewSectionBreakCaretTests
{
    [Theory]
    [InlineData(SectionBreakKind.NextPage)]
    [InlineData(SectionBreakKind.Continuous)]
    [InlineData(SectionBreakKind.EvenPage)]
    [InlineData(SectionBreakKind.OddPage)]
    public async Task Section_break_splits_at_caret_and_keeps_existing_section_on_tail(SectionBreakKind kind)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var originalSection = new Section(new PageSettings { WidthPt = 900 }, SectionBreakKind.NextPage);
            doc.Blocks.Add(new Paragraph("AlphaOmega") { SectionBreak = originalSection });
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.MoveCaretToBlockForTest(0, 5);
            view.InsertSectionBreak(kind);

            var first = Assert.IsType<Paragraph>(doc.Blocks[0]);
            var second = Assert.IsType<Paragraph>(doc.Blocks[1]);
            Assert.Equal("Alpha", first.PlainText);
            Assert.Equal(kind, first.SectionBreak!.BreakKind);
            Assert.Equal(900, first.SectionBreak.Page.WidthPt);
            Assert.Equal("Omega", second.PlainText);
            Assert.Equal(SectionBreakKind.NextPage, second.SectionBreak!.BreakKind);
            view.InsertText("X");
            Assert.Equal("XOmega", ((Paragraph)doc.Blocks[1]).PlainText);
            view.Undo();
            view.Undo();
            Assert.Single(doc.Blocks);
            Assert.Equal("AlphaOmega", ((Paragraph)doc.Blocks[0]).PlainText);
            Assert.Same(originalSection, ((Paragraph)doc.Blocks[0]).SectionBreak);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Section_break_preserves_inline_flow_markers_on_their_own_sides()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph("Alpha");
            paragraph.Runs.Add(Run.PageBreak());
            paragraph.Runs.Add(new Run("Beta"));
            paragraph.Runs.Add(Run.ColumnBreak());
            paragraph.Runs.Add(new Run("Omega"));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.MoveCaretToBlockForTest(0, 7);
            view.InsertSectionBreak(SectionBreakKind.Continuous);
            var first = (Paragraph)doc.Blocks[0];
            var second = (Paragraph)doc.Blocks[1];
            Assert.Equal("AlphaBe", first.PlainText);
            Assert.Equal("taOmega", second.PlainText);
            Assert.Single(first.Runs.Where(run => run.IsPageBreak));
            Assert.Single(second.Runs.Where(run => run.IsColumnBreak));
            Assert.DoesNotContain(first.Runs, run => run.IsColumnBreak);
            Assert.DoesNotContain(second.Runs, run => run.IsPageBreak);
            view.Undo();
            Assert.Single(doc.Blocks);
            Assert.Equal(2, ((Paragraph)doc.Blocks[0]).Runs.Count(run => run.IsPageBreak || run.IsColumnBreak));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Section_break_replaces_selected_text()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("AlphaBetaOmega"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.MoveCaretToBlockForTest(0, 9);
            for (var i = 0; i < 4; i++)
                view.SimulateKeyForTest(Key.Left, shift: true);
            view.InsertSectionBreak(SectionBreakKind.Continuous);
            Assert.Equal("Alpha", ((Paragraph)doc.Blocks[0]).PlainText);
            Assert.Equal("Omega", ((Paragraph)doc.Blocks[1]).PlainText);
            view.Undo();
            Assert.Single(doc.Blocks);
            Assert.Equal("AlphaBetaOmega", ((Paragraph)doc.Blocks[0]).PlainText);
        });
        Assert.True(ran);
    }
}
