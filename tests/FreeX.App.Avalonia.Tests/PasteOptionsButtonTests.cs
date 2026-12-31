using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;

using FluentAssertions;

using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Excel's Paste Options button: after Ctrl+V the "(Ctrl)" button appears at the pasted range, and
/// choosing Values from it replaces the paste with values only.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class PasteOptionsButtonTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(100, 50, 40, 500, 400, 100, 50)]
    [InlineData(490, 50, 40, 500, 400, 460, 50)]
    [InlineData(100, 395, 40, 500, 400, 100, 380)]
    [InlineData(100, 395, 40, 0, 0, 100, 395)]
    [InlineData(10, 10, 600, 500, 400, 0, 10)]
    public void ClampPasteOptionsButtonPosition_KeepsButtonInsideOverlayLikeWpf(
        double left,
        double top,
        double buttonWidth,
        double overlayWidth,
        double overlayHeight,
        double expectedLeft,
        double expectedTop)
    {
        var (clampedLeft, clampedTop) = MainWindow.ClampPasteOptionsButtonPosition(
            left, top, buttonWidth, overlayWidth, overlayHeight);

        clampedLeft.Should().Be(expectedLeft);
        clampedTop.Should().Be(expectedTop);
    }

    [Fact]
    public async Task Paste_ShowsTheButton_AndValuesReplacesThePasteWithValues()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var a1 = new CellAddress(sheet.Id, 1, 1);
                var c3 = new CellAddress(sheet.Id, 3, 3);
                window.Session.SelectCell(a1);
                window.Session.CommitCellText("=1+1").Success.Should().BeTrue();
                window.Session.SelectCell(a1);
                window.ActiveCellBorderForTest!.Focus().Should().BeTrue();
                Press(window, Key.C, RawInputModifiers.Control, PhysicalKey.C);
                await DrainAsync();

                window.Session.SelectCell(c3);
                window.ActiveCellBorderForTest!.Focus().Should().BeTrue();
                Press(window, Key.V, RawInputModifiers.Control, PhysicalKey.V);
                await DrainAsync();

                sheet.GetCell(c3)!.FormulaText.Should().NotBeNullOrEmpty("sanity: Ctrl+V pasted the formula");
                window.PasteOptionsButtonForTest.Should().NotBeNull("the Paste Options button follows a paste");

                window.ApplyPasteOption("Paste Values", new GridRange(c3, c3));
                await DrainAsync();

                sheet.GetCell(c3)!.FormulaText.Should().BeNullOrEmpty("Values replaces the pasted formula");
                sheet.GetValue(c3).Should().Be(new NumberValue(2));
                window.Session.CanUndo.Should().BeTrue();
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
    public async Task PasteOptions_FormulasRetainsCopiedFormulaAndRebasesReferences()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var source = new CellAddress(sheet.Id, 1, 2);
                var destination = new CellAddress(sheet.Id, 3, 4);
                window.Session.SelectCell(source);
                window.Session.CommitCellText("=A1+1").Success.Should().BeTrue();
                window.Session.SelectCell(source);
                window.ActiveCellBorderForTest!.Focus().Should().BeTrue();
                Press(window, Key.C, RawInputModifiers.Control, PhysicalKey.C);
                await DrainAsync();

                window.Session.SelectCell(destination);
                window.ActiveCellBorderForTest!.Focus().Should().BeTrue();
                Press(window, Key.V, RawInputModifiers.Control, PhysicalKey.V);
                await DrainAsync();
                window.PasteOptionsButtonForTest.Should().NotBeNull();

                window.ApplyPasteOption("Paste Formulas", new GridRange(destination, destination));
                await DrainAsync();
                sheet.GetCell(destination)!.FormulaText.Should().Be("C3+1");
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
    public async Task CutMove_DoesNotOfferReplacementAfterClipboardIsConsumed()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var source = new CellAddress(sheet.Id, 1, 1);
                var destination = new CellAddress(sheet.Id, 3, 4);
                window.Session.SelectCell(source);
                window.Session.CommitCellText("42").Success.Should().BeTrue();
                window.Session.SelectCell(source);
                var cut = window.Session.TryCutSelectedRangeText();
                cut.Success.Should().BeTrue();
                window.Session.SelectCell(destination);
                var paste = window.Session.PasteClipboardTextAtActiveCell(cut.Text, clipboardMarker: cut.ClipboardMarker);
                paste.Success.Should().BeTrue();
                paste.ClipboardCutMoveCompleted.Should().BeTrue();
                window.RefreshShellForTest();
                await DrainAsync();

                window.PasteOptionsButtonForTest.Should().BeNull();
                window.Session.UndoLastPasteForOptions().Success.Should().BeFalse();
                sheet.GetCell(source).Should().BeNull();
                sheet.GetValue(destination).Should().Be(new NumberValue(42));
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
    public async Task PasteOption_WhenClipboardBecomesUnavailable_RestoresOriginalPaste()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow(
                [],
                WorkbookShareSheetServiceFactory.Create("macOS Share Sheet"),
                WorkbookFileAccessServiceFactory.Create(),
                PlatformPrintServiceSelector.Select(
                    windowsFactory: null,
                    cupsFactory: static () => new CupsPrintService(discoveryMode: CupsPrinterDiscoveryMode.DestinationNames)),
                new UnavailableClipboard());
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var destination = new CellAddress(sheet.Id, 3, 4);
                window.Session.SelectCell(destination);
                window.Session.PasteClipboardTextAtActiveCell("123").Success.Should().BeTrue();
                window.RefreshShellForTest();

                await window.ApplyPasteOptionAsync("Paste Values", new GridRange(destination, destination));

                sheet.GetValue(destination).Should().Be(new NumberValue(123));
                window.Session.CanUndo.Should().BeTrue();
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
    public async Task PasteOption_WhenClipboardChanges_LeavesOriginalPasteIntact()
    {
        await Session.Dispatch(async () =>
        {
            var clipboard = new MutablePasteClipboard { Text = "=1+1" };
            var window = new MainWindow(
                [], WorkbookShareSheetServiceFactory.Create("macOS Share Sheet"),
                WorkbookFileAccessServiceFactory.Create(),
                PlatformPrintServiceSelector.Select(windowsFactory: null,
                    cupsFactory: static () => new CupsPrintService(discoveryMode: CupsPrinterDiscoveryMode.DestinationNames)),
                clipboard);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var destination = new CellAddress(sheet.Id, 3, 4);
                window.Session.SelectCell(destination);
                var paste = typeof(MainWindow).GetMethod("PasteClipboardTextCoreAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await (Task)paste.Invoke(window, [null])!;
                sheet.GetCell(destination)!.FormulaText.Should().NotBeNullOrEmpty();
                clipboard.Text = "999";

                await window.ApplyPasteOptionAsync("Paste Values", new GridRange(destination, destination));

                sheet.GetCell(destination)!.FormulaText.Should().NotBeNullOrEmpty();
                sheet.GetValue(destination).Should().Be(new NumberValue(2));
                window.Session.CanUndo.Should().BeTrue();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PasteOption_WhenSelectionOrWorkbookChangesDuringClipboardRead_DoesNotPasteElsewhere(bool edit)
    {
        await Session.Dispatch(async () =>
        {
            var clipboard = new DelayedClipboard();
            var window = new MainWindow(
                [],
                WorkbookShareSheetServiceFactory.Create("macOS Share Sheet"),
                WorkbookFileAccessServiceFactory.Create(),
                PlatformPrintServiceSelector.Select(
                    windowsFactory: null,
                    cupsFactory: static () => new CupsPrintService(discoveryMode: CupsPrinterDiscoveryMode.DestinationNames)),
                clipboard);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var destination = new CellAddress(sheet.Id, 3, 4);
                var other = new CellAddress(sheet.Id, 8, 8);
                window.Session.SelectCell(destination);
                window.Session.PasteClipboardTextAtActiveCell("123").Success.Should().BeTrue();
                window.RefreshShellForTest();

                var replacement = window.ApplyPasteOptionAsync("Paste Values", new GridRange(destination, destination));
                try
                {
                    replacement.IsCompleted.Should().BeFalse();
                    sheet.GetValue(destination).Should().Be(new NumberValue(123));
                    window.Session.SelectCell(other);
                    if (edit)
                        window.Session.CommitCellText("456").Success.Should().BeTrue();
                }
                finally
                {
                    clipboard.Release.TrySetResult();
                    await replacement;
                }

                sheet.GetValue(other).Should().Be(edit ? new NumberValue(456) : BlankValue.Instance);
                sheet.GetValue(destination).Should().Be(new NumberValue(123));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("PasteClipboardTextAsync", true)]
    [InlineData("PasteSpecialExternalTextFromClipboardAsync", false)]
    [InlineData("PasteColumnWidthsFromClipboardAsync", false)]
    [InlineData("PasteCommentsFromClipboardAsync", false)]
    [InlineData("PasteDataValidationFromClipboardAsync", false)]
    [InlineData("PasteLinkFromClipboardAsync", false)]
    public async Task Paste_WhenWorkbookChangesDuringClipboardRead_DoesNotEditReplacement(
        string methodName, bool delayHtml)
    {
        await Session.Dispatch(async () =>
        {
            var clipboard = new GatedPasteClipboard(delayHtml);
            var window = new MainWindow(
                [],
                WorkbookShareSheetServiceFactory.Create("macOS Share Sheet"),
                WorkbookFileAccessServiceFactory.Create(),
                PlatformPrintServiceSelector.Select(
                    windowsFactory: null,
                    cupsFactory: static () => new CupsPrintService(discoveryMode: CupsPrinterDiscoveryMode.DestinationNames)),
                clipboard);
            window.Show();
            Task? paste = null;
            try
            {
                var oldSheet = window.Session.ActiveSheet;
                var method = typeof(MainWindow).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance)!;
                var arguments = method.GetParameters()
                    .Select(parameter => parameter.HasDefaultValue ? parameter.DefaultValue : "Test").ToArray();
                paste = (Task)method.Invoke(window, arguments)!;
                clipboard.Started.Task.IsCompleted.Should().BeTrue();
                paste.IsCompleted.Should().BeFalse();

                window.ReplaceSession(new FreeX.App.Services.WorkbookSessionFactory().CreateNew(600, 800, includeObjects: true));
                var sheet = window.Session.ActiveSheet;
                var address = new CellAddress(sheet.Id, 1, 1);
                window.Session.SelectCell(address);
                clipboard.Release.TrySetResult();
                await paste;

                sheet.GetValue(address).Should().Be(BlankValue.Instance);
                oldSheet.GetValue(new CellAddress(oldSheet.Id, 1, 1)).Should().Be(BlankValue.Instance);
            }
            finally
            {
                clipboard.Release.TrySetResult();
                if (paste is not null)
                    await paste;
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private sealed class GatedPasteClipboard(bool delayHtml) : IPlatformClipboard
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(
            PlatformClipboardReadRequest request, CancellationToken cancellationToken = default)
        {
            if (delayHtml ? !request.IncludeText && request.CustomFormats.Count > 0 : request.IncludeText)
            {
                Started.TrySetResult();
                await Release.Task;
            }

            return PlatformClipboardReadResult<PlatformClipboardContent>.Success(
                new PlatformClipboardContent(Text: request.IncludeText ? "123" : null));
        }

        public ValueTask<PlatformClipboardWriteResult> WriteAsync(
            PlatformClipboardContent content, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Unavailable());

        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Unavailable());
    }

    private sealed class DelayedClipboard : IPlatformClipboard
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(
            PlatformClipboardReadRequest request, CancellationToken cancellationToken = default)
        {
            await Release.Task;
            return PlatformClipboardReadResult<PlatformClipboardContent>.Success(new PlatformClipboardContent(Text: "123"));
        }

        public ValueTask<PlatformClipboardWriteResult> WriteAsync(
            PlatformClipboardContent content, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Unavailable());

        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Unavailable());
    }

    private sealed class MutablePasteClipboard : IPlatformClipboard
    {
        public string? Text { get; set; }
        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(
            PlatformClipboardReadRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Success(
                new PlatformClipboardContent(Text: request.IncludeText ? Text : null)));

        public ValueTask<PlatformClipboardWriteResult> WriteAsync(
            PlatformClipboardContent content, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Unavailable());

        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Unavailable());
    }

    private sealed class UnavailableClipboard : IPlatformClipboard
    {
        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(
            PlatformClipboardReadRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Unavailable());

        public ValueTask<PlatformClipboardWriteResult> WriteAsync(
            PlatformClipboardContent content, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Unavailable());

        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Unavailable());
    }

    private static void Layout(Window window)
    {
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
    }

    private static void Press(MainWindow window, Key key, RawInputModifiers modifiers, PhysicalKey physical)
    {
        window.KeyPress(key, modifiers, physical, null);
        window.KeyRelease(key, modifiers, physical, null);
    }

    private static async Task DrainAsync()
    {
        for (var i = 0; i < 6; i++)
        {
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        }
    }
}
