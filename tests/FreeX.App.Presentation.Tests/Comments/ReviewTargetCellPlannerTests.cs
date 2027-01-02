using FluentAssertions;
using FreeX.App.Presentation.Comments;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Comments;

// Checked in Excel 365: with B2:D4 selected and C3 the active cell, New Note puts the note on C3,
// not on B2. The Windows app put it on the selection's top-left corner.
public sealed class ReviewTargetCellPlannerTests
{
    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) => Workbook.GetSheet(sheetId)!;
    }

    [Fact]
    public void Resolve_GivesTheActiveCellInsideTheSelection()
    {
        var sheet = SheetId.New();
        var selection = new GridRange(new CellAddress(sheet, 2, 2), new CellAddress(sheet, 4, 4));
        var active = new CellAddress(sheet, 3, 3);

        ReviewTargetCellPlanner.Resolve(selection, active).Should().Be(new GridRange(active, active));
        ReviewTargetCellPlanner.Resolve(selection, new CellAddress(sheet, 9, 9)).Should().Be(selection);
        ReviewTargetCellPlanner.Resolve(selection, null).Should().Be(selection);
        ReviewTargetCellPlanner.Resolve((GridRange?)null, active).Should().BeNull();
    }

    [Fact]
    public void NewNote_WithTheActiveCellNotAtTheSelectionCorner_GoesOnTheActiveCell()
    {
        // Wired as the Windows app wires its review commands.
        var workbook = new Workbook("Review");
        var sheet = workbook.AddSheet("Sheet1");
        var selection = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 4, 4));
        var active = new CellAddress(sheet.Id, 3, 3);
        var controller = new PresentationReviewSessionController(new PresentationReviewSessionAdapter(
            () => workbook,
            () => sheet.Id,
            () => ReviewTargetCellPlanner.Resolve(selection, active),
            () => "Reviewer",
            (plan, _) =>
            {
                var command = plan.CreateCommand(ReviewTargetCellPlanner.Resolve(selection, active));
                return new PresentationCommentMutationExecutionResult(command.Apply(new Context(workbook)).Success, null);
            },
            _ => { }));

        controller.GetSelectedNoteTarget()!.Address.Should().Be(active);
        controller.ApplyNote("Checked").Success.Should().BeTrue();

        sheet.Comments.Should().ContainSingle().Which.Key.Should().Be(active);
    }
}
