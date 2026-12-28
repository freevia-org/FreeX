using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Excel keeps one border on a shared gridline. Measured in Excel: a thin outline on A2:D4, then a
/// thick box on A5:D5, leaves A4:D4 with no bottom border (the row-5 top border owns the line).
/// FreeX used to keep both, so the saved file carried an extra border.
/// </summary>
public sealed class BorderPresetSharedEdgeTests
{
    [Fact]
    public void BorderOnTheRowBelow_RemovesTheFacingBottomBorderAbove_AndUndoRestoresIt()
    {
        var (session, sheet) = CreateSession();
        Select(session, sheet, 2, 1, 4, 4);
        session.SetSelectedRangeBorderPreset(CellBorderPreset.Outside).Success.Should().BeTrue();
        Bottom(session, sheet, 4, 2).Should().Be(BorderStyle.Thin);

        Select(session, sheet, 5, 1, 5, 4);
        session.SetSelectedRangeBorderPreset(CellBorderPreset.ThickOutside).Success.Should().BeTrue();

        for (uint col = 1; col <= 4; col++)
        {
            Bottom(session, sheet, 4, col).Should().Be(BorderStyle.None);
            Top(session, sheet, 5, col).Should().Be(BorderStyle.Medium);
        }
        Left(session, sheet, 4, 1).Should().Be(BorderStyle.Thin);

        session.UndoLastEdit().Success.Should().BeTrue();
        Bottom(session, sheet, 4, 2).Should().Be(BorderStyle.Thin);
    }

    [Fact]
    public void BottomBorder_LeavesTheRowBelowsTopBorder_WhenItOnlyDrawsTheBottom()
    {
        var (session, sheet) = CreateSession();
        Select(session, sheet, 1, 1, 1, 1);
        session.SetSelectedRangeBorderPreset(CellBorderPreset.Bottom).Success.Should().BeTrue();
        Select(session, sheet, 3, 1, 3, 1);
        session.SetSelectedRangeBorderPreset(CellBorderPreset.Top).Success.Should().BeTrue();

        Select(session, sheet, 2, 1, 2, 1);
        session.SetSelectedRangeBorderPreset(CellBorderPreset.Left).Success.Should().BeTrue();

        Bottom(session, sheet, 1, 1).Should().Be(BorderStyle.Thin);
        Top(session, sheet, 3, 1).Should().Be(BorderStyle.Thin);
    }

    private static BorderStyle Bottom(WorkbookSession session, Sheet sheet, uint row, uint col) =>
        session.Workbook.GetStyle(sheet.GetEffectiveStyleId(row, col)).BorderBottom.Style;

    private static BorderStyle Top(WorkbookSession session, Sheet sheet, uint row, uint col) =>
        session.Workbook.GetStyle(sheet.GetEffectiveStyleId(row, col)).BorderTop.Style;

    private static BorderStyle Left(WorkbookSession session, Sheet sheet, uint row, uint col) =>
        session.Workbook.GetStyle(sheet.GetEffectiveStyleId(row, col)).BorderLeft.Style;

    private static void Select(WorkbookSession session, Sheet sheet, uint r1, uint c1, uint r2, uint c2) =>
        session.SelectRange(new GridRange(new CellAddress(sheet.Id, r1, c1), new CellAddress(sheet.Id, r2, c2)));

    private static (WorkbookSession Session, Sheet Sheet) CreateSession()
    {
        var workbook = new Workbook("Book");
        workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        return (session, workbook.Sheets.Single());
    }
}
