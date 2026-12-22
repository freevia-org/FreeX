using FluentAssertions;
using FreeX.App.Presentation.FormulaAuditing;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class FormulaTraceSplitOverlapTests
{
    [Fact]
    public void TraceAndMarker_UseScrollableOccurrenceAfterOverlappingBands()
    {
        var sheet = SheetId.New();
        var other = SheetId.New();
        RowMetric[] rows = [new(1, 20, 0), new(2, 20, 20), new(3, 20, 40)];
        ColMetric[] columns = [new(1, 40, 0), new(2, 40, 40), new(3, 40, 80)];
        var viewport = new ViewportModel([], rows, columns, SplitPanes: new SplitPaneState(
            3, 3, rows[..2], columns[..2]));
        var projected = MainWindow.ProjectFormulaTraceViewport(viewport);
        var projection = MainWindow.CreateFormulaTraceProjection(viewport, false, 1) with
        {
            MinimumColumnWidth = 0,
            MinimumRowHeight = 0
        };
        projection.PreferLastMetricOccurrence.Should().BeTrue();
        var from = new CellAddress(sheet, 3, 2);
        var to = new CellAddress(sheet, 3, 3);
        var remote = new CellAddress(other, 3, 3);
        var arrows = new[] { new FormulaTraceArrow(from, to), new FormulaTraceArrow(to, remote) };

        var layouts = FormulaTraceOverlayPlanner.CalculateLayouts(
            projected, arrows, sheet, projection, FormulaTraceOverlayProfiles.Avalonia);
        layouts[0].Start.Should().Be(new LayoutPoint(140, 90));
        layouts[0].End.Should().Be(new LayoutPoint(180, 90));
        layouts[1].Kind.Should().Be(FormulaTraceArrowLayoutKind.CrossSheetMarker);
        layouts[1].Start.Should().Be(new LayoutPoint(180, 90));
        FormulaTraceOverlayPlanner.HitTestMarker(
            projected, arrows, sheet, projection, FormulaTraceOverlayProfiles.Avalonia, new LayoutPoint(180, 90))
            .Should().Be(remote);
    }
}
