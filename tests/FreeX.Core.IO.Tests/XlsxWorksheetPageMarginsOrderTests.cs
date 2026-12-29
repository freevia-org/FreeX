using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxWorksheetPageMarginsOrderTests
{
    [Fact]
    public void MissingMargins_AreInsertedBeforeHeaderFooterAndBreaks()
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PageMarginsMetadata = new NativeXmlPreserveBag();
        sheet.PageMarginsMetadata.Set("pageMargins", "<e/>");
        using var package = XlsxPackageTestHelper.SaveWorkbook(workbook);
        XlsxPackageTestHelper.PatchWorksheetXml(package, document =>
        {
            var root = document.Root!;
            root.Elements(ns + "pageMargins").Remove();
            root.Elements(ns + "pageSetup").Remove();
            root.Elements(ns + "printOptions").Remove();
            root.Elements(ns + "headerFooter").Remove();
            root.Elements(ns + "rowBreaks").Remove();
            XlsxWorksheetElementOrder.Insert(root, new XElement(ns + "headerFooter"));
            XlsxWorksheetElementOrder.Insert(root, new XElement(ns + "rowBreaks"));
        });

        XlsxWorkbookWorksheetPathMap paths;
        using (var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true))
            paths = XlsxWorkbookWorksheetPathMap.TryCreate(archive)!;
        XlsxWorksheetPageMarginsMetadataWriter.Save(package, workbook, paths);

        var elements = XlsxPackageTestHelper.ReadWorksheetXml(package).Root!.Elements().Select(e => e.Name.LocalName).ToList();
        elements.IndexOf("pageMargins").Should().BeGreaterThanOrEqualTo(0);
        elements.IndexOf("pageMargins").Should().BeLessThan(elements.IndexOf("headerFooter"));
        elements.IndexOf("headerFooter").Should().BeLessThan(elements.IndexOf("rowBreaks"));
    }
}
