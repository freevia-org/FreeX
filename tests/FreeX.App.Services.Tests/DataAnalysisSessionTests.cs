using FluentAssertions;
using FreeX.App.Presentation.DataAnalysis;
using FreeX.Core.Calc.AnalysisToolPak;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class DataAnalysisSessionTests
{
    private static WorkbookSession SessionWithData()
    {
        var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Sales"));
        double[] values = [12, 15, 11, 18, 15, 14, 16, 13];
        for (var i = 0; i < values.Length; i++)
            sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 2, 1), new NumberValue(values[i]));
        return session;
    }

    [Fact]
    public void DescriptiveStatistics_WritesOutputRangeSelectsItAndUndoes()
    {
        using var session = SessionWithData();
        var sheet = session.ActiveSheet;
        var plan = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.DescriptiveStatistics)
        {
            InputRange = "$A$1:$A$9",
            Labels = true,
            SummaryStatistics = true,
            OutputRange = "$C$1",
        });

        plan.IsReady.Should().BeTrue(plan.ErrorMessage);
        plan.OverwritesExistingData.Should().BeFalse();
        plan.OutputRange.Should().Be(GridRange.Parse("C1:D15", sheet.Id));

        session.ExecuteDataAnalysisPlan(plan).Success.Should().BeTrue();

        sheet.GetValue(1, 3).Should().Be(new TextValue("Sales"));
        sheet.GetValue(3, 4).Should().Be(new NumberValue(14.25));
        session.ActiveCell.Should().Be(new CellAddress(sheet.Id, 1, 3));
        session.CanUndo.Should().BeTrue();

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(new CellAddress(sheet.Id, 1, 3)).Should().BeNull();
    }

    [Fact]
    public void MovingAverage_FormulasCalculateAfterWrite()
    {
        using var session = SessionWithData();
        var sheet = session.ActiveSheet;
        var plan = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.MovingAverage)
        {
            InputRange = "A1:A9",
            Labels = true,
            Interval = "2",
            OutputRange = "B2",
        });

        session.ExecuteDataAnalysisPlan(plan).Success.Should().BeTrue();

        sheet.GetCell(new CellAddress(sheet.Id, 3, 2))!.FormulaText.Should().Be("AVERAGE(A2:A3)");
        sheet.GetValue(3, 2).Should().Be(new NumberValue(13.5));
        sheet.GetValue(2, 2).Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void NewWorksheet_AddsSheetBeforeActiveAndQualifiesFormulaReferences()
    {
        using var session = SessionWithData();
        var dataSheet = session.ActiveSheet;
        var plan = DataAnalysisPlanner.CreatePlan(session.Workbook, dataSheet.Id, new DataAnalysisRequest(AnalysisToolKind.ExponentialSmoothing)
        {
            InputRange = "A2:A9",
            OutputMode = DataAnalysisOutputMode.NewWorksheet,
            NewWorksheetName = "Smoothed",
        });

        session.ExecuteDataAnalysisPlan(plan).Success.Should().BeTrue();

        session.ActiveSheet.Name.Should().Be("Smoothed");
        session.Workbook.IndexOfSheet(session.ActiveSheet.Id).Should().Be(session.Workbook.IndexOfSheet(dataSheet.Id) - 1);
        session.ActiveSheet.GetCell(new CellAddress(session.ActiveSheet.Id, 2, 1))!.FormulaText.Should().Be(dataSheet.Name + "!A2");
        session.ActiveSheet.GetValue(2, 1).Should().Be(new NumberValue(12));
    }

    [Fact]
    public void Planner_ReportsOverwriteAndInputErrors()
    {
        using var session = SessionWithData();
        var sheet = session.ActiveSheet;

        var overwrite = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.Sampling)
        {
            InputRange = "A2:A9",
            SamplingValue = "2",
            OutputRange = "A5",
        });
        overwrite.IsReady.Should().BeTrue();
        overwrite.OverwritesExistingData.Should().BeTrue();

        var missing = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.Histogram) { OutputRange = "C1" });
        missing.Status.Should().Be(DataAnalysisPlanStatus.InvalidInput);
        missing.ErrorMessage.Should().Contain("Input Range");

        var text = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.Histogram) { InputRange = "A1:A9", OutputRange = "C1" });
        text.Status.Should().Be(DataAnalysisPlanStatus.ToolFailed);
        text.ErrorMessage.Should().Be("Input range contains non-numeric data.");

        var badAlpha = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.AnovaSingleFactor) { InputRange = "A2:A9", Alpha = "abc", OutputRange = "C1" });
        badAlpha.ErrorMessage.Should().Be("Alpha must be a number.");
    }
}
