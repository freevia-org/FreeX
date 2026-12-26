using System.IO;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CitationContextInsertionTests
{
    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("nested")]
    public async Task CitationRemainsAnEditableFieldInTheActiveStory(string context)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("Body"));
            var source = new Source { Tag = "Sm24", Author = "Smith", Year = "2024" };
            document.Sources.Add(source);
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

            view.InsertCitation(source);
            var field = DocumentFieldStories.Enumerate(document)
                .SelectMany(story => story.Paragraph.Runs)
                .Single(run => run.ComplexField?.Keyword == "CITATION").ComplexField!;
            view.ApplyCitationOptions(field, [new CitationFieldOptions("Sm24", Pages: "12")]);
            var updated = DocumentFieldStories.Enumerate(document)
                .SelectMany(story => story.Paragraph.Runs)
                .Single(run => run.ComplexField?.Keyword == "CITATION");
            updated.Text.Should().Contain("12");
            using var stream = new MemoryStream();
            DocxWriter.Write(document, stream);
            stream.Position = 0;
            var reopened = DocxReader.Read(stream);
            DocumentFieldStories.Enumerate(reopened).SelectMany(story => story.Paragraph.Runs)
                .Should().ContainSingle(run => run.ComplexField != null && run.ComplexField.Keyword == "CITATION");

            view.Undo();
            view.Undo();
            DocumentFieldStories.Enumerate(document).SelectMany(story => story.Paragraph.Runs)
                .Should().NotContain(run => run.ComplexField != null && run.ComplexField.Keyword == "CITATION");
        });
        ran.Should().BeTrue();
    }
}
