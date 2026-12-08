using FluentAssertions;
using FreeX.App.Presentation.Filtering;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Filtering;

public sealed class WorksheetFilterWorkflowSessionTests
{
    [Fact]
    public void PlanDialogResult_AutoFilterSortKeepsHeaderOutsideCommandRange()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetText(sheet, 1, 1, "Name");
        SetText(sheet, 2, 1, "Zulu");
        SetText(sheet, 3, 1, "Alpha");
        var range = Range(sheet, 1, 1, 3, 1);
        var session = new WorksheetFilterWorkflowSession();

        var plan = session.PlanDialogResult(
            sheet,
            range,
            0,
            new AutoFilterDialogResult(
                AutoFilterSortDirection.Ascending,
                [],
                string.Empty,
                string.Empty));
        var outcome = plan.CreateCommand().Apply(new TestCommandContext(workbook));

        outcome.Success.Should().BeTrue();
        sheet.GetValue(1, 1).Should().Be(new TextValue("Name"));
        sheet.GetValue(2, 1).Should().Be(new TextValue("Alpha"));
        sheet.GetValue(3, 1).Should().Be(new TextValue("Zulu"));
    }

    [Fact]
    public void PlanDialogResult_AutoFilterSortOnTableWithTotalsRowKeepsTotalsRowOutsideCommandRange()
    {
        // R142-app-presentation-autofilter-totalsrow-sort-1: sorting from a structured table's
        // AutoFilter dropdown must exclude BOTH the header row and the Totals Row from the sorted
        // range -- otherwise the row holding the table's SUBTOTAL gets shuffled into the data body.
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetText(sheet, 1, 1, "Name");
        SetText(sheet, 2, 1, "Zulu");
        SetText(sheet, 3, 1, "Alpha");
        SetText(sheet, 4, 1, "Mike");
        SetText(sheet, 5, 1, "Total");
        var range = Range(sheet, 1, 1, 5, 1);
        sheet.StructuredTables.Add(new StructuredTableModel
        {
            Id = 1,
            Name = "Table1",
            DisplayName = "Table1",
            Range = range,
            HasAutoFilter = true,
            TotalsRowShown = true
        });
        var session = new WorksheetFilterWorkflowSession();

        var plan = session.PlanDialogResult(
            sheet,
            range,
            0,
            new AutoFilterDialogResult(
                AutoFilterSortDirection.Ascending,
                [],
                string.Empty,
                string.Empty));
        var outcome = plan.CreateCommand().Apply(new TestCommandContext(workbook));

        outcome.Success.Should().BeTrue();
        sheet.GetValue(1, 1).Should().Be(new TextValue("Name"), "the header row must stay out of the sort");
        sheet.GetValue(5, 1).Should().Be(new TextValue("Total"), "the Totals Row must never be shuffled into the sorted data body");
        sheet.GetValue(2, 1).Should().Be(new TextValue("Alpha"));
        sheet.GetValue(3, 1).Should().Be(new TextValue("Mike"));
        sheet.GetValue(4, 1).Should().Be(new TextValue("Zulu"));
    }

    [Fact]
    public void PlanDialogResult_AutoFilterSortOnTableWithoutTotalsRowSortsFullDataBody()
    {
        // Sibling of the totals-row test above: a table with NO Totals Row shown must still sort
        // every data row (nothing gets over-excluded just because the range came from a table).
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetText(sheet, 1, 1, "Name");
        SetText(sheet, 2, 1, "Zulu");
        SetText(sheet, 3, 1, "Alpha");
        SetText(sheet, 4, 1, "Mike");
        var range = Range(sheet, 1, 1, 4, 1);
        sheet.StructuredTables.Add(new StructuredTableModel
        {
            Id = 1,
            Name = "Table1",
            DisplayName = "Table1",
            Range = range,
            HasAutoFilter = true,
            TotalsRowShown = false
        });
        var session = new WorksheetFilterWorkflowSession();

        var plan = session.PlanDialogResult(
            sheet,
            range,
            0,
            new AutoFilterDialogResult(
                AutoFilterSortDirection.Ascending,
                [],
                string.Empty,
                string.Empty));
        var outcome = plan.CreateCommand().Apply(new TestCommandContext(workbook));

        outcome.Success.Should().BeTrue();
        sheet.GetValue(1, 1).Should().Be(new TextValue("Name"));
        sheet.GetValue(2, 1).Should().Be(new TextValue("Alpha"));
        sheet.GetValue(3, 1).Should().Be(new TextValue("Mike"));
        sheet.GetValue(4, 1).Should().Be(new TextValue("Zulu"));
    }

    [Fact]
    public void PlanDialogResult_InvalidCriteriaReturnsPortableError()
    {
        var sheet = new Workbook("Book").AddSheet("Sheet1");
        var range = Range(sheet, 1, 1, 3, 1);
        var session = new WorksheetFilterWorkflowSession();

        var plan = session.PlanDialogResult(
            sheet,
            range,
            0,
            new AutoFilterDialogResult(
                AutoFilterSortDirection.None,
                [],
                string.Empty,
                "top:0"));

        plan.Success.Should().BeFalse();
        plan.Error.Should().Be(WorksheetFilterMutationError.InvalidCriteria);
        plan.PromptError.Should().Be(FilterPromptPlanError.PositiveItemCount);
    }

    [Fact]
    public void CreateClearAllPlan_ClearsEveryActiveColumnAsOneWorkflow()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetText(sheet, 1, 1, "Region");
        SetText(sheet, 1, 2, "Status");
        SetText(sheet, 2, 1, "North");
        SetText(sheet, 2, 2, "Open");
        SetText(sheet, 3, 1, "South");
        SetText(sheet, 3, 2, "Closed");
        var range = Range(sheet, 1, 1, 3, 2);
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        var context = new TestCommandContext(workbook);
        new FilterCommand(sheet.Id, range, 0, ["North"]).Apply(context).Success.Should().BeTrue();
        new FilterCommand(sheet.Id, range, 1, ["Open"]).Apply(context).Success.Should().BeTrue();
        var session = new WorksheetFilterWorkflowSession();

        var plan = session.CreateClearAllPlan(sheet, range);
        var outcome = plan.Command.Apply(context);

        outcome.Success.Should().BeTrue();
        plan.DefinitionCount.Should().Be(2);
        sheet.ActiveValueFilterColumns.Should().BeEmpty();
        sheet.FilterHiddenRows.Should().BeEmpty();
        sheet.AutoFilter!.FilterColumns.Should().BeEmpty();
    }

    [Fact]
    public void CreateReapplyPlan_ReconstructsWorksheetValueFilterFromDurableMetadata()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetText(sheet, 1, 1, "Status");
        SetText(sheet, 2, 1, "Open");
        SetText(sheet, 3, 1, "Closed");
        var range = Range(sheet, 1, 1, 3, 1);
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        sheet.AutoFilter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, ["Open"]));
        var session = new WorksheetFilterWorkflowSession();

        var plan = session.CreateReapplyPlan(sheet);
        var outcome = plan!.CreateCommand("Reapply Filters").Apply(new TestCommandContext(workbook));

        outcome.Success.Should().BeTrue();
        plan.DefinitionCount.Should().Be(1);
        sheet.FilterHiddenRows.Should().Contain(3);
        sheet.FilterHiddenRows.Should().NotContain(2);
    }

    [Fact]
    public void CreateReapplyPlan_RetainsLiveStructuredTableCriterionNotModeledDurably()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetText(sheet, 1, 1, "Score");
        SetNumber(sheet, 2, 1, 1);
        SetNumber(sheet, 3, 1, 10);
        SetNumber(sheet, 4, 1, 5);
        var range = Range(sheet, 1, 1, 4, 1);
        sheet.StructuredTables.Add(new StructuredTableModel
        {
            Id = 1,
            Name = "Table1",
            DisplayName = "Table1",
            Range = range,
            HasAutoFilter = true
        });
        var context = new TestCommandContext(workbook);
        var session = new WorksheetFilterWorkflowSession();
        var mutation = session.PlanDialogResult(
            sheet,
            range,
            0,
            new AutoFilterDialogResult(
                AutoFilterSortDirection.None,
                [],
                string.Empty,
                "top:1"));
        mutation.CreateCommand().Apply(context).Success.Should().BeTrue();
        session.RecordSuccessfulMutation(mutation);
        SetNumber(sheet, 2, 1, 20);

        var reapply = session.CreateReapplyPlan(sheet);
        var outcome = reapply!.CreateCommand("Reapply Filters").Apply(context);

        outcome.Success.Should().BeTrue();
        sheet.FilterHiddenRows.Should().NotContain(2);
        sheet.FilterHiddenRows.Should().Contain([3u, 4u]);
    }

    [Fact]
    public void CreateReapplyPlan_ReconstructsStructuredTableAverageFilter()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetText(sheet, 1, 1, "Score");
        SetNumber(sheet, 2, 1, 1);
        SetNumber(sheet, 3, 1, 10);
        SetNumber(sheet, 4, 1, 5);
        var range = Range(sheet, 1, 1, 4, 1);
        sheet.StructuredTables.Add(new StructuredTableModel
        {
            Id = 1,
            Name = "Table1",
            DisplayName = "Table1",
            Range = range,
            HasAutoFilter = true
        });

        var context = new TestCommandContext(workbook);
        new AverageFilterCommand(sheet.Id, range, 0, above: true).Apply(context).Success.Should().BeTrue();
        sheet.FilterHiddenRows.Should().BeEquivalentTo(new uint[] { 2, 4 });
        SetNumber(sheet, 2, 1, 20);

        var session = new WorksheetFilterWorkflowSession();
        var reapply = session.CreateReapplyPlan(sheet);
        reapply.Should().NotBeNull();
        reapply!.DefinitionCount.Should().Be(1);
        reapply.CreateCommand("Reapply Filters").Apply(context).Success.Should().BeTrue();

        sheet.FilterHiddenRows.Should().BeEquivalentTo(new uint[] { 3, 4 });
        sheet.FilterHiddenRows.Should().NotContain(2u);
    }

    [Fact]
    public void CreateReapplyPlan_ReconstructsStructuredTableDynamicDateFilter()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetText(sheet, 1, 1, "Date");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), DateTimeValue.FromDateTime(DateTime.Today.AddDays(-1)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), DateTimeValue.FromDateTime(DateTime.Today));
        var range = Range(sheet, 1, 1, 3, 1);
        sheet.StructuredTables.Add(new StructuredTableModel
        {
            Id = 1,
            Name = "Table1",
            DisplayName = "Table1",
            Range = range,
            HasAutoFilter = true
        });

        var context = new TestCommandContext(workbook);
        new FilterConditionCommand(sheet.Id, range, 0, new DynamicDateFilterCriterion("today"))
            .Apply(context).Success.Should().BeTrue();
        sheet.StructuredTables[0].FilterColumns.Single().DynamicFilter!.Type.Should().Be("today");

        sheet.FilterHiddenRows.Clear();
        var session = new WorksheetFilterWorkflowSession();
        var reapply = session.CreateReapplyPlan(sheet);
        reapply.Should().NotBeNull();
        reapply!.DefinitionCount.Should().Be(1);
        reapply.CreateCommand("Reapply Filters").Apply(context).Success.Should().BeTrue();

        sheet.FilterHiddenRows.Should().Contain(2u).And.NotContain(3u);
    }

    [Fact]
    public void SelectionPlanner_ExpandsOnlySingleHeaderCellsInsideFilterRange()
    {
        var sheet = new Workbook("Book").AddSheet("Sheet1");
        var filterRange = Range(sheet, 2, 3, 8, 6);

        WorksheetFilterSelectionPlanner.ShouldExpandHeaderCell(
                Range(sheet, 2, 5, 2, 5),
                filterRange)
            .Should().BeTrue();
        WorksheetFilterSelectionPlanner.ShouldExpandHeaderCell(filterRange, filterRange)
            .Should().BeFalse();
        WorksheetFilterSelectionPlanner.ShouldExpandHeaderCell(
                Range(sheet, 3, 5, 3, 5),
                filterRange)
            .Should().BeFalse();
        WorksheetFilterSelectionPlanner.ShouldExpandHeaderCell(
                Range(sheet, 2, 7, 2, 7),
                filterRange)
            .Should().BeFalse();
        WorksheetFilterSelectionPlanner.ShouldExpandHeaderCell(
                Range(sheet, 2, 4, 2, 5),
                filterRange)
            .Should().BeFalse();
    }

    private static GridRange Range(Sheet sheet, uint startRow, uint startCol, uint endRow, uint endCol) =>
        new(new CellAddress(sheet.Id, startRow, startCol), new CellAddress(sheet.Id, endRow, endCol));

    private static void SetText(Sheet sheet, uint row, uint col, string text) =>
        sheet.SetCell(new CellAddress(sheet.Id, row, col), new TextValue(text));

    private static void SetNumber(Sheet sheet, uint row, uint col, double value) =>
        sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(value));

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) => Workbook.GetSheet(sheetId)!;
    }
}

public sealed class WorksheetFilterWorkflowSessionSourceGuardTests
{
    [Fact]
    public void RendererLayersDelegateFilterWorkflowOwnershipToPresentation()
    {
        var presentationRoot = RepositoryFileLocator.FindDirectory("src", "FreeX.App.Presentation");
        var repoRoot = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var hostFilter = File.ReadAllText(Path.Combine(
            repoRoot,
            "src",
            "FreeX.App.Host",
            "MainWindow.DataFilterCommands.cs"));
        var hostData = File.ReadAllText(Path.Combine(
            repoRoot,
            "src",
            "FreeX.App.Host",
            "MainWindow.DataCommands.cs"));
        var avaloniaFilter = File.ReadAllText(Path.Combine(
            repoRoot,
            "src",
            "FreeX.App.Avalonia",
            "MainWindow.AutoFilter.cs"));
        var avaloniaData = File.ReadAllText(Path.Combine(
            repoRoot,
            "src",
            "FreeX.App.Avalonia",
            "MainWindow.DataTools.cs"));
        var avaloniaMain = File.ReadAllText(Path.Combine(
            repoRoot,
            "src",
            "FreeX.App.Avalonia",
            "MainWindow.cs"));

        hostFilter.Should().Contain("_filterWorkflowSession.PlanDialogResult(");
        hostFilter.Should().Contain("_filterWorkflowSession.CreateReapplyPlan(sheet)");
        hostFilter.Should().Contain("_filterWorkflowSession.CreateClearAllPlan(sheet, range)");
        hostFilter.Should().Contain("_session.ExecuteWorksheetFilterMutationPlan(plan)");
        hostFilter.Should().Contain("_session.ExecuteWorksheetFilterReapplyPlan(plan, \"Reapply Filter\")");
        hostFilter.Should().NotContain("RestoreAutoFilterRangeSelection");
        hostFilter.Should().NotContain("_activeAutoFilterColumnFactories");
        hostFilter.Should().NotContain("_lastAutoFilterRange");
        hostFilter.Should().NotContain("BuildClearAllValueFiltersCommand");
        hostData.Should().Contain("_filterWorkflowSession.RememberAdvancedFilter(");

        avaloniaFilter.Should().Contain("_filterWorkflowSession.PlanDialogResult(");
        avaloniaFilter.Should().Contain("_filterWorkflowSession.CreateClearAllPlan(sheet, range)");
        avaloniaFilter.Should().Contain("_session.ExecuteWorksheetFilterMutationPlan(plan)");
        avaloniaFilter.Should().Contain("_session.ExecuteWorksheetFilterCommand(");
        avaloniaFilter.Should().NotContain("ExecuteReviewCommand(plan.CreateCommand())");
        avaloniaFilter.Should().NotContain("new FilterCommand(");
        avaloniaFilter.Should().NotContain("new SortCommand(");
        avaloniaFilter.Should().NotContain("new CellFillColorFilterCommand(");
        avaloniaData.Should().Contain("_filterWorkflowSession.CreateReapplyPlan(sheet)");
        avaloniaData.Should().Contain("_session.ExecuteWorksheetFilterReapplyPlan(plan, \"Reapply Filters\")");
        avaloniaData.Should().NotContain("_session.SelectRanges(");
        avaloniaData.Should().NotContain("TryBuildAutoFilterColumnReapplyCommand");
        avaloniaData.Should().NotContain("new CompositeWorkbookCommand(");
        avaloniaMain.Should().Contain("_filterWorkflowSession.RememberAdvancedFilter(");
    }
}
