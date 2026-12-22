using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class InsertCutCellsRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AlignedCut_InsertsWithoutPromptAndConsumesClipboard(bool vertical) =>
        Session.Dispatch(async () =>
        {
            var clipboard = new TestClipboard();
            var window = CreateWindow(clipboard);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var first = new CellAddress(sheet.Id, vertical ? 6u : 2u, vertical ? 2u : 6u);
                var second = new CellAddress(sheet.Id, vertical ? 7u : 2u, vertical ? 2u : 7u);
                sheet.SetCell(first, Cell.FromValue(new TextValue("first")));
                sheet.SetCell(second, Cell.FromValue(new TextValue("second")));
                var destination = new CellAddress(sheet.Id, 2, 2);
                sheet.SetCell(destination, Cell.FromValue(new TextValue("existing")));
                window.Session.SelectRange(new GridRange(first, second));
                window.Session.TryCutSelectedRangeText().Success.Should().BeTrue();
                window.Session.SelectCell(destination);

                await InsertAsync(window).WaitAsync(TimeSpan.FromSeconds(5));

                sheet.GetValue(destination).Should().Be(new TextValue("first"));
                sheet.GetValue(new CellAddress(sheet.Id, vertical ? 3u : 2u, vertical ? 2u : 3u))
                    .Should().Be(new TextValue("second"));
                sheet.GetValue(new CellAddress(sheet.Id, vertical ? 4u : 2u, vertical ? 2u : 4u))
                    .Should().Be(new TextValue("existing"));
                window.Session.HasPendingClipboardMarquee.Should().BeFalse();
                clipboard.ClearCount.Should().Be(1);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task UnalignedCutOrAlignedCopy_StillPromptsAndCancelPreservesClipboard(bool cut) =>
        Session.Dispatch(async () =>
        {
            var clipboard = new TestClipboard();
            var window = CreateWindow(clipboard);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var first = new CellAddress(sheet.Id, 6, 2);
                sheet.SetCell(first, Cell.FromValue(new TextValue("source")));
                window.Session.SelectCell(first);
                (cut ? window.Session.TryCutSelectedRangeText() : window.Session.TryCopySelectedRangeText())
                    .Success.Should().BeTrue();
                window.Session.SelectCell(new CellAddress(sheet.Id, 2, cut ? 4u : 2u));

                var insertion = InsertAsync(window);
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (!window.OwnedWindows.Any(w => w.IsVisible) && DateTimeOffset.UtcNow < deadline && !insertion.IsCompleted)
                    await Task.Delay(25);
                var dialog = window.OwnedWindows.SingleOrDefault(w => w.IsVisible);
                dialog.Should().NotBeNull();
                dialog!.Close();
                await insertion.WaitAsync(TimeSpan.FromSeconds(5));
                window.Session.HasPendingClipboardMarquee.Should().BeTrue();
                clipboard.ClearCount.Should().Be(0);
                sheet.GetValue(first).Should().Be(new TextValue("source"));
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray())
                    dialog.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    private static Task InsertAsync(MainWindow window) =>
        (Task)typeof(MainWindow).GetMethod("InsertCopiedCellsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, null)!;

    private static MainWindow CreateWindow(IPlatformClipboard clipboard) => new(
        [],
        WorkbookShareSheetServiceFactory.Create("macOS Share Sheet"),
        WorkbookFileAccessServiceFactory.Create(),
        PlatformPrintServiceSelector.Select(
            windowsFactory: null,
            cupsFactory: static () => new CupsPrintService(discoveryMode: CupsPrinterDiscoveryMode.DestinationNames)),
        clipboard);

    private sealed class TestClipboard : IPlatformClipboard
    {
        public int ClearCount { get; private set; }

        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(
            PlatformClipboardReadRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Success(new()));

        public ValueTask<PlatformClipboardWriteResult> WriteAsync(
            PlatformClipboardContent content, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Success());

        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default)
        {
            ClearCount++;
            return ValueTask.FromResult(PlatformClipboardWriteResult.Success());
        }
    }
}
