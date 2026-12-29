using FluentAssertions;
using Free.Shared.AppServices;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class FindReplaceWorkflowSessionTests
{
    [Fact]
    public void SearchFailures_UseInjectedPolicyText()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var workflow = CreateWorkflow(
            workbook,
            () => Address(sheet, 1, 1),
            _ => { },
            FindReplacePolicyTextSpec.NeutralEnglish with
            {
                SearchTermRequired = "localized required",
                NotFoundFormat = "localized missing: {0}"
            });

        workflow.FindNext().ErrorMessage.Should().Be("localized required");
        workflow.FindNext("needle").ErrorMessage.Should().Be("localized missing: needle");
    }

    [Fact]
    public void FindNext_AfterManualSelection_ResumesFromTheActiveCell()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = Address(sheet, 1, 1);
        var b1 = Address(sheet, 1, 2);
        var c1 = Address(sheet, 1, 3);
        var d1 = Address(sheet, 1, 4);
        var e1 = Address(sheet, 1, 5);
        foreach (var address in new[] { b1, c1, e1 })
            sheet.SetCell(address, new TextValue("match"));
        var activeCell = a1;
        var workflow = CreateWorkflow(workbook, () => activeCell, address => activeCell = address);
        var options = Options(sheet, FindSearchOrder.ByRows);

        workflow.FindNext("match", options).SelectedMatch!.Address.Should().Be(b1);
        activeCell = d1; // The user selected a different cell while the dialog remained open.

        workflow.FindNext("match", options).SelectedMatch!.Address.Should().Be(e1);
        workflow.FindNext("match", options).SelectedMatch!.Address.Should().Be(b1);
    }

    [Fact]
    public void FindPrevious_UsesActiveCellAndWrapsWhenChangingDirectionOrSelection()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = Address(sheet, 1, 1);
        var b1 = Address(sheet, 1, 2);
        var d1 = Address(sheet, 1, 4);
        var a2 = Address(sheet, 2, 1);
        foreach (var address in new[] { b1, d1, a2 })
            sheet.SetCell(address, new TextValue("match"));
        var activeCell = a1;
        var workflow = CreateWorkflow(workbook, () => activeCell, address => activeCell = address);
        var options = Options(sheet, FindSearchOrder.ByRows);

        workflow.FindNext("match", options, previous: true).SelectedMatch!.Address.Should().Be(a2);
        workflow.FindNext("match", options, previous: true).SelectedMatch!.Address.Should().Be(d1);
        workflow.FindNext("match", options).SelectedMatch!.Address.Should().Be(a2);
        activeCell = Address(sheet, 1, 3);
        workflow.FindNext("match", options, previous: true).SelectedMatch!.Address.Should().Be(b1);
        workflow.FindNext("match", options, previous: true).SelectedMatch!.Address.Should().Be(a2);
    }

    [Fact]
    public void FindNext_ChangedSearchOrder_RestartsFromActiveCellInTheNewOrder()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = Address(sheet, 1, 1);
        var b1 = Address(sheet, 1, 2);
        var a2 = Address(sheet, 2, 1);
        sheet.SetCell(b1, new TextValue("match"));
        sheet.SetCell(a2, new TextValue("match"));
        var activeCell = a1;
        var workflow = CreateWorkflow(workbook, () => activeCell, address => activeCell = address);

        var byRows = workflow.FindNext(
            "match",
            Options(sheet, FindSearchOrder.ByRows));
        var byColumns = workflow.FindNext(
            "match",
            Options(sheet, FindSearchOrder.ByColumns));

        byRows.SelectedMatch!.Address.Should().Be(b1);
        byColumns.SelectedMatch!.Address.Should().Be(a2);
        activeCell.Should().Be(a2);
    }

    [Fact]
    public void ReplaceNext_SubmittedDialogStyle_AdvancesPastStillMatchingReplacementWithoutSkippingItNextTime()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = Address(sheet, 1, 1);
        var a2 = Address(sheet, 2, 1);
        sheet.SetCell(a1, new TextValue("Report"));
        sheet.SetCell(a2, new TextValue("Report"));
        var activeCell = a1;
        var workflow = CreateWorkflow(workbook, () => activeCell, address => activeCell = address);

        var first = workflow.ReplaceNext(
            "Report",
            "Report_v2",
            Options(sheet, FindSearchOrder.ByRows),
            behavior: FindReplaceNextBehavior.SubmittedDialogStyle);
        var second = workflow.ReplaceNext(
            "Report",
            "Report_v2",
            Options(sheet, FindSearchOrder.ByRows),
            behavior: FindReplaceNextBehavior.SubmittedDialogStyle);

        first.ReplacedMatch!.Address.Should().Be(a2);
        first.CurrentMatches[first.CurrentIndex].Address.Should().Be(a1);
        second.ReplacedMatch!.Address.Should().Be(a1);
        sheet.GetCell(a1)!.Value.Should().Be(new TextValue("Report_v2"));
        sheet.GetCell(a2)!.Value.Should().Be(new TextValue("Report_v2"));
    }

    [Fact]
    public void FreeXFindReplaceRenderers_DelegateWorkflowPolicyToPortableSession()
    {
        var workflowSource = File.ReadAllText(RepositoryFileLocator.Find(
            "src", "FreeX.App.Services", "FindReplaceWorkflowSession.cs"));
        var workbookSessionSource = File.ReadAllText(RepositoryFileLocator.Find(
            "src", "FreeX.App.Services", "WorkbookSession.cs"));
        var wpfSource = File.ReadAllText(RepositoryFileLocator.Find(
            "src", "FreeX.App.Host", "FindReplaceDialog.xaml.cs"));
        var avaloniaSource = File.ReadAllText(RepositoryFileLocator.Find(
            "src", "FreeX.App.Avalonia", "MainWindow.cs"));

        workflowSource.Should().Contain("public sealed class FindReplaceWorkflowSession");
        workbookSessionSource.Should().Contain("_findReplaceWorkflow.FindNext(");
        workbookSessionSource.Should().Contain("_findReplaceWorkflow.ReplaceNext(");
        wpfSource.Should().Contain("_workflow.FindNext(");
        wpfSource.Should().Contain("_workflow.ReplaceNext(");
        avaloniaSource.Should().Contain("_session.FindNext(");
        avaloniaSource.Should().Contain("_session.ReplaceNextValue(");
        wpfSource.Should().NotContain("FindReplaceService.Find(");
        wpfSource.Should().NotContain("FindReplaceService.TryReplaceAll(");
        workbookSessionSource.Should().NotContain("private int GetNextFindResultIndex(");
        workbookSessionSource.Should().NotContain("private int GetReplaceTargetIndex(");
    }

    private static FindReplaceWorkflowSession CreateWorkflow(
        Workbook workbook,
        Func<CellAddress?> getActiveCell,
        Action<CellAddress> setActiveCell,
        FindReplacePolicyTextSpec? policyText = null)
    {
        var commandBus = new CommandBus(_ => new WorkbookCommandContext(workbook));
        return new FindReplaceWorkflowSession(
            () => workbook,
            getActiveCell,
            address =>
            {
                setActiveCell(address);
                return WorkbookNavigationResult.Selected(new GridRange(address, address));
            },
            command =>
            {
                var outcome = commandBus.Execute(workbook.Id, command);
                return new WorkbookCellEditResult(
                    outcome.Success,
                    outcome.ErrorMessage,
                    outcome.AffectedCells ?? [],
                    RecalcReport: null,
                    IsNoOp: outcome.IsNoOp);
            },
            policyText);
    }

    private static FindOptions Options(Sheet sheet, FindSearchOrder searchOrder) =>
        new(
            Within: FindWithin.Sheet,
            CurrentSheetId: sheet.Id,
            SearchOrder: searchOrder,
            LookIn: FindLookIn.Values);

    private static Workbook CreateWorkbook()
    {
        var workbook = new Workbook("Book");
        workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        return workbook;
    }

    private static CellAddress Address(Sheet sheet, uint row, uint column) =>
        new(sheet.Id, row, column);
}
