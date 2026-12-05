using System.Text.Json;
using Avalonia.Headless;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedMissingOffsetContractTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task MissingHintsRenderBeforeParentParagraphsAndFindEditsTheOriginalLeafWithoutAuthoringHints(int depth) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); var root = TableAt(360);
            var child = TableAt(240); var rootCell = root.Rows[0].Cells[0]; rootCell.Paragraphs.Clear();
            rootCell.Paragraphs.AddRange([P("OUTERBEFORE"), P("OUTERAFTER")]); rootCell.NestedTables.Add(child);
            var childCell = child.Rows[0].Cells[0]; childCell.Paragraphs.Clear();
            var target = P(depth == 1 ? "CHILDTOKEN" : "DEEPTOKEN"); target.BookmarkNames.Add("target_mark");
            var leaf = child; string[] expected;
            if (depth == 1) { childCell.Paragraphs.Add(target); expected = ["CHILDTOKEN", "OUTERBEFORE", "OUTERAFTER"]; }
            else
            {
                var deep = TableAt(160); childCell.Paragraphs.AddRange([P("CHILDBEFORE"), P("CHILDAFTER")]); childCell.NestedTables.Add(deep);
                deep.Rows[0].Cells[0].Paragraphs.Clear(); deep.Rows[0].Cells[0].Paragraphs.Add(target); leaf = deep;
                expected = ["DEEPTOKEN", "CHILDBEFORE", "CHILDAFTER", "OUTERBEFORE", "OUTERAFTER"];
            }
            document.Blocks.Add(root); var before = Snapshot(document); var text = target.PlainText;
            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            AssertNativeAndPdf(view, string.Concat(expected)); Snapshot(document).Should().Be(before);
            view.FindNext(text).Should().BeTrue(); view.SelectedText.Should().Be(text);
            view.TryGetDisplaySelectionProjection(out var source, out _).Should().BeTrue(); source.Should().BeSameAs(target);
            view.CaretTableCell()!.Value.Table.Should().BeSameAs(leaf);
            view.InsertText("EDITED"); target.PlainText.Should().Be("EDITED"); var after = Snapshot(document);
            rootCell.NestedTables[0].Should().BeSameAs(child); rootCell.NestedTableParagraphOffsets.Should().BeEmpty();
            childCell.NestedTableParagraphOffsets.Should().BeEmpty(); leaf.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(target);
            view.Undo(); Snapshot(document).Should().Be(before); view.SelectedText.Should().Be(text);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
            view.Redo(); Snapshot(document).Should().Be(after); view.CanRedo.Should().BeFalse();
            rootCell.NestedTableParagraphOffsets.Should().BeEmpty(); childCell.NestedTableParagraphOffsets.Should().BeEmpty();
        }, CancellationToken.None);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public Task AShortHintListUsesZeroForTheAbsentTailWithoutChangingRawOrderingMetadata(int authored) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); var root = TableAt(360);
            var cell = root.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([P("PARENTBEFORE"), P("PARENTAFTER")]);
            var first = TableAt(240); first.Rows[0].Cells[0].Paragraphs.Clear(); first.Rows[0].Cells[0].Paragraphs.Add(P("FIRSTCHILD"));
            var second = TableAt(240); var target = P("SECONDCHILD"); second.Rows[0].Cells[0].Paragraphs.Clear(); second.Rows[0].Cells[0].Paragraphs.Add(target);
            cell.NestedTables.AddRange([first, second]); cell.NestedTableParagraphOffsets.Add(authored); document.Blocks.Add(root);
            var before = Snapshot(document); using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            AssertNativeAndPdf(view, authored == 0 ? "FIRSTCHILDSECONDCHILDPARENTBEFOREPARENTAFTER" : "SECONDCHILDPARENTBEFOREFIRSTCHILDPARENTAFTER");
            Snapshot(document).Should().Be(before); view.FindNext("SECONDCHILD").Should().BeTrue();
            view.TryGetDisplaySelectionProjection(out var selected, out _).Should().BeTrue(); selected.Should().BeSameAs(target);
            view.InsertText("EDITED"); target.PlainText.Should().Be("EDITED"); cell.NestedTableParagraphOffsets.Should().Equal(authored);
            view.Undo(); Snapshot(document).Should().Be(before); view.SelectedText.Should().Be("SECONDCHILD");
            view.Redo(); target.PlainText.Should().Be("EDITED"); cell.NestedTableParagraphOffsets.Should().Equal(authored);
        }, CancellationToken.None);

    private static void AssertNativeAndPdf(FreeW.App.Avalonia.Editing.DocumentView view, string expected)
    {
        BodyTableGlyphPdfSaveTests.Capture(view.Render).Text.Should().Be(expected);
        using var output = new MemoryStream(); FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(output.ToArray()); pdf.NumberOfPages.Should().Be(1);
        string.Concat(pdf.GetPage(1).Letters.Select(letter => letter.Value)).Should().Be(expected);
    }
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
