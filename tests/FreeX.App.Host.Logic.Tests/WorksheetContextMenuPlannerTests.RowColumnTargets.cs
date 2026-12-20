using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed partial class WorksheetContextMenuPlannerTests
{
    [Fact]
    public void BuildCommands_ForWholeRowSelectionIncludesOnlyRowLayoutCommands()
    {
        var commands = WorksheetContextMenuPlanner.BuildCommands(WorksheetContextMenuTargetKind.RowSelection);

        commands.Select(command => command.Header).Should().ContainInOrder(
            "Cut",
            "Copy",
            "Paste Options",
            "Insert",
            "Delete",
            "Clear Contents",
            "Format Cells",
            "Row Height",
            "Hide",
            "Unhide");
        commands.Single(command => command.Header == "Paste Options").Children
            .Should().ContainSingle().Which.Should().BeEquivalentTo(
                new WorksheetContextMenuCommand(
                    "Paste Special",
                    WorksheetContextMenuAction.PasteSpecial,
                    AccessHeader: "Paste _Special"));
        commands.Select(command => command.Header).Should().NotContain([
            "Paste",
            "Insert Column Left",
            "Insert Row Above",
            "Delete Row(s)",
            "Delete Column(s)",
            "Column Width...",
            "AutoFit Column Width",
            "AutoFit Row Height",
            "Hide Rows",
            "Unhide Rows",
            "Group",
            "Ungroup",
            "Format Cells..."
        ]);
    }

    [Fact]
    public void BuildCommands_ForWholeColumnSelectionIncludesOnlyColumnLayoutCommands()
    {
        var commands = WorksheetContextMenuPlanner.BuildCommands(WorksheetContextMenuTargetKind.ColumnSelection);

        commands.Select(command => command.Header).Should().ContainInOrder(
            "Cut",
            "Copy",
            "Paste Options",
            "Insert",
            "Delete",
            "Clear Contents",
            "Format Cells",
            "Column Width",
            "Hide",
            "Unhide");
        commands.Single(command => command.Header == "Paste Options").Children
            .Should().ContainSingle().Which.Should().BeEquivalentTo(
                new WorksheetContextMenuCommand(
                    "Paste Special",
                    WorksheetContextMenuAction.PasteSpecial,
                    AccessHeader: "Paste _Special"));
        commands.Single(command => command.Header == "Insert").Should().BeEquivalentTo(
            new WorksheetContextMenuCommand("Insert", WorksheetContextMenuAction.InsertColumnLeft, AccessHeader: "_Insert"));
        commands.Single(command => command.Header == "Delete").Should().BeEquivalentTo(
            new WorksheetContextMenuCommand("Delete", WorksheetContextMenuAction.DeleteColumns, AccessHeader: "_Delete"));
        commands.Single(command => command.Header == "Format Cells").Should().BeEquivalentTo(
            new WorksheetContextMenuCommand(
                "Format Cells",
                WorksheetContextMenuAction.FormatCells,
                AccessHeader: "Format _Cells"));
        commands.Select(command => command.Header).Should().NotContain([
            "Paste",
            "Insert Column Left",
            "Delete Column(s)",
            "AutoFit Column Width",
            "Group",
            "Ungroup",
            "Insert Row Above",
            "Delete Row(s)",
            "Row Height...",
            "AutoFit Row Height",
            "Hide Rows",
            "Unhide Rows"
        ]);
    }

    [Theory]
    [MemberData(nameof(RowColumnSizingVisibilityCases))]
    public void BuildCommands_RowAndColumnTargetsExposeSizingVisibilityMetadata(
        WorksheetContextMenuTargetKind targetKind,
        WorksheetContextMenuCommand[] expectedCommands)
    {
        var commands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(targetKind));

        commands.Select(command => command.Header).Should().ContainInOrder(
            expectedCommands.Select(command => command.Header));
        foreach (var expectedCommand in expectedCommands)
        {
            commands.Single(command => command.Header == expectedCommand.Header)
                .Should()
                .BeEquivalentTo(expectedCommand);
        }
    }

    [Theory]
    [MemberData(nameof(TargetSpecificCommandEnvelopeCases))]
    public void BuildCommands_TargetSpecificMenusExposeOnlyExpectedCommandFamilies(
        WorksheetContextMenuTargetKind targetKind,
        string[] expectedHeaders,
        string[] absentHeaders)
    {
        var commands = FlattenActionCommands(WorksheetContextMenuPlanner.BuildCommands(targetKind));

        commands.Select(command => command.Header)
            .Where(header => header.Length > 0)
            .Should()
            .Contain(expectedHeaders)
            .And.NotContain(absentHeaders);
    }
}
