using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellParagraphFormattingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProtectedTableFormattingRespectsRevisionPolicy(bool omitFormatting)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 2);
            table.Rows[0].Cells[0] = new TableCell("first");
            table.Rows[0].Cells[1] = new TableCell("second");
            var paragraphs = table.Rows[0].Cells.Select(c => c.Paragraphs[0]).ToArray();
            var original = paragraphs.Select(p => p.Formatting).ToArray();
            var doc = TextDocument.CreateEmpty();
            doc.DoNotTrackFormatting = omitFormatting;
            doc.Blocks.Clear();
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.SetCellBlockSelection(0, 0, 0, 0, 1);
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.SetAlignment(TextAlignment.Center);
            Assert.All(paragraphs, p =>
            {
                Assert.Equal(TextAlignment.Center, p.Formatting.Alignment);
                Assert.Equal(!omitFormatting, p.ParagraphFormatRevision is not null);
            });
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 0, 4);
            view.ToggleBold();
            var run = Assert.Single(paragraphs[0].Runs, r => r.Text == "irs");
            Assert.True(run.Formatting.Bold);
            Assert.Equal(!omitFormatting, run.FormatRevision is not null);
            view.Undo();
            view.Undo();
            Assert.Equal(original, paragraphs.Select(p => p.Formatting));
            view.Redo();
            view.Redo();
            if (!omitFormatting)
            {
                view.SetProtection(ProtectionMode.None);
                view.RejectAllRevisions();
                Assert.Equal(original, paragraphs.Select(p => p.Formatting));
                Assert.All(paragraphs[0].Runs, r => Assert.False(r.Formatting.Bold));
            }
        }));
    }

    [Fact]
    public async Task AlignmentAndSpacingApplyToSelectedCellsAndUndoTogether()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0] = new TableCell("first");
        table.Rows[0].Cells[1] = new TableCell("second");
        var first = table.Rows[0].Cells[0].Paragraphs[0];
        var second = table.Rows[0].Cells[1].Paragraphs[0];
        var originalFirst = first.Formatting;
        var originalSecond = second.Formatting;
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SetCellBlockSelection(0, 0, 0, 0, 1);
        view.SetAlignment(TextAlignment.Center);
        view.SetSpaceBefore(12);
        Assert.All(new[] { first, second }, p =>
        {
            Assert.Equal(TextAlignment.Center, p.Formatting.Alignment);
            Assert.Equal(12, p.Formatting.SpaceBeforePt);
        });
        view.Undo();
        Assert.Equal(0, first.Formatting.SpaceBeforePt);
        view.Undo();
        Assert.Equal(originalFirst, first.Formatting);
        Assert.Equal(originalSecond, second.Formatting);
        Assert.False(view.CanUndo);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task EmptyCellCaretSupportsParagraphFormattingAndToggle()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
        var table = Table.Create(1, 1);
        var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.PlaceCaretInCell(0, 0, 0, 0, 0);
        view.SetIndents(leftPt: 15);
        view.ToggleKeepWithNext();
        Assert.Equal(15, paragraph.Formatting.IndentLeftPt);
        Assert.True(paragraph.Formatting.KeepWithNext);
        view.Undo();
        Assert.False(paragraph.Formatting.KeepWithNext);
        });
        Assert.True(ran);
    }
}
