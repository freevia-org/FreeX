using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class NoteTableLayoutPlannerTests
{
    [Theory]
    [InlineData(TableCellVerticalAlignment.Top, 0)]
    [InlineData(TableCellVerticalAlignment.Center, 29)]
    [InlineData(TableCellVerticalAlignment.Bottom, 58)]
    public void ContentOffsetUsesFullRowHeightAndAsymmetricPadding(TableCellVerticalAlignment alignment, double expected)
    {
        var table = Table.Create(1, 1);
        table.Rows[0].HeightPt = 60;
        var cell = table.Rows[0].Cells[0];
        cell.Margins = new TableCellMargins(3, 0, 6, 0);
        cell.VerticalAlignment = alignment;

        var box = NoteTableLayoutPlanner.Build(table, 200, (_, _) => 10).Cells.Single();

        NoteTableLayoutPlanner.ResolveContentOffset(table, box).Should().Be(expected);
    }

    [Fact]
    public void BuildUsesCellMarginsBeforeTableDefaultsForMeasurementAndHeight()
    {
        var table = Table.Create(1, 2);
        table.DefaultCellMargins = new TableCellMargins(3, 0, 6, 3);
        table.Rows[0].Cells[0].Margins = new TableCellMargins(6, 1.5, 9, 0);
        var widths = new List<double>();

        var layout = NoteTableLayoutPlanner.Build(table, 200, (_, width) =>
        {
            widths.Add(width);
            return 10;
        });

        widths.Should().Equal(98, 96);
        layout.Height.Should().Be(30);
        NoteTableLayoutPlanner.ResolvePadding(table, table.Rows[0].Cells[0])
            .Should().Be(new NoteTableCellPadding(2, 8, 0, 12));
    }
}
