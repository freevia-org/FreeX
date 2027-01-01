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
    public void TypingAndItsRefit_AreOneUndoStep()
    {
        var (session, sheet) = WrappedA1();
        var stepsBefore = session.UndoStackDepth;

        session.CommitCellText(LongText).Success.Should().BeTrue();
        sheet.RowHeights.Should().ContainKey(1u);
        session.UndoStackDepth.Should().Be(stepsBefore + 1, "Excel undoes the text and the row height together");

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(1, 1).Should().Be(new TextValue("x"));
        sheet.RowHeights.Should().NotContainKey(1u);

        session.RedoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(1, 1).Should().Be(new TextValue(LongText));
        sheet.AutoFitRowHeights.Should().Contain(1u);
        sheet.RowHeights.Should().ContainKey(1u);
    }

    [Fact]
    public void AFillAndItsRefit_AreOneUndoStep()
    {
        var (session, sheet) = WrappedA1();
        session.CommitCellText(LongText).Success.Should().BeTrue();
        session.SelectRange(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 1)));
        session.FillSelectedRange(FillCellsDirection.Down).Success.Should().BeTrue();
        sheet.RowHeights.Should().ContainKey(2u);

        session.UndoLastEdit().Success.Should().BeTrue();

        sheet.GetCell(2, 1).Should().BeNull();
        sheet.RowHeights.Should().NotContainKey(2u);
        sheet.GetValue(1, 1).Should().Be(new TextValue(LongText), "only the fill is undone");
    }

    [Fact]
    public void ASmallerFontSize_ShrinksAFittedRowBack_AndLeavesARowSetByHand()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        sheet.DefaultRowHeight = 20;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("x"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("x"));
        sheet.RowHeights[2] = 40;
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        session.SelectRange(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 1)));

        session.SetSelectedRangeFontSize(24).Success.Should().BeTrue();
        sheet.RowHeights[1].Should().BeGreaterThan(sheet.DefaultRowHeight);
        sheet.AutoFitRowHeights.Should().Contain(1u);

        session.SetSelectedRangeFontSize(11).Success.Should().BeTrue();

        sheet.RowHeights.Should().NotContainKey(1u, "Excel: font 24 gives 31pt, back to 11 gives 14.5pt");
        sheet.AutoFitRowHeights.Should().NotContain(1u);
        sheet.RowHeights[2].Should().Be(40, "a row set by hand keeps its height");
    }

    [Fact]
    public void ASmallerFontSize_KeepsWhatTheRestOfTheRowNeeds()
    {
        var (session, sheet) = WrappedA1();
        session.CommitCellText(LongText).Success.Should().BeTrue();
        var wrappedHeight = sheet.RowHeights[1];
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("y"));
        session.SelectRange(new GridRange(new CellAddress(sheet.Id, 1, 2), new CellAddress(sheet.Id, 1, 2)));

        session.SetSelectedRangeFontSize(8).Success.Should().BeTrue();

        sheet.RowHeights[1].Should().Be(wrappedHeight, "the wrapped text in A1 still needs its height");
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

    // Saved by FreeX 0.9.1, which grew rows without marking them: row 1 grew to fit wrapped text
    // typed into it, row 9 when wrap was turned on; row 3 is a banner set to 45pt by hand, row 5 a
    // 6pt spacer, and row 7 holds one wrapped "x" in a row made 60pt by hand.
    private static WorkbookSession Open091File()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "FreeX091RowHeights.fxl");
        var workbook = new FreeX.Core.IO.NativeJsonAdapter().Load(File.OpenRead(path));
        workbook.ActiveSheetIndex = 0;
        return new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
    }

    [Fact]
    public void AFileFrom091_HasTheRowsItGrewFitted_AndTheRowsSetByHandNot()
    {
        var session = Open091File();
        var sheet = session.Workbook.Sheets[0];

        sheet.AutoFitRowHeights.Should().BeEquivalentTo([1u, 9u]);
        (sheet.RowHeights[3], sheet.RowHeights[5], sheet.RowHeights[7]).Should().Be((60, 8, 80));
        sheet.RowFitUnknown.Should().BeFalse();
        session.IsDirty.Should().BeFalse("opening a file does not change it");
    }

    [Fact]
    public void AFileFrom091_GrowsTheRowsItGrew_AndLeavesTheOthers()
    {
        var session = Open091File();
        var sheet = session.Workbook.Sheets[0];
        var grown = sheet.RowHeights[1];

        session.SelectRange(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1)));
        session.CommitCellText(LongText + " " + LongText).Success.Should().BeTrue();
        session.SelectRange(new GridRange(new CellAddress(sheet.Id, 7, 1), new CellAddress(sheet.Id, 7, 1)));
        session.CommitCellText(LongText).Success.Should().BeTrue();

        sheet.RowHeights[1].Should().BeGreaterThan(grown);
        sheet.RowHeights[7].Should().Be(80);
    }

    [Fact]
    public void ALargeSheetFrom091_IsDecidedQuickly()
    {
        var workbook = new Workbook("Big");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var wrap = workbook.RegisterStyle(new CellStyle { WrapText = true });
        for (uint row = 1; row <= 50_000; row++)
        {
            for (uint col = 1; col <= 20; col++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), new TextValue(col == 1 ? LongText : "v"));
            sheet.GetCell(row, 1)!.StyleId = wrap;
            sheet.RowHeights[row] = row % 2 == 0 ? 60 : 30;
        }
        sheet.RowFitUnknown = true;

        var watch = System.Diagnostics.Stopwatch.StartNew();
        FreeX.App.Services.Ribbon.RowFitRule.ResolveUnknownFits(workbook, sheet);
        watch.Stop();

        // About 0.8 s on its own; the bound leaves room for a loaded test machine.
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15));
        sheet.RowFitUnknown.Should().BeFalse();
        sheet.AutoFitRowHeights.Should().HaveCount(50_000, "every row is shorter than its wrapped text needs, so 0.9 would have grown it");
    }

    [Fact]
    public void WrapTextOnAColumnOfALargeSheet_StaysQuick()
    {
        var workbook = new Workbook("Big");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        for (uint row = 1; row <= 50_000; row++)
            for (uint col = 1; col <= 20; col++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), new TextValue(col == 1 ? LongText : "v"));
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Big.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        session.SelectRange(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, CellAddress.MaxRow, 1)));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        session.SetSelectedRangeWrapText(true).Success.Should().BeTrue();
        watch.Stop();

        sheet.AutoFitRowHeights.Should().HaveCount(50_000);
        // About 0.6 s on its own; one command per row took 6.4 s. The bound leaves room for a
        // loaded test machine.
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15));
        var fitted = sheet.RowHeights[1];
        FreeX.App.Services.Ribbon.RowFitRule.CreateRefitCommands(
                sheet,
                Enumerable.Range(1, 50_000).Select(row => (uint)row),
                (row, col) => new FreeX.Core.Commands.AutoFitCellText(col == 1 ? LongText + " " + LongText : "v", col == 1),
                workbook: workbook,
                isPending: (_, col) => col == 1)
            .Should().ContainSingle("rows fitted to one height share one command")
            .Which.Should().BeOfType<SetRowHeightCommand>();
        fitted.Should().BeGreaterThan(sheet.DefaultRowHeight);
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
