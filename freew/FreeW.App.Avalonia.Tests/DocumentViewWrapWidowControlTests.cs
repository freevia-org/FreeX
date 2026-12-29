using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using SkiaSharp;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewWrapWidowControlTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(ImageWrapping.Square)]
    [InlineData(ImageWrapping.Tight)]
    [InlineData(ImageWrapping.Through)]
    public async Task Keep_lines_together_moves_wrapped_paragraphs_as_a_unit(ImageWrapping wrapping)
    {
        int[] guarded = [];
        var found = false;
        var ran = await HeadlessUiThread.Run(() =>
        {
            for (var filler = 1; filler < 18 && !found; filler++)
            for (var spacing = 0; spacing <= 18; spacing += 2)
            {
                var ordinary = LinesPerPage(filler, spacing, false, wrapping, repetitions: 1);
                if (ordinary.Length != 2 || ordinary.Sum() > 7) continue;
                var together = LinesPerPage(filler, spacing, false, wrapping, keepLines: true, repetitions: 1);
                if (together.Length != 1) continue;
                found = true;
                guarded = together;
                break;
            }
        });
        ran.Should().BeTrue();
        found.Should().BeTrue("a paragraph that fits on one page should move together around a floating object");
        guarded.Should().ContainSingle();
    }

    [Theory]
    [InlineData(ImageWrapping.Square)]
    [InlineData(ImageWrapping.Tight)]
    [InlineData(ImageWrapping.Through)]
    public async Task Default_widow_control_protects_wrapped_paragraphs_at_page_boundaries(ImageWrapping wrapping)
    {
        var foundUnguardedSingleton = false;
        int[] guardedLinesPerPage = [];
        var ran = await HeadlessUiThread.Run(() =>
        {
            for (var fillerCount = 1; fillerCount < 18 && !foundUnguardedSingleton; fillerCount++)
            for (var extraSpacing = 0; extraSpacing <= 18; extraSpacing += 2)
            {
                var unguarded = LinesPerPage(fillerCount, extraSpacing, widowControl: false, wrapping: wrapping);
                if (unguarded.Length < 2 || !unguarded.Any(lines => lines == 1))
                    continue;

                foundUnguardedSingleton = true;
                guardedLinesPerPage = LinesPerPage(fillerCount, extraSpacing, widowControl: true, wrapping: wrapping);
                break;
            }
        });

        ran.Should().BeTrue();
        foundUnguardedSingleton.Should().BeTrue("the fixture sweep must reach a page boundary with one unprotected line");
        guardedLinesPerPage.Should().OnlyContain(lines => lines >= 2,
            $"Word's default widow/orphan control must apply to {wrapping} floating-wrap lines");
    }

    private static int[] LinesPerPage(int fillerCount, int extraSpacing, bool widowControl, ImageWrapping wrapping,
        bool keepLines = false, int repetitions = 8)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Page.WidthPt = 360;
        document.Page.HeightPt = 216;
        document.Page.MarginLeftPt = document.Page.MarginRightPt = 36;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = 36;

        for (var index = 0; index < fillerCount; index++)
            document.Blocks.Add(new Paragraph($"Filler paragraph {index + 1}.")
            {
                Formatting = index == fillerCount - 1
                    ? ParagraphFormatting.Default with { SpaceAfterPt = extraSpacing, SpaceAfterIsSet = true }
                    : ParagraphFormatting.Default
            });

        using var bitmap = new SKBitmap(8, 8, SKColorType.Rgba8888, SKAlphaType.Premul);
        bitmap.Erase(new SKColor(0, 100, 230));
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 90);

        var paragraph = new Paragraph(string.Join(" ", Enumerable.Repeat(
            "Widow and orphan control keeps wrapped lines together across page boundaries.", repetitions)))
        {
            Formatting = ParagraphFormatting.Default with
            {
                WidowControl = widowControl,
                WidowControlIsSet = !widowControl,
                KeepLinesTogether = keepLines
            }
        };
        paragraph.Runs.Add(new Run(string.Empty, RunFormatting.Default)
        {
            Image = new InlineImage(encoded.ToArray(), 108, 108)
            {
                Wrapping = wrapping,
                WrapPolygon = wrapping == ImageWrapping.Through
                    ? new FloatingWrapPolygon(
                        [new(0, 0), new(21600, 0), new(21600, 21600), new(16200, 21600),
                         new(16200, 5400), new(5400, 5400), new(5400, 21600), new(0, 21600)], true)
                    : null,
                HorizontalAnchor = HorizontalAnchor.Column,
                VerticalAnchor = VerticalAnchor.Paragraph,
                HorizontalOffsetPt = 0,
                VerticalOffsetPt = 0
            }
        });
        document.Blocks.Add(paragraph);

        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(600, 4000));
        var ys = view.GetPlacedForBlock(fillerCount)
            .Where(item => item.W > 0 && !char.IsWhiteSpace(item.Ch) && item.Ch != '\0')
            .Select(item => item.Y)
            .Distinct()
            .OrderBy(y => y)
            .ToArray();
        var linesPerPage = new List<int>();
        var previousY = double.NaN;
        foreach (var y in ys)
        {
            if (linesPerPage.Count == 0 || y - previousY > 60)
                linesPerPage.Add(1);
            else
                linesPerPage[^1]++;
            previousY = y;
        }
        return [.. linesPerPage];
    }
}
