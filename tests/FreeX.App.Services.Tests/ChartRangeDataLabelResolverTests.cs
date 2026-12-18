using Free.Shared.Pdf;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class ChartRangeDataLabelResolverTests
{
    [Fact]
    public void LiveReferencesFollowEditsAndVisibleSourceIndexesWithoutChangingTheWorkbookChart()
    {
        var workbook = new Workbook("Labels");
        var data = workbook.AddSheet("Data");
        var labels = workbook.AddSheet("Label Sheet");
        labels.SetCell(new CellAddress(labels.Id, 1, 1), new TextValue("First"));
        labels.SetCell(new CellAddress(labels.Id, 1, 3), new TextValue("Third"));
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A3", data.Id),
            RangeDataLabels = [new(0, 0, "Old first"), new(0, 1, "Old third"), new(1, 0, "Fallback")],
            SeriesRangeDataLabels = [new(0, "'Label Sheet'!$A$1:$C$1", 3, []),
                new(1, "Missing!$A$1", 1, [])]
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A", "C"], SourcePointIndexes = [0, 2],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] },
                new ChartSeriesData { SeriesIndex = 1, Values = [5, 6] }],
            PlotArea = new PlotRect(0, 0, 400, 300), TextMeasurer = new Measurer()
        };

        var resolved = ChartRangeDataLabelResolver.Apply(workbook, request);
        Assert.Equal("First", resolved.Chart.RangeDataLabels.Single(x => x.SeriesIndex == 0 && x.PointIndex == 0).Text);
        Assert.Equal("Third", resolved.Chart.RangeDataLabels.Single(x => x.SeriesIndex == 0 && x.PointIndex == 1).Text);
        Assert.Contains(resolved.Chart.RangeDataLabels, x => x.Text == "Fallback");
        labels.SetCell(new CellAddress(labels.Id, 1, 3), new TextValue("Updated"));
        Assert.Contains(ChartRangeDataLabelResolver.Apply(workbook, request).Chart.RangeDataLabels, x => x.Text == "Updated");
        Assert.Contains(chart.RangeDataLabels, x => x.Text == "Old third");
    }

    [Fact]
    public void UnqualifiedReferencesUseHostAndBlankCellsRemoveCachedText()
    {
        var workbook = new Workbook("Labels");
        var data = workbook.AddSheet("Data");
        var host = workbook.AddSheet("Host");
        host.SetCell(new CellAddress(host.Id, 2, 4), new TextValue("Host label"));
        var chart = new ChartModel
        {
            Type = ChartType.Line, DataRange = GridRange.Parse("A1:A3", data.Id), ShowDataLabels = true,
            RangeDataLabels = [new(0, 0, "Stale"), new(0, 1, "Stale"), new(0, 2, "Stale")],
            SeriesRangeDataLabels = [new(0, "$D$1:$D$3", 3, [])]
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A", "B", "C"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2, 3] }],
            PlotArea = new PlotRect(0, 0, 400, 300), TextMeasurer = new Measurer()
        };
        var resolved = ChartRangeDataLabelResolver.Apply(workbook, request, host.Id);
        Assert.Equal(new ChartRangeDataLabel[] { new(0, 0, ""), new(0, 1, "Host label"), new(0, 2, "") },
            resolved.Chart.RangeDataLabels);
        Assert.Equal("Host label", Assert.Single(ChartLayoutEngine.Layout(resolved).DataLabels).Text);
    }

    [Fact]
    public void PdfUsesCurrentCellText()
    {
        var workbook = new Workbook("PDF labels");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), new TextValue("Current label"));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false, Width = 300, Height = 150,
            RangeDataLabels = [new(0, 0, "Stale label")],
            SeriesRangeDataLabels = [new(0, "$D$1", 1, [new(0, "Stale label")])]
        });

        string[] Text()
        {
            var print = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
                new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0));
            return WorkbookPdfContentBuilder.BuildWithPageSetup(workbook,
                    PortablePdfExportPlanner.CreatePlan(print, workbook)).Pages
                .SelectMany(page => Flatten(page.Ops)).OfType<PdfText>().Select(text => text.Text).ToArray();
        }

        Assert.Contains("Current label", Text());
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), new TextValue("Edited label"));
        var text = Text();
        Assert.Contains("Edited label", text);
        Assert.DoesNotContain("Stale label", text);
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            yield return operation;
            var children = operation switch
            {
                PdfClipGroup clip => clip.Ops,
                PdfOpacityGroup opacity => opacity.Ops,
                PdfRotationGroup rotation => rotation.Ops,
                _ => null
            };
            if (children is not null)
                foreach (var child in Flatten(children))
                    yield return child;
        }
    }

    private sealed class Measurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) => TextSize.Empty;
    }
}
