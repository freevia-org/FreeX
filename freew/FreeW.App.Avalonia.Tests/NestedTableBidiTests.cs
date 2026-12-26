using Avalonia;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NestedTableBidiTests
{
    [Fact]
    public async Task Arrow_keys_follow_visual_order_in_nested_rtl_text()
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
            var start = view.NestedCaretStopsForTest.Single(stop => stop.Text == text && stop.Offset == 1);
            Assert.True(view.PlaceNestedCaretForTest(start.Point));
            view.SimulateKeyForTest(global::Avalonia.Input.Key.Right, shift: true);
            Assert.Equal(0, view.NestedCaretOffsetForTest);
            Assert.Equal("\u05d0", view.SelectedText);
            view.SimulateKeyForTest(global::Avalonia.Input.Key.Left);
            Assert.Equal(1, view.NestedCaretOffsetForTest);
            view.SimulateKeyForTest(global::Avalonia.Input.Key.Left, shift: true);
            Assert.Equal(2, view.NestedCaretOffsetForTest);
            view.SimulateKeyForTest(global::Avalonia.Input.Key.Right);
            Assert.Equal(1, view.NestedCaretOffsetForTest);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Nested_bidi_links_and_revisions_keep_shaping_and_export_visibility()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            const string text = "\u05d0\u05d1 ABC X \u05d2\u05d3";
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Formatting = ParagraphFormatting.Default with { Rtl = true };
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("\u05d0\u05d1 "));
            paragraph.Runs.Add(new Run("ABC") {
                Formatting = RunFormatting.Default with { Bold = true },
                HyperlinkUrl = "https://example.test/", CommentId = 7
            });
            paragraph.Runs.Add(new Run(" X") { Revision = RevisionKind.Deleted, RevisionAuthor = "Bob" });
            paragraph.Runs.Add(new Run(" \u05d2\u05d3"));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.ApplyDisplayForReview(ReviewDisplayMode.NoMarkup);
            view.Measure(new Size(816, 2000));

            var stops = view.NestedCaretStopsForTest.Where(stop => stop.Text == text)
                .ToDictionary(stop => stop.Offset);
            stops[0].Point.X.Should().BeGreaterThan(stops[1].Point.X);
            stops[3].Point.X.Should().BeLessThan(stops[4].Point.X);
            var pages = view.BuildPdfContent().Pages;
            var ops = pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            ops.Should().Contain(op => op.Text == "ABC" && op.Face == PdfFontFace.Bold && op.Glyphs != null);
            string.Concat(ops.Select(op => op.Text)).Should().NotContain("X");
            pages.SelectMany(page => page.LinkOverlays ?? [])
                .Should().Contain(link => link.Uri == "https://example.test/");
        });
        ran.Should().BeTrue();
    }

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
            var pdfText = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .Select(op => op.Text);
            string.Concat(pdfText).Should().Contain(text);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Nested_bidi_preserves_character_formatting_in_pdf()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var cell = new TableCell("");
            var paragraph = cell.Paragraphs[0];
            paragraph.Formatting = ParagraphFormatting.Default with { Rtl = true };
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("\u05d0\u05d1 "));
            paragraph.Runs.Add(new Run("ABC") { Formatting = RunFormatting.Default with { Bold = true } });
            paragraph.Runs.Add(new Run(" \u05d2\u05d3"));
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = cell;
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));

            var ops = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            ops.Should().Contain(op => op.Text == "ABC" && op.Face == PdfFontFace.Bold && op.Glyphs != null);
            var stops = view.NestedCaretStopsForTest.Where(stop => stop.Text == "\u05d0\u05d1 ABC \u05d2\u05d3")
                .ToDictionary(stop => stop.Offset);
            stops[0].Point.X.Should().BeGreaterThan(stops[1].Point.X);
            stops[3].Point.X.Should().BeLessThan(stops[4].Point.X);
        });
        ran.Should().BeTrue();
    }
}
