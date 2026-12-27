using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.App.Avalonia;
using FreeX.App.Services;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Icons and SVG pictures are stored with a PNG rendering, so these need the production Skia renderer.</summary>
public sealed class SvgPictureInsertPixelTests
{
    private static readonly byte[] Svg = Encoding.UTF8.GetBytes(
        """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 40 20" width="80" height="40"><rect width="40" height="20" fill="#ff0000" /></svg>""");

    [Fact]
    public Task SvgPicture_KeepsVectorOriginalAndAuthoredSize() => Run(async window =>
    {
        window.InsertObjectFilePickerForTest = _ => Task.FromResult<MainWindow.InsertObjectPickedFile?>(
            new MainWindow.InsertObjectPickedFile(
                "logo.svg", "/picker-fixtures/logo.svg",
                () => Task.FromResult<Stream>(new MemoryStream(Svg, writable: false)), new MemoryStream()));

        await window.InsertPictureFromFileForTestAsync();

        var picture = window.Session.ActiveSheet.Pictures.Should().ContainSingle().Subject;
        picture.ContentType.Should().Be("image/png");
        using var png = SKBitmap.Decode(picture.ImageBytes);
        (png.Width, png.Height).Should().Be((256, 128));
        png.GetPixel(128, 64).Should().Be(SKColors.Red);
        picture.SvgImageBytes.Should().Equal(Svg);
        (picture.Width, picture.Height).Should().Be((80d, 40d));
    });

    [Fact]
    public Task IconGallery_FiltersAndInsertsTheChosenIconOnGroupedSheets() => Run(async window =>
    {
        var session = window.Session;
        var first = session.ActiveSheet;
        var second = session.Workbook.AddSheet("Second");
        session.SelectAllVisibleSheets();
        var workflow = window.InsertIconGalleryForTestAsync();
        try
        {
            await Drain();
            var dialog = Dialog(window, "InsertIconsDialog");
            var allIcons = Tiles(dialog).Length;
            allIcons.Should().BeGreaterThan(20);

            Find<TextBox>(dialog, "InsertIconsSearchBox").Text = "chart";
            await Drain();
            var matches = Tiles(dialog);
            matches.Length.Should().BeInRange(1, allIcons - 1);
            matches.Should().OnlyContain(tile =>
                AutomationProperties.GetName(tile)!.Contains("chart", StringComparison.OrdinalIgnoreCase));

            Click(matches[0]);
            Click(dialog.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault));
            await workflow;
        }
        finally
        {
            CloseOwned(window);
            await workflow;
        }

        foreach (var sheet in new[] { first, second })
        {
            var picture = sheet.Pictures.Should().ContainSingle().Subject;
            picture.SvgImageBytes.Should().NotBeNullOrEmpty();
            Math.Max(picture.Width, picture.Height).Should().BeApproximately(96, 0.01);
        }

        session.UndoLastEdit().Success.Should().BeTrue();
        first.Pictures.Should().BeEmpty();
        second.Pictures.Should().BeEmpty();
    });

    private static Button[] Tiles(Window dialog) =>
        dialog.GetVisualDescendants().OfType<WrapPanel>().First().Children.OfType<Button>().ToArray();

    private static Window Dialog(MainWindow owner, string id) =>
        owner.OwnedWindows.Single(window => AutomationProperties.GetAutomationId(window) == id);

    private static T Find<T>(Control root, string id) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void CloseOwned(MainWindow window)
    {
        foreach (var dialog in window.OwnedWindows.ToArray())
            dialog.Close();
    }

    private static async Task Drain()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await Task.Delay(10);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }

    private static Task Run(Func<MainWindow, Task> test) => AvaloniaParityCaptureSession.Session.Dispatch(async () =>
    {
        var window = new MainWindow([], null!, new FreeXOptionsRuntimeSession(load: static () => new AppOptions(), save: static _ => true));
        window.ReplaceSession(new WorkbookSessionFactory().CreateNew(600, 800, includeObjects: false));
        try
        {
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            await test(window);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }

        return true;
    }, CancellationToken.None);
}
