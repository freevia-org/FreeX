using System.Reflection;
using System.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.App.Avalonia;
using FreeX.Core.IO;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

public sealed class EmbeddedImagePreviewPixelTests
{
    [Fact]
    public Task CachedPreviewPreservesImagePixelsAndAspectRatio() =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            using var source = new SKBitmap(8, 4);
            using (var canvas = new SKCanvas(source))
            {
                canvas.Clear(SKColors.Red);
                using var blue = new SKPaint { Color = SKColors.Blue };
                canvas.DrawRect(4, 0, 4, 4, blue);
            }
            using var image = SKImage.FromBitmap(source);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            var method = typeof(MainWindow).GetMethod("TryCreateEmbeddedImagePreview", BindingFlags.Static | BindingFlags.NonPublic)!;
            var result = method.Invoke(null, [encoded.ToArray()]);
            result.Should().NotBeNull();
            var preview = ((byte[] Png, FreeX.App.Services.PictureInsertionSize Size))result!;
            preview.Size.Width.Should().BeApproximately(8, .01);
            preview.Size.Height.Should().BeApproximately(4, .01);
            using var decoded = SKBitmap.Decode(preview.Png);
            decoded.GetPixel(1, 1).Should().Be(SKColors.Red);
            decoded.GetPixel(6, 1).Should().Be(SKColors.Blue);
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task InsertObject_CachesNamedIconAndOriginalFile() => AvaloniaParityCaptureSession.Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        byte[] source = [1, 2, 3, 4, 5];
        window.InsertObjectFilePickerForTest = _ => Task.FromResult<MainWindow.InsertObjectPickedFile?>(
            new MainWindow.InsertObjectPickedFile("Budget.dat", "/fixtures/Budget.dat",
                () => Task.FromResult<Stream>(new MemoryStream(source)), new MemoryStream()));
        try
        {
            window.Show();
            var sheet = window.Session.ActiveSheet;
            var workflow = window.ShowInsertObjectForTestAsync();
            await Drain();
            var dialog = window.OwnedWindows.Single(w => AutomationProperties.GetAutomationId(w) == "WfInsertObjectDialog");
            Click(dialog, "WfInsertObjectBrowseButton");
            await Drain();
            Click(dialog, "WfInsertObjectInsertButton");
            await workflow.WaitAsync(TimeSpan.FromSeconds(10));

            var item = sheet.OleObjects.Single();
            item.DisplayAsIcon.Should().BeTrue();
            OlePackagePayloadBuilder.TryExtract(item.EmbeddedPackageBytes, out var name, out var bytes).Should().BeTrue();
            name.Should().Be("Budget.dat");
            bytes.Should().Equal(source);
            using var bitmap = SKBitmap.Decode(item.PreviewImageBytes);
            bitmap.Should().NotBeNull();
            bitmap!.Width.Should().Be(160);
            bitmap.Height.Should().Be(120);
            var captionInk = Enumerable.Range(78, 40).Sum(y =>
                Enumerable.Range(4, 152).Count(x => bitmap.GetPixel(x, y).Red < 100));
            captionInk.Should().BeGreaterThan(15);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);

    private static void Click(Window dialog, string id) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == id)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task Drain()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await Task.Delay(10);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }
}
