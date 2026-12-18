using Free.Shared.Pdf;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class ChartErrorBarRangeResolverTests
{
    [Fact]
    public void CustomRangesTrackWorkbookEditsAndKeepSourcePointIndexes()
    {
        var workbook = new Workbook("Error bars");
        var sheet = workbook.AddSheet("Data");
        var errors = workbook.AddSheet("Error values");
        errors.SetCell(new CellAddress(errors.Id, 1, 1), new NumberValue(2));
        errors.SetCell(new CellAddress(errors.Id, 3, 1), new NumberValue(7));
        errors.SetCell(new CellAddress(errors.Id, 1, 2), new NumberValue(4));
        errors.SetCell(new CellAddress(errors.Id, 3, 2), new NumberValue(9));
        var chart = new ChartModel
        {
            Type = ChartType.Line,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            ShowErrorBars = true,
            SeriesErrorBars = [new ChartSeriesErrorBars
            {
                SeriesIndex = 0, Kind = ChartErrorBarKind.Custom,
                PlusRangeFormula = "'Error values'!$A$1:$A$3",
                MinusRangeFormula = "'Error values'!$B$1:$B$3",
                PlusRangeCacheXml = "<numCache><pt idx=\"0\"><v>99</v></pt></numCache>"
            }]
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A", "C"], SourcePointIndexes = [0, 2],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] }],
            PlotArea = new PlotRect(0, 0, 400, 300), TextMeasurer = new Measurer()
        };

        void AssertRanges(double plus, double minus)
        {
            var resolved = ChartErrorBarRangeResolver.Apply(workbook, request).Chart.SeriesErrorBars.Single();
            Assert.Equal(new double[] { 2, plus }, ChartRenderPolicyPlanner.ParseErrorBarRangeCache(resolved.PlusRangeCacheXml));
            Assert.Equal(new double[] { 4, minus }, ChartRenderPolicyPlanner.ParseErrorBarRangeCache(resolved.MinusRangeCacheXml));
        }

        AssertRanges(7, 9);
        var layout = ChartLayoutEngine.Layout(ChartErrorBarRangeResolver.Apply(workbook, request));
        var scale = layout.ValueAxis!.Scale;
        var last = layout.Series[0].ErrorBars!.Whiskers.Last();
        Assert.Equal(27, scale.InverseTransform(last.PlusEnd.Y), 6);
        Assert.Equal(11, scale.InverseTransform(last.MinusEnd.Y), 6);

        var gapRequest = new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A", "B", "C"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, null, 20] }],
            PlotArea = request.PlotArea, TextMeasurer = request.TextMeasurer
        };
        var gapLayout = ChartLayoutEngine.Layout(ChartErrorBarRangeResolver.Apply(workbook, gapRequest));
        var gapLast = gapLayout.Series[0].ErrorBars!.Whiskers.Last();
        Assert.Equal(27, gapLayout.ValueAxis!.Scale.InverseTransform(gapLast.PlusEnd.Y), 6);

        errors.SetCell(new CellAddress(errors.Id, 3, 1), new NumberValue(12));
        errors.SetCell(new CellAddress(errors.Id, 3, 2), new NumberValue(15));
        AssertRanges(12, 15);
        Assert.Contains("99", chart.SeriesErrorBars.Single().PlusRangeCacheXml);
    }

    [Fact]
    public void UnqualifiedRangesUseTheChartHostSheet()
    {
        var workbook = new Workbook("Host");
        var data = workbook.AddSheet("Data");
        var host = workbook.AddSheet("Host");
        data.SetCell(new CellAddress(data.Id, 1, 4), new NumberValue(1));
        host.SetCell(new CellAddress(host.Id, 1, 4), new NumberValue(9));
        var request = new ChartLayoutRequest
        {
            Chart = new ChartModel
            {
                Type = ChartType.Line, DataRange = GridRange.Parse("A1:A1", data.Id),
                ShowErrorBars = true, ErrorBarKind = ChartErrorBarKind.Custom,
                ErrorBarPlusRangeFormula = "$D$1"
            },
            Categories = ["A"], Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10] }],
            PlotArea = new PlotRect(0, 0, 400, 300), TextMeasurer = new Measurer()
        };
        var resolved = ChartErrorBarRangeResolver.Apply(workbook, request, host.Id);
        Assert.Equal(new double[] { 9 },
            ChartRenderPolicyPlanner.ParseErrorBarRangeCache(resolved.Chart.ErrorBarPlusRangeCacheXml));
    }

    [Fact]
    public void SparseCachesKeepTheirOriginalPointIndexes()
    {
        var values = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(
            "<numCache><pt idx=\"0\"><v>2</v></pt><pt idx=\"2\"><v>8</v></pt></numCache>", preserveIndexes: true);
        Assert.Equal(new double[] { 2, 0, 8 }, values);
        var chart = new ChartModel { ErrorBarKind = ChartErrorBarKind.Custom };
        var amounts = ChartRenderPolicyPlanner.ResolveErrorBarAmounts(chart, new double[] { 10, 20 },
            1, values, null, customIndex: 2);
        Assert.Equal(8, amounts.Plus);
    }

    [Fact]
    public void PdfUsesCurrentCustomErrorValues()
    {
        var workbook = new Workbook("PDF errors");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        for (uint row = 1; row <= 3; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row * 10));
            sheet.SetCell(new CellAddress(sheet.Id, row, 4), new NumberValue(2));
        }
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Line, DataRange = GridRange.Parse("A1:A3", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false, Width = 300, Height = 150,
            YAxisMinimum = 0, YAxisMaximum = 100, ShowErrorBars = true,
            ErrorBarKind = ChartErrorBarKind.Custom, ErrorBarDirection = ChartErrorBarDirection.Plus,
            ErrorBarEndCaps = false, ErrorBarPlusRangeFormula = "$D$1:$D$3",
            ErrorBarColor = new CellColor(210, 20, 40)
        });

        double Length()
        {
            var print = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
                new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0));
            var pages = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook,
                PortablePdfExportPlanner.CreatePlan(print, workbook)).Pages;
            return Flatten(pages.Single().Ops).OfType<PdfLine>()
                .Where(line => line.Color == new PdfColor(210, 20, 40))
                .Sum(line => Math.Sqrt(Math.Pow(line.X2 - line.X1, 2) + Math.Pow(line.Y2 - line.Y1, 2)));
        }

        var small = Length();
        Assert.True(small > 0);
        for (uint row = 1; row <= 3; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 4), new NumberValue(20));
        Assert.True(Length() > small * 5);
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

    [Fact]
    public void EditingCustomRangesIsUndoableAndSurvivesXlsx()
    {
        var workbook = new Workbook("Error bars");
        var sheet = workbook.AddSheet("Data");
        for (uint row = 1; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 2));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row * 3));
        }
        var chart = new ChartModel
        {
            Type = ChartType.Line, DataRange = GridRange.Parse("A1:C4", sheet.Id),
            ShowErrorBars = true, FirstColIsCategories = true,
            SeriesErrorBars = [new ChartSeriesErrorBars
            {
                SeriesIndex = 0, Kind = ChartErrorBarKind.Custom,
                PlusRangeFormula = "Data!$A$1:$A$4",
                PlusRangeCacheXml = "<numCache><pt idx='0'><v>1</v></pt></numCache>"
            }]
        };
        sheet.Charts.Add(chart);
        var context = new Context(workbook);
        var input = ChartErrorBarsPlanner.Read(chart, 0) with
        {
            Ranges = new ChartErrorBarRanges("Data!$C$1:$C$4", "Data!$B$1:$B$4")
        };
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, ChartErrorBarsPlanner.Plan(input, 0));
        Assert.True(command.Apply(context).Success);
        Assert.Equal("Data!$C$1:$C$4", chart.SeriesErrorBars.Single().PlusRangeFormula);
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).GetSheet("Data")!.Charts.Single();
        Assert.Equal("Data!$C$1:$C$4", loaded.SeriesErrorBars.Single().PlusRangeFormula);
        Assert.Equal("Data!$B$1:$B$4", loaded.SeriesErrorBars.Single().MinusRangeFormula);
        command.Revert(context);
        Assert.Equal("Data!$A$1:$A$4", chart.SeriesErrorBars.Single().PlusRangeFormula);
        Assert.Contains("<v>1</v>", chart.SeriesErrorBars.Single().PlusRangeCacheXml);
    }

    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) => Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException();
    }

    private sealed class Measurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) => TextSize.Empty;
    }
}
