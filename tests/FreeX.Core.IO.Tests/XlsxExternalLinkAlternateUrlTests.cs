using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel 2021 and later give a linked workbook's path two relationships to the same file: one for
/// externalBook r:id and one for xxl21:alternateUrls/absoluteUrl. FreeX kept only one of them on
/// save, so the externalBook's r:id named no relationship and Excel refused to open the file.
/// </summary>
public sealed class XlsxExternalLinkAlternateUrlTests
{
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothRelationshipsOfALinkedWorkbook_AreKept(bool edit)
    {
        var workbook = new XlsxFileAdapter().Load(new MemoryStream(ExcelStyleLink()));
        if (edit)
            workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 5, 1), new Cell { Value = new NumberValue(1) });

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);

        using var archive = new ZipArchive(new MemoryStream(saved.ToArray()), ZipArchiveMode.Read);
        var part = archive.Entries.Single(e => Regex.IsMatch(e.FullName, @"^xl/externalLinks/externalLink\d+\.xml$"));
        var referenced = Load(part).Descendants().Attributes(Rel + "id").Select(a => a.Value).ToList();
        var rels = archive.GetEntry(part.FullName.Replace("externalLinks/", "externalLinks/_rels/") + ".rels")!;
        var ids = Load(rels).Root!.Elements().Select(r => r.Attribute("Id")!.Value).ToList();

        // An edited save rebuilds the part from the model and leaves the alternate address out.
        referenced.Should().HaveCount(edit ? 1 : 2);
        ids.Should().Contain(referenced);
    }

    // A FreeX workbook with a link, given the second relationship and the alternateUrls element
    // Excel 2021 writes.
    private static byte[] ExcelStyleLink()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Main");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = @"'[C:\Data\Src.xlsx]Data'!$A$1", Value = new NumberValue(42) });
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var part = archive.Entries.Single(e => Regex.IsMatch(e.FullName, @"^xl/externalLinks/externalLink\d+\.xml$"));
            var rels = archive.GetEntry(part.FullName.Replace("externalLinks/", "externalLinks/_rels/") + ".rels")!;
            var relsXml = Load(rels);
            var first = relsXml.Root!.Elements().Single();
            var second = new XElement(first);
            second.SetAttributeValue("Id", "rIdAbsolute");
            relsXml.Root.AddFirst(second);
            Replace(archive, rels, relsXml);

            var linkXml = Load(part);
            XNamespace xxl21 = "http://schemas.microsoft.com/office/spreadsheetml/2021/extlinks2021";
            var book = linkXml.Root!.Elements().Single();
            book.AddFirst(new XElement(xxl21 + "alternateUrls", new XAttribute(XNamespace.Xmlns + "xxl21", xxl21.NamespaceName),
                new XElement(xxl21 + "absoluteUrl", new XAttribute(Rel + "id", "rIdAbsolute"))));
            Replace(archive, part, linkXml);
        }

        return stream.ToArray();
    }

    private static XDocument Load(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static void Replace(ZipArchive archive, ZipArchiveEntry entry, XDocument xml)
    {
        var name = entry.FullName;
        entry.Delete();
        using var stream = archive.CreateEntry(name).Open();
        xml.Save(stream);
    }
}
