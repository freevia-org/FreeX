using FluentAssertions;
using FreeX.App.Presentation.Editing;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

/// <summary>
/// The Windows app fits rows to their content again after a paste, a fill-handle drag and a font
/// size change, as Excel does and as the Avalonia shell does (RowFitRule): a fitted row follows
/// its content, taller or shorter; a row set by hand keeps its height. Checked in Excel with column
/// A 10 characters wide and wrapped: paste and fill grow a fitted row to 72.5 pt; font 24 gives
/// 31 pt and going back to 11 gives 14.5 pt.
/// </summary>
public sealed class HostRowRefitTests
{
    private const string LongText = "one two three four five six seven eight nine ten";

    [Fact]
    public void APaste_FitsTheFittedRows_AndLeavesARowSetByHand()
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var (sheet, wrapped) = WrappedSheet(workbook);
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new TextValue(LongText)));
                sheet.GetCell(1, 1)!.StyleId = wrapped;
                sheet.RowHeights[3] = 40;

                window.SheetGrid.SelectedRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
                R49MainWindowTestHarness.Invoke(window, "ExecuteCopy", false);
                window.SheetGrid.SelectedRange = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 3, 1));
                R49MainWindowTestHarness.Invoke(
                    window, "ExecutePaste", PasteMode.All, default(PasteSpecialOptions), false, false);

                sheet.GetCell(2, 1)!.Value.Should().Be(new TextValue(LongText));
                sheet.RowHeights[2].Should().BeGreaterThan(sheet.DefaultRowHeight);
                sheet.AutoFitRowHeights.Should().Contain(2u);
                sheet.RowHeights[3].Should().Be(40, "a row set by hand keeps its height");
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }

    [Fact]
    public void AFillHandleDrag_FitsTheFittedRows_InTheFillsUndoStep()
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var (sheet, wrapped) = WrappedSheet(workbook);
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new TextValue(LongText)));
                sheet.GetCell(1, 1)!.StyleId = wrapped;
                var source = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
                var fill = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 2, 1));

                R49MainWindowTestHarness.Invoke(window, "ExecuteAutofill", source, fill, false);

                sheet.RowHeights[2].Should().BeGreaterThan(sheet.DefaultRowHeight);
                sheet.AutoFitRowHeights.Should().Contain(2u);

                window.ExecuteUndo().Should().BeTrue();

                sheet.GetCell(2, 1).Should().BeNull("one Undo takes back the fill");
                sheet.RowHeights.Should().NotContainKey(2u, "and the refit that came with it");
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }

    [Fact]
    public void ASmallerFontSize_ShrinksAFittedRowBack_AndLeavesARowSetByHand()
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.GetSheetAt(0);
                sheet.DefaultRowHeight = 20;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("x"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("x"));
                sheet.RowHeights[2] = 40;
                window.SheetGrid.SelectedRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 1));

                R49MainWindowTestHarness.Invoke(window, "ApplyFontSizeAndFitRows", 24.0);
                var grown = sheet.RowHeights[1];
                grown.Should().BeGreaterThan(sheet.DefaultRowHeight);
                sheet.AutoFitRowHeights.Should().Contain(1u);

                R49MainWindowTestHarness.Invoke(window, "ApplyFontSizeAndFitRows", 11.0);

                sheet.RowHeights.Should().NotContainKey(1u, "a fitted row shrinks back to the default with the font");
                sheet.AutoFitRowHeights.Should().NotContain(1u);
                sheet.RowHeights[2].Should().Be(40, "a row set by hand keeps its height");
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }

    private static (Sheet Sheet, StyleId Wrapped) WrappedSheet(Workbook workbook)
    {
        var sheet = workbook.GetSheetAt(0);
        sheet.DefaultRowHeight = 20;
        return (sheet, workbook.RegisterStyle(new CellStyle { WrapText = true }));
    }
}
