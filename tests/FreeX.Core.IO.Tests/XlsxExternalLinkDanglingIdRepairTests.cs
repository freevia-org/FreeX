using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// FreeX 0.9.1 could save an Excel 2021 link with its externalBook r:id naming a relationship that
/// was no longer in the part, and Excel refuses such a file. Opening it and saving again repairs it.
/// </summary>
public sealed class XlsxExternalLinkDanglingIdRepairTests
{
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALinkWhoseIdNamesNothing_IsRepairedBySaving(bool edit)
    {
        var workbook = new XlsxFileAdapter().Load(new MemoryStream(BrokenLink(@"C:\Data\Src.xlsx")));
        if (edit)
            workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 5, 1), new Cell { Value = new NumberValue(1) });

        var (referenced, relationships) = LinkPart(Save(workbook));

        referenced.Should().NotBeEmpty();
        relationships.Keys.Should().Contain(referenced);
        relationships[referenced[0]].Should().Be(@"C:\Data\Src.xlsx");
    }

    [Fact]
    public void ALinkWhoseIdNamesNothing_IsLeftAloneWhenItsWorkbookIsUnclear()
    {
        var bytes = BrokenLink(@"C:\Data\Src.xlsx", extraTarget: @"C:\Data\Other.xlsx");
        var (referenced, _) = LinkPart(Save(new XlsxFileAdapter().Load(new MemoryStream(bytes))));

        referenced.Should().Equal("rId1");
    }

    // The file FreeX 0.9.1 wrote: externalBook r:id="rId1", but the part's only relationship has
    // the id Excel gave the alternate address.
    private static byte[] BrokenLink(string target, string? extraTarget = null)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Main");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = $"'[{target}]Data'!$A$1", Value = new NumberValue(42) });
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var part = archive.Entries.Single(e => Regex.IsMatch(e.FullName, @"^xl/externalLinks/externalLink\d+\.xml$"));
            var linkXml = Load(part);
            linkXml.Root!.Elements().Single().SetAttributeValue(Rel + "id", "rId1");
            Replace(archive, part, linkXml);

            var rels = archive.GetEntry(RelsName(part.FullName))!;
            var relsXml = Load(rels);
            var only = relsXml.Root!.Elements().Single();
            only.SetAttributeValue("Id", "rIdAbsolute");
            if (extraTarget is not null)
            {
                var extra = new XElement(only);
                extra.SetAttributeValue("Id", "rIdOther");
                extra.SetAttributeValue("Target", extraTarget);
                relsXml.Root.Add(extra);
            }

            Replace(archive, rels, relsXml);
        }

        return stream.ToArray();
    }

    private static byte[] Save(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        return saved.ToArray();
    }

    private static (List<string> Referenced, Dictionary<string, string> Relationships) LinkPart(byte[] package)
    {
        using var archive = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        var part = archive.Entries.Single(e => Regex.IsMatch(e.FullName, @"^xl/externalLinks/externalLink\d+\.xml$"));
        var referenced = Load(part).Descendants().Attributes(Rel + "id").Select(a => a.Value).ToList();
        var relationships = Load(archive.GetEntry(RelsName(part.FullName))!).Root!.Elements()
            .ToDictionary(r => r.Attribute("Id")!.Value, r => r.Attribute("Target")!.Value);
        return (referenced, relationships);
    }

    private static string RelsName(string part) => part.Replace("externalLinks/", "externalLinks/_rels/") + ".rels";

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
