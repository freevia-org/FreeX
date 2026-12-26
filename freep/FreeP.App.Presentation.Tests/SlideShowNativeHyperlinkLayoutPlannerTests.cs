using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class SlideShowNativeHyperlinkLayoutPlannerTests
{
    [Fact]
    public void InversePointHandlesComposedRotationAndReflection()
    {
        var transform = ShapeTransformPlanner.PlanShapeTransform(
            new LayoutRect(10, 20, 100, 40), 35, true, false).Append(
            ShapeTransformPlanner.PlanShapeTransform(new LayoutRect(0, 0, 200, 150), 70, false, false));
        var local = new SlideShowPoint(27, 38);
        var screen = new SlideShowPoint(
            local.X * transform.M11 + local.Y * transform.M21 + transform.OffsetX,
            local.X * transform.M12 + local.Y * transform.M22 + transform.OffsetY);

        SlideShowNativeHyperlinkLayoutPlanner.TryInversePoint(transform, screen, out var actual).Should().BeTrue();
        actual.X.Should().BeApproximately(local.X, 1e-8);
        actual.Y.Should().BeApproximately(local.Y, 1e-8);
    }

    [Fact]
    public void SingularTransformCannotHit()
    {
        var transform = new ShapeAffineTransform(0, 0, 0, 1, 0, 0);
        SlideShowNativeHyperlinkLayoutPlanner.TryInversePoint(transform, new SlideShowPoint(1, 2), out _)
            .Should().BeFalse();
    }

    [Fact]
    public void NativeRangesUseColumnPlacementsAndLogicalRunOffsets()
    {
        var first = new Hyperlink { Url = "https://example.com/1" };
        var second = new Hyperlink { Url = "https://example.com/2" };
        var source = new TextBody();
        var p1 = new Paragraph();
        p1.Runs.Add(new Run { Text = "plain" });
        p1.Runs.Add(new Run { Text = "link", Hyperlink = first });
        var p2 = new Paragraph();
        p2.Runs.Add(new Run { Text = "link", Hyperlink = second });
        source.Paragraphs.Add(p1);
        source.Paragraphs.Add(p2);
        var text = new ResolvedTextLayout
        {
            InsetLeftDip = 0, InsetRightDip = 0, InsetTopDip = 0, InsetBottomDip = 0,
            ColumnCount = 2,
            Paragraphs = new[]
            {
                new ResolvedParagraph { Runs = new[] { new ResolvedRun { Text = "plain" }, new ResolvedRun { Text = "link" } } },
                new ResolvedParagraph { Runs = new[] { new ResolvedRun { Text = "link" } } }
            }
        };
        var ranges = SlideShowNativeHyperlinkLayoutPlanner.Plan<string>(
            source, text, new LayoutRect(0, 0, 200, 40),
            request => new(request.Paragraph.Runs[0].Text, 30),
            request => new(request.Paragraph.Runs[0].Text, 30),
            _ => 1,
            (_, _, start, length, _, _) => new[] { new LayoutRect(start, 0, length, 10) },
            (_, _, _, _, rect, _) => rect);
        ranges.Should().HaveCount(2);
        ranges[0].Link.Should().BeSameAs(first);
        ranges[0].X.Should().Be(5);
        ranges[1].Link.Should().BeSameAs(second);
        ranges[1].X.Should().BeGreaterThan(ranges[0].X);
    }

    [Fact]
    public void StackedLinksUseIndividualMeasuredGlyphPlacements()
    {
        var link = new Hyperlink { Url = "https://example.com" };
        var source = new TextBody();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run { Text = "A" });
        paragraph.Runs.Add(new Run { Text = "B\U0001F600", Hyperlink = link });
        source.Paragraphs.Add(paragraph);
        var text = new ResolvedTextLayout
        {
            InsetLeftDip = 0, InsetRightDip = 0, InsetTopDip = 0, InsetBottomDip = 0,
            VerticalType = TextVerticalType.EastAsianVertical,
            Paragraphs = new[]
            {
                new ResolvedParagraph
                {
                    Runs = new[]
                    {
                        new ResolvedRun { Text = "A", FontSizePt = 6 },
                        new ResolvedRun { Text = "B\U0001F600", FontSizePt = 6 }
                    }
                }
            }
        };
        var ranges = SlideShowNativeHyperlinkLayoutPlanner.PlanStacked(
            source, text, new LayoutRect(0, 0, 100, 100), (_, _) => new TextGlyphMeasure(4, 10));
        ranges.Should().HaveCount(2);
        ranges[0].Link.Should().BeSameAs(link);
        ranges[0].X.Should().Be(48);
        ranges[0].Y.Should().Be(10);
        ranges[1].Y.Should().Be(20);
    }

    [Theory]
    [InlineData("tab")]
    [InlineData("baseline")]
    [InlineData("effect")]
    public void SpecialRoutesDoNotExposePlainParagraphBounds(string route)
    {
        var link = new Hyperlink { Url = "https://example.com" };
        var source = new TextBody();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run { Text = "link", Hyperlink = link });
        source.Paragraphs.Add(paragraph);
        var run = route switch
        {
            "tab" => new ResolvedRun { Text = "a\tb" },
            "baseline" => new ResolvedRun { Text = "link", BaselineOffset = 30000 },
            _ => new ResolvedRun { Text = "link", TextGlow = new ResolvedRunGlow() }
        };
        var text = new ResolvedTextLayout
        {
            Paragraphs = new[] { new ResolvedParagraph { Runs = new[] { run } } }
        };
        var ranges = SlideShowNativeHyperlinkLayoutPlanner.Plan<string>(
            source, text, new LayoutRect(0, 0, 200, 100),
            _ => new("paragraph", 20), _ => new("column", 20), _ => 1,
            (_, _, _, _, _, _) => throw new InvalidOperationException("Plain ranges must not be queried"),
            (_, _, _, _, rect, _) => rect);
        ranges.Should().BeEmpty();
    }

    [Theory]
    [InlineData("tab")]
    [InlineData("baseline")]
    [InlineData("effect")]
    public void SupportedSpecialRoutesUseTheirOwnPlacements(string route)
    {
        var link = new Hyperlink { Url = "https://example.com" };
        var source = new TextBody();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run { Text = "a" });
        paragraph.Runs.Add(new Run { Text = "b", Hyperlink = link });
        source.Paragraphs.Add(paragraph);
        var text = new ResolvedTextLayout
        {
            InsetLeftDip = 0, InsetRightDip = 0, InsetTopDip = 0, InsetBottomDip = 0,
            WarpPreset = route == "effect" ? "textArchUp" : null,
            Paragraphs = new[]
            {
                new ResolvedParagraph
                {
                    Runs = new[]
                    {
                        new ResolvedRun { Text = route == "tab" ? "a\t" : "a" },
                        new ResolvedRun { Text = "b", BaselineOffset = route == "baseline" ? 30000 : null }
                    }
                }
            }
        };
        var ranges = SlideShowNativeHyperlinkLayoutPlanner.Plan<string>(
            source, text, new LayoutRect(0, 0, 200, 100),
            _ => new("paragraph", 20), _ => new("column", 20), _ => 1,
            (_, _, _, _, _, _) => throw new InvalidOperationException("Plain ranges must not be queried"),
            (_, _, _, _, rect, _) => rect,
            (run, value, scale, rtl, actualRoute, width) => new(value.Length * 10 * scale, 8 * scale, 10 * scale));
        ranges.Should().HaveCount(1);
        ranges[0].Link.Should().BeSameAs(link);
        if (route == "tab")
            ranges[0].X.Should().Be(96);
        else if (route == "baseline")
            ranges[0].Y.Should().BeLessThan(0);
        else
        {
            ranges[0].Y.Should().NotBe(0);
            var region = ranges[0];
            var center = new SlideShowPoint(region.X + region.Width / 2, region.Y + region.Height / 2);
            if (region.Transform is { } t)
                center = new SlideShowPoint(center.X * t.M11 + center.Y * t.M21 + t.OffsetX,
                    center.X * t.M12 + center.Y * t.M22 + t.OffsetY);
            region.Contains(center).Should().BeTrue();
        }
    }

    [Fact]
    public void WrappedEffectUsesEachNativeLineRegionWithTheSameWarp()
    {
        var link = new Hyperlink { Url = "https://example.com" };
        var source = new TextBody();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run { Text = "linked text", Hyperlink = link });
        source.Paragraphs.Add(paragraph);
        var text = new ResolvedTextLayout
        {
            InsetLeftDip = 0, InsetRightDip = 0, InsetTopDip = 0, InsetBottomDip = 0,
            WarpPreset = "textArchUp",
            Paragraphs = new[] { new ResolvedParagraph { Runs = new[] { new ResolvedRun { Text = "linked text" } } } }
        };
        var ranges = SlideShowNativeHyperlinkLayoutPlanner.Plan<string>(
            source, text, new LayoutRect(0, 0, 200, 100),
            _ => new("paragraph", 20), _ => new("column", 20), _ => 1,
            (_, _, _, _, _, _) => throw new InvalidOperationException("Plain ranges must not be queried"),
            (_, _, _, _, rect, _) => rect,
            (_, _, _, _, _, width) => new(20, 8, width > 0 ? 25 : 10),
            (_, _, _) => new[] { new LayoutRect(0, 0, 20, 10), new LayoutRect(0, 15, 12, 10) });
        ranges.Should().HaveCount(2);
        ranges[0].Link.Should().BeSameAs(link);
        ranges[0].Transform.Should().Be(ranges[1].Transform);
        var transform = ranges[0].Transform ?? ShapeAffineTransform.Identity;
        SlideShowPoint Map(double x, double y) => new(
            x * transform.M11 + y * transform.M21 + transform.OffsetX,
            x * transform.M12 + y * transform.M22 + transform.OffsetY);
        ranges[0].Contains(Map(ranges[0].X + 5, ranges[0].Y + 5)).Should().BeTrue();
        ranges[1].Contains(Map(ranges[1].X + 5, ranges[1].Y + 5)).Should().BeTrue();
        var gap = Map(ranges[0].X + 5, ranges[0].Y + 12);
        ranges.Any(r => r.Contains(gap)).Should().BeFalse();
    }
}
