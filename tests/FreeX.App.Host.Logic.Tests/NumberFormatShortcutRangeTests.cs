using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

/// <summary>
/// Ctrl+Shift+# / % / ^ format every cell of the selected range, as Excel does: a live run left
/// the second cell of A1:A2 (and, for the date shortcut, both cells) in General.
/// </summary>
public sealed class NumberFormatShortcutRangeTests
{
    [Theory]
    [InlineData(NumberFormatShortcut.Date, "45000", "45500.75", "d-mmm-yy")]
    [InlineData(NumberFormatShortcut.Percentage, "0.125", "2", "0%")]
    [InlineData(NumberFormatShortcut.Scientific, "123456", "0.00042", "0.00E+00")]
    [InlineData(NumberFormatShortcut.Number, "1234.567", "-0.5", "#,##0.00")]
    public void NumberFormatShortcut_FormatsEveryCellOfTheSelection(
        NumberFormatShortcut shortcut, string first, string second, string format)
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.GetSheetAt(0);
                var a1 = new CellAddress(sheet.Id, 1, 1);
                var a2 = new CellAddress(sheet.Id, 2, 1);
                sheet.SetCell(a1, new TextValue(first));
                sheet.SetCell(a2, new TextValue(second));

                R49MainWindowTestHarness.Invoke(window, "SetActiveCell", a1);
                R49MainWindowTestHarness.Invoke(window, "ExtendSelection", a1, a2);
                R49MainWindowTestHarness.Invoke(window, "ApplyNumberFormatShortcut", shortcut);

                workbook.GetStyle(sheet.GetCell(a1)!.StyleId).NumberFormat.Should().Be(format);
                workbook.GetStyle(sheet.GetCell(a2)!.StyleId).NumberFormat.Should().Be(format);
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }
}
