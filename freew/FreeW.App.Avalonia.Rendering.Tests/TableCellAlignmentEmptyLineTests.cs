using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Free.Shared.Pdf;
using FreeW.Core.Model;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;
using TextAlignment = FreeW.Core.Model.TextAlignment;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class TableCellAlignmentEmptyLineTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, TextAlignment.Center)]
    [InlineData(false, TextAlignment.Right)]
    [InlineData(true, TextAlignment.Center)]
    [InlineData(true, TextAlignment.Right)]
    public Task TerminalHardBreakKeepsAlignedEmptyLineCaret(bool nested, TextAlignment alignment) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 180;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(180);
        table.DefaultCellMargins = new TableCellMargins(3, 7, 5, 11);
        table.Formatting = new TableFormatting { Borders = false, HeaderRow = false, BandedRows = false };
        var paragraph = table.Rows[0].Cells[0].Paragraphs.Single();
        paragraph.Runs.Clear(); paragraph.Runs.Add(new Run("HH\n", DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" }));
        paragraph.Formatting = paragraph.Formatting with { Alignment = alignment, AlignmentIsSet = true };
        table.Rows[0].Cells[0].ShadingColorHex = "#AACCAA";
        if (nested)
        {
            var outer = Table.Create(1, 1); outer.AutoFit = AutoFitMode.Fixed; outer.PreferredWidthPt = 260;
            outer.ColumnWidthsPt.Clear(); outer.ColumnWidthsPt.Add(260);
            outer.Formatting = new TableFormatting { Borders = false, HeaderRow = false, BandedRows = false };
            outer.Rows[0].Cells[0].NestedTables.Add(table); document.Blocks.Add(outer);
        }
        else document.Blocks.Add(table);
        using var view = Paint.Layout(document); view.ShowRuler = false;
        var window = new Window { Width = 816, Height = 1200, Content = view };
        try
        {
            window.Show(); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
            view.Focus().Should().BeTrue();
            var paint = Paint.Capture(view.Render); paint.Text.Should().Be("HH"); paint.Paper.Should().NotBeNull();
            var fill = view.BuildPdfContent().Pages.Single().Ops.SelectMany(Flat).OfType<PdfFillRect>()
                .Single(rect => rect.Color.R == 0xAA && rect.Color.G == 0xCC && rect.Color.B == 0xAA);
            var margins = table.DefaultCellMargins!;
            var expectedX = paint.Paper!.Value.X + (fill.X + margins.LeftPt
                + (fill.Width - margins.LeftPt - margins.RightPt) * (alignment == TextAlignment.Center ? .5 : 1)) * 4 / 3;
            view.FindNext("HH").Should().BeTrue(); view.SelectedText.Should().Be("HH");
            void Right() => view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right });
            Right(); Right();
            view.SelectedText.Should().BeEmpty();
            view.CaretLeft.Should().BeApproximately(expectedX, .001);
            view.CaretTop.Should().BeGreaterThan(Paint.PhysicalGlyphs(paint)[0].YDip);
            paragraph.PlainText.Should().Be("HH\n");
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }
        finally { window.Close(); }
    }, CancellationToken.None);
    private static IEnumerable<PdfDrawOp> Flat(PdfDrawOp op) => op switch
    {
        PdfClipGroup clip => clip.Ops.SelectMany(Flat),
        PdfOpacityGroup opacity => opacity.Ops.SelectMany(Flat),
        PdfRotationGroup rotation => rotation.Ops.SelectMany(Flat),
        _ => [op],
    };
}
