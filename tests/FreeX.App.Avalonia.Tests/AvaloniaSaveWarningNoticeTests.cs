using Free.Shared.AppServices;

using Avalonia.Headless;
using Free.Shared.Shell;
using Free.Shared.Opc;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaSaveWarningNoticeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task CommittedSave_ShowsIndividualWarningsAndMarksWorkbookSaved()
    {
        await Session.Dispatch(async () =>
        {
            using var temp = new TestTemporaryDirectory("save-warning-");
            var path = Path.Combine(temp.Path, "Book.xlsx");
            var window = new MainWindow([]);
            string? message = null;
            UserMessageIcon? icon = null;
            window.SaveFailureNoticeOverrideForTest = (_, text, severity) =>
            {
                message = text;
                icon = severity;
            };
            try
            {
                window.Session.MarkDirtyForRecovery();
                var saved = await window.SaveWorkbookToTargetAsyncForTest(new FileSaveTarget(path, new WarningAdapter()));

                saved.Should().BeTrue();
                File.ReadAllText(path).Should().Be("saved");
                window.Session.IsDirty.Should().BeFalse();
                icon.Should().Be(UserMessageIcon.Warning);
                message.Should().Contain("A comment could not be saved.");
                message.Should().Contain("A named range could not be saved.");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private sealed class WarningAdapter : IFileAdapter, IWarningCollectingFileAdapter
    {
        public string Extension => ".xlsx";
        public string FormatName => "XLSX";
        public Workbook Load(Stream stream) => throw new NotSupportedException();
        public void Save(Workbook workbook, Stream stream) => throw new NotSupportedException();
        public XlsxSaveResult SaveWithWarnings(Workbook workbook, Stream stream)
        {
            using var writer = new StreamWriter(stream, leaveOpen: true);
            writer.Write("saved");
            return new XlsxSaveResult(["A comment could not be saved.", "A named range could not be saved."]);
        }
    }
}
