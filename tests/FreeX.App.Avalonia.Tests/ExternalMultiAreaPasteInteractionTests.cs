using Avalonia.Headless;
using Avalonia.Input;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ExternalMultiAreaPasteInteractionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task PasteShortcutAppliesExternalTextToEverySelectedArea()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow(
                [], WorkbookShareSheetServiceFactory.Create("macOS Share Sheet"),
                WorkbookFileAccessServiceFactory.Create(),
                PlatformPrintServiceSelector.Select(windowsFactory: null,
                    cupsFactory: static () => new CupsPrintService(discoveryMode: CupsPrinterDiscoveryMode.DestinationNames)),
                new TextClipboard());
            try
            {
                var sheet = window.Session.Workbook.AddSheet("Paste");
                window.Session.SelectSheet(sheet.Id);
                var first = GridRange.Parse("A1:B1", sheet.Id);
                var second = GridRange.Parse("D4:E4", sheet.Id);
                window.Session.SelectRanges(second, [first, second]);

                await window.RaiseKeyDownForTest(new KeyEventArgs { Key = Key.V, KeyModifiers = KeyModifiers.Control });

                foreach (var range in new[] { first, second })
                {
                    sheet.GetValue(range.Start).Should().Be(new TextValue("one"));
                    sheet.GetValue(range.End).Should().Be(new TextValue("two"));
                }
                window.Session.SelectedRanges.Should().Equal(first, second);
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                sheet.GetCell(first.Start).Should().BeNull();
                sheet.GetCell(second.Start).Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    private sealed class TextClipboard : IPlatformClipboard
    {
        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(
            PlatformClipboardReadRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Success(
                new PlatformClipboardContent(Text: request.IncludeText ? "one\ttwo" : null)));

        public ValueTask<PlatformClipboardWriteResult> WriteAsync(
            PlatformClipboardContent content, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Success());

        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Success());
    }
}
