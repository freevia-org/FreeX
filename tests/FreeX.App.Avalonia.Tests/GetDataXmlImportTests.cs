using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using Avalonia.Headless;
using FreeX.App.Presentation.Import;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class GetDataXmlImportTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task XmlRefreshAfterReopenUsesTheSpreadsheetParser(bool xlsx, bool renewAccess) =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly)
            .Dispatch(async () =>
            {
                static byte[] Xml(int value) => Encoding.UTF8.GetBytes(
                    $"<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\"><Worksheet ss:Name=\"Source\"><Table><Row><Cell><Data ss:Type=\"Number\">{value}</Data></Cell></Row></Table></Worksheet></Workbook>");
                var window = new MainWindow([]);
                try
                {
                    var sheet = window.Session.ActiveSheet;
                    window.Session.SelectCell(new CellAddress(sheet.Id, 3, 2));
                    var method = typeof(MainWindow).GetMethod("TryImportFromXml", BindingFlags.NonPublic | BindingFlags.Instance)!;
                    var args = new object?[] { "/data/source.XML", Xml(12), new ImportDataOptions(), null, null };
                    ((bool)method.Invoke(window, args)!).Should().BeTrue();
                    FreeX.Core.IO.IFileAdapter adapter = xlsx ? new FreeX.Core.IO.XlsxFileAdapter() : new FreeX.Core.IO.NativeJsonAdapter();
                    using var stream = new MemoryStream();
                    adapter.Save(window.Session.Workbook, stream);
                    stream.Position = 0;
                    var loaded = adapter.Load(stream);
                    window.ReplaceSession(new FreeX.App.Services.WorkbookSessionFactory().Create(
                        new FreeX.App.Services.StartupWorkbookLoadResult(loaded, "Saved", "", false), 600, 800, includeObjects: true));
                    var reads = 0;
                    var renewals = 0;
                    var success = new Free.Shared.AppServices.FileByteReadResult(Free.Shared.AppServices.FileByteReadOutcome.Succeeded, Xml(56));
                    await window.RefreshImportedDataFromPathAsync(_ =>
                    {
                        reads++;
                        return Task.FromResult(renewAccess
                            ? new Free.Shared.AppServices.FileByteReadResult(Free.Shared.AppServices.FileByteReadOutcome.Failed, [], new UnauthorizedAccessException())
                            : success);
                    }, path =>
                    {
                        renewals++;
                        return Task.FromResult<(Free.Shared.AppServices.FileByteReadResult, Free.Shared.AppServices.WorkbookFileAccessIdentity)?>(
                            (success, new Free.Shared.AppServices.WorkbookFileAccessIdentity(path, "test", "bookmark")));
                    });
                    reads.Should().Be(1);
                    renewals.Should().Be(renewAccess ? 1 : 0);
                    loaded.GetSheet(sheet.Name)!.GetValue(3, 2).Should().Be(new NumberValue(56));
                    if (renewAccess)
                    {
                        var source = typeof(MainWindow).GetField("_lastImportSource", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
                        var identity = (Free.Shared.AppServices.WorkbookFileAccessIdentity)source.GetType().GetProperty("AccessIdentity")!.GetValue(source)!;
                        identity.BookmarkPayload.Should().Be("bookmark");
                    }
                }
                finally
                {
                    window.AllowCloseWithoutDirtyPromptForParityCapture();
                    window.Close();
                }
                return true;
            }, CancellationToken.None);

    [Fact]
    public Task XmlImportAndRefreshUseOriginalAnchorAndClearShrunkenExtent() =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly)
            .Dispatch(async () =>
            {
                var path = Path.Combine(Path.GetTempPath(), $"freex-xml-{Guid.NewGuid():N}.xml");
                var window = new MainWindow([]);
                static string Xml(string rows) =>
                    "<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\"><Worksheet ss:Name=\"Source\"><Table>" +
                    rows + "</Table></Worksheet></Workbook>";
                static string Row(string value) =>
                    $"<Row><Cell><Data ss:Type=\"Number\">{value}</Data></Cell></Row>";
                try
                {
                    var sheet = window.Session.ActiveSheet;
                    var anchor = new CellAddress(sheet.Id, 2, 2);
                    window.Session.SelectCell(anchor);
                    var bytes = Encoding.UTF8.GetBytes(Xml(Row("12") + Row("34")));
                    File.WriteAllBytes(path, bytes);
                    var method = typeof(MainWindow).GetMethod("TryImportFromXml", BindingFlags.NonPublic | BindingFlags.Instance)!;
                    var args = new object?[] { path, bytes, new ImportDataOptions(), null, null };
                    ((bool)method.Invoke(window, args)!).Should().BeTrue();
                    sheet.GetValue(anchor).Should().Be(new NumberValue(12));
                    var next = new CellAddress(sheet.Id, 3, 2);
                    sheet.GetValue(next).Should().Be(new NumberValue(34));
                    var other = new CellAddress(sheet.Id, 10, 1);
                    window.Session.SelectCell(other);
                    window.Session.CommitCellText("Keep").Success.Should().BeTrue();
                    File.WriteAllText(path, Xml(Row("56")));
                    await window.RefreshImportedDataFromPathAsync(p => Free.Shared.AppServices.FileByteReadWorkflow.ReadLocalPathAsync(p));
                    sheet.GetValue(anchor).Should().Be(new NumberValue(56));
                    sheet.GetValue(next).Should().Be(BlankValue.Instance);
                    sheet.GetValue(other).Should().Be(new TextValue("Keep"));
                }
                finally
                {
                    window.AllowCloseWithoutDirtyPromptForParityCapture();
                    window.Close();
                    File.Delete(path);
                }
                return true;
            }, CancellationToken.None);
}
