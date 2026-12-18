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
