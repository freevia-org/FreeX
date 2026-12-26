using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class ChartHyperlinkCommandTests
{
    [Fact]
    public void SetAndRemoveLinkCanBeUndone()
    {
        var workbook = new Workbook("Chart links");
        var sheet = workbook.AddSheet("Data");
        var chart = new ChartModel { DataRange = GridRange.Parse("A1:B3", sheet.Id) };
        sheet.Charts.Add(chart);
        var context = new Context(workbook);
        var link = new DrawingObjectHyperlink("https://example.test", "External", "Report");
        var set = new SetChartHyperlinkCommand(sheet.Id, chart.Id, link);
        Assert.True(set.Apply(context).Success);
        Assert.Equal(link, chart.Hyperlink);
        Assert.True(new SetChartHyperlinkCommand(sheet.Id, chart.Id, link).Apply(context).IsNoOp);
        var clear = new SetChartHyperlinkCommand(sheet.Id, chart.Id, null);
        Assert.True(clear.Apply(context).Success);
        Assert.Null(chart.Hyperlink);
        clear.Revert(context);
        Assert.Equal(link, chart.Hyperlink);
        set.Revert(context);
        Assert.Null(chart.Hyperlink);
    }

    [Fact]
    public void ProtectedLockedChartRejectsLinkChanges()
    {
        var workbook = new Workbook("Protected chart");
        var sheet = workbook.AddSheet("Data");
        var chart = new ChartModel { DataRange = GridRange.Parse("A1:B3", sheet.Id) };
        sheet.Charts.Add(chart);
        sheet.IsProtected = true;
        var context = new Context(workbook);
        var command = new SetChartHyperlinkCommand(sheet.Id, chart.Id, new("Links!C4"));
        Assert.False(command.Apply(context).Success);
        Assert.Null(chart.Hyperlink);
        chart.Locked = false;
        Assert.True(command.Apply(context).Success);
    }

    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook => workbook;
        public Sheet GetSheet(SheetId id) => workbook.GetSheet(id) ?? throw new KeyNotFoundException();
    }
}
