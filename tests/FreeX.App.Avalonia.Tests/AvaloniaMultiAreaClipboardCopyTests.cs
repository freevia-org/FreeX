using Avalonia.Headless;
using Avalonia.Input;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeX.App.Presentation.Editing;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaMultiAreaClipboardCopyTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Copy_MultipleAlignedAreas_ExportsOnlySelectedCellsInSheetOrder(bool horizontal)
    {
        await Session.Dispatch(async () =>
        {
            var clipboard = new RecordingClipboard();
            var window = CreateWindow(clipboard);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("MultiAreaCopy");
                window.Session.SelectSheet(sheet.Id);
                var first = new CellAddress(sheet.Id, 1, 1);
                var gap = new CellAddress(sheet.Id, horizontal ? 1u : 2u, horizontal ? 2u : 1u);
                var last = new CellAddress(sheet.Id, horizontal ? 1u : 3u, horizontal ? 3u : 1u);
                sheet.SetCell(first, new TextValue("First, value"));
                sheet.SetCell(gap, new TextValue("Unselected secret"));
                sheet.SetCell(last, new TextValue("Last value"));
                sheet.GetCell(first)!.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle { Bold = true });
                window.Session.UpdateViewportSize(881, 1440);
                var firstArea = new GridRange(first, first);
                var lastArea = new GridRange(last, last);
                window.Session.SelectRanges(lastArea, [lastArea, firstArea], last);

                await Copy(window);

                clipboard.WriteCount.Should().Be(1);
                var written = clipboard.LastWritten!;
                var expected = horizontal ? "First, value\tLast value" : "First, value\nLast value";
                written.Text!.Replace("\r\n", "\n").Should().Be(expected);
                var html = written.GetText("text/html");
                html.Should().NotBeNullOrEmpty();
                html.Should().Contain("font-weight:bold;").And.Contain("First, value").And.Contain("Last value");
                html.Should().NotContain("Unselected secret");
                html!.IndexOf("First, value", StringComparison.Ordinal).Should()
                    .BeLessThan(html.IndexOf("Last value", StringComparison.Ordinal));
                written.GetText("HTML Format").Should().Contain("font-weight:bold;").And.NotContain("Unselected secret");
                var csv = horizontal ? "\"First, value\",Last value" : "\"First, value\"\r\nLast value";
                written.GetText("text/csv").Should().Be(csv);
                written.GetText("Csv").Should().Be(csv);
                written.Image.Should().NotBeNull();
                written.Image!.PngBytes.Should().NotBeEmpty();
                var marker = written.GetText(WorkbookClipboardSession.MarkerFormatName, PlatformClipboardFormatScope.Application);
                Guid.TryParseExact(marker, "N", out _).Should().BeTrue();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Copy_UnalignedAreas_DoesNotReplacePreviousClipboardPayload()
    {
        await Session.Dispatch(async () =>
        {
            var clipboard = new RecordingClipboard();
            var window = CreateWindow(clipboard);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("RejectedCopy");
                window.Session.SelectSheet(sheet.Id);
                var first = new CellAddress(sheet.Id, 1, 1);
                var diagonal = new CellAddress(sheet.Id, 3, 3);
                sheet.SetCell(first, new TextValue("Original"));
                sheet.SetCell(diagonal, new TextValue("Other"));
                window.Session.SelectCell(first);
                await Copy(window);
                var original = clipboard.LastWritten;
                clipboard.WriteCount.Should().Be(1);

                var firstArea = new GridRange(first, first);
                var diagonalArea = new GridRange(diagonal, diagonal);
                window.Session.SelectRanges(diagonalArea, [firstArea, diagonalArea], diagonal);
                await Copy(window);

                clipboard.WriteCount.Should().Be(1);
                clipboard.LastWritten.Should().BeSameAs(original);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    private static Task Copy(MainWindow window) => window.RaiseKeyDownForTest(new KeyEventArgs
    {
        Key = Key.C,
        KeyModifiers = KeyModifiers.Control,
    });

    private static MainWindow CreateWindow(IPlatformClipboard clipboard) => new(
        [], WorkbookShareSheetServiceFactory.Create("macOS Share Sheet"), WorkbookFileAccessServiceFactory.Create(),
        PlatformPrintServiceSelector.Select(windowsFactory: null,
            cupsFactory: static () => new CupsPrintService(discoveryMode: CupsPrinterDiscoveryMode.DestinationNames)), clipboard);

    private sealed class RecordingClipboard : IPlatformClipboard
    {
        public PlatformClipboardContent? LastWritten { get; private set; }
        public int WriteCount { get; private set; }

        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(
            PlatformClipboardReadRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Empty());

        public ValueTask<PlatformClipboardWriteResult> WriteAsync(
            PlatformClipboardContent content, CancellationToken cancellationToken = default)
        {
            LastWritten = content;
            WriteCount++;
            return ValueTask.FromResult(PlatformClipboardWriteResult.Success());
        }

        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Success());
    }
}
