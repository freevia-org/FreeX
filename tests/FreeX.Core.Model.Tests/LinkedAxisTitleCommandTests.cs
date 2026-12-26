using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class LinkedAxisTitleCommandTests
{
    [Fact]
    public void EditingAxisTitleRemovesLinkAndUndoRestoresIt()
    {
        var workbook = new Workbook("Axes");
        var sheet = workbook.AddSheet("Data");
        var context = new TestCommandContext(workbook);
        new AddChartCommand(sheet.Id, GridRange.Parse("A1:B3", sheet.Id), ChartType.Line, "Title").Apply(context);
        var chart = sheet.Charts[0];
        const string linked = """
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
              <c:tx><c:strRef><c:f>Data!$C$1</c:f></c:strRef></c:tx>
            </c:title>
            """;
        chart.XAxisTitle = "Original";
        chart.XAxisTitleVerbatimXml = linked;
        chart.SecondaryAxisTitleVerbatimXml = linked;
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id,
            new ChartLayoutOptions(XAxisTitle: "Edited") { SecondaryAxisTitleFontSize = 18 });
        Assert.True(command.Apply(context).Success);
        Assert.Null(chart.XAxisTitleVerbatimXml);
        Assert.Contains("Data!$C$1", chart.SecondaryAxisTitleVerbatimXml);
        Assert.Contains("sz=\"1800\"", chart.SecondaryAxisTitleVerbatimXml);
        command.Revert(context);
        Assert.Equal(linked, chart.XAxisTitleVerbatimXml);
        Assert.Equal(linked, chart.SecondaryAxisTitleVerbatimXml);
    }
}
