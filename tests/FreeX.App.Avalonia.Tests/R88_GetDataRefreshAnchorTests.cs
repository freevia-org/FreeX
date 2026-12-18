using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Headless;

using Free.Shared.AppServices;
using FreeX.App.Presentation.Import;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// R88-io-text-import-wizard-5-1: Data ▸ Refresh All re-imported at the CURRENT selection instead of the
/// original import anchor. <c>TryImportFromText</c> unconditionally computed
/// <c>destination = _session.SelectedRange.Start</c> even when called from
/// <c>RefreshImportedData</c>, so moving the selection after the first import and then refreshing wrote
/// the refreshed data wherever the cursor happened to be -- clobbering whatever the user had since typed
/// there -- while the original block was left stale. Fixed by remembering the exact anchor
/// (<see cref="WorkbookImportRefreshSource.Anchor"/>) the first import wrote to and re-targeting it on refresh.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class R88_GetDataRefreshAnchorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task RefreshImportedData_PreservesLeadingBlanksAndClearsEmptyFields() =>
        Session.Dispatch(async () =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"freex-getdata-blanks-{Guid.NewGuid():N}.csv");
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("Blanks");
                window.Session.SelectSheet(sheet.Id);
                window.Session.SelectCell(new CellAddress(sheet.Id, 4, 3));
                var options = new ImportDataOptions
                {
                    Delimiter = ImportDelimiterKind.Comma,
                    Destination = ImportDestinationKind.CurrentSheet,
                };
                File.WriteAllText(path, "1,2\r\n3,4\r\n");
                InvokeTryImportFromText(window, path, "1,2\r\n3,4\r\n", options).Should().BeTrue();
                File.WriteAllText(path, ",20\r\n,40\r\n");
                await InvokePrivateTaskAsync(window, "RefreshImportedDataAsync");
                sheet.GetValue(4, 3).Should().Be(BlankValue.Instance);
                sheet.GetValue(4, 4).Should().Be(new NumberValue(20));
                sheet.GetValue(5, 3).Should().Be(BlankValue.Instance);
                sheet.GetValue(5, 4).Should().Be(new NumberValue(40));
                File.WriteAllText(path, "");
                await InvokePrivateTaskAsync(window, "RefreshImportedDataAsync");
                sheet.GetValue(4, 4).Should().Be(BlankValue.Instance);
                sheet.GetValue(5, 4).Should().Be(BlankValue.Instance);
                File.WriteAllText(path, ",50\r\n");
                await InvokePrivateTaskAsync(window, "RefreshImportedDataAsync");
                sheet.GetValue(4, 3).Should().Be(BlankValue.Instance);
                sheet.GetValue(4, 4).Should().Be(new NumberValue(50));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
                File.Delete(path);
            }
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task RefreshImportedData_AfterSelectionMoves_ReimportsAtOriginalAnchorNotCurrentSelection() =>
        Session.Dispatch(async () =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"freex-r88-getdata-refresh-anchor-{Guid.NewGuid():N}.csv");
            File.WriteAllText(path, "11,22\r\n33,44\r\n");
            try
            {
                var window = new MainWindow([]);
                var sheet = window.Session.Workbook.AddSheet("ImportSheet");
                window.Session.SelectSheet(sheet.Id);

                // Import lands at B2 (the active cell at import time) because Destination is
                // CurrentSheet.
                window.Session.SelectCell(new CellAddress(sheet.Id, 2, 2));
                var options = new ImportDataOptions
                {
                    Delimiter = ImportDelimiterKind.Comma,
                    Destination = ImportDestinationKind.CurrentSheet,
                };

                InvokeTryImportFromText(window, path, "11,22\r\n33,44\r\n", options).Should().BeTrue();
                var identity = new WorkbookFileAccessIdentity(path, "macos-security-scoped-bookmark", "test-bookmark");
                var sourceField = typeof(MainWindow).GetField("_lastImportSource", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var source = sourceField.GetValue(window)!;
                source.GetType().GetProperty("AccessIdentity")!.SetValue(source, identity);
                void AssertBookmarkRetained()
                {
                    var current = sourceField.GetValue(window)!;
                    current.GetType().GetProperty("AccessIdentity")!.GetValue(current).Should().BeSameAs(identity);
                }

                sheet.GetValue(new CellAddress(sheet.Id, 2, 2)).Should().Be(new NumberValue(11));
                sheet.GetValue(new CellAddress(sheet.Id, 2, 3)).Should().Be(new NumberValue(22));

                // The user now clicks A20 and types an unrelated formula -- this must survive Refresh.
                window.Session.SelectCell(new CellAddress(sheet.Id, 20, 1));
                window.Session.CommitCellText("=1+1").Success.Should().BeTrue();
                sheet.GetValue(new CellAddress(sheet.Id, 20, 1)).Should().Be(new NumberValue(2));

                // The source file changes (as a real refreshed data source would) before Refresh All.
                File.WriteAllText(path, "99,88\r\n77,66\r\n");

                await InvokePrivateTaskAsync(window, "RefreshImportedDataAsync");
                AssertBookmarkRetained();

                // Refreshed data must land back at the original anchor (B2:C3), updated in place...
                sheet.GetValue(new CellAddress(sheet.Id, 2, 2)).Should().Be(new NumberValue(99),
                    "Refresh All must re-target the original import anchor, not the current selection");
                sheet.GetValue(new CellAddress(sheet.Id, 2, 3)).Should().Be(new NumberValue(88));
                sheet.GetValue(new CellAddress(sheet.Id, 3, 2)).Should().Be(new NumberValue(77));
                sheet.GetValue(new CellAddress(sheet.Id, 3, 3)).Should().Be(new NumberValue(66));

                // ...and A20's unrelated formula must be untouched, not clobbered by the refresh.
                sheet.GetValue(new CellAddress(sheet.Id, 20, 1)).Should().Be(new NumberValue(2),
                    "Refresh All must not overwrite whatever the user has since typed at the current selection");

                File.WriteAllText(path, "100\r\n");
                await InvokePrivateTaskAsync(window, "RefreshImportedDataAsync");
                AssertBookmarkRetained();
                sheet.GetValue(new CellAddress(sheet.Id, 2, 2)).Should().Be(new NumberValue(100));
                sheet.GetValue(new CellAddress(sheet.Id, 2, 3)).Should().Be(BlankValue.Instance);
                sheet.GetValue(new CellAddress(sheet.Id, 3, 2)).Should().Be(BlankValue.Instance);
                sheet.GetValue(new CellAddress(sheet.Id, 3, 3)).Should().Be(BlankValue.Instance);
                sheet.GetValue(new CellAddress(sheet.Id, 20, 1)).Should().Be(new NumberValue(2));

                window.AllowCloseWithoutDirtyPromptForParityCapture();

                window.Close();
            }
            finally
            {
                File.Delete(path);
            }
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task RefreshAll_UpdatesEveryDestinationAndReplacesTheSourceAtTheSameAnchor() =>
        Session.Dispatch(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"freex-refresh-all-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            var first = Path.Combine(root, "first.csv");
            var second = Path.Combine(root, "second.csv");
            var replacement = Path.Combine(root, "replacement.csv");
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("RefreshAll");
                window.Session.SelectSheet(sheet.Id);
                var options = new ImportDataOptions
                {
                    Delimiter = ImportDelimiterKind.Comma, Destination = ImportDestinationKind.CurrentSheet
                };
                File.WriteAllText(first, "1,2\r\n3,4");
                File.WriteAllText(second, "5,6");
                File.WriteAllText(replacement, "7,8");
                window.Session.SelectCell(new CellAddress(sheet.Id, 1, 1));
                InvokeTryImportFromText(window, first, "1,2\r\n3,4", options).Should().BeTrue();
                window.Session.SelectCell(new CellAddress(sheet.Id, 5, 1));
                InvokeTryImportFromText(window, second, "5,6", options).Should().BeTrue();
                window.Session.SelectCell(new CellAddress(sheet.Id, 1, 1));
                InvokeTryImportFromText(window, replacement, "7,8", options).Should().BeTrue();

                var reads = new List<string>();
                await window.RefreshImportedDataFromPathAsync(path =>
                {
                    reads.Add(path);
                    var text = path == replacement ? "70,80" : path == second ? "50,60" : throw new InvalidOperationException();
                    return Task.FromResult(new FileByteReadResult(FileByteReadOutcome.Succeeded, Encoding.UTF8.GetBytes(text)));
                });

                reads.Should().BeEquivalentTo(new[] { replacement, second });
                sheet.GetValue(1, 1).Should().Be(new NumberValue(70));
                sheet.GetValue(1, 2).Should().Be(new NumberValue(80));
                sheet.GetValue(2, 1).Should().Be(BlankValue.Instance);
                sheet.GetValue(2, 2).Should().Be(BlankValue.Instance);
                sheet.GetValue(5, 1).Should().Be(new NumberValue(50));
                sheet.GetValue(5, 2).Should().Be(new NumberValue(60));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
                Directory.Delete(root, recursive: true);
            }
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task RefreshImportedData_RejectsMissingWorkbookOrSheetBeforeAndAfterRead(
        bool replaceWorkbook, bool whileReading) =>
        Session.Dispatch(async () =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"freex-getdata-refresh-missing-target-{Guid.NewGuid():N}.csv");
            var window = new MainWindow([]);
            var read = new TaskCompletionSource<FileByteReadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                File.WriteAllText(path, "5,6\r\n");
                var options = new ImportDataOptions
                {
                    Delimiter = ImportDelimiterKind.Comma,
                    Destination = ImportDestinationKind.NewSheet,
                };
                InvokeTryImportFromText(window, path, "5,6\r\n", options).Should().BeTrue();
                var importSheetId = window.Session.ActiveSheet.Id;

                var readStarted = false;
                Task<FileByteReadResult> ReadSource(string sourcePath)
                {
                    sourcePath.Should().Be(path);
                    readStarted = true;
                    return read.Task;
                }

                var refresh = whileReading ? window.RefreshImportedDataFromPathAsync(ReadSource) : null;
                if (whileReading)
                    readStarted.Should().BeTrue();

                if (replaceWorkbook)
                    window.ReplaceSession(new WorkbookSessionFactory().CreateNew(600, 800, includeObjects: true));
                else
                    window.Session.DeleteActiveSheet().Success.Should().BeTrue();

                var workbook = window.Session.Workbook;
                workbook.GetSheet(importSheetId).Should().BeNull();
                var sheetCount = workbook.Sheets.Count;
                var sheet = window.Session.ActiveSheet;
                var address = new CellAddress(sheet.Id, 1, 1);
                sheet.SetCell(address, new TextValue("Keep"));
                window.Session.SelectCell(address);

                refresh ??= window.RefreshImportedDataFromPathAsync(ReadSource);
                read.SetResult(new FileByteReadResult(FileByteReadOutcome.Succeeded, Encoding.UTF8.GetBytes("99,88\r\n")));
                await refresh;

                readStarted.Should().Be(whileReading);
                workbook.Sheets.Should().HaveCount(sheetCount);
                sheet.GetValue(address).Should().Be(new TextValue("Keep"));
                window.Session.ActiveCell.Should().Be(address);
            }
            finally
            {
                read.TrySetResult(new FileByteReadResult(FileByteReadOutcome.Canceled, []));
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
                File.Delete(path);
            }
            return true;
        }, CancellationToken.None);

    // No-regression sibling: a FIRST import (no prior remembered source) must still land at the current
    // selection exactly as before -- the anchor-override path only applies to a Refresh, never to the
    // initial Load.
    [Fact]
    public Task TryImportFromText_FirstImport_StillLandsAtCurrentSelection_NoRegression() =>
        Session.Dispatch(() =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"freex-r88-getdata-first-import-{Guid.NewGuid():N}.csv");
            File.WriteAllText(path, "5,6\r\n");
            try
            {
                var window = new MainWindow([]);
                var sheet = window.Session.Workbook.AddSheet("FirstImportSheet");
                window.Session.SelectSheet(sheet.Id);
                window.Session.SelectCell(new CellAddress(sheet.Id, 4, 3));

                var options = new ImportDataOptions
                {
                    Delimiter = ImportDelimiterKind.Comma,
                    Destination = ImportDestinationKind.CurrentSheet,
                };

                InvokeTryImportFromText(window, path, "5,6\r\n", options).Should().BeTrue();

                sheet.GetValue(new CellAddress(sheet.Id, 4, 3)).Should().Be(new NumberValue(5));
                sheet.GetValue(new CellAddress(sheet.Id, 4, 4)).Should().Be(new NumberValue(6));

                window.AllowCloseWithoutDirtyPromptForParityCapture();

                window.Close();
            }
            finally
            {
                File.Delete(path);
            }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RefreshImportedData_AfterSaveAndReopen_RestoresAnchorAndOptions(bool xlsx) =>
        Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("SavedImports");
                window.Session.SelectSheet(sheet.Id);
                window.Session.SelectCell(new CellAddress(sheet.Id, 4, 3));
                var options = new ImportDataOptions { Delimiter = ImportDelimiterKind.Pipe, Encoding = ImportEncodingKind.Utf8 };
                InvokeTryImportFromText(window, "/data/source.txt", "1|2\n3|4", options).Should().BeTrue();
                FreeX.Core.IO.IFileAdapter adapter = xlsx ? new FreeX.Core.IO.XlsxFileAdapter() : new FreeX.Core.IO.NativeJsonAdapter();
                using var stream = new MemoryStream();
                adapter.Save(window.Session.Workbook, stream);
                stream.Position = 0;
                var loaded = adapter.Load(stream);
                window.ReplaceSession(new WorkbookSessionFactory().Create(
                    new StartupWorkbookLoadResult(loaded, "Saved", "", false), 600, 800, includeObjects: true));
                var restored = loaded.GetSheet("SavedImports")!;
                await window.RefreshImportedDataFromPathAsync(_ => Task.FromResult(
                    new FileByteReadResult(FileByteReadOutcome.Succeeded, Encoding.UTF8.GetBytes("9|8"))));
                restored.GetValue(4, 3).Should().Be(new NumberValue(9));
                restored.GetValue(4, 4).Should().Be(new NumberValue(8));
                restored.GetValue(5, 3).Should().Be(BlankValue.Instance);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    private static bool InvokeTryImportFromText(
        MainWindow window,
        string filePath,
        string decodedText,
        ImportDataOptions options)
    {
        var method = typeof(MainWindow).GetMethod(
            "TryImportFromText", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingMethodException(nameof(MainWindow), "TryImportFromText");
        var args = new object?[] { filePath, decodedText, options, null, null };
        var result = (bool)method.Invoke(window, args)!;
        return result;
    }

    private static async Task InvokePrivateTaskAsync(MainWindow window, string methodName)
    {
        var method = typeof(MainWindow).GetMethod(
            methodName, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingMethodException(nameof(MainWindow), methodName);
        await (Task)method.Invoke(window, null)!;
    }
}
