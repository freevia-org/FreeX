using FluentAssertions;
using FreeX.App.Presentation.QuickAnalysis;
using FreeX.Core.Model;
using System;
using System.Diagnostics;
using System.Linq;

namespace FreeX.App.Host.Tests;

public sealed class QuickAnalysisMenuPlacementPlannerTests
{
    [Fact]
    public void BuildAnchor_PlacesMenuAtVisibleSelectionBottomRight()
    {
        var sheetId = SheetId.New();
        var selection = new GridRange(new CellAddress(sheetId, 2, 2), new CellAddress(sheetId, 4, 4));
        var viewport = new ViewportModel(
            [],
            [
                new RowMetric(1, 20, 0),
                new RowMetric(2, 20, 20),
                new RowMetric(3, 20, 40),
                new RowMetric(4, 20, 60)
            ],
            [
                new ColMetric(1, 80, 0),
                new ColMetric(2, 80, 80),
                new ColMetric(3, 80, 160),
                new ColMetric(4, 80, 240)
            ]);

        var anchor = QuickAnalysisMenuPlacementPlanner.BuildAnchor(
            selection,
            viewport,
            rowHeaderWidth: 44,
            columnHeaderHeight: 24);

        anchor.Should().Be(new QuickAnalysisMenuAnchor(368, 108));
    }

    [Fact]
    public void BuildAnchor_UsesVisibleSelectionEdgeWhenRangeExtendsOffscreen()
    {
        var sheetId = SheetId.New();
        var selection = new GridRange(new CellAddress(sheetId, 2, 2), new CellAddress(sheetId, 20, 20));
        var viewport = new ViewportModel(
            [],
            [
                new RowMetric(2, 20, 20),
                new RowMetric(3, 20, 40),
                new RowMetric(4, 20, 60)
            ],
            [
                new ColMetric(2, 80, 80),
                new ColMetric(3, 80, 160)
            ]);

        var anchor = QuickAnalysisMenuPlacementPlanner.BuildAnchor(
            selection,
            viewport,
            rowHeaderWidth: 44,
            columnHeaderHeight: 24);

        anchor.Should().Be(new QuickAnalysisMenuAnchor(288, 108));
    }

    [Fact]
    public void BuildAnchor_ScansTheMetricsInDisplayOrderWithoutLinq()
    {
        // Split panes repeat addresses and can show a higher-numbered pinned band before the
        // scrollable band, so the metrics are in display order, not address order, and a binary
        // search by address could find the wrong band (8e677703f6). The anchor walks back from the
        // last metric shown, with no LINQ sorting or filtering.
        var source = DialogSourceTestSupport.ReadPresentationSources("QuickAnalysis", "QuickAnalysisMenuPlacementPlanner.cs");

        var method = source[
            source.IndexOf("public static QuickAnalysisMenuAnchor BuildAnchor", StringComparison.Ordinal)..];
        method.Should().NotContain(".Where(");
        method.Should().NotContain(".OrderByDescending(");
        method.Should().NotContain("while (low <= high)");
        source.Should().Contain("private static RowMetric? FindLastVisibleRowInSelection");
        source.Should().Contain("private static ColMetric? FindLastVisibleColumnInSelection");
        source.Should().Contain("for (var i = metrics.Count - 1; i >= 0; i--)");
    }

    [BenchmarkFact]
    public void Benchmark_BuildAnchor_WithLargeViewportMetricLists()
    {
        var sheetId = SheetId.New();
        var rows = Enumerable.Range(1, 20_000)
            .Select(index => new RowMetric((uint)index, 20, (index - 1) * 20))
            .ToArray();
        var columns = Enumerable.Range(1, 4_000)
            .Select(index => new ColMetric((uint)index, 80, (index - 1) * 80))
            .ToArray();
        var viewport = new ViewportModel([], rows, columns);
        var selection = new GridRange(new CellAddress(sheetId, 250, 100), new CellAddress(sheetId, 260, 110));

        var sw = Stopwatch.StartNew();
        QuickAnalysisMenuAnchor anchor = default;
        for (var i = 0; i < 2_000; i++)
        {
            anchor = QuickAnalysisMenuPlacementPlanner.BuildAnchor(
                selection,
                viewport,
                rowHeaderWidth: 44,
                columnHeaderHeight: 24);
        }

        sw.Stop();
        Console.WriteLine($"Quick Analysis anchor large metric scan: {sw.ElapsedMilliseconds}ms for 2000 runs");
        anchor.Should().Be(new QuickAnalysisMenuAnchor(8848, 5228));
        sw.ElapsedMilliseconds.Should().BeLessThan(500);
    }
}
