using Avalonia;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NestedTableBidiTests
{
    [Fact]
    public async Task Nested_rtl_line_uses_visual_caret_order_and_exports_logical_text()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            const string text = "\u05d0\u05d1\u05d2";
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell(text);
            inner.Rows[0].Cells[0].Paragraphs[0].Formatting = ParagraphFormatting.Default with { Rtl = true };
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));

            var stops = view.NestedCaretStopsForTest.Where(stop => stop.Text == text)
                .ToDictionary(stop => stop.Offset);
            stops[0].Point.X.Should().BeGreaterThan(stops[1].Point.X);
            stops[1].Point.X.Should().BeGreaterThan(stops[2].Point.X);
            stops[2].Point.X.Should().BeGreaterThan(stops[3].Point.X);
            view.PlaceNestedCaretForTest(stops[1].Point).Should().BeTrue();
            view.MoveCaretHorizontalForTest(1, extend: true);
            view.NestedCaretOffsetForTest.Should().Be(0);
            view.SelectedText.Should().Be("\u05d0");
            view.MoveCaretHorizontalForTest(-1);
            view.NestedCaretOffsetForTest.Should().Be(1);
            view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .Select(op => op.Text).Should().Contain(text);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Nested_mixed_direction_line_preserves_logical_text_for_pdf()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            const string text = "\u05d0\u05d1 ABC \u05d2\u05d3";
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell(text);
            inner.Rows[0].Cells[0].Paragraphs[0].Formatting = ParagraphFormatting.Default with { Rtl = true };
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .Select(op => op.Text).Should().Contain(text);
        });
        ran.Should().BeTrue();
    }
}
