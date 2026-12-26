using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;

using FluentAssertions;

using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class EscapeCancelsCutClipboardTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task Escape_AfterCut_EndsClipboardSessionAndKeepsSource()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            try
            {
                var sheet = window.Session.ActiveSheet;
                var source = new CellAddress(sheet.Id, 1, 1);
                sheet.SetCell(source, new NumberValue(42));
                window.Session.SelectCell(source);
                window.ActiveCellBorderForTest!.Focus().Should().BeTrue();

                window.KeyPress(Key.X, RawInputModifiers.Control, PhysicalKey.X, null);
                window.KeyRelease(Key.X, RawInputModifiers.Control, PhysicalKey.X, null);
                await DrainInputAsync();
                window.ClipboardMarqueeRangeForTest.Should().NotBeNull();
                window.Session.HasPendingClipboardMarquee.Should().BeTrue();
                var marker = window.Session.OwnedCellClipboardMarker;

                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                await DrainInputAsync();

                window.ClipboardMarqueeRangeForTest.Should().BeNull();
                window.Session.HasPendingClipboardMarquee.Should().BeFalse();
                sheet.GetValue(source).Should().Be(new NumberValue(42));
                window.Session.SelectCell(new CellAddress(sheet.Id, 2, 2));
                window.Session.PasteClipboardTextAtActiveCell("42", clipboardMarker: marker).Success.Should().BeTrue();
                sheet.GetValue(source).Should().Be(new NumberValue(42), "an escaped cut must never move its source");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static async Task DrainInputAsync()
    {
        for (var i = 0; i < 4; i++)
        {
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        }
    }
}
