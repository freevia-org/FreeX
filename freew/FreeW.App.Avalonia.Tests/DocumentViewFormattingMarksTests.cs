using System.Threading;
using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewFormattingMarksTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Manual_line_breaks_in_cells_show_a_bent_arrow() =>
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var table = new Table();
            var row = new TableRow();
            row.Cells.Add(new TableCell("First\nSecond"));
            table.Rows.Add(row);
            document.Blocks.Add(table);
            var view = new DocumentView { ShowParagraphMarks = true };
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            view.FormattingMarksForTest.Select(mark => mark.Glyph).Should().Contain(FormattingMarks.ManualLineBreak);
            row.Cells[0].Paragraphs.Single().PlainText.Should().Be("First\nSecond");
        }, CancellationToken.None);

    [Fact]
    public async Task Manual_line_breaks_are_not_shown_as_paragraph_ends() =>
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("First\nSecond"));
            var view = new DocumentView { ShowParagraphMarks = true };
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            new string(view.FormattingMarksForTest.Select(mark => mark.Glyph).ToArray()).Should().Be(
                $"{FormattingMarks.ManualLineBreak}{FormattingMarks.Pilcrow}");
            document.Paragraphs.Single().PlainText.Should().Be("First\nSecond");
        }, CancellationToken.None);

    [Fact]
    public async Task Show_marks_overlays_spaces_tabs_and_each_paragraph_without_editing_text() =>
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            foreach (var text in new[] { "A B\tC", "D E" })
            {
                var paragraph = new Paragraph();
                paragraph.Runs.Add(new Run(text));
                document.Blocks.Add(paragraph);
            }

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            view.FormattingMarksForTest.Should().BeEmpty();

            view.ShowParagraphMarks = true;
            var marks = view.FormattingMarksForTest;
            new string(marks.Select(mark => mark.Glyph).ToArray()).Should().Be(
                $"{FormattingMarks.SpaceDot}{FormattingMarks.TabArrow}{FormattingMarks.Pilcrow}" +
                $"{FormattingMarks.SpaceDot}{FormattingMarks.Pilcrow}");
            marks.Should().OnlyContain(mark => mark.Bounds.Height > 0);
            marks[1].Bounds.Width.Should().BeGreaterThan(0, "the tab occupies its laid-out advance");
            marks[2].Bounds.Y.Should().BeLessThan(marks[4].Bounds.Y);
            document.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("A B\tC", "D E");

            view.ShowParagraphMarks = false;
            view.FormattingMarksForTest.Should().BeEmpty();
        }, CancellationToken.None);
}
