using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewWholeTableSelectionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Tracked_replacement_resolves_body_and_table_together(bool accept)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("before"));
            var table = Table.Create(2, 1);
            table.Rows[0].Cells[0] = new TableCell("first");
            table.Rows[1].Cells[0] = new TableCell("second");
            doc.Blocks.Add(table);
            doc.Blocks.Add(new Paragraph("after"));
            var view = new DocumentView { RevisionAuthor = "Reviewer" };
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.ToggleTrackChanges();
            view.SelectAllText();
            view.InsertText("replacement");

            var markedTable = Assert.IsType<Table>(doc.Blocks[2]);
            Assert.All(markedTable.Rows, row =>
            {
                Assert.Equal(RevisionKind.Deleted, row.RowRevision);
                Assert.Equal("Reviewer", row.RowRevisionAuthor);
            });
            if (accept)
            {
                TrackChanges.AcceptAll(doc);
                Assert.Equal("replacement", Assert.IsType<Paragraph>(Assert.Single(doc.Blocks)).PlainText);
            }
            else
            {
                TrackChanges.RejectAll(doc);
                Assert.Equal(3, doc.Blocks.Count);
                Assert.Equal("before", Assert.IsType<Paragraph>(doc.Blocks[0]).PlainText);
                Assert.Equal("second", Assert.IsType<Table>(doc.Blocks[1]).Rows[1].Cells[0].PlainText);
                Assert.Equal("after", Assert.IsType<Paragraph>(doc.Blocks[2]).PlainText);
            }
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Select_all_copies_and_deletes_tables_at_document_boundaries(bool tableOnly)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(1, 2);
            table.Rows[0].Cells[0] = new TableCell("left");
            table.Rows[0].Cells[1] = new TableCell("right");
            doc.Blocks.Add(table);
            if (!tableOnly)
            {
                doc.Blocks.Add(new Paragraph("middle"));
                var last = Table.Create(1, 1);
                last.Rows[0].Cells[0] = new TableCell("last");
                doc.Blocks.Add(last);
            }
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInCell(0, 0, 0, 0, 2);
            view.SelectAllText();

            Assert.True(view.IsWholeBodyTableSelection);
            Assert.Equal(tableOnly ? "left\tright" : "left\tright\nmiddle\nlast", view.SelectedText);
            var (source, ranges) = view.GetSelectionRichSnapshot();
            var copy = Assert.IsType<TextDocument>(
                FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(source, ranges, wholeBody: true));
            Assert.Equal(doc.Blocks.Count, copy.Blocks.Count);
            Assert.IsType<Table>(copy.Blocks[0]);
            Assert.NotSame(table, copy.Blocks[0]);

            Assert.True(view.TryDeleteSelection());
            Assert.IsType<Paragraph>(Assert.Single(doc.Blocks));
            view.Undo();
            Assert.IsType<Table>(doc.Blocks[0]);
            Assert.Equal(tableOnly ? 1 : 3, doc.Blocks.Count);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Typing_over_table_only_document_is_one_undo_step()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("cell");
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SelectAll();
            view.InsertText("replacement");
            Assert.Equal("replacement", Assert.IsType<Paragraph>(Assert.Single(doc.Blocks)).PlainText);
            view.Undo();
            Assert.Equal("cell", Assert.IsType<Table>(Assert.Single(doc.Blocks)).Rows[0].Cells[0].PlainText);
        });
        Assert.True(ran);
    }
}
