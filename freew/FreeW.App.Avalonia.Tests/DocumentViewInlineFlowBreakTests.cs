using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewInlineFlowBreakTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Inserted_break_moves_only_following_text_to_the_next_flow_slot(bool column)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.ColumnCount = 2;
            doc.Blocks.Add(new Paragraph("AlphaOmega"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.MoveCaretToBlockForTest(0, 5);
            if (column) view.InsertColumnBreak();
            else view.InsertPageBreak();
            view.BuildPdfContent();
            var glyphs = view.GetPlacedForBlock(0);
            var first = glyphs.First(glyph => glyph.Ch == 'A');
            var next = glyphs.First(glyph => glyph.Ch == 'O');
            if (column) Assert.True(next.X > first.X + 100);
            else Assert.True(next.Y > first.Y + 100);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Flow_break_replaces_selection_at_caret_and_typing_follows_it(bool column)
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
            for (var index = 0; index < 4; index++)
                view.SimulateKeyForTest(Key.Left, shift: true);
            view.SimulateKeyForTest(Key.Enter, shift: column, control: true);
            var paragraph = (Paragraph)doc.Blocks[0];
            var marker = paragraph.Runs.FindIndex(run => column ? run.IsColumnBreak : run.IsPageBreak);
            Assert.True(marker >= 0);
            Assert.Equal("Alpha", string.Concat(paragraph.Runs.Take(marker).Select(run => run.Text)));
            Assert.Equal("Omega", string.Concat(paragraph.Runs.Skip(marker + 1).Select(run => run.Text)));
            view.InsertText("X");
            paragraph = (Paragraph)doc.Blocks[0];
            marker = paragraph.Runs.FindIndex(run => column ? run.IsColumnBreak : run.IsPageBreak);
            Assert.Equal("XOmega", string.Concat(paragraph.Runs.Skip(marker + 1).Select(run => run.Text)));
            view.Undo();
            view.Undo();
            Assert.Equal("AlphaBetaOmega", ((Paragraph)doc.Blocks[0]).PlainText);
            Assert.DoesNotContain(((Paragraph)doc.Blocks[0]).Runs, run => run.IsPageBreak || run.IsColumnBreak);
        });
        Assert.True(ran);
    }
}
