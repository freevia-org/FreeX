using FreeP.App.Compositor;
using FreeP.Core.IO;

namespace FreeP.App.Compositor.Tests;

public sealed class ChartErrorBarStrokeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuthoredStrokeSurvivesPackageAndClone(bool hidden)
    {
        var chart = MakeChart(hidden);
        var presentation = new Presentation();
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 1, Name = "Error bars", Kind = SlideShapeKind.Chart,
            ExtentCxEmu = 5_000_000, ExtentCyEmu = 3_000_000, Chart = chart,
        });
        presentation.Slides.Add(slide);

        var original = chart.Series[0].ErrorBars!;
        var clone = original.Clone();
        clone.LineStyle.Should().NotBeSameAs(original.LineStyle);
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        stream.Position = 0;
        var style = PptxPackageReader.Read(stream).Slides[0].Shapes[0].Chart!.Series[0].ErrorBars!.LineStyle!;
        style.NoFill.Should().Be(hidden);
        style.Dash.Should().Be(OutlineDash.Dot);
        style.WidthPt.Should().Be(2.5);
        if (!hidden)
            style.Color!.Resolved.Should().Be(SrgbColor.FromRgb(0xC00000));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RendererProfileUsesAuthoredStrokeAndSuppressesNoFill(bool avalonia)
    {
        var profile = avalonia ? ChartRenderExecutionProfile.Avalonia : ChartRenderExecutionProfile.Wpf;
        var chart = MakeChart(false);
        var scene = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 480, 320));
        scene.ErrorBars.Should().HaveCount(2);
        foreach (var bar in scene.ErrorBars)
        {
            bar.Stroke.Color.Should().Be(SrgbColor.FromRgb(0xC00000));
            bar.Stroke.Thickness.Should().BeApproximately(10.0 / 3, 0.0001);
            bar.Stroke.Dash.Should().Be(OutlineDash.Dot);
        }
        var lines = ChartRenderCommandPlanner.Plan(scene, profile).OfType<ChartRenderCommand.Line>()
            .Where(line => line.Primitive.Stroke.Color == SrgbColor.FromRgb(0xC00000)).ToArray();
        lines.Should().HaveCount(8, "each bar has two stem segments and two caps");
        lines.Should().OnlyContain(line => line.Primitive.Stroke.Dash == OutlineDash.Dot);

        chart.Series[0].ErrorBars!.LineStyle!.NoFill = true;
        ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 480, 320)).ErrorBars.Should().BeEmpty();
        chart.Series[0].ErrorBars!.LineStyle = null;
        ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 480, 320)).ErrorBars
            .Should().HaveCount(2, "unformatted error bars retain the series fallback");
    }

    private static ChartShape MakeChart(bool hidden)
    {
        var chart = new ChartShape { ChartType = ChartType.Line };
        chart.Categories.AddRange(new[] { "A", "B" });
        var series = new ChartSeries
        {
            ErrorBars = new ChartErrorBars
            {
                Value = 1,
                LineStyle = new ChartLineStyle
                {
                    Color = hidden ? null : new ThemeAwareColor(SrgbColor.FromRgb(0xC00000)),
                    WidthPt = 2.5, Dash = OutlineDash.Dot, NoFill = hidden,
                },
            },
        };
        series.Values.AddRange(new double?[] { 10, 15 });
        chart.Series.Add(series);
        return chart;
    }
}
