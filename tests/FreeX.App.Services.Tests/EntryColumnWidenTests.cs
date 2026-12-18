using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Excel widens a default-width column when a typed number picks up a number format that would not
/// fit (checked in desktop Excel: "$1,234.50" in a fresh column makes it 8.71 wide), keeps the width
/// when the text fits, and never changes a column the user sized.
/// </summary>
public sealed class EntryColumnWidenTests
{
    [Theory]
    [InlineData("$1,234.50", 8.71)]
    [InlineData("12/16/2026", 9.71)]
    [InlineData("$123.50", null)]
    [InlineData("1,234", null)]
    [InlineData("Some long text here", null)]
    public void TypedFormattedNumber_WidensADefaultColumnOnlyWhenItWouldNotFit(string typed, double? expectedWidth)
    {
        var (session, sheet) = CreateSession();
        using var culture = TestCultureScope.CurrentCulture("en-US");

        session.CommitCellText(typed).Success.Should().BeTrue();

        if (expectedWidth is { } width)
            sheet.ColumnWidths[1].Should().BeApproximately(width, 0.005);
        else
            sheet.ColumnWidths.Should().NotContainKey(1u);
    }

    [Fact]
    public void TypedFormattedNumber_LeavesAUserSizedColumnAlone_AndUndoRemovesTheWidening()
    {
        var (session, sheet) = CreateSession();
        using var culture = TestCultureScope.CurrentCulture("en-US");

        session.CommitCellText("$1,234.50").Success.Should().BeTrue();
        sheet.ColumnWidths.Should().ContainKey(1u);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.ColumnWidths.Should().NotContainKey(1u);

        sheet.ColumnWidths[1] = 5;
        session.CommitCellText("$1,234.50").Success.Should().BeTrue();
        sheet.ColumnWidths[1].Should().Be(5);
    }

    private static (WorkbookSession Session, Sheet Sheet) CreateSession()
    {
        var workbook = new Workbook("Book");
        workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var sheet = workbook.Sheets.Single();
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        session.SelectCell(new CellAddress(sheet.Id, 1, 1));
        return (session, sheet);
    }
}
