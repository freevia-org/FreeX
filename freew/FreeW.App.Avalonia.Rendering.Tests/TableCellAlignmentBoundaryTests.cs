using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.Core.Model;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using TextAlignment = FreeW.Core.Model.TextAlignment;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class TableCellAlignmentBoundaryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task CellWithoutPhysicalParagraphStillUsesItsNonMutatingLayoutFallback() => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        document.Blocks.Add(table);
        using var view = Paint.Layout(document); view.ShowRuler = false;
        var drawing = new DrawingGroup(); using (var context = drawing.Open()) view.Render(context);
        view.BuildPdfContent().Pages.Should().NotBeEmpty();
        cell.Paragraphs.Should().BeEmpty(); document.Blocks.Single().Should().BeSameAs(table);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);

    [Theory]
    [InlineData("preserved-numbering")]
    [InlineData("run-direction")]
    public Task ExistingExcludedParagraphLayoutsKeepTheirPriorOriginAndSource(string boundary) => Session.Dispatch(() =>
    {
        var (document, paragraph) = Paint.Document("HHHH");
        var table = (Table)document.Blocks[0]; var cell = table.Rows[0].Cells[0];
        cell.ShadingColorHex = "#AACCAA";
        paragraph.Formatting = paragraph.Formatting with { Alignment = TextAlignment.Right, AlignmentIsSet = true };
        if (boundary == "preserved-numbering") paragraph.PreservedNumbering = new PreservedNumbering(3, 0);
        else paragraph.Runs[0].Formatting = paragraph.Runs[0].Formatting with { Rtl = true };
        var before = JsonSerializer.Serialize(table);
        using var view = Paint.Layout(document); view.ShowRuler = false;
        var paint = Paint.Capture(view.Render); paint.Text.Should().Be("HHHH"); paint.Paper.Should().NotBeNull();
        var fill = view.BuildPdfContent().Pages.Single().Ops.SelectMany(Flat).OfType<PdfFillRect>()
            .Single(rect => rect.Color.R == 0xAA && rect.Color.G == 0xCC && rect.Color.B == 0xAA);
        var margins = cell.Margins ?? table.DefaultCellMargins ?? TableCellMargins.Default;
        Paint.PhysicalGlyphs(paint)[0].XDip.Should().BeApproximately(
            paint.Paper!.Value.X + (fill.X + margins.LeftPt) * 4 / 3, .001,
            "this positional slice must not change the existing list/direction layouts");
        JsonSerializer.Serialize(table).Should().Be(before);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);
    private static IEnumerable<PdfDrawOp> Flat(PdfDrawOp op) => op switch
    {
        PdfClipGroup clip => clip.Ops.SelectMany(Flat),
        PdfOpacityGroup opacity => opacity.Ops.SelectMany(Flat),
        PdfRotationGroup rotation => rotation.Ops.SelectMany(Flat),
        _ => [op],
    };
}
