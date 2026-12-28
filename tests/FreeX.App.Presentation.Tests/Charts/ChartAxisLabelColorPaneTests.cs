using FluentAssertions;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartAxisLabelColorPaneTests
{
    [Theory]
    [InlineData(ChartElementKind.CategoryAxis, true, false)]
    [InlineData(ChartElementKind.ValueAxis, false, false)]
    [InlineData(ChartElementKind.SecondaryValueAxis, false, true)]
    public void Label_color_edit_is_scoped_persisted_and_undoable(ChartElementKind kind, bool horizontal, bool secondary)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Item {row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row / 10.0));
        }
        var original = new CellColor(10, 20, 30);
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:C4", sheet.Id),
            ShowSecondaryAxis = true,
            SecondaryAxisSeriesIndexes = [1],
            UseComboLineForSecondarySeries = true,
            XAxisLabelTextColor = original,
            YAxisLabelTextColor = original,
            SecondaryAxisLabelTextColor = original,
        };
        sheet.Charts.Add(chart);
        var context = new CommandContext(workbook);
        var element = new ChartElementRef(kind);
        var color = new CellColor(0x12, 0x34, 0x56);
        CellColor? Selected(ChartModel model) => secondary ? model.SecondaryAxisLabelTextColor
            : horizontal ? model.XAxisLabelTextColor : model.YAxisLabelTextColor;
        SetChartLayoutCommand Apply(string value)
        {
            var options = ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowAxisLabelTextColor, value);
            options.Should().NotBeNull();
            var command = new SetChartLayoutCommand(sheet.Id, chart.Id, options!);
            command.Apply(context).Success.Should().BeTrue();
            return command;
        }

        ChartFormatPanePlanner.Build(chart, element).Rows.Single(row => row.Id == ChartFormatPanePlanner.RowAxisLabelTextColor)
            .Value.Should().Be("#0A141E");
        var edit = Apply("#123456");
        Selected(chart).Should().Be(color);
        (horizontal ? chart.YAxisLabelTextColor : chart.XAxisLabelTextColor).Should().Be(original);
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single().Charts.Single();
        Selected(reopened).Should().Be(color);
        var clear = Apply("");
        Selected(chart).Should().BeNull();
        clear.Revert(context);
        Selected(chart).Should().Be(color);
        edit.Revert(context);
        Selected(chart).Should().Be(original);
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowAxisLabelTextColor, "invalid").Should().BeNull();
    }

    private sealed class CommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException();
    }
}
