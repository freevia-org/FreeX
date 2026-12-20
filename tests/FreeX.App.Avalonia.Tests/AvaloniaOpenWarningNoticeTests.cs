using System.IO.Compression;
using Avalonia.Headless;
using Free.Shared.AppServices;
using Free.Shared.IO;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaOpenWarningNoticeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task PartialNativeLoad_ShowsWarningAfterOpeningWorkbook()
    {
        await Session.Dispatch(async () =>
        {
            using var temp = new TestTemporaryDirectory("open-warning-");
            var path = Path.Combine(temp.Path, "Book.fxl");
            WritePartialWorkbook(path);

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
                var adapter = new NativeJsonAdapter();
                await window.OpenWorkbookFromTargetAsyncForTest(new WorkbookOpenTarget(
                    path, adapter, ".fxl", new FileFormatDescriptor(".fxl", adapter.FormatName)));
                window.Session.CurrentFilePath.Should().Be(path);
                icon.Should().Be(UserMessageIcon.Warning);
                message.Should().Contain("Sheet1");
                message.Should().Contain("rows");

                var original = File.ReadAllBytes(path);
                window.Session.MarkDirtyForRecovery();
                var overwritten = await window.SaveWorkbookToTargetAsyncForTest(new FileSaveTarget(path, adapter));
                overwritten.Should().BeFalse();
                File.ReadAllBytes(path).Should().Equal(original);

                var copyPath = Path.Combine(temp.Path, "Copy.fxl");
                var copied = await window.SaveWorkbookToTargetAsyncForTest(new FileSaveTarget(copyPath, adapter));
                copied.Should().BeTrue();
                File.Exists(copyPath).Should().BeTrue();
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
    public async Task StartupPartialLoad_ShowsWarningWhenWindowOpens()
    {
        await Session.Dispatch(() =>
        {
            using var temp = new TestTemporaryDirectory("startup-warning-");
            var path = Path.Combine(temp.Path, "Book.fxl");
            WritePartialWorkbook(path);
            var window = new MainWindow([path]);
            string? message = null;
            window.SaveFailureNoticeOverrideForTest = (_, text, _) => message = text;
            try
            {
                window.Show();
                message.Should().Contain("Sheet1");
                window.Session.CurrentFilePath.Should().Be(path);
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
    public async Task UnsupportedXlsxFeatures_WarnOnOpenAndStartup(bool startup)
    {
        await Session.Dispatch(async () =>
        {
            using var temp = new TestTemporaryDirectory("unsupported-open-");
            var path = Path.Combine(temp.Path, "Book.xlsx");
            var workbook = new Workbook("Book");
            workbook.AddSheet("Sheet1");
            using (var stream = File.Create(path))
                new XlsxFileAdapter().Save(workbook, stream);
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
            using (var part = archive.CreateEntry("xl/vbaProject.bin").Open())
                part.WriteByte(1);
            using (var stream = File.OpenRead(path))
                XlsxFeatureInspector.Inspect(stream).HasUnsupportedFeatures.Should().BeTrue();

            var window = startup ? new MainWindow([path]) : new MainWindow([]);
            var notices = new List<(string Title, string Body, UserMessageIcon Icon)>();
            window.SaveFailureNoticeOverrideForTest = (title, body, icon) => notices.Add((title, body, icon));
            try
            {
                if (startup)
                    window.Show();
                else
                {
                    var adapter = new XlsxFileAdapter();
                    await window.OpenWorkbookFromTargetAsyncForTest(new WorkbookOpenTarget(
                        path, adapter, ".xlsx", new FileFormatDescriptor(".xlsx", adapter.FormatName)));
                }

                window.Session.CurrentXlsxFeatureReport!.HasUnsupportedFeatures.Should().BeTrue();
                notices.Should().Contain(n => n.Icon == UserMessageIcon.Warning &&
                    n.Body.Contains(UiText.Get("UnsupportedXlsxFeatureKind_Macros")));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static void WritePartialWorkbook(string path)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("outside grid"));
        using (var stream = File.Create(path))
            new NativeJsonAdapter().Save(workbook, stream);
        var json = File.ReadAllText(path);
        json.Should().Contain("\"A1\"");
        File.WriteAllText(path, json.Replace("\"A1\"", "\"A1048577\""));
    }
}
