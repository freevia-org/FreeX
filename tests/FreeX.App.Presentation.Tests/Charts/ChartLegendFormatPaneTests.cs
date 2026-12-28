using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartLegendFormatPaneTests
{
    [Fact]
    public void Legend_defaults_edit_save_and_undo_without_changing_entry_overrides()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 3)),
            LegendEntries = [new ChartLegendEntryModel(1, null, TextBold: false)],
        };
        sheet.Charts.Add(chart);
        var context = new CommandContext(workbook);
        var legend = new ChartElementRef(ChartElementKind.Legend);
        var commands = new List<SetChartLayoutCommand>();
        void Apply(string row, string value)
        {
            var options = ChartFormatPanePlanner.Plan(chart, legend, row, value);
            options.Should().NotBeNull();
            var command = new SetChartLayoutCommand(sheet.Id, chart.Id, options!);
            command.Apply(context).Success.Should().BeTrue();
            commands.Add(command);
        }

        Apply(ChartFormatPanePlanner.RowLegendTextBold, "true");
        Apply(ChartFormatPanePlanner.RowLegendTextItalic, "true");
        Apply(ChartFormatPanePlanner.RowLegendTextColor, "#123456");
        Apply(ChartFormatPanePlanner.RowFontSize, "18");
        chart.LegendBold.Should().BeTrue();
        chart.LegendItalic.Should().BeTrue();
        chart.LegendTextColor.Should().Be(new CellColor(0x12, 0x34, 0x56));
        var overrideEntry = ChartLegendTextStyle.Entry(chart, 1);
        ChartLegendTextStyle.Bold(chart, overrideEntry).Should().BeFalse();
        ChartLegendTextStyle.Italic(chart, overrideEntry).Should().BeTrue();
        ChartLegendTextStyle.FontSize(chart, overrideEntry).Should().Be(18);
        ChartFormatPanePlanner.Plan(chart, legend, ChartFormatPanePlanner.RowLegendTextColor, "invalid").Should().BeNull();

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single().Charts.Single();
        reopened.LegendBold.Should().BeTrue();
        reopened.LegendItalic.Should().BeTrue();
        reopened.LegendTextColor.Should().Be(chart.LegendTextColor);
        reopened.LegendFontSize.Should().Be(18);
        reopened.LegendEntries.Single().TextBold.Should().BeFalse();

        foreach (var command in commands.AsEnumerable().Reverse())
            command.Revert(context);
        chart.LegendBold.Should().BeNull();
        chart.LegendItalic.Should().BeNull();
        chart.LegendTextColor.Should().BeNull();
        chart.LegendEntries.Single().TextBold.Should().BeFalse();
    }

    [Fact]
    public void Clearing_font_family_restores_inheritance_and_undo_restores_overrides()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            LegendFontFamily = "Arial",
            LegendEntries = [new ChartLegendEntryModel(0, null, TextFontFamily: "Courier New")]
        };
        sheet.Charts.Add(chart);
        var context = new CommandContext(workbook);
        var legend = new ChartElementRef(ChartElementKind.Legend);
        var entry = ChartElementRef.ForLegendEntry(0);
        var clearEntry = new SetChartLayoutCommand(sheet.Id, chart.Id,
            ChartFormatPanePlanner.Plan(chart, entry, ChartFormatPanePlanner.RowLegendFontFamily, "")!);
        clearEntry.Apply(context).Success.Should().BeTrue();
        chart.LegendEntries.Single().TextFontFamily.Should().BeNull();
        chart.LegendFontFamily.Should().Be("Arial");
        var clearLegend = new SetChartLayoutCommand(sheet.Id, chart.Id,
            ChartFormatPanePlanner.Plan(chart, legend, ChartFormatPanePlanner.RowLegendFontFamily, "")!);
        clearLegend.Apply(context).Success.Should().BeTrue();
        chart.LegendFontFamily.Should().BeNull();
        clearLegend.Revert(context);
        clearEntry.Revert(context);
        chart.LegendFontFamily.Should().Be("Arial");
        chart.LegendEntries.Single().TextFontFamily.Should().Be("Courier New");
    }

    private sealed class CommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException();
    }
}
