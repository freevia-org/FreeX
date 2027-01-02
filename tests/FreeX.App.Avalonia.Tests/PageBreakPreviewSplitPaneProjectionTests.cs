using Avalonia;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class PageBreakPreviewSplitPaneProjectionTests
{
    [Fact]
    public void SplitPanes_UseIndependentScrollPositionsAndLocalCoordinates()
    {
        var viewport = new ViewportModel([], [new RowMetric(20, 20, 0), new RowMetric(21, 20, 20)],
            [new ColMetric(12, 40, 0), new ColMetric(13, 40, 40)], null, [],
            new SplitPaneState(2, 2,
                [new RowMetric(1, 20, 0), new RowMetric(2, 20, 20)],
                [new ColMetric(1, 40, 0), new ColMetric(2, 40, 40)], [],
                [new ColMetric(7, 40, 0), new ColMetric(8, 40, 40)],
                [new RowMetric(10, 20, 0), new RowMetric(11, 20, 20)]));

        var panes = PageBreakPreviewSplitPaneProjection.Create(viewport, 1, 40, 20, 160, 80);

        panes.Should().HaveCount(4);
        var topRight = panes.Single(pane => pane.Contains(100, 10));
        topRight.Viewport.RowMetrics.Select(row => row.Row).Should().Equal(1u, 2u);
        topRight.Viewport.ColMetrics.Select(col => col.Col).Should().Equal(7u, 8u);
        topRight.Left.Should().Be(80);
        var bottomLeft = panes.Single(pane => pane.Contains(10, 50));
        bottomLeft.Viewport.RowMetrics.Select(row => row.Row).Should().Equal(10u, 11u);
        var bottomRight = panes.Single(pane => pane.Contains(100, 50));
        bottomRight.Viewport.RowMetrics[0].TopOffset.Should().Be(0);
        bottomRight.Viewport.ColMetrics[0].LeftOffset.Should().Be(0);
        MainWindow.HitTestPageBreakLinePointer(bottomRight.Viewport, [21], [13],
            new Point(40, 20), 0, 0, bottomRight.Width, bottomRight.Height)
            .Should().Be((FreeX.App.Presentation.PageLayout.PageBreakAxis.Row, 21u));
        MainWindow.CalculatePageBreakLineDragTarget(bottomRight.Viewport,
            FreeX.App.Presentation.PageLayout.PageBreakAxis.Column, new Point(39, 10),
            0, 0, bottomRight.Width, bottomRight.Height).Should().Be(13u);
    }

    [Fact]
    public void UnsplitViewport_DoesNotProducePanes()
    {
        var viewport = new ViewportModel([], [new RowMetric(1, 20, 0)], [new ColMetric(1, 40, 0)], null, []);
        PageBreakPreviewSplitPaneProjection.Create(viewport, 1, 40, 20, 40, 20).Should().BeEmpty();
    }
}
