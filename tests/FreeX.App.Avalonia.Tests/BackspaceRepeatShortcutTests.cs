using Avalonia.Headless;
using Avalonia.Input;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class BackspaceRepeatShortcutTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task PhysicalF4AfterBackspaceClearsNewCellAndUndoesSeparately()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("BackspaceRepeat");
            window.Session.SelectSheet(sheet.Id);
            var first = new CellAddress(sheet.Id, 1, 1);
            var second = new CellAddress(sheet.Id, 3, 2);
            sheet.SetCell(first, new TextValue("Original"));
            sheet.SetCell(second, new TextValue("Repeated"));
            try
            {
                window.SelectCellForTest(first);
                var backspace = new KeyEventArgs { Key = Key.Back, PhysicalKey = PhysicalKey.Backspace };
                await window.RaiseKeyDownForTest(backspace);
                Assert.True(backspace.Handled);
                Assert.Equal(first, window.Session.FormulaEditAddress);
                Assert.IsType<BlankValue>(sheet.GetValue(first));

                var escape = new KeyEventArgs { Key = Key.Escape, PhysicalKey = PhysicalKey.Escape };
                window.RaiseInlineCellEditorKeyDownForTest(escape);
                Assert.True(escape.Handled);
                Assert.Null(window.Session.FormulaEditAddress);
                Assert.IsType<BlankValue>(sheet.GetValue(first));

                window.SelectCellForTest(second);
                var repeat = new KeyEventArgs { Key = Key.F4, PhysicalKey = PhysicalKey.F4 };
                await window.RaiseKeyDownForTest(repeat);
                Assert.True(repeat.Handled);
                Assert.IsType<BlankValue>(sheet.GetValue(first));
                Assert.IsType<BlankValue>(sheet.GetValue(second));

                Assert.True(window.Session.UndoLastEdit().Success);
                Assert.Equal(new TextValue("Repeated"), sheet.GetValue(second));
                Assert.IsType<BlankValue>(sheet.GetValue(first));
                Assert.True(window.Session.UndoLastEdit().Success);
                Assert.Equal(new TextValue("Original"), sheet.GetValue(first));
                Assert.Equal(new TextValue("Repeated"), sheet.GetValue(second));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }
}
