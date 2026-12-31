using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// FreeX 0.9.1 dropped one of the two relationships Excel 2021+ gives a linked workbook, leaving
/// externalBook r:id naming nothing, and Excel refuses such a file. The fixtures were saved by the
/// freex-v0.9.1 code itself (from an Excel-2021-style linked workbook, edited before saving, which
/// is what broke). Opening and saving them again must restore the relationship.
/// </summary>
public sealed class XlsxExternalLinkRelationshipRepairTests
{
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    [Theory]
    [InlineData("ExternalLinkSaved091Edited.xlsx", false)]
    [InlineData("ExternalLinkSaved091Edited.xlsx", true)]
    [InlineData("ExternalLinkSaved091TwoLinksEdited.xlsx", false)]
    [InlineData("ExternalLinkSaved091TwoLinksEdited.xlsx", true)]
    public void FileBrokenBy091_IsRepairedOnSave(string fixture, bool edit)
    {
        var bytes = Fixture(fixture);
        Links(bytes).Should().Contain(link => !link.Resolves, "the fixture must be a file 0.9.1 broke");

        var saved = LoadAndSave(bytes, edit, out var warnings);

        var links = Links(saved);
        links.Should().HaveCount(Links(bytes).Count);
        links.Should().OnlyContain(link => link.Resolves);
        links.Should().OnlyContain(link => link.Target == link.SourceTarget, "the restored relationship points at the part's own file");
        warnings.Should().NotContain(w => w.Contains("lost the path", StringComparison.Ordinal));
    }

    [Fact]
    public void TwoLinks_EachPartIsRepairedFromItsOwnRelationships()
    {
        var saved = LoadAndSave(Fixture("ExternalLinkSaved091TwoLinksEdited.xlsx"), edit: false, out _);
        Links(saved).Select(link => link.Target).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WorkingLink_IsLeftUnchanged(bool edit)
    {
        var bytes = Fixture("ExternalLinkSaved091Unedited.xlsx");
        Links(bytes).Should().OnlyContain(link => link.Resolves);

        var repairedStream = new MemoryStream(bytes);
        XlsxExternalLinkRelationshipRepairer.Repair(repairedStream, []).Should().BeFalse();
        repairedStream.ToArray().Should().Equal(bytes);

        Links(LoadAndSave(bytes, edit, out _)).Should().OnlyContain(link => link.Resolves);
    }

    [Fact]
    public void AmbiguousTargets_AreLeftAloneWithAWarning()
    {
        var bytes = WithExtraLinkPath(Fixture("ExternalLinkSaved091Edited.xlsx"), @"file:///C:\Data\Elsewhere.xlsx");
        var stream = new MemoryStream(bytes);
        var warnings = new List<string>();

        XlsxExternalLinkRelationshipRepairer.Repair(stream, warnings).Should().BeFalse();

        stream.ToArray().Should().Equal(bytes);
        warnings.Should().ContainSingle(w => w.Contains("lost the path", StringComparison.Ordinal));
    }

    private static byte[] LoadAndSave(byte[] bytes, bool edit, out List<string> warnings)
    {
        var adapter = new XlsxFileAdapter();
        var result = adapter.LoadWithWarnings(new MemoryStream(bytes));
        var workbook = result.Workbook;
        warnings = result.Warnings.ToList();
        if (edit)
            workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 12, 1), new Cell { Value = new NumberValue(3) });
        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);
        return saved.ToArray();
    }

    private sealed record Link(string Part, bool Resolves, string? Target, string? SourceTarget);

    private static List<Link> Links(byte[] bytes)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var links = new List<Link>();
        foreach (var part in archive.Entries.Where(e => Regex.IsMatch(e.FullName, @"^xl/externalLinks/externalLink\d+\.xml$")))
        {
            var book = Load(part).Root!.Elements().Single(e => e.Name.LocalName == "externalBook");
            var id = (string)book.Attribute(Rel + "id")!;
            var rels = archive.GetEntry(RelsPath(part.FullName)) is { } entry
                ? Load(entry).Root!.Elements(PackageRel + "Relationship").ToList()
                : [];
            var match = rels.FirstOrDefault(r => (string?)r.Attribute("Id") == id);
            var anyLinkPath = rels.FirstOrDefault(r => ((string?)r.Attribute("Type"))?.EndsWith("/externalLinkPath", StringComparison.Ordinal) == true);
            links.Add(new Link(part.FullName, match is not null, (string?)match?.Attribute("Target"), (string?)anyLinkPath?.Attribute("Target")));
        }

        return links;
    }

    private static byte[] WithExtraLinkPath(byte[] bytes, string target)
    {
        using var stream = new MemoryStream();
        stream.Write(bytes);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var part = archive.Entries.First(e => Regex.IsMatch(e.FullName, @"^xl/externalLinks/externalLink\d+\.xml$"));
            var relsName = RelsPath(part.FullName);
            var rels = Load(archive.GetEntry(relsName)!);
            var extra = new XElement(rels.Root!.Elements().First());
            extra.SetAttributeValue("Id", "rIdOther");
            extra.SetAttributeValue("Target", target);
            rels.Root.Add(extra);
            archive.GetEntry(relsName)!.Delete();
            using var output = archive.CreateEntry(relsName).Open();
            rels.Save(output);
        }

        return stream.ToArray();
    }

    private static string RelsPath(string part) => part.Replace("externalLinks/", "externalLinks/_rels/") + ".rels";

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static XDocument Load(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }
}
