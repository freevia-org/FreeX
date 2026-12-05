using System.Text.Json;
using Avalonia.Headless;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyIndependentOffsetHintEquivalenceTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public Task ExplicitAndMissingZeroHintsHaveTheSameNativePdfFindAndOriginalOwnerHistory(bool explicitZero, int targetIndex) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); var root = TableAt(360);
            var parent = root.Rows[0].Cells[0]; var beforeParagraph = P("PARENTBEFORE"); var afterParagraph = P("PARENTAFTER");
            parent.Paragraphs.Clear(); parent.Paragraphs.AddRange([beforeParagraph, afterParagraph]);
            var first = TableAt(240); var firstSource = P("FIRSTCHILD"); firstSource.BookmarkNames.Add("first_mark");
            var second = TableAt(240); var secondSource = P("SECONDCHILD"); secondSource.BookmarkNames.Add("second_mark");
            first.Rows[0].Cells[0].Paragraphs.Clear(); first.Rows[0].Cells[0].Paragraphs.Add(firstSource);
            second.Rows[0].Cells[0].Paragraphs.Clear(); second.Rows[0].Cells[0].Paragraphs.Add(secondSource);
            parent.NestedTables.AddRange([first, second]); var hints = explicitZero ? new[] { 1, 0 } : new[] { 1 };
            parent.NestedTableParagraphOffsets.AddRange(hints); document.Blocks.Add(root);
            var source = targetIndex == 0 ? firstSource : secondSource; var leaf = targetIndex == 0 ? first : second;
            var text = targetIndex == 0 ? "FIRSTCHILD" : "SECONDCHILD";
            var other = targetIndex == 0 ? secondSource : firstSource; var otherBefore = JsonSerializer.Serialize(other);
            var before = Snapshot(document); var rawFormat = source.Runs[0].Formatting;
            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            // Every offset is a count of preceding direct paragraphs, independently of sibling
            // hint order. A missing second hint and an authored zero describe the same placement.
            const string expected = "SECONDCHILDPARENTBEFOREFIRSTCHILDPARENTAFTER";
            BodyTableGlyphPdfSaveTests.Capture(view.Render).Text.Should().Be(expected);
            using var output = new MemoryStream(); FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            using var pdf = PdfDocument.Open(output.ToArray()); pdf.NumberOfPages.Should().Be(1);
            string.Concat(pdf.GetPage(1).Letters.Select(letter => letter.Value)).Should().Be(expected);
            Snapshot(document).Should().Be(before); parent.NestedTableParagraphOffsets.Should().Equal(hints);
            view.FindNext(text).Should().BeTrue(); view.SelectedText.Should().Be(text);
            view.TryGetDisplaySelectionProjection(out var selected, out var selection).Should().BeTrue();
            selected.Should().BeSameAs(source); selection.SelectedText.Should().Be(text);
            view.CaretTableCell()!.Value.Table.Should().BeSameAs(leaf);
            view.InsertText("EDITED"); source.PlainText.Should().Be("EDITED"); var after = Snapshot(document);
            source.Runs.Should().OnlyContain(run => run.Formatting == rawFormat);
            JsonSerializer.Serialize(other).Should().Be(otherBefore);
            root.Rows[0].Cells[0].Should().BeSameAs(parent); parent.NestedTables.Should().Equal(first, second);
            leaf.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(source);
            parent.Paragraphs.Should().Equal(beforeParagraph, afterParagraph); parent.NestedTableParagraphOffsets.Should().Equal(hints);
            view.Undo(); Snapshot(document).Should().Be(before); view.SelectedText.Should().Be(text);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
            view.Redo(); Snapshot(document).Should().Be(after); view.CanRedo.Should().BeFalse();
            parent.NestedTableParagraphOffsets.Should().Equal(hints);
        }, CancellationToken.None);

    private static Paragraph P(string text) => new()
    {
        Runs = { new Run(text, DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" }) },
        Formatting = new() { LineRule = LineSpacingRule.Exact, LineHeightPt = 18, LineSpacingIsSet = true,
            SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true }
    };
    private static Table TableAt(double width)
    {
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = width;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(width); table.DefaultCellMargins = new(4, 4, 4, 4); return table;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
