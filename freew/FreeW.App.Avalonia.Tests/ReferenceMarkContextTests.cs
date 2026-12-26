using System.IO;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ReferenceMarkContextTests
{
    [Theory]
    [InlineData("cell", false)]
    [InlineData("header", false)]
    [InlineData("nested", false)]
    [InlineData("cell", true)]
    [InlineData("header", true)]
    [InlineData("nested", true)]
    public async Task HiddenMarksBelongToTheActiveStory(string context, bool authority)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("Body"));
            document.FinalSectionHeadersFooters.Header = new HeaderFooter("Header");
            var outer = Table.Create(1, 1);
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("Nested");
            outer.Rows[0].Cells[0] = new TableCell("Cell");
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 4000));

            if (context == "header")
                view.PlaceCaretInHeaderFooter(footer: false, paraIdx: 0, offset: 2);
            else if (context == "cell")
                view.SetCellTextSelectionForTest(1, 0, 0, 0, 2, 0, 0, 0, 2);
            else
            {
                var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "Nested" && stop.Offset == 2).Point;
                view.PlaceNestedCaretForTest(point).Should().BeTrue();
            }

            if (authority)
                view.MarkCitation(new Citation("Case", CitationCategory.Cases));
            else
            {
                view.MarkIndexEntry(new IndexMark("Term"));
                view.MarkIndexEntry(new IndexMark("Term"));
            }

            Paragraph Story(TextDocument doc)
            {
                if (context == "header")
                    return doc.FinalSectionHeadersFooters.Header!.Paragraphs[0];
                var cell = ((Table)doc.Blocks[1]).Rows[0].Cells[0];
                return context == "cell" ? cell.Paragraphs[0] : cell.NestedTables[0].Rows[0].Cells[0].Paragraphs[0];
            }

            bool IsMark(Run run) => authority ? run.Citation is not null : DocumentIndex.MarkedEntry(run) is not null;
            Story(document).Runs.Count(IsMark).Should().Be(1);
            ((Paragraph)document.Blocks[0]).Runs.Should().NotContain(run => run.Citation != null || run.ComplexField != null);

            using var stream = new MemoryStream();
            DocxWriter.Write(document, stream);
            stream.Position = 0;
            var reopened = DocxReader.Read(stream);
            Story(reopened).Runs.Count(IsMark).Should().Be(1);

            if (context == "header" && authority)
            {
                view.InsertText("X");
                Story(document).Runs.Count(IsMark).Should().Be(1);
                view.Undo();
            }

            view.Undo();
            Story(document).Runs.Count(IsMark).Should().Be(0);
        });
        ran.Should().BeTrue();
    }
}
