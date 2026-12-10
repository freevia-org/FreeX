using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class UnequalPageColumnWidowTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false, 56, 108d, 324d, 14)]
    [InlineData(false, true, 56, 108d, 324d, 14)]
    [InlineData(true, false, 56, 108d, 324d, 14)]
    [InlineData(true, true, 56, 108d, 324d, 14)]
    [InlineData(false, true, 45, 75d, 225d, 10)]
    [InlineData(true, true, 45, 75d, 225d, 10)]
    public Task WiderDestinationCannotLeaveOneWidowAfterRewrapping(bool shaped, bool widow, int count, double narrow, double wide, int capacity) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Page.HeightPt = 216; document.Page.MarginTopPt = document.Page.MarginBottomPt = 24;
        document.Page.ColumnCount = 2; document.Page.ColumnSpacingPt = 36; document.Page.ColumnWidthsPt = [narrow, wide];
        var format = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80", KerningMinSizePt = 1 };
        var paragraphFormat = ParagraphFormatting.Default with { LineRule = LineSpacingRule.Exact, LineHeightPt = 12,
            SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
            KeepWithNext = false, KeepLinesTogether = false, WidowControl = false, WidowControlIsSet = true };
        var filler = new Paragraph { Formatting = paragraphFormat };
        filler.Runs.Add(new Run(string.Join("\n", Enumerable.Repeat("X", 11)), format with { ColorHex = "#000000" }));
        var target = new Paragraph { Formatting = paragraphFormat with { WidowControl = widow }, MarkFormatting = shaped ? null : format };
        target.Runs.Add(new Run(new string('H', count), format));
        document.Blocks.Add(filler); document.Blocks.Add(target);
        document = DocumentEmbeddedFontTests.Reopen(document); target = (Paragraph)document.Blocks[1];
        using var view = Paint.Layout(document); view.ShowRuler = false;
        view.BodyUsesShapedLiteralText(target).Should().Be(shaped);
        var fillerPaint = Paint.Capture(view.Render, textColor: Colors.Black);
        var fillerGlyphs = Paint.PhysicalGlyphs(fillerPaint); fillerGlyphs.Should().HaveCount(11);
        (fillerGlyphs[^1].YDip - fillerGlyphs[0].YDip).Should().BeApproximately(10 * 16, .001);
        var paint = Paint.Capture(view.Render); var glyphs = Paint.PhysicalGlyphs(paint); glyphs.Should().HaveCount(count);
        ((int)Math.Floor(narrow * 4d / 3 / glyphs[0].AdvanceDip)).Should().Be(capacity,
            "the exact source font must establish four narrow lines of Hs and at most two wide lines");
        var left = fillerGlyphs[0].XDip;
        if (widow)
        {
            glyphs[0].XDip.Should().BeApproximately(left + (narrow + 36) * 4d / 3, .001);
            glyphs.GroupBy(glyph => glyph.YDip).Should().HaveCount(2);
            glyphs[0].YDip.Should().BeApproximately(fillerGlyphs[0].YDip, .001);
        }
        else
        {
            glyphs[0].XDip.Should().BeApproximately(left, .001);
            glyphs[0].YDip.Should().BeApproximately(fillerGlyphs[^1].YDip + 16, .001);
            glyphs.Count(glyph => glyph.XDip < left + narrow * 4d / 3).Should().Be(3 * capacity);
        }
        using var bytes = new MemoryStream(); FreeWAvaloniaPdfExport.Save(view, bytes).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(bytes.ToArray()); pdf.NumberOfPages.Should().Be(1);
        pdf.GetPage(1).Letters.Count(letter => letter.Value == "H").Should().Be(count);
        target.PlainText.Should().Be(new string('H', count)); target.Formatting.WidowControl.Should().Be(widow);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);
}
