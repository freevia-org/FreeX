using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Headless;

using FluentAssertions;

using Free.Shared.AppServices;
using Free.Shared.IO;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Excel's Compatibility Checker on macOS and Linux: a save to the Excel 97-2003 format that would
/// lose content shows the writer's list before the file is replaced. Cancel leaves the file on disk
/// as it was; OK saves.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class LegacyFormatSaveLossConfirmTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveAsXls_ThatLosesContent_AsksFirst(bool proceed)
    {
        await Session.Dispatch(async () =>
        {
            using var tempDir = new TestTemporaryDirectory("XlsLoss-");
            var xlsxPath = Path.Combine(tempDir.Path, "Book1.xlsx");
            var xlsPath = Path.Combine(tempDir.Path, "Book1.xls");
            File.WriteAllBytes(xlsPath, [1, 2, 3]);
            WriteWorkbookBeyondRow65536(xlsxPath);

            var window = new MainWindow([]);
            try
            {
                await window.OpenWorkbookFromTargetAsyncForTest(new WorkbookOpenTarget(
                    xlsxPath, new XlsxFileAdapter(), ".xlsx",
                    new FileFormatDescriptor(".xlsx", "XLSX Workbook", CanOpen: true, CanSave: true)));
                IReadOnlyList<string>? shown = null;
                window.LegacyFormatSaveLossConfirmOverrideForTest = losses =>
                {
                    shown = losses;
                    return proceed ? UserMessageResult.Ok : UserMessageResult.Cancel;
                };

                var result = await window.SaveWorkbookToTargetAsyncForTest(
                    new FileSaveTarget(xlsPath, new LegacyXlsFileAdapter()));

                shown.Should().ContainSingle().Which.Should().Contain("65,536");
                result.Should().Be(proceed);
                if (proceed)
                    File.ReadAllBytes(xlsPath).Length.Should().BeGreaterThan(3);
                else
                {
                    File.ReadAllBytes(xlsPath).Should().Equal(1, 2, 3);
                    // Cancel is the user's own answer: no "save canceled" note.
                    window.StatusTextForTest.Text.Should().NotBe(UiText.Get("File_SaveCanceledMessage"));
                }
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            // Dispatch's Func<Task<T>> overload is the one that reports a failed assertion.
            return true;
        }, CancellationToken.None);
    }

    private static void WriteWorkbookBeyondRow65536(string path)
    {
        var workbook = WorkbookFactory.Create();
        var sheet = workbook.GetSheet("Sheet1")!;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("kept"));
        sheet.SetCell(new CellAddress(sheet.Id, 70000, 1), new NumberValue(1));
        using var stream = File.Create(path);
        new XlsxFileAdapter().Save(workbook, stream);
    }
}
