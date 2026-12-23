using Avalonia.Headless;
using Avalonia.Input;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FlashFillRepeatShortcutTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task PhysicalF4AfterFlashFillReplansOnNewSelectionAndUndoesSeparately()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("FlashFillRepeat");
            window.Session.SelectSheet(sheet.Id);
            CellAddress At(uint row, uint col) => new(sheet.Id, row, col);
            void Seed(uint row, string source, string example, string next)
            {
                sheet.SetCell(At(row, 1), new TextValue(source));
                sheet.SetCell(At(row, 2), new TextValue(example));
                sheet.SetCell(At(row + 1, 1), new TextValue(next));
            }

            try
            {
                Seed(1, "John Smith", "John", "Jane Doe");
                Seed(6, "Grace Hopper", "Grace", "Alan Turing");
                window.Session.SelectCell(At(2, 2));
                var flash = new KeyEventArgs { Key = Key.E, PhysicalKey = PhysicalKey.E, KeyModifiers = KeyModifiers.Control };
                await window.RaiseKeyDownForTest(flash);
                Assert.True(flash.Handled);
                Assert.Equal(new TextValue("Jane"), sheet.GetValue(2, 2));
                Assert.IsType<BlankValue>(sheet.GetValue(7, 2));

                window.Session.SelectCell(At(7, 2));
                var repeat = new KeyEventArgs { Key = Key.F4, PhysicalKey = PhysicalKey.F4 };
                await window.RaiseKeyDownForTest(repeat);
                Assert.True(repeat.Handled);
                Assert.Equal(new TextValue("Jane"), sheet.GetValue(2, 2));
                Assert.Equal(new TextValue("Alan"), sheet.GetValue(7, 2));

                Assert.True(window.Session.UndoLastEdit().Success);
                Assert.IsType<BlankValue>(sheet.GetValue(7, 2));
                Assert.Equal(new TextValue("Jane"), sheet.GetValue(2, 2));
                Assert.True(window.Session.UndoLastEdit().Success);
                Assert.IsType<BlankValue>(sheet.GetValue(2, 2));
                Assert.Equal(new TextValue("Alan Turing"), sheet.GetValue(7, 1));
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
