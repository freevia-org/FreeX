using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.App.Avalonia;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class SparklineCellPanelZoomTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task LineSparkline_ZoomScalesInsetStrokesAndMarkers()
    {
        await Session.Dispatch(() =>
        {
            var model = new SparklineModel
            {
                Kind = SparklineKind.Line,
                ShowAxis = true,
                ShowMarkers = true,
                LineWeight = 1.5,
            };
            var normal = ArrangePanel([-2, 0, 3], model, 1);
            var zoomed = ArrangePanel([-2, 0, 3], model, 2);
            var normalLines = normal.Children.OfType<Line>().ToArray();
            var zoomedLines = zoomed.Children.OfType<Line>().ToArray();

            normalLines.Should().HaveCount(3, "the axis and two series segments are drawn");
            zoomedLines.Should().HaveCount(normalLines.Length);
            for (var i = 0; i < normalLines.Length; i++)
            {
                zoomedLines[i].StrokeThickness.Should().BeApproximately(normalLines[i].StrokeThickness * 2, 0.001);
                zoomedLines[i].StartPoint.X.Should().BeApproximately(normalLines[i].StartPoint.X * 2, 0.001);
                zoomedLines[i].StartPoint.Y.Should().BeApproximately(normalLines[i].StartPoint.Y * 2, 0.001);
                zoomedLines[i].EndPoint.X.Should().BeApproximately(normalLines[i].EndPoint.X * 2, 0.001);
                zoomedLines[i].EndPoint.Y.Should().BeApproximately(normalLines[i].EndPoint.Y * 2, 0.001);
            }
            normalLines[0].StartPoint.X.Should().BeGreaterThan(0, "the plot has a cell inset");
            normalLines[0].StrokeThickness.Should().BeApproximately(0.75, 0.001);
            normalLines[1].StrokeThickness.Should().BeApproximately(2, 0.001, "1.5 pt is 2 DIP");

            var normalMarkers = normal.Children.OfType<Ellipse>().ToArray();
            var zoomedMarkers = zoomed.Children.OfType<Ellipse>().ToArray();
            normalMarkers.Should().HaveCount(3);
            zoomedMarkers.Should().HaveCount(normalMarkers.Length);
            for (var i = 0; i < normalMarkers.Length; i++)
            {
                zoomedMarkers[i].Width.Should().BeApproximately(normalMarkers[i].Width * 2, 0.001);
                zoomedMarkers[i].Height.Should().BeApproximately(normalMarkers[i].Height * 2, 0.001);
                zoomedMarkers[i].Margin.Left.Should().BeApproximately(normalMarkers[i].Margin.Left * 2, 0.001);
                zoomedMarkers[i].Margin.Top.Should().BeApproximately(normalMarkers[i].Margin.Top * 2, 0.001);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ColumnSparkline_ZoomScalesBars()
    {
        await Session.Dispatch(() =>
        {
            var model = new SparklineModel { Kind = SparklineKind.Column, ShowAxis = true };
            var normal = ArrangePanel([-2, 0, 3], model, 1).Children.OfType<Rectangle>().ToArray();
            var zoomed = ArrangePanel([-2, 0, 3], model, 2).Children.OfType<Rectangle>().ToArray();
            normal.Should().NotBeEmpty();
            zoomed.Should().HaveCount(normal.Length);
            for (var i = 0; i < normal.Length; i++)
            {
                zoomed[i].Width.Should().BeApproximately(normal[i].Width * 2, 0.001);
                zoomed[i].Height.Should().BeApproximately(normal[i].Height * 2, 0.001);
                zoomed[i].Margin.Left.Should().BeApproximately(normal[i].Margin.Left * 2, 0.001);
                zoomed[i].Margin.Top.Should().BeApproximately(normal[i].Margin.Top * 2, 0.001);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SinglePoint_ZoomScalesDotAndPosition()
    {
        await Session.Dispatch(() =>
        {
            var model = new SparklineModel { Kind = SparklineKind.Line };
            var normal = ArrangePanel([4], model, 1).Children.OfType<Ellipse>().Single();
            var zoomed = ArrangePanel([4], model, 2).Children.OfType<Ellipse>().Single();
            zoomed.Width.Should().BeApproximately(normal.Width * 2, 0.001);
            zoomed.Height.Should().BeApproximately(normal.Height * 2, 0.001);
            zoomed.Margin.Left.Should().BeApproximately(normal.Margin.Left * 2, 0.001);
            zoomed.Margin.Top.Should().BeApproximately(normal.Margin.Top * 2, 0.001);
        }, CancellationToken.None);
    }

    private static SparklineCellPanel ArrangePanel(double[] values, SparklineModel model, double zoom)
    {
        var panel = new SparklineCellPanel(values, model, zoomFactor: zoom);
        var size = new Size(80 * zoom, 24 * zoom);
        panel.Measure(size);
        panel.Arrange(new Rect(size));
        return panel;
    }
}
