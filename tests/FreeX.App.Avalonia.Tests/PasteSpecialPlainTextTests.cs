using System.Reflection;
using System.Threading;
using Avalonia.Headless;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PasteSpecialPlainTextTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task TextPaste_UsesPlainTextEvenWhenHtmlHasDifferentCellBoundaries() =>
        Session.Dispatch(async () =>
        {
            var clipboard = new ConflictingClipboard();
            var window = new MainWindow(
                [], WorkbookShareSheetServiceFactory.Create("macOS Share Sheet"),
                WorkbookFileAccessServiceFactory.Create(),
                PlatformPrintServiceSelector.Select(windowsFactory: null,
                    cupsFactory: static () => new CupsPrintService(discoveryMode: CupsPrinterDiscoveryMode.DestinationNames)),
                clipboard);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("PlainText");
                window.Session.SelectSheet(sheet.Id);
                var a1 = new CellAddress(sheet.Id, 1, 1);
                window.Session.SelectCell(a1);

                var method = typeof(MainWindow).GetMethod("PasteSpecialExternalTextFromClipboardAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                await (Task)method.Invoke(window, ["Text"])!;

                sheet.GetValue(a1).Should().Be(new TextValue("first"));
                sheet.GetValue(new CellAddress(sheet.Id, 1, 2)).Should().Be(new TextValue("second"));
                sheet.GetValue(new CellAddress(sheet.Id, 2, 1)).Should().Be(new TextValue("third"));
                clipboard.CustomReadCount.Should().Be(0);
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                sheet.GetCell(a1).Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    private sealed class ConflictingClipboard : IPlatformClipboard
    {
        public int CustomReadCount { get; private set; }

        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(
            PlatformClipboardReadRequest request, CancellationToken cancellationToken = default)
        {
            if (request.CustomFormats.Any(format => format.Name is "text/html" or "HTML Format"))
                CustomReadCount++;
            return ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Success(
                new PlatformClipboardContent(
                    Text: request.IncludeText ? "first\tsecond\nthird" : null,
                    CustomData: [PlatformClipboardData.FromText("text/html", "<table><tr><td>HTML</td></tr></table>")])));
        }

        public ValueTask<PlatformClipboardWriteResult> WriteAsync(
            PlatformClipboardContent content, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Unavailable());

        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Unavailable());
    }
}
