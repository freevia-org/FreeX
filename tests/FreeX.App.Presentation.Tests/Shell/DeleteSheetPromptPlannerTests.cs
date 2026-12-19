using FluentAssertions;
using FreeX.App.Presentation.Shell;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Shell;

public sealed class DeleteSheetPromptPlannerTests
{
    [Fact]
    public void EmptySheet_IsDeletedWithoutAsking_LikeExcel()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet2");

        DeleteSheetPromptPlanner.NeedsConfirmation([sheet]).Should().BeFalse();
    }

    [Fact]
    public void SheetWithData_AsksFirst()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));

        DeleteSheetPromptPlanner.NeedsConfirmation([sheet]).Should().BeTrue();
    }

    [Fact]
    public void SheetWithOnlyANoteOnABlankCell_AsksFirst()
    {
        var sheet = new Sheet(SheetId.New(), "Notes");
        sheet.Comments[new CellAddress(sheet.Id, 2, 2)] = "Remember this";

        DeleteSheetPromptPlanner.NeedsConfirmation([sheet]).Should().BeTrue();
    }
}
