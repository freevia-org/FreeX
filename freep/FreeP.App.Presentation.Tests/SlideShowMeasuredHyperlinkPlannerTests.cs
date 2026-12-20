using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class SlideShowMeasuredHyperlinkPlannerTests
{
    private static TextBaselineFragmentMeasure Measure(ResolvedRun run, string text, bool rtl) =>
        new(text.Length * (run.Bold ? 20 : 10), 9, 12);

    private static (TextBody Source, ResolvedTextLayout Layout, Hyperlink Link) Create(TextAlign align)
    {
        var link = new Hyperlink { Url = "https://example.com" };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run { Text = "aa " });
        paragraph.Runs.Add(new Run { Text = "bb", Bold = true, Hyperlink = link });
        paragraph.Runs.Add(new Run { Text = "cc" });
        var source = new TextBody();
        source.Paragraphs.Add(paragraph);
        var layout = new ResolvedTextLayout
        {
            InsetLeftDip = 0, InsetRightDip = 0, InsetTopDip = 0, InsetBottomDip = 0,
            Paragraphs = new[]
            {
                new ResolvedParagraph
                {
                    Align = align,
                    Runs = new[]
                    {
                        new ResolvedRun { Text = "aa " },
                        new ResolvedRun { Text = "bb", Bold = true },
                        new ResolvedRun { Text = "cc" }
                    }
                }
            }
        };
        return (source, layout, link);
    }

    [Fact]
    public void StyledRunUsesMeasuredEdgesAndDoesNotIncludeAdjacentText()
    {
        var (source, layout, link) = Create(TextAlign.Left);
        Hyperlink? Hit(double x) => SlideShowMeasuredHyperlinkPlanner.HitTest(
            source, layout, new LayoutRect(0, 0, 100, 50), new SlideShowPoint(x, 5), Measure);
        Hit(29.9).Should().BeNull();
        Hit(30).Should().BeSameAs(link);
        Hit(69.9).Should().BeSameAs(link);
        Hit(70).Should().BeNull();
    }

    [Fact]
    public void WrappedRunHitsOnlyOnItsVisualLine()
    {
        var (source, layout, link) = Create(TextAlign.Left);
        Hyperlink? Hit(double x, double y) => SlideShowMeasuredHyperlinkPlanner.HitTest(
            source, layout, new LayoutRect(0, 0, 60, 50), new SlideShowPoint(x, y), Measure);
        Hit(5, 5).Should().BeNull();
        Hit(5, 12).Should().BeSameAs(link);
        Hit(39.9, 23.9).Should().BeSameAs(link);
        Hit(40, 15).Should().BeNull();
        Hit(5, 24).Should().BeNull();
    }

    [Fact]
    public void JustifiedNonFinalLineUsesStretchedGaps()
    {
        var (source, layout, link) = Create(TextAlign.Justify);
        Hyperlink? Hit(double x) => SlideShowMeasuredHyperlinkPlanner.HitTest(
            source, layout, new LayoutRect(0, 0, 75, 50), new SlideShowPoint(x, 5), Measure);
        Hit(34.9).Should().BeNull();
        Hit(35).Should().BeSameAs(link);
        Hit(74.9).Should().BeSameAs(link);
        Hit(75).Should().BeNull();
    }

    [Fact]
    public void NoWrapClipsAtTextAreaAndHonorsMiddleAnchor()
    {
        var (source, original, link) = Create(TextAlign.Left);
        var layout = new ResolvedTextLayout
        {
            InsetLeftDip = 0, InsetRightDip = 0, InsetTopDip = 0, InsetBottomDip = 0,
            Anchor = VerticalAnchor.Middle, Wrap = false, Paragraphs = original.Paragraphs
        };
        Hyperlink? Hit(double x, double y) => SlideShowMeasuredHyperlinkPlanner.HitTest(
            source, layout, new LayoutRect(0, 0, 60, 50), new SlideShowPoint(x, y), Measure);
        Hit(45, 18).Should().BeNull();
        Hit(45, 19).Should().BeSameAs(link);
        Hit(59.9, 30.9).Should().BeSameAs(link);
        Hit(60, 25).Should().BeNull();
    }
}
