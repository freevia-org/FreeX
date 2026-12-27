using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class ChartFirstSeriesLayoutRoundTripTests
{
    [Fact]
    public void LayoutCommand_FirstSeriesLineAndSecondaryAxis_SurviveXlsxRoundTrip()
    {
        var workbook = new Workbook("Chart layout");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Line"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Columns"));
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Item {row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row * 10));
        }

        var chart = new ChartModel
        {
            Type = ChartType.Column,
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3))
        };
        sheet.Charts.Add(chart);
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions(
            UseComboLineForSecondarySeries: true,
            ComboLineSeriesIndexes: [0],
            ShowSecondaryAxis: true,
            SecondaryAxisSeriesIndexes: [0]));
        var result = command.Apply(new TestCommandContext(workbook));
        result.Success.Should().BeTrue(result.ErrorMessage);

        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).GetSheetAt(0).Charts.Should().ContainSingle().Subject;
        loaded.UseComboLineForSecondarySeries.Should().BeTrue();
        loaded.ComboLineSeriesIndexes.Should().Equal(0);
        loaded.ShowSecondaryAxis.Should().BeTrue();
        loaded.SecondaryAxisSeriesIndexes.Should().Equal(0);
    }
}
