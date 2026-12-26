using Avalonia.Headless;
using Avalonia.Input;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormulaPointCtrlEnterTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CtrlEnterWhilePointing_CommitsOnlyTheOriginalFormulaCell(bool inline)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("Pointing");
                window.Session.SelectSheet(sheet.Id);
                var source = new CellAddress(sheet.Id, 3, 3);
                var first = new CellAddress(sheet.Id, 3, 4);
                var second = new CellAddress(sheet.Id, 4, 4);
                sheet.SetCell(first, new NumberValue(7));
                sheet.SetCell(second, new NumberValue(9));
                window.Session.SelectCell(source);
                if (inline)
                    window.BeginInlineCellEditForTest(source, "=", 1);
                else
                    window.BeginFormulaEditForTest(source, "=");

                void Press(Key key, KeyModifiers modifiers = KeyModifiers.None)
                {
                    var args = new KeyEventArgs { Key = key, KeyModifiers = modifiers };
                    if (inline)
                        window.RaiseInlineCellEditorKeyDownForTest(args);
                    else
                        window.RaiseFormulaBoxKeyDownForTest(args);
                    args.Handled.Should().BeTrue();
                }

                Press(Key.Right);
                Press(Key.Down, KeyModifiers.Shift);
                window.FormulaBoxTextForTest.Should().Be("=D3:D4");
                window.Session.SelectedRange.Should().Be(new GridRange(first, second));
                window.Session.FormulaEditAddress.Should().Be(source);
                Press(Key.Enter, KeyModifiers.Control);

                sheet.GetCell(source)!.FormulaText.Should().Be("D3:D4");
                sheet.GetValue(first).Should().Be(new NumberValue(7));
                sheet.GetValue(second).Should().Be(new NumberValue(9));
                window.Session.FormulaEditAddress.Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CtrlEnterWithoutPointing_StillFillsTheSelection(bool inline)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("Fill");
                window.Session.SelectSheet(sheet.Id);
                var range = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 4, 2));
                window.Session.SelectRange(range);
                if (inline)
                    window.BeginInlineCellEditForTest(range.Start, "99", 2);
                else
                    window.BeginFormulaEditForTest(range.Start, "99");
                var args = new KeyEventArgs { Key = Key.Enter, KeyModifiers = KeyModifiers.Control };
                if (inline)
                    window.RaiseInlineCellEditorKeyDownForTest(args);
                else
                    window.RaiseFormulaBoxKeyDownForTest(args);
                args.Handled.Should().BeTrue();
                foreach (var address in range.AllCells())
                    sheet.GetValue(address).Should().Be(new NumberValue(99));
                window.Session.SelectedRange.Should().Be(range);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
