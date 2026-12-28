using FluentAssertions;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartLegendEntryFormatPaneTests
{
    [Theory]
    [InlineData(ChartType.Column, 2)]
    [InlineData(ChartType.Pie, 0)]
    public void Entry_edits_preserve_other_entries_and_round_trip(ChartType type, int xmlIndex)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel
        {
            Type = type,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 4)),
            SeriesPlotOrder = [2, 1, 0],
            LegendEntries = [new ChartLegendEntryModel(1, true, TextItalic: true)],
        };
        sheet.Charts.Add(chart);
        var context = new CommandContext(workbook);
        var element = ChartElementRef.ForLegendEntry(0);

        void Apply(string row, string value)
        {
            var options = ChartFormatPanePlanner.Plan(chart, element, row, value);
            options.Should().NotBeNull();
            new SetChartLayoutCommand(sheet.Id, chart.Id, options!).Apply(context).Success.Should().BeTrue();
        }

        Apply(ChartFormatPanePlanner.RowFontSize, "18");
        Apply(ChartFormatPanePlanner.RowLegendTextBold, "true");
        Apply(ChartFormatPanePlanner.RowLegendTextItalic, "true");
        Apply(ChartFormatPanePlanner.RowLegendTextColor, "#123456");
        var entry = chart.LegendEntries.Single(e => e.Index == xmlIndex);
        entry.TextFontSize.Should().Be(18);
        entry.TextBold.Should().BeTrue();
        entry.TextItalic.Should().BeTrue();
        entry.TextColor.Should().Be(new CellColor(0x12, 0x34, 0x56));
        chart.LegendEntries.Single(e => e.Index == 1).IsDeleted.Should().BeTrue();
        var rows = ChartFormatPanePlanner.Build(chart, element).Rows;
        rows.Single(row => row.Id == ChartFormatPanePlanner.RowFontSize).Value.Should().Be("18");
        rows.Single(row => row.Id == ChartFormatPanePlanner.RowLegendTextBold).Value.Should().Be("true");
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowLegendTextColor, "invalid").Should().BeNull();

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        adapter.Load(stream).Sheets.Single().Charts.Single().LegendEntries.Single(e => e.Index == xmlIndex)
            .Should().BeEquivalentTo(entry);

        var clear = new SetChartLayoutCommand(sheet.Id, chart.Id,
            ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowLegendTextColor, "")!);
        clear.Apply(context).Success.Should().BeTrue();
        chart.LegendEntries.Single(e => e.Index == xmlIndex).TextColor.Should().BeNull();
        clear.Revert(context);
        chart.LegendEntries.Single(e => e.Index == xmlIndex).Should().Be(entry);
    }

    private sealed class CommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException();
    }
}
