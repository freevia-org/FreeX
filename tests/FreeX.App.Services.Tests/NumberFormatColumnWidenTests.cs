using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Like Excel, applying a number format widens a default-width column whose numbers would
/// otherwise show as "####" (Ctrl+Shift+# on 45000 shows 15-Mar-23), and leaves a column the
/// user sized alone.
/// </summary>
public sealed class NumberFormatColumnWidenTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NumberFormat_RewidensAnEntrySizedColumn_AndHistoryRestoresOwnership(bool useFormatDialog)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        using var culture = TestCultureScope.CurrentCulture("en-US");
        session.SelectCell(new CellAddress(sheet.Id, 1, 1));
        session.CommitCellText("123456789").Success.Should().BeTrue();
        var entryWidth = sheet.ColumnWidths[1];
        sheet.EntryWidenedColumns.Should().Contain(1u);

        var result = useFormatDialog
            ? session.ApplySelectedRangeCompactFormat(new StyleDiff(NumberFormat: "#,##0.0000"), null)
            : session.SetSelectedRangeNumberFormat("#,##0.0000");
        result.Success.Should().BeTrue();
        var formatWidth = sheet.ColumnWidths[1];
        formatWidth.Should().BeGreaterThan(entryWidth);
        sheet.EntryWidenedColumns.Should().Contain(1u);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.ColumnWidths[1].Should().Be(entryWidth);
        sheet.EntryWidenedColumns.Should().Contain(1u);
        session.RedoLastEdit().Success.Should().BeTrue();
        sheet.ColumnWidths[1].Should().Be(formatWidth);
        sheet.EntryWidenedColumns.Should().Contain(1u);
    }

    [Fact]
    public void PreviouslyAutoSizedColumn_NeverShrinksForShorterFormats()
    {
        var (workbook, sheet, range) = Create(45000);
        sheet.ColumnWidths[1] = 30;
        sheet.EntryWidenedColumns.Add(1);
        SelectionStyleCommandPlanner.CreateNumberFormatColumnWidenCommands(
            workbook, [sheet.Id], [range], new StyleDiff(NumberFormat: "0.00")).Should().BeEmpty();
    }

    [Fact]
    public void DateFormat_WidensADefaultColumnThatWouldShowHashes()
    {
        var (workbook, sheet, range) = Create(45000);

        var commands = SelectionStyleCommandPlanner.CreateNumberFormatColumnWidenCommands(
            workbook, [sheet.Id], [range], new StyleDiff(NumberFormat: "d-mmm-yy"));

        commands.Should().ContainSingle().Which.Should().BeOfType<SetColumnWidthCommand>();
    }

    [Fact]
    public void FormatThatFits_LeavesTheColumnAlone()
    {
        var (workbook, sheet, range) = Create(0.5);

        SelectionStyleCommandPlanner.CreateNumberFormatColumnWidenCommands(
            workbook, [sheet.Id], [range], new StyleDiff(NumberFormat: "0%")).Should().BeEmpty();
    }

    [Fact]
    public void ColumnTheUserSized_IsNotWidened()
    {
        var (workbook, sheet, range) = Create(45000);
        sheet.ColumnWidths[1] = 5;

        SelectionStyleCommandPlanner.CreateNumberFormatColumnWidenCommands(
            workbook, [sheet.Id], [range], new StyleDiff(NumberFormat: "d-mmm-yy")).Should().BeEmpty();
    }

    private static (Workbook, Sheet, GridRange) Create(double value)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var a1 = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(a1, new NumberValue(value));
        return (workbook, sheet, new GridRange(a1, a1));
    }
}
