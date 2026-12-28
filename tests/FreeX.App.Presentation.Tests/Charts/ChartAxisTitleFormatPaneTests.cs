using FluentAssertions;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartAxisTitleFormatPaneTests
{
    [Theory]
    [InlineData(ChartElementKind.CategoryAxisTitle, true, false)]
    [InlineData(ChartElementKind.ValueAxisTitle, false, false)]
    [InlineData(ChartElementKind.SecondaryAxisTitle, false, true)]
    public void Axis_title_edits_are_scoped_persisted_and_undoable(ChartElementKind kind, bool horizontal, bool secondary)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Item {row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row / 10.0));
        }
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            FirstRowIsHeader = false,
            FirstColIsCategories = false,
            DataRange = GridRange.Parse("A1:C4", sheet.Id),
            ShowSecondaryAxis = true,
            SecondaryAxisSeriesIndexes = [1],
            UseComboLineForSecondarySeries = true,
            XAxisTitle = "Quarter",
            YAxisTitle = "Revenue",
            SecondaryAxisTitle = "Rate",
            XAxisTitleFontSize = 14,
            YAxisTitleFontSize = 15,
            SecondaryAxisTitleFontSize = 16,
        };
        sheet.Charts.Add(chart);
        var context = new CommandContext(workbook);
        var element = new ChartElementRef(kind);
        var commands = new List<SetChartLayoutCommand>();
        void Apply(string row, string value)
        {
            var options = ChartFormatPanePlanner.Plan(chart, element, row, value);
            options.Should().NotBeNull();
            var command = new SetChartLayoutCommand(sheet.Id, chart.Id, options!);
            command.Apply(context).Success.Should().BeTrue();
            commands.Add(command);
        }

        Apply(ChartFormatPanePlanner.RowFontSize, "24");
        Apply(ChartFormatPanePlanner.RowTitleColor, "#123456");
        (chart.XAxisTitleFontSize, chart.YAxisTitleFontSize, chart.SecondaryAxisTitleFontSize)
            .Should().Be((horizontal ? 24d : 14d, !horizontal && !secondary ? 24d : 15d, secondary ? 24d : 16d));
        var color = new CellColor(0x12, 0x34, 0x56);
        chart.XAxisTitleTextColor.Should().Be(horizontal ? color : null);
        chart.YAxisTitleTextColor.Should().Be(!horizontal && !secondary ? color : null);
        chart.SecondaryAxisTitleTextColor.Should().Be(secondary ? color : null);
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single().Charts.Single();
        (secondary ? reopened.SecondaryAxisTitleFontSize : horizontal ? reopened.XAxisTitleFontSize : reopened.YAxisTitleFontSize).Should().Be(24);
        (secondary ? reopened.SecondaryAxisTitleTextColor : horizontal ? reopened.XAxisTitleTextColor : reopened.YAxisTitleTextColor).Should().Be(color);

        Apply(ChartFormatPanePlanner.RowTitleColor, "");
        (secondary ? chart.SecondaryAxisTitleTextColor : horizontal ? chart.XAxisTitleTextColor : chart.YAxisTitleTextColor).Should().BeNull();
        foreach (var command in commands.AsEnumerable().Reverse())
            command.Revert(context);
        (chart.XAxisTitleFontSize, chart.YAxisTitleFontSize, chart.SecondaryAxisTitleFontSize).Should().Be((14d, 15d, 16d));
    }

    private sealed class CommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException();
    }
}
