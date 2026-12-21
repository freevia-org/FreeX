using FreeX.App.Presentation.DefinedNames;
using FreeX.App.Services;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Checks that Create Names from Selection executes one shared command.</summary>
public sealed class SharedUndoBoundariesF2_CreateNamesFromSelectionUndoTests
{
    [Fact]
    public void CreateNamesFromSelectionSource_ExecutesSharedCommandOnce()
    {
        var source = TestWorkspaceFileLocator.ReadAllTextFromBaseDirectory(
            "src", "FreeX.App.Avalonia", "MainWindow.DefinedNames.cs");
        source.Should().Contain("new CreateNamedRangesFromSelectionCommand(");
        source.Should().Contain("var result = ExecuteCreateNamesFromSelection(options);");
        source.Should().NotContain("definedNames.BuildCreateCommands(planned)");
    }

    // ── (2) Behavioral: wrapping DefinedNamesSession.BuildCreateCommands' output in a
    // CompositeWorkbookCommand (the previous composite mechanism) collapses N name creations into one undo
    // step; the old per-command-loop mechanism (reproduced here as the "before" case) leaves N
    // separate undo entries behind, matching the finding's reported break. ─────────────────────

    [Fact]
    public void FixedMechanism_CompositeCommand_UndoesAllCreatedNamesInOneStep()
    {
        var (workbook, sheet, service, planned) = BuildThreeLabelFixture();
        var definedNames = new DefinedNamesSession(workbook, sheet.Id);
        var commands = definedNames.BuildCreateCommands(planned);
        commands.Should().HaveCount(3, "the fixture selects three distinct row labels");

        // The previous composite approach also grouped its undo entries.
        IWorkbookCommand command = commands.Count == 1
            ? commands[0]
            : new CompositeWorkbookCommand("Create Names from Selection", commands);

        var result = service.ExecuteEditCommand(workbook, command);
        result.Success.Should().BeTrue();

        workbook.NamedRanges.Should().ContainKeys("Jan", "Feb", "Mar");
        service.GetUndoStackDepth(workbook.Id).Should().Be(
            1, "the whole dialog action must push exactly one undo entry, matching the WPF host");

        var undoResult = service.UndoLastEdit(workbook);
        undoResult.Success.Should().BeTrue();

        // A single Ctrl+Z must remove every name the dialog just created, not just the last one.
        workbook.NamedRanges.Should().NotContainKeys("Jan", "Feb", "Mar");
        service.GetUndoStackDepth(workbook.Id).Should().Be(0);
    }

    [Fact]
    public void BuggyMechanism_PerCommandLoop_LeavesPartialNamesAfterOneUndo()
    {
        // No-regression / bug-reproduction sibling: this reconstructs the ORIGINAL per-command
        // loop the finding describes (one ExecuteReviewCommand per BuildCreateCommands entry) to
        // confirm it really does leave N separate undo entries -- i.e. that the fixed test above
        // is actually distinguishing the fix from the bug, not passing either way.
        var (workbook, sheet, service, planned) = BuildThreeLabelFixture();
        var definedNames = new DefinedNamesSession(workbook, sheet.Id);
        var commands = definedNames.BuildCreateCommands(planned);
        commands.Should().HaveCount(3);

        foreach (var command in commands)
        {
            var result = service.ExecuteEditCommand(workbook, command);
            result.Success.Should().BeTrue();
        }

        workbook.NamedRanges.Should().ContainKeys("Jan", "Feb", "Mar");
        service.GetUndoStackDepth(workbook.Id).Should().Be(
            3, "the pre-fix loop pushes one undo entry per created name");

        var undoResult = service.UndoLastEdit(workbook);
        undoResult.Success.Should().BeTrue();

        // Only the last-created name comes back off; the other two are left behind -- the exact
        // user-visible break the finding reports (Ctrl+Z once does not remove every name).
        workbook.NamedRanges.Keys.Should().HaveCount(2);
        service.GetUndoStackDepth(workbook.Id).Should().Be(2);
    }

    // ── Fixture ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Mirrors the finding's user gesture: a selection whose left column holds three distinct row
    /// labels (Jan/Feb/Mar) over numeric data, with "Left column" the only detected edge -- the
    /// same shape <see cref="CreateNamesFromSelectionPlanner.DetectOptions"/> would pre-check and
    /// <see cref="DefinedNamesSession.PlanCreateNamesFromSelection"/> would plan from real cell
    /// values in the live dialog.
    /// </summary>
    private static (Workbook Workbook, Sheet Sheet, WorkbookCellEditService Service, IReadOnlyList<PlannedDefinedName> Planned)
        BuildThreeLabelFixture()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");

        var labels = new[] { "Jan", "Feb", "Mar" };
        for (var i = 0; i < labels.Length; i++)
        {
            var row = (uint)(i + 1);
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(labels[i]));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(10 + i));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(20 + i));
        }

        var selection = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 3, 3));

        var definedNames = new DefinedNamesSession(workbook, sheet.Id);
        var planned = definedNames.PlanCreateNamesFromSelection(
            selection,
            new CreateNamesFromSelectionOptions(UseTopRow: false, UseLeftColumn: true, UseBottomRow: false, UseRightColumn: false),
            address => (sheet.GetValue(address) as TextValue)?.Value);

        var recalcEngine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        var commandBus = new CommandBus(_ => new WorkbookCommandContext(workbook));
        var service = new WorkbookCellEditService(commandBus, recalcEngine);

        return (workbook, sheet, service, planned);
    }
}
