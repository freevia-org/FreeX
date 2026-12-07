using System.Globalization;
using System.IO;
using System.Linq;
using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.DataAnalysis;
using FreeX.Core.Calc.AnalysisToolPak;
using FreeX.Core.IO;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.App.Services.Tests;

public sealed class DataAnalysisChartOutputTests
{
    private static readonly double[] Sales = [12, 15, 11, 18, 15, 14, 16, 13];

    private static WorkbookSession SessionWithData()
    {
        var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Price"));
        for (var i = 0; i < Sales.Length; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 2, 1), new NumberValue(Sales[i]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 2, 2), new NumberValue(20 - i * 0.5 + (i % 3)));
        }

        return session;
    }

    private static ChartDataPlan ResolveData(Workbook workbook, ChartModel chart)
    {
        var sheet = workbook.GetSheet(chart.DataRange.Start.Sheet)!;
        ChartLayoutRequestBuilder.ChartCellValueAccessor accessor =
            (uint row, uint col, out ScalarValue? raw, out double value, out string text) =>
            {
                var cell = sheet.GetValue(row, col);
                raw = cell;
                value = cell is NumberValue n ? n.Value : 0;
                text = cell switch
                {
                    TextValue t => t.Value,
                    NumberValue number => number.Value.ToString(CultureInfo.InvariantCulture),
                    _ => string.Empty,
                };
                return cell is not BlankValue;
            };
        return ChartLayoutRequestBuilder.TryResolveData(chart, accessor)!;
    }

    [Fact]
    public void Histogram_ChartOutput_PlotsFrequencyColumnLiveAndUndoes()
    {
        using var session = SessionWithData();
        var sheet = session.ActiveSheet;
        var plan = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.Histogram)
        {
            InputRange = "A1:A9",
            Labels = true,
            CumulativePercentage = true,
            ChartOutput = true,
            OutputRange = "D1",
        });
        plan.IsReady.Should().BeTrue(plan.ErrorMessage);

        session.ExecuteDataAnalysisPlan(plan).Success.Should().BeTrue();

        var chart = sheet.Charts.Should().ContainSingle().Subject;
        chart.Type.Should().Be(ChartType.Column);
        chart.Title.Should().Be("Histogram");
        chart.EmbeddedSeriesData.Should().BeNull("the Histogram table is plotted live");
        chart.DataRange.Start.Should().Be(new CellAddress(sheet.Id, 1, 4));
        chart.ComboLineSeriesIndexes.Should().Equal(1);
        chart.SecondaryAxisSeriesIndexes.Should().Equal(1);
        chart.Left.Should().BeGreaterThan(0);

        var data = ResolveData(session.Workbook, chart);
        data.Series.Select(s => s.Name).Should().Equal("Frequency", "Cumulative %");
        data.Series[0].Values.Sum(v => v ?? 0).Should().Be(Sales.Length);
        data.Categories.Last().Should().Be("More");

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.Charts.Should().BeEmpty();
        session.RedoLastEdit().Success.Should().BeTrue();
        sheet.Charts.Should().ContainSingle().Which.Id.Should().Be(chart.Id);
    }

    [Fact]
    public void MovingAverage_ChartOutput_PlotsActualAndForecastFromTheirOwnRanges()
    {
        using var session = SessionWithData();
        var sheet = session.ActiveSheet;
        var plan = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.MovingAverage)
        {
            InputRange = "A1:A9",
            Labels = true,
            Interval = "3",
            ChartOutput = true,
            OutputRange = "D2",
        });
        plan.IsReady.Should().BeTrue(plan.ErrorMessage);
        session.ExecuteDataAnalysisPlan(plan).Success.Should().BeTrue();

        var chart = sheet.Charts.Should().ContainSingle().Subject;
        chart.Type.Should().Be(ChartType.Line);
        chart.Title.Should().Be("Moving Average");
        chart.VerbatimSeriesFormulas!.Select(f => f.ValFormula).Should().Equal("Sheet1!$A$2:$A$9", "Sheet1!$D$2:$D$9");

        var data = ResolveData(session.Workbook, chart);
        data.Series.Select(s => s.Name).Should().Equal("Actual", "Forecast");
        data.Series[0].Values.Should().Equal(Sales.Select(v => (double?)v));
        data.Series[1].Values[0].Should().BeNull();
        data.Series[1].Values[2].Should().BeApproximately((12 + 15 + 11) / 3.0, 1e-12);
        ((NumberValue)sheet.GetValue(4, 4)).Value.Should().BeApproximately(data.Series[1].Values[2]!.Value, 1e-12);

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(session.Workbook, stream);
        var xml = ReadPart(stream.ToArray(), "xl/charts/chart1.xml");
        xml.Should().Contain("<c:lineChart>").And.Contain("<c:v>Actual</c:v>").And.Contain("<c:v>Forecast</c:v>");
        xml.Should().Contain("<c:f>Sheet1!$A$2:$A$9</c:f>").And.Contain("<c:f>Sheet1!$D$2:$D$9</c:f>");
    }

    [Fact]
    public void MovingAverage_OutputOnAnotherSheet_LineChartReopensWithItsValues()
    {
        using var session = SessionWithData();
        var sheet = session.ActiveSheet;
        session.Workbook.InsertSheet(session.Workbook.Sheets.Count, "Out");
        var plan = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.MovingAverage)
        {
            InputRange = "A1:A9",
            Labels = true,
            Interval = "2",
            ChartOutput = true,
            OutputRange = "Out!$B$3",
        });
        plan.IsReady.Should().BeTrue(plan.ErrorMessage);
        session.ExecuteDataAnalysisPlan(plan).Success.Should().BeTrue();
        var output = session.Workbook.Sheets.Single(s => s.Name == "Out");
        var chart = output.Charts.Should().ContainSingle().Subject;
        var before = ResolveData(session.Workbook, chart);

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(session.Workbook, stream);
        var reloaded = new XlsxFileAdapter().Load(new MemoryStream(stream.ToArray(), writable: false));
        var reloadedChart = reloaded.Sheets.Single(s => s.Name == "Out").Charts.Should().ContainSingle().Subject;
        reloadedChart.Type.Should().Be(ChartType.Line);
        var after = ResolveData(reloaded, reloadedChart);
        after.Series.Select(s => s.Name).Should().Equal("Actual", "Forecast");
        after.Series[0].Values.Should().Equal(before.Series[0].Values);
        after.Series[1].Values.Should().Equal(before.Series[1].Values);

        using var resaved = new MemoryStream();
        new XlsxFileAdapter().Save(reloaded, resaved);
        var xml = ReadPart(resaved.ToArray(), "xl/charts/chart1.xml");
        xml.Should().Contain("<c:f>Sheet1!$A$2:$A$9</c:f>").And.Contain("<c:f>Out!$B$3:$B$10</c:f>");
    }

    [Fact]
    public void Regression_PlotsGoToNewSheetAndSurviveXlsxSave()
    {
        using var session = SessionWithData();
        var sheet = session.ActiveSheet;
        var plan = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.Regression)
        {
            InputRange = "A1:A9",
            SecondRange = "B1:B9",
            Labels = true,
            ResidualPlots = true,
            LineFitPlots = true,
            NormalProbabilityPlots = true,
            OutputMode = DataAnalysisOutputMode.NewWorksheet,
            NewWorksheetName = "Fit",
        });
        plan.IsReady.Should().BeTrue(plan.ErrorMessage);
        session.ExecuteDataAnalysisPlan(plan).Success.Should().BeTrue();

        var output = session.Workbook.Sheets.Single(s => s.Name == "Fit");
        output.Charts.Select(c => c.Title).Should().Equal("Price Residual Plot", "Price Line Fit Plot", "Normal Probability Plot");
        output.Charts.Should().OnlyContain(c => c.Type == ChartType.Scatter);
        output.Charts[0].VerbatimSeriesFormulas![0].CatFormula.Should().Be("Sheet1!$B$2:$B$9");
        output.Charts[2].EmbeddedSeriesData.Should().BeNull("the probability table is plotted live");
        output.Charts.Select(c => c.Top).Should().BeInAscendingOrder();

        var residuals = ResolveData(session.Workbook, output.Charts[0]);
        residuals.Series.Should().ContainSingle().Which.XValues.Should().HaveCount(Sales.Length);
        var lineFit = ResolveData(session.Workbook, output.Charts[1]);
        lineFit.Series.Select(s => s.Name).Should().Equal("Sales", "Predicted Sales");

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(session.Workbook, stream);
        var lineFitXml = ReadPart(stream.ToArray(), "xl/charts/chart2.xml");
        lineFitXml.Should().Contain("<c:v>Sales</c:v>").And.Contain("<c:v>Predicted Sales</c:v>");
        lineFitXml.Should().Contain("<c:f>Sheet1!$B$2:$B$9</c:f>").And.Contain("<c:f>Fit!$B$25:$B$32</c:f>");
        lineFitXml.Should().NotContain("Fit!$A$1");

        var reloaded = new XlsxFileAdapter().Load(new MemoryStream(stream.ToArray(), writable: false));
        var reloadedOutput = reloaded.Sheets.Single(s => s.Name == "Fit");
        reloadedOutput.Charts.Should().HaveCount(3);
        reloadedOutput.Charts.Should().OnlyContain(c => c.Type == ChartType.Scatter);

        // The plots mix Sheet1 (X) with Fit (residuals, predictions): reopened, they still draw
        // the saved values, not a union range across the two sheets.
        var reloadedResiduals = ResolveData(reloaded, reloadedOutput.Charts[0]).Series.Should().ContainSingle().Subject;
        reloadedResiduals.Values.Should().Equal(residuals.Series[0].Values);
        reloadedResiduals.XValues.Should().Equal(residuals.Series[0].XValues);
        var reloadedLineFit = ResolveData(reloaded, reloadedOutput.Charts[1]);
        reloadedLineFit.Series.Select(s => s.Name).Should().Equal("Sales", "Predicted Sales");
        reloadedLineFit.Series[1].Values.Should().Equal(lineFit.Series[1].Values);

        // Saving again writes the same references.
        using var resaved = new MemoryStream();
        new XlsxFileAdapter().Save(reloaded, resaved);
        var resavedXml = ReadPart(resaved.ToArray(), "xl/charts/chart2.xml");
        resavedXml.Should().Contain("<c:f>Sheet1!$B$2:$B$9</c:f>").And.Contain("<c:f>Fit!$B$25:$B$32</c:f>").And.Contain("<c:f>Sheet1!$A$2:$A$9</c:f>");
        resavedXml.Should().Contain("<c:v>Predicted Sales</c:v>");
    }

    [Fact]
    public void NewWorkbookOutput_WritesValuesAtA1OfAFreshWorkbookAndLeavesSourceAlone()
    {
        using var session = SessionWithData();
        var sheet = session.ActiveSheet;
        var plan = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.Regression)
        {
            InputRange = "A1:A9",
            SecondRange = "B1:B9",
            Labels = true,
            ResidualPlots = true,
            NormalProbabilityPlots = true,
            OutputMode = DataAnalysisOutputMode.NewWorkbook,
        });
        plan.IsReady.Should().BeTrue(plan.ErrorMessage);
        plan.CreatesNewWorkbook.Should().BeTrue();
        plan.Command.Should().BeNull();

        var workbook = WorkbookFactory.Create(new WorkbookCreationOptions(Name: "Book2"));
        using var output = DataAnalysisWorkbookBuilder.CreateSession(plan, new WorkbookSessionFactory(), workbook, 240, 320);
        output.Should().NotBeNull();
        var target = output!.Workbook.Sheets[0];
        target.GetValue(1, 1).Should().Be(new TextValue("SUMMARY OUTPUT"));
        // The residual plot would point at Book1's X values, so only the output-only
        // Normal Probability Plot comes along.
        target.Charts.Select(c => c.Title).Should().Equal("Normal Probability Plot");
        sheet.GetCell(new CellAddress(sheet.Id, 1, 4)).Should().BeNull();
        session.Workbook.Sheets.Should().ContainSingle();
    }

    [Fact]
    public void NewWorkbookOutput_IsRefusedForFormulaTools()
    {
        using var session = SessionWithData();
        var plan = DataAnalysisPlanner.CreatePlan(session.Workbook, session.ActiveSheet.Id, new DataAnalysisRequest(AnalysisToolKind.MovingAverage)
        {
            InputRange = "A1:A9",
            Labels = true,
            OutputMode = DataAnalysisOutputMode.NewWorkbook,
        });
        plan.IsReady.Should().BeFalse();
    }

    private static string ReadPart(byte[] package, string name)
    {
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(package));
        using var reader = new StreamReader(archive.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }
}
