using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Excel's rule for rows fitted to their content (Ribbon.RowFitRule), checked in Excel: a fitted
/// row grows with long wrapped text and shrinks back with short text, and stays fitted; a row whose
/// height was set by hand keeps it; AutoFit Row Height makes a row fitted again; undo brings back
/// the height and the mark together.
/// </summary>
public sealed class RowFitRuleTests
{
    private const string LongText = "one two three four five six seven eight nine ten";

    [Fact]
    public void AFittedRow_GrowsWithWrappedText_AndShrinksBack()
    {
        var (session, sheet) = WrappedA1();

        session.CommitCellText(LongText).Success.Should().BeTrue();
        sheet.RowHeights[1].Should().BeGreaterThan(sheet.DefaultRowHeight);
        sheet.AutoFitRowHeights.Should().Contain(1u);

        session.CommitCellText("x").Success.Should().BeTrue();
        sheet.RowHeights.Should().NotContainKey(1u);
        sheet.AutoFitRowHeights.Should().NotContain(1u);
    }

    [Fact]
    public void ARowSetByHand_KeepsItsHeight()
    {
        var (session, sheet) = WrappedA1();
        sheet.RowHeights[1] = 40;

        session.CommitCellText(LongText).Success.Should().BeTrue();
        session.CommitCellText("x").Success.Should().BeTrue();

        sheet.RowHeights[1].Should().Be(40);
        sheet.AutoFitRowHeights.Should().BeEmpty();
    }

    [Fact]
    public void AutoFitRowHeight_MakesARowSetByHandFittedAgain()
    {
        var (session, sheet) = WrappedA1();
        sheet.RowHeights[1] = 40;
        session.CommitCellText(LongText).Success.Should().BeTrue();

        session.AutoFitSelectedRowHeight().Success.Should().BeTrue();
        sheet.AutoFitRowHeights.Should().Contain(1u);
        session.CommitCellText("x").Success.Should().BeTrue();

        sheet.RowHeights.Should().NotContainKey(1u);
    }

    [Fact]
    public void UndoAndRedo_BringBackTheHeightAndTheMark()
    {
        var (session, sheet) = WrappedA1();
        session.CommitCellText(LongText).Success.Should().BeTrue();
        var grown = sheet.RowHeights[1];

        session.CommitCellText("x").Success.Should().BeTrue();
        session.UndoLastEdit().Success.Should().BeTrue();
        (sheet.RowHeights.GetValueOrDefault(1u), sheet.AutoFitRowHeights.Contains(1u)).Should().Be((grown, true));

        session.RedoLastEdit().Success.Should().BeTrue();
        sheet.RowHeights.Should().NotContainKey(1u);
        sheet.AutoFitRowHeights.Should().NotContain(1u);
    }

    [Fact]
    public void AFill_FitsTheFittedRowsItFills()
    {
        var (session, sheet) = WrappedA1();
        session.CommitCellText(LongText).Success.Should().BeTrue();
        sheet.RowHeights[3] = 40;
        session.SelectRange(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1)));

        session.FillSelectedRange(FillCellsDirection.Down).Success.Should().BeTrue();

        sheet.RowHeights[2].Should().Be(sheet.RowHeights[1]);
        sheet.AutoFitRowHeights.Should().Contain(2u);
        sheet.RowHeights[3].Should().Be(40, "a row set by hand keeps its height");
    }

    private static (WorkbookSession Session, Sheet Sheet) WrappedA1()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        sheet.DefaultRowHeight = 20;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("x"));
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        session.SelectRange(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1)));
        session.SetSelectedRangeWrapText(true).Success.Should().BeTrue();
        return (session, sheet);
    }
}
