using FreeX.Core.Commands;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Fill Down/Right/Up/Left (Ctrl+D, Ctrl+R) against results recorded from Excel through COM.
/// </summary>
public sealed class FillCellsExcelParityTests
{
    [Theory]
    [InlineData("B2:B2", FillCellsDirection.Down, "B1", "=A1*2", "B2", "=A2*2")]
    [InlineData("B2:B2", FillCellsDirection.Right, "A2", "=A1*2", "B2", "=B1*2")]
    [InlineData("A3:C3", FillCellsDirection.Down, "A2", "=D2", "A3", "=D3")]
    [InlineData("A3:C3", FillCellsDirection.Up, "A4", "=D4", "A3", "=D3")]
    [InlineData("B1:B3", FillCellsDirection.Right, "A2", "=C2+1", "B2", "=D2+1")]
    [InlineData("B1:B3", FillCellsDirection.Left, "C2", "=D2", "B2", "=C2")]
    public void OneRowOrColumnCopiesFromItsNeighbourAsInExcel(
        string selection, FillCellsDirection direction, string sourceCell, string sourceFormula, string targetCell, string expectedFormula)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        Type(session, sheet, sourceCell, sourceFormula);
        Type(session, sheet, targetCell, "old");
        session.SelectRange(GridRange.Parse(selection, sheet.Id));

        session.CanFillSelectedRange(direction).Should().BeTrue();
        session.FillSelectedRange(direction).Success.Should().BeTrue();

        sheet.GetCell(CellAddress.Parse(targetCell, sheet.Id))!.FormulaText.Should().Be(expectedFormula[1..]);
        sheet.GetCell(CellAddress.Parse(sourceCell, sheet.Id))!.FormulaText.Should().Be(sourceFormula[1..]);

        session.UndoLastEdit();
        sheet.GetValue(CellAddress.Parse(targetCell, sheet.Id)).Should().Be(new TextValue("old"));
    }

    [Theory]
    [InlineData("A1:C1", FillCellsDirection.Down)]
    [InlineData("A1:A3", FillCellsDirection.Right)]
    public void OneRowOrColumnAtTheSheetEdgeHasNothingToCopyFrom(string selection, FillCellsDirection direction)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        Type(session, sheet, "A1", "old");
        session.SelectRange(GridRange.Parse(selection, sheet.Id));

        session.CanFillSelectedRange(direction).Should().BeFalse();
        session.FillSelectedRange(direction).Success.Should().BeFalse();
        sheet.GetValue(CellAddress.Parse("A1", sheet.Id)).Should().Be(new TextValue("old"));
    }

    [Fact]
    public void FillDownCopiesAMergeInTheTopRowToEveryRow()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        Type(session, sheet, "A1", "m");
        Type(session, sheet, "C1", "c");
        Type(session, sheet, "A3", "old");
        session.SelectRange(GridRange.Parse("A1:B1", sheet.Id));
        session.MergeAndCenterSelectedRange().Success.Should().BeTrue();
        session.SelectRange(GridRange.Parse("A1:C4", sheet.Id));

        session.FillSelectedRange(FillCellsDirection.Down).Success.Should().BeTrue();

        Merges(sheet).Should().BeEquivalentTo("A1:B1", "A2:B2", "A3:B3", "A4:B4");
        for (uint row = 2; row <= 4; row++)
        {
            sheet.GetValue(new CellAddress(sheet.Id, row, 1)).Should().Be(new TextValue("m"));
            sheet.GetValue(new CellAddress(sheet.Id, row, 3)).Should().Be(new TextValue("c"));
        }

        session.UndoLastEdit();
        Merges(sheet).Should().BeEquivalentTo("A1:B1");
        sheet.GetValue(CellAddress.Parse("A3", sheet.Id)).Should().Be(new TextValue("old"));
        sheet.GetCell(CellAddress.Parse("A2", sheet.Id)).Should().BeNull();
    }

    [Fact]
    public void FillRightCopiesAMergeInTheLeftColumnToEveryColumn()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        Type(session, sheet, "A1", "m");
        Type(session, sheet, "B1", "old");
        session.SelectRange(GridRange.Parse("A1:A2", sheet.Id));
        session.MergeAndCenterSelectedRange().Success.Should().BeTrue();
        session.SelectRange(GridRange.Parse("A1:C2", sheet.Id));

        session.FillSelectedRange(FillCellsDirection.Right).Success.Should().BeTrue();

        Merges(sheet).Should().BeEquivalentTo("A1:A2", "B1:B2", "C1:C2");
        sheet.GetValue(CellAddress.Parse("B1", sheet.Id)).Should().Be(new TextValue("m"));
        sheet.GetValue(CellAddress.Parse("C1", sheet.Id)).Should().Be(new TextValue("m"));
    }

    [Theory]
    [InlineData("A1:A4", "A1:B1")] // merge sticks out of the selection
    [InlineData("A1:A5", "A1:A2")] // merge spans the source row and a target row
    public void AMergeThatIsNotWhollyInTheSourceRowStillBlocksTheFill(string selection, string merge)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        Type(session, sheet, "A1", "m");
        Type(session, sheet, "A4", "old");
        session.SelectRange(GridRange.Parse(merge, sheet.Id));
        session.MergeAndCenterSelectedRange().Success.Should().BeTrue();
        session.SelectRange(GridRange.Parse(selection, sheet.Id));

        session.FillSelectedRange(FillCellsDirection.Down).Success.Should().BeFalse();

        Merges(sheet).Should().BeEquivalentTo(merge);
        sheet.GetValue(CellAddress.Parse("A4", sheet.Id)).Should().Be(new TextValue("old"));
    }

    private static string[] Merges(Sheet sheet) =>
        sheet.MergedRegions.Select(region => region.ToString()).ToArray();

    private static void Type(WorkbookSession session, Sheet sheet, string cell, string text)
    {
        session.SelectCell(CellAddress.Parse(cell, sheet.Id));
        session.CommitCellText(text).Success.Should().BeTrue();
    }
}
