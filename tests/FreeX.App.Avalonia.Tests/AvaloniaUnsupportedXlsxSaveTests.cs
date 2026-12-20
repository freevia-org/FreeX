using System.IO.Compression;
using Avalonia.Headless;
using Free.Shared.AppServices;
using Free.Shared.IO;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaUnsupportedXlsxSaveTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task UnsupportedFeatures_RequireConfirmationBeforeSavingXlsx()
    {
        await Session.Dispatch(async () =>
        {
            using var temp = new TestTemporaryDirectory("unsupported-save-");
            var path = Path.Combine(temp.Path, "Book.xlsx");
            var workbook = new Workbook("Book");
            workbook.AddSheet("Sheet1");
            var adapter = new XlsxFileAdapter();
            using (var stream = File.Create(path))
                adapter.Save(workbook, stream);
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
            using (var part = archive.CreateEntry("xl/vbaProject.bin").Open())
                part.WriteByte(1);

            var window = new MainWindow([]);
            window.SaveFailureNoticeOverrideForTest = (_, _, _) => { };
            try
            {
                await window.OpenWorkbookFromTargetAsyncForTest(new WorkbookOpenTarget(
                    path, adapter, ".xlsx", new FileFormatDescriptor(".xlsx", adapter.FormatName)));
                window.Session.CurrentXlsxFeatureReport!.HasUnsupportedFeatures.Should().BeTrue();
                window.Session.MarkDirtyForRecovery();
                var original = File.ReadAllBytes(path);
                var prompts = new List<string>();
                window.UnsupportedXlsxFeatureSaveConfirmOverrideForTest = (_, body) =>
                {
                    prompts.Add(body);
                    return UserMessageResult.No;
                };

                (await window.SaveWorkbookToTargetAsyncForTest(new FileSaveTarget(path, adapter))).Should().BeFalse();
                File.ReadAllBytes(path).Should().Equal(original);
                window.Session.IsDirty.Should().BeTrue();
                prompts.Should().ContainSingle().Which.Should().Contain(UiText.Get("UnsupportedXlsxFeatureKind_Macros"));

                window.UnsupportedXlsxFeatureSaveConfirmOverrideForTest = (_, body) =>
                {
                    prompts.Add(body);
                    return UserMessageResult.Yes;
                };
                (await window.SaveWorkbookToTargetAsyncForTest(new FileSaveTarget(path, adapter))).Should().BeTrue();
                prompts.Should().HaveCount(2);
                window.Session.IsDirty.Should().BeFalse();
                window.Session.CurrentXlsxFeatureReport.Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }
}
