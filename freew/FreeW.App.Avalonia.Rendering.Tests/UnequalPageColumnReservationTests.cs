using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.Core.Model;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class UnequalPageColumnReservationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OnlyTheCompletedLineCanReserveHeightBeforeAColumnTransition(bool leadingBreak) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Page.HeightPt = 216; document.Page.MarginTopPt = document.Page.MarginBottomPt = 24;
        document.Page.ColumnCount = 2; document.Page.ColumnSpacingPt = 36; document.Page.ColumnWidthsPt = [108d, 324d];
        var format = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" };
        var paragraphFormat = ParagraphFormatting.Default with { LineRule = LineSpacingRule.Exact, LineHeightPt = 12,
            SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
            KeepWithNext = false, KeepLinesTogether = false, WidowControl = false, WidowControlIsSet = true };
        var fillerLines = leadingBreak ? 13 : 12;
        var filler = new Paragraph { Formatting = paragraphFormat };
        filler.Runs.Add(new Run(string.Join("\n", Enumerable.Repeat("X", fillerLines)), format with { ColorHex = "#000000" }));
        var target = new Paragraph { Formatting = paragraphFormat with { LineRule = LineSpacingRule.Multiple,
            LineSpacing = 1, LineSpacingIsSet = true }, MarkFormatting = format };
        if (leadingBreak) target.Runs.Add(DocumentOps.CreateColumnBreak().Runs.Single());
        target.Runs.Add(new Run(new string('H', 14), format));
        if (!leadingBreak) target.Runs.Add(new Run("X", format with { FontSizePt = 36, ColorHex = "#2255AA" }));
        document.Blocks.Add(filler); document.Blocks.Add(target);
        document = DocumentEmbeddedFontTests.Reopen(document); target = (Paragraph)document.Blocks[1];
        using var view = Paint.Layout(document); view.ShowRuler = false;
        view.BodyUsesShapedLiteralText(target).Should().BeFalse();
        var fillerGlyphs = Paint.PhysicalGlyphs(Paint.Capture(view.Render, textColor: Colors.Black));
        fillerGlyphs.Should().HaveCount(fillerLines);
        (fillerGlyphs[^1].YDip - fillerGlyphs[0].YDip).Should().BeApproximately((fillerLines - 1) * 16, .001);
        var paint = Paint.Capture(view.Render); var glyphs = Paint.PhysicalGlyphs(paint); glyphs.Should().HaveCount(14);
        var left = fillerGlyphs[0].XDip;
        if (leadingBreak)
        {
            glyphs[0].XDip.Should().BeApproximately(left + (108 + 36) * 4d / 3, .001);
            glyphs[0].YDip.Should().BeLessThan(100, "one explicit break must not first reserve a nonexistent line and skip a page");
        }
        else
        {
            glyphs[0].XDip.Should().BeApproximately(left, .001,
                "the completed small-font line fits before the tall glyph that wraps to the next band");
            var tall = Paint.PhysicalGlyphs(Paint.Capture(view.Render, textColor: Color.Parse("#2255AA")));
            tall.Should().ContainSingle(); tall[0].XDip.Should().BeApproximately(left + (108 + 36) * 4d / 3, .001);
        }
        view.BuildPdfContent().Pages.Should().ContainSingle();
        target.PlainText.Should().Be(new string('H', 14) + (leadingBreak ? "" : "X"));
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);
}
