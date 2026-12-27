using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed partial class ChartCommandTests
{
    [Fact]
    public void GlobalAxisTitleFormatting_OverridesIndividualRunsAndRestoresOnUndo()
    {
        const string rich = """
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                     xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:tx><c:rich><a:p>
                <a:r><a:rPr b="1" sz="1100"><a:solidFill><a:srgbClr val="FF0000"/></a:solidFill></a:rPr><a:t>Net </a:t></a:r>
                <a:r><a:rPr i="1" sz="1500"/><a:t>sales</a:t></a:r>
              </a:p></c:rich></c:tx>
            </c:title>
            """;
        const string linked = """
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
              <c:tx><c:strRef><c:f>Sheet1!$A$1</c:f></c:strRef></c:tx>
            </c:title>
            """;
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var ctx = new TestCommandContext(workbook);
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B3", sheet.Id),
            XAxisTitle = "Net sales", XAxisTitleVerbatimXml = rich, XAxisTitleFontSize = 11,
            XAxisTitleTextColor = new CellColor(255, 0, 0), YAxisTitleFontSize = 19,
            YAxisTitleTextThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2),
            SecondaryAxisTitleVerbatimXml = linked, SecondaryAxisTitleFontSize = 20,
            SecondaryAxisTitleTextColor = new CellColor(0, 0, 255)
        };
        sheet.Charts.Add(chart);
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id,
            new ChartLayoutOptions(AxisTitleTextColor: new CellColor(12, 34, 56), AxisTitleFontSize: 16));
        command.Apply(ctx).Success.Should().BeTrue();
        chart.XAxisTitleFontSize.Should().BeNull();
        chart.YAxisTitleFontSize.Should().BeNull();
        chart.SecondaryAxisTitleFontSize.Should().BeNull();
        chart.XAxisTitleTextColor.Should().BeNull();
        chart.YAxisTitleTextThemeColor.Should().BeNull();
        chart.SecondaryAxisTitleTextColor.Should().BeNull();
        XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace chartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        var updated = XElement.Parse(chart.XAxisTitleVerbatimXml!);
        var runs = updated.Descendants(drawing + "rPr").ToArray();
        runs.Should().HaveCount(2);
        runs.Should().OnlyContain(run => (string?)run.Attribute("sz") == "1600");
        ((string?)runs[0].Attribute("b")).Should().Be("1");
        ((string?)runs[1].Attribute("i")).Should().Be("1");
        updated.Descendants(drawing + "srgbClr").Should().OnlyContain(c => (string?)c.Attribute("val") == "0C2238");
        XElement.Parse(chart.SecondaryAxisTitleVerbatimXml!).Descendants(chartNs + "f")
            .Single().Value.Should().Be("Sheet1!$A$1");

        command.Revert(ctx);
        chart.XAxisTitleVerbatimXml.Should().Be(rich);
        chart.SecondaryAxisTitleVerbatimXml.Should().Be(linked);
        chart.XAxisTitleFontSize.Should().Be(11);
        chart.YAxisTitleFontSize.Should().Be(19);
        chart.SecondaryAxisTitleFontSize.Should().Be(20);
        chart.XAxisTitleTextColor.Should().Be(new CellColor(255, 0, 0));
        chart.YAxisTitleTextThemeColor.Should().Be(new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2));
        chart.SecondaryAxisTitleTextColor.Should().Be(new CellColor(0, 0, 255));
        command.Apply(ctx).Success.Should().BeTrue();
        chart.AxisTitleFontSize.Should().Be(16);
    }

    [Fact]
    public void ChartTitleFormatting_UpdatesRunsAndRestoresOnUndo()
    {
        const string xml = """
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                     xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:tx><c:rich><a:p><a:r><a:rPr i="1" sz="1200"/><a:t>Sales</a:t></a:r></a:p></c:rich></c:tx>
            </c:title>
            """;
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var ctx = new TestCommandContext(workbook);
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B3", sheet.Id),
            Title = "Sales", TitleVerbatimXml = xml
        };
        sheet.Charts.Add(chart);
        var format = new SetChartLayoutCommand(sheet.Id, chart.Id,
            new ChartLayoutOptions(ChartTitleTextColor: new CellColor(12, 34, 56), ChartTitleFontSize: 20));
        format.Apply(ctx).Success.Should().BeTrue();
        XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var properties = XElement.Parse(chart.TitleVerbatimXml!).Descendants(drawing + "rPr").Single();
        ((string?)properties.Attribute("sz")).Should().Be("2000");
        ((string?)properties.Attribute("i")).Should().Be("1");
        ((string?)properties.Descendants(drawing + "srgbClr").Single().Attribute("val")).Should().Be("0C2238");
        format.Revert(ctx);
        chart.TitleVerbatimXml.Should().Be(xml);
        var rename = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions(Title: "Revenue"));
        rename.Apply(ctx).Success.Should().BeTrue();
        chart.TitleVerbatimXml.Should().BeNull();
        rename.Revert(ctx);
        chart.TitleVerbatimXml.Should().Be(xml);
    }
}
