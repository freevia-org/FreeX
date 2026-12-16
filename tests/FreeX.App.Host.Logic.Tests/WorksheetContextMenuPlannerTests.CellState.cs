using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed partial class WorksheetContextMenuPlannerTests
{
    [Fact]
    public void BuildCommands_DisablesTargetSpecificEntriesWhenCellHasNoMatchingMetadata()
    {
        var state = new WorksheetContextMenuState(
            HasThreadedComment: false,
            HasNote: false,
            HasHyperlink: false);

        var commands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(state: state));

        commands.Single(command => command.Action == WorksheetContextMenuAction.EditComment).IsEnabled.Should().BeFalse();
        commands.Single(command => command.Action == WorksheetContextMenuAction.ResolveComment).IsEnabled.Should().BeFalse();
        commands.Single(command => command.Action == WorksheetContextMenuAction.DeleteComment).IsEnabled.Should().BeFalse();
        commands.Single(command => command.Action == WorksheetContextMenuAction.EditNote).IsEnabled.Should().BeFalse();
        commands.Single(command => command.Action == WorksheetContextMenuAction.DeleteNote).IsEnabled.Should().BeFalse();
        commands.Single(command => command.Action == WorksheetContextMenuAction.ShowHideNote).IsEnabled.Should().BeFalse();
        commands.Single(command => command.Action == WorksheetContextMenuAction.ClearHyperlinks).IsEnabled.Should().BeFalse();
        commands.Single(command => command.Action == WorksheetContextMenuAction.ClearFilter).IsEnabled.Should().BeFalse();
        commands.Single(command => command.Action == WorksheetContextMenuAction.ReapplyFilter).IsEnabled.Should().BeFalse();
        commands.Single(command => command.Action == WorksheetContextMenuAction.PickFromDropDown).IsEnabled.Should().BeTrue(
            "Excel offers Pick From Drop-down List on any cell; it lists the column's entries");
        commands.Select(command => command.Action).Should().NotContain(WorksheetContextMenuAction.PivotTableOptions);
    }

    [Fact]
    public void BuildCommands_EnablesTargetSpecificEntriesWhenCellHasMatchingMetadata()
    {
        var state = new WorksheetContextMenuState(
            HasThreadedComment: true,
            HasNote: true,
            HasHyperlink: true);

        var commands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(state: state));

        commands.Single(command => command.Action == WorksheetContextMenuAction.EditComment).IsEnabled.Should().BeTrue();
        commands.Single(command => command.Action == WorksheetContextMenuAction.ResolveComment).IsEnabled.Should().BeTrue();
        commands.Single(command => command.Action == WorksheetContextMenuAction.DeleteComment).IsEnabled.Should().BeTrue();
        commands.Single(command => command.Action == WorksheetContextMenuAction.EditNote).IsEnabled.Should().BeTrue();
        commands.Single(command => command.Action == WorksheetContextMenuAction.DeleteNote).IsEnabled.Should().BeTrue();
        commands.Single(command => command.Action == WorksheetContextMenuAction.ShowHideNote).IsEnabled.Should().BeTrue();
        commands.Single(command => command.Header == "Clear Hyperlinks").IsEnabled.Should().BeTrue();
    }

    [Fact]
    public void BuildCommands_KeepsThreadedCommentAndNoteStateIndependent()
    {
        var threadedOnlyCommands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(
            state: new WorksheetContextMenuState(HasThreadedComment: true)));

        threadedOnlyCommands.Single(command => command.Action == WorksheetContextMenuAction.EditComment).IsEnabled.Should().BeTrue();
        threadedOnlyCommands.Single(command => command.Action == WorksheetContextMenuAction.ResolveComment).IsEnabled.Should().BeTrue();
        threadedOnlyCommands.Single(command => command.Action == WorksheetContextMenuAction.DeleteComment).IsEnabled.Should().BeTrue();
        threadedOnlyCommands.Single(command => command.Action == WorksheetContextMenuAction.EditNote).IsEnabled.Should().BeFalse();
        threadedOnlyCommands.Single(command => command.Action == WorksheetContextMenuAction.DeleteNote).IsEnabled.Should().BeFalse();
        threadedOnlyCommands.Single(command => command.Action == WorksheetContextMenuAction.ShowHideNote).IsEnabled.Should().BeFalse();

        var noteOnlyCommands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(
            state: new WorksheetContextMenuState(HasNote: true)));

        noteOnlyCommands.Single(command => command.Action == WorksheetContextMenuAction.EditComment).IsEnabled.Should().BeFalse();
        noteOnlyCommands.Single(command => command.Action == WorksheetContextMenuAction.ResolveComment).IsEnabled.Should().BeFalse();
        noteOnlyCommands.Single(command => command.Action == WorksheetContextMenuAction.DeleteComment).IsEnabled.Should().BeFalse();
        noteOnlyCommands.Single(command => command.Action == WorksheetContextMenuAction.EditNote).IsEnabled.Should().BeTrue();
        noteOnlyCommands.Single(command => command.Action == WorksheetContextMenuAction.DeleteNote).IsEnabled.Should().BeTrue();
        noteOnlyCommands.Single(command => command.Action == WorksheetContextMenuAction.ShowHideNote).IsEnabled.Should().BeTrue();
    }

    [Fact]
    public void BuildCommands_EnablesFilterContextEntriesOnlyForFilterOrDropdownTargets()
    {
        var filterHeaderCommands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(
            state: new WorksheetContextMenuState(
                HasAutoFilterHeaderTarget: true,
                HasDropdownTarget: true)));

        filterHeaderCommands.Single(command => command.Action == WorksheetContextMenuAction.ClearFilter).IsEnabled.Should().BeTrue();
        filterHeaderCommands.Single(command => command.Action == WorksheetContextMenuAction.ReapplyFilter).IsEnabled.Should().BeTrue();
        filterHeaderCommands.Single(command => command.Action == WorksheetContextMenuAction.PickFromDropDown).IsEnabled.Should().BeTrue();

        var validationDropdownCommands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(
            state: new WorksheetContextMenuState(HasDropdownTarget: true)));

        validationDropdownCommands.Single(command => command.Action == WorksheetContextMenuAction.ClearFilter).IsEnabled.Should().BeFalse();
        validationDropdownCommands.Single(command => command.Action == WorksheetContextMenuAction.ReapplyFilter).IsEnabled.Should().BeFalse();
        validationDropdownCommands.Single(command => command.Action == WorksheetContextMenuAction.PickFromDropDown).IsEnabled.Should().BeTrue();
    }

    [Fact]
    public void BuildCommands_ShowsUnresolveCommentForResolvedThreadedComment()
    {
        var state = new WorksheetContextMenuState(
            HasThreadedComment: true,
            IsThreadedCommentResolved: true);

        var commands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(state: state));

        commands.Select(command => command.Header).Should().ContainInOrder(
            "Edit Comment...",
            "Unresolve Comment",
            "Delete Comment");
        commands.Single(command => command.Header == "Unresolve Comment").Should().BeEquivalentTo(
            new WorksheetContextMenuCommand(
                "Unresolve Comment",
                WorksheetContextMenuAction.UnresolveComment,
                AccessHeader: "Un_resolve Comment"));
        commands.Select(command => command.Header).Should().NotContain("Resolve Comment");
    }

    [Fact]
    public void BuildCommands_UsesExcelLikeHyperlinkStateCommands()
    {
        var withoutLink = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(
            state: new WorksheetContextMenuState(HasHyperlink: false)));
        withoutLink.Select(command => command.Header).Should().Contain("Hyperlink...");
        withoutLink.Select(command => command.Header).Should().NotContain(["Open Hyperlink", "Edit Hyperlink...", "Remove Hyperlink"]);

        var withLink = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(
            state: new WorksheetContextMenuState(HasHyperlink: true)));

        withLink.Select(command => command.Header).Should().ContainInOrder(
            "Open Hyperlink",
            "Edit Hyperlink...",
            "Remove Hyperlink",
            "Format Cells...");
        withLink.Select(command => command.Header).Should().NotContain("Hyperlink...");
        withLink.Single(command => command.Header == "Open Hyperlink")
            .Action.Should().Be(WorksheetContextMenuAction.OpenHyperlink);
        withLink.Single(command => command.Header == "Edit Hyperlink...")
            .Action.Should().Be(WorksheetContextMenuAction.Hyperlink);
        withLink.Single(command => command.Header == "Remove Hyperlink")
            .Action.Should().Be(WorksheetContextMenuAction.RemoveHyperlinks);
    }

    [Fact]
    public void BuildCommands_ShowsPivotTableActionsOnlyForPivotTableCells()
    {
        var normalCellCommands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(
            state: new WorksheetContextMenuState(HasPivotTableTarget: false)));

        normalCellCommands.Select(command => command.Header)
            .Should()
            .NotContain("PivotTable Options...");
        normalCellCommands.Select(command => command.Action)
            .Should()
            .NotContain(WorksheetContextMenuAction.RefreshPivotTable);

        var pivotCellCommands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(
            state: new WorksheetContextMenuState(HasPivotTableTarget: true)));

        pivotCellCommands.Select(command => command.Header).Should().ContainInOrder(
            "Hyperlink...",
            "Refresh",
            "PivotTable Options...",
            "Format Cells...");
        pivotCellCommands.Single(command => command.Header == "Refresh")
            .Should()
            .BeEquivalentTo(new WorksheetContextMenuCommand(
                "Refresh",
                WorksheetContextMenuAction.RefreshPivotTable,
                AccessHeader: "_Refresh"));
        pivotCellCommands.Single(command => command.Header == "PivotTable Options...")
            .Should()
            .BeEquivalentTo(new WorksheetContextMenuCommand(
                "PivotTable Options...",
                WorksheetContextMenuAction.PivotTableOptions,
                AccessHeader: "PivotTable _Options..."));
    }

    [Fact]
    public void BuildCommands_ShowsFieldWideExpandCollapseOnlyForHierarchyItems()
    {
        var noHierarchyCommands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(
            state: new WorksheetContextMenuState(HasPivotTableTarget: true)));
        noHierarchyCommands.Select(command => command.Action).Should().NotContain(
            WorksheetContextMenuAction.CollapseEntirePivotField);
        noHierarchyCommands.Select(command => command.Action).Should().NotContain(
            WorksheetContextMenuAction.ExpandEntirePivotField);

        var target = new PivotFieldExpandCollapseTarget(
            new SheetId(Guid.NewGuid()), "Pivot1", SourceFieldIndex: 2, Axis: PivotFieldAxis.Column);
        var commands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(
            state: new WorksheetContextMenuState(HasPivotTableTarget: true)
            {
                PivotFieldExpandCollapseTarget = target,
            }));

        commands.Select(command => command.Header).Should().ContainInOrder(
            "Collapse Entire Field",
            "Expand Entire Field",
            "PivotTable Options...");
        commands.Single(command => command.Action == WorksheetContextMenuAction.CollapseEntirePivotField)
            .AccessHeader.Should().Be("Collapse Entire _Field");
        commands.Single(command => command.Action == WorksheetContextMenuAction.ExpandEntirePivotField)
            .AccessHeader.Should().Be("Expand Entire F_ield");
    }
}
