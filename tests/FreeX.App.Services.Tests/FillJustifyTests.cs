using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class FillJustifyTests
{
    [Fact]
    public void BlankRowsSeparateParagraphsAndUndoRestoresTheirPositions()
    {
        var (session, sheet) = Create();
        using var lifetime = session;
        sheet.ColumnWidths[1] = 30;
        Set(sheet, 1, 1, "one");
        Set(sheet, 2, 1, "two");
        Set(sheet, 4, 1, "three");
        Set(sheet, 5, 1, "four");
        session.SelectRange(GridRange.Parse("A1:A5", sheet.Id));

        var plan = session.PlanFillJustify();
        plan.Error.Should().BeNull();
        session.ExecuteCommandPreservingSelection(plan.Command!).Success.Should().BeTrue();
        Text(sheet, 1, 1).Should().Be("one two");
        sheet.GetValue(2, 1).Should().BeOfType<BlankValue>();
        Text(sheet, 3, 1).Should().Be("three four");
        sheet.GetValue(4, 1).Should().BeOfType<BlankValue>();
        sheet.GetValue(5, 1).Should().BeOfType<BlankValue>();

        session.UndoLastEdit().Success.Should().BeTrue();
        Text(sheet, 2, 1).Should().Be("two");
        sheet.GetValue(3, 1).Should().BeOfType<BlankValue>();
        Text(sheet, 4, 1).Should().Be("three");
        Text(sheet, 5, 1).Should().Be("four");
    }

    [Fact]
    public void ExpandedParagraphKeepsItsSeparatorAndReportsOverflow()
    {
        var (session, sheet) = Create();
        using var lifetime = session;
        sheet.ColumnWidths[1] = 5;
        Set(sheet, 1, 1, "one two three four");
        Set(sheet, 3, 1, "last");
        session.SelectRange(GridRange.Parse("A1:A3", sheet.Id));

        var plan = session.PlanFillJustify();
        plan.Error.Should().BeNull();
        plan.ExtendsSelection.Should().BeTrue();
        session.ExecuteCommandPreservingSelection(plan.Command!).Success.Should().BeTrue();
        var last = sheet.EnumerateCells().Single(item => item.Cell.Value is TextValue { Value: "last" });
        last.Address.Row.Should().BeGreaterThan(3);
        sheet.GetValue(last.Address.Row - 1, 1).Should().BeOfType<BlankValue>();
    }

    [Fact]
    public void TextFromSelectedRowsIsReflowedAndUndoRestoresIt()
    {
        var (session, sheet) = Create();
        using var lifetime = session;
        sheet.ColumnWidths[1] = 8.43;
        Set(sheet, 1, 1, "one");
        Set(sheet, 2, 1, "two");
        Set(sheet, 3, 1, "three");
        session.SelectRange(GridRange.Parse("A1:A3", sheet.Id));

        var plan = session.PlanFillJustify();
        plan.Error.Should().BeNull();
        plan.ExtendsSelection.Should().BeFalse();
        session.ExecuteCommandPreservingSelection(plan.Command!).Success.Should().BeTrue();
        Text(sheet, 1, 1).Should().Be("one two");
        Text(sheet, 2, 1).Should().Be("three");
        sheet.GetValue(3, 1).Should().BeOfType<BlankValue>();
        session.UndoLastEdit().Success.Should().BeTrue();
        Text(sheet, 1, 1).Should().Be("one");
        Text(sheet, 2, 1).Should().Be("two");
        Text(sheet, 3, 1).Should().Be("three");
        session.RedoLastEdit().Success.Should().BeTrue();
        Text(sheet, 1, 1).Should().Be("one two");
    }

    [Fact]
    public void SelectedColumnWidthsControlReflowAndOverflowIsReportedBeforeEditing()
    {
        var (session, sheet) = Create();
        using var lifetime = session;
        sheet.ColumnWidths[1] = 5;
        sheet.ColumnWidths[2] = 20;
        Set(sheet, 1, 1, "one two three four five six");
        session.SelectRange(GridRange.Parse("A1:B1", sheet.Id));
        var wide = session.PlanFillJustify();
        wide.ExtendsSelection.Should().BeFalse();
        session.SelectRange(GridRange.Parse("A1:A1", sheet.Id));
        var narrow = session.PlanFillJustify();
        narrow.ExtendsSelection.Should().BeTrue();
        narrow.OverwritesBelowSelection.Should().BeFalse();
        Text(sheet, 1, 1).Should().Be("one two three four five six");
    }

    [Fact]
    public void NonTextOrOccupiedAdditionalColumnsAreRejectedWithoutChanges()
    {
        var (session, sheet) = Create();
        using var lifetime = session;
        Set(sheet, 1, 1, "text");
        Set(sheet, 1, 2, "keep");
        session.SelectRange(GridRange.Parse("A1:B2", sheet.Id));
        session.PlanFillJustify().Error!.ResourceKey.Should().Be("FillJustify_TextOnly");
        Text(sheet, 1, 2).Should().Be("keep");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(42));
        session.PlanFillJustify().Error!.ResourceKey.Should().Be("FillJustify_TextOnly");
    }

    [Fact]
    public void ProtectedCellsAreNotChanged()
    {
        var (session, sheet) = Create();
        using var lifetime = session;
        Set(sheet, 1, 1, "one");
        Set(sheet, 2, 1, "two");
        sheet.IsProtected = true;
        session.SelectRange(GridRange.Parse("A1:A2", sheet.Id));
        var plan = session.PlanFillJustify();
        session.ExecuteCommandPreservingSelection(plan.Command!).Success.Should().BeFalse();
        Text(sheet, 1, 1).Should().Be("one");
        Text(sheet, 2, 1).Should().Be("two");
    }

    [Fact]
    public void OverflowReportsExistingDataAndUndoRestoresItAfterConfirmation()
    {
        var (session, sheet) = Create();
        using var lifetime = session;
        sheet.ColumnWidths[1] = 5;
        Set(sheet, 1, 1, "one two three four five six");
        Set(sheet, 2, 1, "keep");
        session.SelectRange(GridRange.Parse("A1:A1", sheet.Id));

        var plan = session.PlanFillJustify();
        plan.Error.Should().BeNull();
        plan.ExtendsSelection.Should().BeTrue();
        plan.OverwritesBelowSelection.Should().BeTrue();
        Text(sheet, 2, 1).Should().Be("keep");
        session.ExecuteCommandPreservingSelection(plan.Command!).Success.Should().BeTrue();
        Text(sheet, 2, 1).Should().NotBe("keep");
        session.UndoLastEdit().Success.Should().BeTrue();
        Text(sheet, 2, 1).Should().Be("keep");
    }

    private static void Set(Sheet sheet, uint row, uint col, string text) =>
        sheet.SetCell(new CellAddress(sheet.Id, row, col), new TextValue(text));

    private static string Text(Sheet sheet, uint row, uint col) =>
        ((TextValue)sheet.GetValue(row, col)).Value;

    private static (WorkbookSession Session, Sheet Sheet) Create()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        return (session, sheet);
    }
}
