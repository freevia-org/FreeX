using System.Xml.Linq;
using FluentAssertions;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartTitleFormatPaneTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void Title_weight_and_color_edit_round_trip_and_undo(bool linked, bool editWeight)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Revenue"));
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false,
            FirstColIsCategories = false,
            Title = "Revenue",
            TitleFormula = linked ? "Sheet1!$A$1" : null,
        };
        sheet.Charts.Add(chart);
        var context = new CommandContext(workbook);
        var title = new ChartElementRef(ChartElementKind.ChartTitle);
        var commands = new List<SetChartLayoutCommand>();
        void Apply(string row, string value)
        {
            var options = ChartFormatPanePlanner.Plan(chart, title, row, value);
            options.Should().NotBeNull();
            var command = new SetChartLayoutCommand(sheet.Id, chart.Id, options!);
            command.Apply(context).Success.Should().BeTrue();
            commands.Add(command);
        }

        if (editWeight)
            Apply(ChartFormatPanePlanner.RowTitleBold, "false");
        Apply(ChartFormatPanePlanner.RowTitleColor, "#123456");
        chart.ChartTitleBold.Should().Be(editWeight ? false : null);
        chart.ChartTitleTextColor.Should().Be(new CellColor(0x12, 0x34, 0x56));
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single().Charts.Single();
        reopened.ChartTitleBold.Should().Be(editWeight ? false : null);
        reopened.ChartTitleTextColor.Should().Be(chart.ChartTitleTextColor);
        reopened.TitleFormula.Should().Be(chart.TitleFormula);

        Apply(ChartFormatPanePlanner.RowTitleColor, "");
        chart.ChartTitleTextColor.Should().BeNull();
        foreach (var command in commands.AsEnumerable().Reverse())
            command.Revert(context);
        chart.ChartTitleBold.Should().BeNull();
        chart.ChartTitleTextColor.Should().BeNull();
    }

    [Fact]
    public void Editing_rich_title_updates_weight_and_color_without_losing_other_run_properties()
    {
        const string xml = """
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                     xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:tx><c:rich><a:bodyPr/><a:p>
                <a:r><a:rPr b="1" i="1" sz="1200"><a:solidFill><a:srgbClr val="FF0000"/></a:solidFill></a:rPr><a:t>Net </a:t></a:r>
                <a:r><a:rPr b="0" sz="1600"/><a:t>revenue</a:t></a:r>
              </a:p></c:rich></c:tx>
            </c:title>
            """;
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel { Title = "Net revenue", TitleVerbatimXml = xml };
        sheet.Charts.Add(chart);
        var context = new CommandContext(workbook);
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id,
            new ChartLayoutOptions { ChartTitleBold = false, ClearChartTitleTextColor = true });
        command.Apply(context).Success.Should().BeTrue();
        XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var runs = XElement.Parse(chart.TitleVerbatimXml!).Descendants(drawing + "rPr").ToArray();
        runs.Select(run => (string?)run.Attribute("b")).Should().Equal("0", "0");
        ((string?)runs[0].Attribute("i")).Should().Be("1");
        ((string?)runs[1].Attribute("sz")).Should().Be("1600");
        runs[0].Element(drawing + "solidFill").Should().BeNull();
        command.Revert(context);
        chart.TitleVerbatimXml.Should().Be(xml);
    }

    private sealed class CommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException();
    }
}
