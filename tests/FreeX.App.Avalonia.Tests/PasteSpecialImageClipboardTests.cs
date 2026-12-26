using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeX.App.Presentation.Editing;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PasteSpecialImageClipboardTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ImageOnlyClipboard_OffersPictureAndPastesIt()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow(
                [], WorkbookShareSheetServiceFactory.Create("macOS Share Sheet"),
                WorkbookFileAccessServiceFactory.Create(),
                PlatformPrintServiceSelector.Select(windowsFactory: null,
                    cupsFactory: static () => new CupsPrintService(discoveryMode: CupsPrinterDiscoveryMode.DestinationNames)),
                new ImageClipboard());
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var before = sheet.Pictures.Count;
                var method = typeof(MainWindow).GetMethod("ShowPasteSpecialDialogAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                var paste = (Task)method.Invoke(window, null)!;
                var dialog = window.OwnedWindows.Single(w => w.IsVisible);
                var radios = dialog.GetVisualDescendants().OfType<RadioButton>().ToArray();
                radios.Count(r => r.IsEnabled).Should().Be(1);
                var picture = radios.Single(r => r.IsEnabled);
                picture.IsChecked.Should().BeTrue();
                picture.Tag.Should().BeOfType<PasteSpecialChoiceDescriptor>()
                    .Which.Mode.Should().Be(PasteSpecialDialogMode.Picture);
                dialog.GetVisualDescendants().OfType<CheckBox>().Should().OnlyContain(c => !c.IsEnabled);
                var ok = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault);
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await paste;
                sheet.Pictures.Count.Should().Be(before + 1);
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    if (owned.IsVisible) owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    private sealed class ImageClipboard : IPlatformClipboard
    {
        private static readonly PlatformClipboardImage Image = new(
            Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="), 1, 1);

        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(
            PlatformClipboardReadRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Success(
                new PlatformClipboardContent(Image: request.IncludeImage ? Image : null)));

        public ValueTask<PlatformClipboardWriteResult> WriteAsync(
            PlatformClipboardContent content, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Success());

        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Success());
    }
}
