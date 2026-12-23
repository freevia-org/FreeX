using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewRichSectionBreakTests
{
    [Fact]
    public async Task Replacing_text_before_a_field_preserves_the_field()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph("AlphaBeta");
            paragraph.Runs.Add(Run.DateField("DATE"));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.MoveCaretToBlockForTest(0, 9);
            for (var i = 0; i < 4; i++)
                view.SimulateKeyForTest(Key.Left, shift: true);
            view.InsertSectionBreak(SectionBreakKind.Continuous);
            Assert.Equal("Alpha", ((Paragraph)doc.Blocks[0]).PlainText);
            var tail = (Paragraph)doc.Blocks[1];
            Assert.Equal("DATE", tail.PlainText);
            Assert.Single(tail.Runs, run => run.FieldKind == RunFieldKind.Date);
            view.Undo();
            Assert.Same(paragraph, Assert.Single(doc.Blocks));
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(2, "Al", "phaDATEOmega")]
    [InlineData(5, "Alpha", "DATEOmega")]
    [InlineData(9, "AlphaDATE", "Omega")]
    public async Task Split_preserves_a_whole_field(int offset, string head, string tail)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph("Alpha");
            paragraph.Runs.Add(Run.DateField("DATE"));
            paragraph.Runs.Add(new Run("Omega"));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.MoveCaretToBlockForTest(0, offset);
            view.InsertSectionBreak(SectionBreakKind.Continuous);
            var first = Assert.IsType<Paragraph>(doc.Blocks[0]);
            var second = Assert.IsType<Paragraph>(doc.Blocks[1]);
            Assert.Equal(head, first.PlainText);
            Assert.Equal(tail, second.PlainText);
            Assert.Single(first.Runs.Concat(second.Runs), run => run.FieldKind == RunFieldKind.Date);
            view.Undo();
            Assert.Same(paragraph, Assert.Single(doc.Blocks));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Split_inside_a_field_leaves_the_document_unchanged()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph("Alpha");
            paragraph.Runs.Add(Run.DateField("DATE"));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.MoveCaretToBlockForTest(0, 7);
            view.InsertSectionBreak(SectionBreakKind.Continuous);
            Assert.Same(paragraph, Assert.Single(doc.Blocks));
            Assert.Null(paragraph.SectionBreak);
        });
        Assert.True(ran);
    }
}
