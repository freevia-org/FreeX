using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// A workbook opened from one folder and saved to another keeps its links to other workbooks
/// pointing at the same files, as Excel's Save As does: the open records the file the relative
/// paths start from and the save the file it writes.
/// </summary>
public sealed class WorkbookSaveServiceLinkPathTests
{
    private static readonly XNamespace PackageRels = "http://schemas.openxmlformats.org/package/2006/relationships";

    [Fact]
    public async Task SaveAsync_ToAnotherFolder_KeepsARelativeLinkOnTheSameFile()
    {
        using var temp = new TestTemporaryDirectory();
        var from = Path.Combine(temp.Path, "a");
        var to = Path.Combine(temp.Path, "a", "copies");
        Directory.CreateDirectory(to);
        var source = Path.Combine(from, "Host.xlsx");
        var host = new Workbook("Host");
        var sheet = host.AddSheet("Sheet1");
        sheet.SetFormula(new CellAddress(sheet.Id, 1, 1), "'[Src.xlsx]Sheet1'!$A$1+1");
        await using (var file = File.Create(source))
            new XlsxFileAdapter().Save(host, file);

        var opened = await new WorkbookOpenService().LoadAsync(
            source, new XlsxFileAdapter(), ".xlsx", new FileFormatDescriptor(".xlsx", "Excel Workbook"));
        var target = Path.Combine(to, "Host.xlsx");
        await new WorkbookSaveService().SaveAsync(target, new XlsxFileAdapter(), opened.Workbook);

        LinkTarget(target).Should().EndWith("/a/Src.xlsx").And.NotContain("copies");
        LinkTarget(source).Should().Be("Src.xlsx");
        opened.Workbook.ExternalLinkSavePath.Should().BeNull();
    }

    private static string LinkTarget(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var rels = XDocument.Load(archive.GetEntry("xl/externalLinks/_rels/externalLink1.xml.rels")!.Open());
        return (string)rels.Root!.Elements(PackageRels + "Relationship").First().Attribute("Target")!;
    }
}
