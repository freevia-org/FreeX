using Avalonia.Headless;
using Avalonia.Input;
using Avalonia;
using Avalonia.VisualTree;
using FreeX.Core.Model;
using FreeX.Core.IO;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class OleObjectDeleteTests
{
    [Fact]
    public void GenericPackage_ExtractsOriginalFileAndRejectsInvalidPayload()
    {
        byte[] source = [0, 1, 2, 0xFE, 0xFF];
        var package = OlePackagePayloadBuilder.Create("sample.dat", "/source/sample.dat", source);
        OlePackagePayloadBuilder.TryExtract(package, out var name, out var bytes).Should().BeTrue();
        name.Should().Be("sample.dat");
        bytes.Should().Equal(source);
        OlePackagePayloadBuilder.TryExtract(null, out _, out _).Should().BeFalse();
        OlePackagePayloadBuilder.TryExtract([1, 2, 3], out _, out _).Should().BeFalse();
        var damaged = new byte[512];
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(damaged, 0);
        OlePackagePayloadBuilder.TryExtract(damaged, out _, out _).Should().BeFalse();
    }

    [Fact]
    public async Task RightClickEmbeddedObject_SelectsPackageForSaving()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        await session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var command = FreeX.App.Services.EmbeddedObjectInsertion.Create(sheet, new CellAddress(sheet.Id, 2, 2),
                    "sample.dat", "sample.dat", [1, 2, 3]);
                window.Session.ExecuteReviewCommand(command).Success.Should().BeTrue();
                window.Show();
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                typeof(MainWindow).GetMethod("RefreshShell", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(window, ["test"]);
                window.UpdateLayout();
                var visual = window.GetVisualDescendants().OfType<OleObjectPreviewVisual>().First();
                var point = visual.TranslatePoint(new Point(visual.Bounds.Width / 2, visual.Bounds.Height / 2), window)!.Value;
                window.MouseMove(point, RawInputModifiers.None);
                window.MouseDown(point, MouseButton.Right, RawInputModifiers.RightMouseButton);
                window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
                var getPackage = typeof(MainWindow).GetMethod("GetSelectedEmbeddedPackage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                ((byte[]?)getPackage.Invoke(window, null)).Should().NotBeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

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
