using System.Threading;
using Avalonia.Headless;
using Avalonia.Input;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaSaveFormatPreferenceTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(null, "xlsx")]
    [InlineData(".xlsx", "xlsx")]
    [InlineData(".fxl", "fxl")]
    [InlineData(".json", "fxl")]
    public async Task SaveAs_UsesTheConfiguredDefaultFormat(string? configuredFormat, string expectedExtension)
    {
        await Session.Dispatch(async () =>
        {
            var optionsSession = new FreeXOptionsRuntimeSession(
                load: () => configuredFormat is null
                    ? new AppOptions()
                    : new AppOptions { DefaultFormat = configuredFormat },
                save: static _ => true);
            var window = new MainWindow([], null!, optionsSession);
            WorkbookSaveAsCommandPickerPlan? observed = null;
            try
            {
                var address = window.Session.ActiveCell;
                var edit = window.Session.ExecuteReviewCommand(
                    EditCellsCommand.ForValue(address.Sheet, address, new TextValue("save-preference")), address);
                edit.Success.Should().BeTrue(edit.ErrorMessage);
                window.WorkbookSaveAsPickerOverrideForTest = plan =>
                {
                    observed = plan;
                    return Task.FromResult<MainWindow.WorkbookSaveAsPickerSelection?>(null);
                };
                var args = new KeyEventArgs { Key = Key.S, KeyModifiers = KeyModifiers.Control };

                await window.RaiseKeyDownForTest(args);

                args.Handled.Should().BeTrue();
                observed.Should().NotBeNull();
                observed!.CanShowPicker.Should().BeTrue();
                observed.DefaultExtensionWithoutDot.Should().Be(expectedExtension);
                observed.SuggestedFileName.Should().Be("Book1." + expectedExtension);
                observed.FileTypes[0].Patterns.Should().Contain("*." + expectedExtension);
                // Cancelling the native boundary must not save or settle the workbook.
                window.Session.CurrentFilePath.Should().BeNull();
                window.Session.IsDirty.Should().BeTrue();
            }
            finally
            {
                window.WorkbookSaveAsPickerOverrideForTest = null;
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SaveAs_UsesUpdatedLivePreferenceOnTheNextAttempt()
    {
        await Session.Dispatch(async () =>
        {
            var optionsSession = new FreeXOptionsRuntimeSession(
                load: static () => new AppOptions(), save: static _ => true);
            var window = new MainWindow([], null!, optionsSession);
            var observed = new List<WorkbookSaveAsCommandPickerPlan>();
            try
            {
                var address = window.Session.ActiveCell;
                window.Session.ExecuteReviewCommand(
                    EditCellsCommand.ForValue(address.Sheet, address, new TextValue("save-preference")), address)
                    .Success.Should().BeTrue();
                window.WorkbookSaveAsPickerOverrideForTest = plan =>
                {
                    observed.Add(plan);
                    return Task.FromResult<MainWindow.WorkbookSaveAsPickerSelection?>(null);
                };
                await window.RaiseKeyDownForTest(new KeyEventArgs { Key = Key.S, KeyModifiers = KeyModifiers.Control });
                optionsSession.Adopt(new AppOptions { DefaultFormat = ".fxl" });
                await window.RaiseKeyDownForTest(new KeyEventArgs { Key = Key.S, KeyModifiers = KeyModifiers.Control });

                observed.Should().HaveCount(2);
                observed[0].DefaultExtensionWithoutDot.Should().Be("xlsx");
                observed[0].FileTypes[0].Patterns.Should().Contain("*.xlsx");
                observed[1].DefaultExtensionWithoutDot.Should().Be("fxl");
                observed[1].FileTypes[0].Patterns.Should().Contain("*.fxl");
            }
            finally
            {
                window.WorkbookSaveAsPickerOverrideForTest = null;
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(".xlsx")]
    [InlineData(".fxl")]
    public async Task SaveAs_ExtensionlessSelectionUsesTheFormatOfferedWhenPickerOpened(string format)
    {
        await Session.Dispatch(async () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), $"freex-save-format-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            var requestedPath = Path.Combine(directory, "workbook");
            var expectedPath = requestedPath + format;
            var optionsSession = new FreeXOptionsRuntimeSession(
                load: () => new AppOptions { DefaultFormat = format }, save: static _ => true);
            var window = new MainWindow([], null!, optionsSession);
            try
            {
                var address = window.Session.ActiveCell;
                var sheetName = window.Session.ActiveSheet.Name;
                window.Session.ExecuteReviewCommand(
                    EditCellsCommand.ForValue(address.Sheet, address, new TextValue("saved value")), address)
                    .Success.Should().BeTrue();
                window.WorkbookSaveAsPickerOverrideForTest = _ =>
                {
                    optionsSession.Adopt(new AppOptions
                    {
                        DefaultFormat = format == ".xlsx" ? ".fxl" : ".xlsx"
                    });
                    return Task.FromResult<MainWindow.WorkbookSaveAsPickerSelection?>(
                        window.CreateTransientWorkbookSaveAsSelection(requestedPath));
                };

                await window.RaiseKeyDownForTest(new KeyEventArgs
                {
                    Key = Key.S,
                    KeyModifiers = KeyModifiers.Control
                });

                window.Session.CurrentFilePath.Should().Be(expectedPath);
                window.Session.IsDirty.Should().BeFalse();
                File.Exists(requestedPath).Should().BeFalse();
                using var stream = File.OpenRead(expectedPath);
                IFileAdapter adapter = format == ".xlsx" ? new XlsxFileAdapter() : new NativeJsonAdapter();
                var saved = adapter.Load(stream);
                var savedSheet = saved.GetSheet(sheetName)!;
                savedSheet.GetValue(new CellAddress(savedSheet.Id, address.Row, address.Col))
                    .Should().Be(new TextValue("saved value"));
            }
            finally
            {
                window.WorkbookSaveAsPickerOverrideForTest = null;
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
                Directory.Delete(directory, recursive: true);
            }
            return true;
        }, CancellationToken.None);
    }
}
