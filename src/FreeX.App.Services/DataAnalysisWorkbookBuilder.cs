using FreeX.App.Presentation.DataAnalysis;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>
/// Builds the workbook for a Data Analysis tool's "New Workbook" output: a fresh workbook with the
/// table on its first sheet at A1, as Excel's Analysis ToolPak does. The output is values only;
/// a chart that would plot the source workbook's cells (Regression residual and line fit plots)
/// is left out, since a new workbook cannot point back at them.
/// </summary>
public static class DataAnalysisWorkbookBuilder
{
    public static WorkbookSession? CreateSession(
        DataAnalysisPlan plan,
        WorkbookSessionFactory factory,
        Workbook workbook,
        double viewportHeight,
        double viewportWidth)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(workbook);
        if (!Fill(plan, workbook))
            return null;

        return factory.Create(
            new StartupWorkbookLoadResult(workbook, workbook.Name, "Created new workbook.", IsFallback: false),
            viewportHeight,
            viewportWidth,
            includeObjects: true);
    }

    /// <summary>Writes the plan's output (and output-only charts) to the first sheet of <paramref name="workbook"/>.</summary>
    public static bool Fill(DataAnalysisPlan plan, Workbook workbook)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(workbook);
        if (!plan.CreatesNewWorkbook || plan.Result?.Output is not { } output || workbook.Sheets.Count == 0)
            return false;

        var sheet = workbook.Sheets[0];
        var command = new AnalysisToolOutputCommand(plan.ToolName ?? "Data Analysis", output, new CellAddress(sheet.Id, 1, 1));
        if (plan.Result.Charts.Count > 0)
            command.WithCharts(plan.Result.Charts, input: null, secondInput: null);
        return command.Apply(new WorkbookCommandContext(workbook)).Success;
    }
}
