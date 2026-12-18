using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using System.IO;

namespace FreeW.App.Avalonia.Tests;

public sealed class NestedTableEditingTests
{
    [Fact]
    public async Task Nested_cell_text_edit_is_undoable_and_round_trips()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("abc");
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.BookmarkNames.Add("target");
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 0, "target"));
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.End, paragraph.Runs.Count));
            var boundaries = paragraph.BookmarkBoundaries.ToArray();
            var middleCell = new TableCell("middle");
            middleCell.NestedTables.Add(inner);
            var middle = Table.Create(1, 1);
            middle.Rows[0].Cells[0] = middleCell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(middle);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));

            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "abc" && stop.Offset == 1).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.InsertText("X");
            inner.Rows[0].Cells[0].PlainText.Should().Be("aXbc");
            view.Backspace();
            inner.Rows[0].Cells[0].PlainText.Should().Be("abc");
            view.Undo();
            inner.Rows[0].Cells[0].PlainText.Should().Be("aXbc");
            view.Redo();
            inner.Rows[0].Cells[0].PlainText.Should().Be("abc");
            view.SelectAllText();
            view.SelectedText.Should().Be("abc");
            view.ToggleBold();
            inner.Rows[0].Cells[0].Paragraphs[0].Runs.Should().OnlyContain(run => run.Formatting.Bold);
            view.InsertText("xyz");
            inner.Rows[0].Cells[0].PlainText.Should().Be("xyz");
            view.Undo();
            view.Undo();
            inner.Rows[0].Cells[0].PlainText.Should().Be("abc");
            paragraph.BookmarkBoundaries.Should().Equal(boundaries);
            using var stream = new MemoryStream();
            DocxWriter.Write(document, stream);
            stream.Position = 0;
            var saved = ((Table)DocxReader.Read(stream).Blocks[0]).Rows[0].Cells[0]
                .NestedTables[0].Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0];
            saved.PlainText.Should().Be("abc");
        });
        ran.Should().BeTrue();
    }
}
