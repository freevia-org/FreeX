using Avalonia.Headless;
using Avalonia.Input;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class OleObjectDeleteTests
{
    [Fact]
    public async Task DeleteSelectedOleObject_PreservesCellAndUndoRestoresObject()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        await session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var address = new CellAddress(sheet.Id, 2, 2);
                sheet.SetCell(address, new NumberValue(99));
                var item = new OleObjectModel();
                sheet.OleObjects.Add(item);
                window.SelectDrawingObjectForTest(SelectionPaneObjectKind.OleObject, item.Id, address);

                await window.RaiseKeyDownForTest(new KeyEventArgs { Key = Key.Delete });

                sheet.OleObjects.Should().NotContain(item);
                sheet.GetCell(address)!.Value.Should().Be(new NumberValue(99));
                window.SelectedDrawingObjectKindForTest.Should().BeNull();
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                sheet.OleObjects.Should().Contain(item);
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
