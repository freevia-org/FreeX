using Free.Shared.Pdf;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class ChartRangeDataLabelResolverTests
{
    [Fact]
    public void PdfDrawsCustomLabelLinesAtDistinctBaselines()
    {
        var workbook = new Workbook("Multiline labels");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false, Width = 300, Height = 150,
            PointDataLabelFormats = [new(0, 0, CustomTextXml: """
                <c:tx xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                      xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                  <c:rich><a:bodyPr/><a:p><a:r><a:t>First</a:t></a:r><a:br/><a:br/>
                    <a:r><a:t>Last</a:t></a:r></a:p></c:rich>
                </c:tx>
                """)]
        });
        var print = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0));
        var text = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(print, workbook))
            .Pages.SelectMany(page => Flatten(page.Ops)).OfType<PdfText>().ToArray();
        var first = Assert.Single(text, item => item.Text == "First");
        var last = Assert.Single(text, item => item.Text == "Last");
        Assert.True(first.Y > last.Y);
        Assert.True(first.Y - last.Y > first.FontSize);
        Assert.True(last.X > first.X);
    }

    private const string LinkedLabel = """
        <c:tx xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
          <c:strRef><c:f>'Label Sheet'!$D$1</c:f>
            <c:strCache><c:pt idx="0"><c:v>Stale label</c:v></c:pt></c:strCache>
          </c:strRef>
        </c:tx>
        """;

    [Fact]
    public void IndividualLinkedLabelsFollowEditsAndKeepTheOriginalFormula()
    {
        var workbook = new Workbook("Linked labels");
        var data = workbook.AddSheet("Data");
        var labels = workbook.AddSheet("Label Sheet");
        labels.SetCell(new CellAddress(labels.Id, 1, 4), new TextValue("Current label"));
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", data.Id),
            ShowLegend = false, PointDataLabelFormats = [new(0, 0, CustomTextXml: LinkedLabel)]
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10] }],
            PlotArea = new PlotRect(0, 0, 400, 300), TextMeasurer = new Measurer()
        };

        string Text() => Assert.Single(ChartLayoutEngine.Layout(
            ChartRangeDataLabelResolver.Apply(workbook, request, data.Id)).DataLabels).Text;

        Assert.Equal("Current label", Text());
        labels.SetCell(new CellAddress(labels.Id, 1, 4), new TextValue("Edited & updated"));
        Assert.Equal("Edited & updated", Text());
        Assert.Equal(LinkedLabel, chart.PointDataLabelFormats[0].CustomTextXml);
    }

    [Fact]
    public void IndividualLabelReferenceRemainsLiveAfterXlsxRoundTrip()
    {
        var workbook = new Workbook("Linked labels");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), new TextValue("Before"));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false,
            PointDataLabelFormats = [new(0, 0, CustomTextXml:
                LinkedLabel.Replace("'Label Sheet'!$D$1", "$D$1"))]
        });
        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var loadedSheet = loaded.GetSheet("Data")!;
        var chart = loadedSheet.Charts.Single();
        var original = chart.PointDataLabelFormats.Single().CustomTextXml;
        loadedSheet.SetCell(new CellAddress(loadedSheet.Id, 1, 4), new TextValue("After"));
        var request = new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10] }],
            PlotArea = new PlotRect(0, 0, 400, 300), TextMeasurer = new Measurer()
        };
        var projected = ChartRangeDataLabelResolver.Apply(loaded, request, loadedSheet.Id);
        Assert.Equal("After", Assert.Single(ChartLayoutEngine.Layout(projected).DataLabels).Text);
        Assert.Contains("$D$1", original);
        Assert.Equal(original, chart.PointDataLabelFormats.Single().CustomTextXml);
    }

    [Fact]
    public void IndividualLinkedLabelsUseHostForUnqualifiedReferencesAndRetainUnresolvedCaches()
    {
        var workbook = new Workbook("Linked labels");
        var data = workbook.AddSheet("Data");
        var host = workbook.AddSheet("Host");
        host.SetCell(new CellAddress(host.Id, 1, 4), new TextValue("Host label"));
        var chart = new ChartModel
        {
            DataRange = GridRange.Parse("A1:A2", data.Id),
            PointDataLabelFormats =
            [
                new(0, 0, CustomTextXml: LinkedLabel.Replace("'Label Sheet'!$D$1", "$D$1")),
                new(0, 1, CustomTextXml: LinkedLabel.Replace("'Label Sheet'!$D$1", "Missing!$D$1"))
            ]
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A", "B"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2] }],
            PlotArea = new PlotRect(0, 0, 400, 300), TextMeasurer = new Measurer()
        };
        var projected = ChartRangeDataLabelResolver.Apply(workbook, request, host.Id);
        Assert.Equal("Host label", ChartDataLabelTextPlanner.FormatDataLabel(chart, "", "", 1,
            pointFormat: projected.Chart.PointDataLabelFormats[0]));
        Assert.Equal(chart.PointDataLabelFormats[1], projected.Chart.PointDataLabelFormats[1]);
        host.SetCell(new CellAddress(host.Id, 1, 4), new TextValue(""));
        projected = ChartRangeDataLabelResolver.Apply(workbook, request, host.Id);
        Assert.Equal("", ChartDataLabelTextPlanner.FormatDataLabel(chart, "", "", 1,
            pointFormat: projected.Chart.PointDataLabelFormats[0]));
    }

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PdfUsesCurrentCellText(bool individualLabel)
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
            RangeDataLabels = individualLabel ? [] : [new(0, 0, "Stale label")],
            SeriesRangeDataLabels = individualLabel ? [] : [new(0, "$D$1", 1, [new(0, "Stale label")])],
            PointDataLabelFormats = individualLabel ? [new(0, 0, CustomTextXml:
                LinkedLabel.Replace("'Label Sheet'!$D$1", "$D$1"))] : []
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
