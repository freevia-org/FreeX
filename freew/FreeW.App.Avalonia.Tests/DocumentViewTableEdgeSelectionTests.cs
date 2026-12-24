using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTableEdgeSelectionTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Tracked_edge_selection_resolves_table_and_partial_paragraph(
        bool leading, bool accept)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("cell");
            var paragraph = new Paragraph("body");
            if (leading)
            {
                doc.Blocks.Add(table);
                doc.Blocks.Add(paragraph);
            }
            else
            {
                doc.Blocks.Add(paragraph);
                doc.Blocks.Add(table);
            }
            var view = new DocumentView { RevisionAuthor = "Reviewer" };
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.ToggleTrackChanges();
            view.SetBodySelectionForTest(leading ? 1 : 0, 2, leading ? 1 : 0, 2);
            view.SimulateKeyForTest(leading ? Key.Home : Key.End, shift: true, control: true);

            Assert.True(view.TryDeleteSelection());
            var markedTable = Assert.IsType<Table>(doc.Blocks[leading ? 0 : 1]);
            Assert.Equal(RevisionKind.Deleted, markedTable.Rows[0].RowRevision);
            Assert.Equal("Reviewer", markedTable.Rows[0].RowRevisionAuthor);
            Assert.Contains(Assert.IsType<Paragraph>(doc.Blocks[leading ? 1 : 0]).Runs,
                run => run.Revision == RevisionKind.Deleted);

            if (accept)
            {
                TrackChanges.AcceptAll(doc);
                Assert.Single(doc.Blocks);
                Assert.Equal(leading ? "dy" : "bo", Assert.IsType<Paragraph>(doc.Blocks[0]).PlainText);
            }
            else
            {
                TrackChanges.RejectAll(doc);
                Assert.Equal(2, doc.Blocks.Count);
                Assert.Equal("body", Assert.IsType<Paragraph>(doc.Blocks[leading ? 1 : 0]).PlainText);
                Assert.Equal(RevisionKind.None, Assert.IsType<Table>(doc.Blocks[leading ? 0 : 1]).Rows[0].RowRevision);
            }
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Control_shift_document_edge_selects_copies_and_deletes_boundary_table(bool leading)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("cell");
            var paragraph = new Paragraph("body");
            if (leading)
            {
                doc.Blocks.Add(table);
                doc.Blocks.Add(paragraph);
            }
            else
            {
                doc.Blocks.Add(paragraph);
                doc.Blocks.Add(table);
            }
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetBodySelectionForTest(leading ? 1 : 0, 2, leading ? 1 : 0, 2);
            view.SimulateKeyForTest(leading ? Key.Home : Key.End, shift: true, control: true);

            Assert.Equal(leading ? "cell\nbo" : "dy\ncell", view.SelectedText);
            var (source, ranges) = view.GetSelectionRichSnapshot();
            var copied = Assert.IsType<TextDocument>(
                FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(source, ranges));
            Assert.Contains(copied.Blocks, block => block is Table);

            Assert.True(view.TryDeleteSelection());
            Assert.Equal(leading ? "dy" : "bo", Assert.IsType<Paragraph>(Assert.Single(doc.Blocks)).PlainText);
            view.Undo();
            Assert.Equal(2, doc.Blocks.Count);
            Assert.IsType<Table>(doc.Blocks[leading ? 0 : 1]);
            Assert.Same(paragraph, doc.Blocks[leading ? 1 : 0]);
        });
        Assert.True(ran);
    }
}
