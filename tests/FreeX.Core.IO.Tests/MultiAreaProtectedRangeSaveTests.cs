using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// FreeX models each area of an "Allow Users to Edit Ranges" entry as its own range. A save wrote
/// one protectedRange per area, each with the entry's name, and Excel repairs a workbook with two
/// ranges of the same name by removing the sheet's protection. The areas are joined back into the
/// one element Excel wrote, with its name, password and permissions.
/// </summary>
public sealed class MultiAreaProtectedRangeSaveTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private const string Hash =
        "algorithmName=\"SHA-512\" hashValue=\"IMlk2FXYYaJg08qsYQdjAbkm6gJLu4gzBn+npVUaMoXL+HI53CZYr0gAYWbi71Rv0543ZdWoDxS/t6dF6MjnGg==\" " +
        "saltValue=\"h1icS9rHeibKPII3OoXAsA==\" spinCount=\"100000\"";

    [Theory]
    [InlineData("<protectedRange sqref=\"E1:E3 G7\" name=\"Open\"/>")]
    [InlineData("<protectedRange sqref=\"E1:E3 G7 B10:C12\" name=\"Open\"/>")]
    [InlineData("<protectedRange " + Hash + " sqref=\"B2:C5 E9\" name=\"Budget\"/>")]
    [InlineData("<protectedRange password=\"CBEB\" sqref=\"B2:C5 E9\" name=\"Budget\"/>")]
    [InlineData("<protectedRange sqref=\"B2:C5 E9\" name=\"Team\" securityDescriptor=\"O:WDG:WDD:(A;;CC;;;WD)\"/>")]
    [InlineData("<protectedRange sqref=\"B2:C5 E9\" name=\"Budget\"/><protectedRange sqref=\"H1 H3:H4\" name=\"Other\"/>")]
    [InlineData("<protectedRange sqref=\"B2:C5\" name=\"Budget\"/><protectedRange sqref=\"H1 H3:H4\" name=\"Other\"/>")]
    public void AMultiAreaRange_IsSavedAsOneRange(string ranges)
    {
        var source = Package(ranges);
        var workbook = new XlsxFileAdapter().Load(new MemoryStream(source));
        var sheet = workbook.GetSheetAt(0);
        sheet.SetCell(new CellAddress(sheet.Id, 30, 1), new TextValue("edited"));

        var saved = Ranges(Save(workbook));

        var expected = XElement.Parse("<r xmlns=\"" + Ns.NamespaceName + "\">" + ranges + "</r>").Elements().ToList();
        saved.Should().HaveCount(expected.Count);
        foreach (var range in expected)
        {
            var match = saved.Should().ContainSingle(element => (string?)element.Attribute("name") == (string?)range.Attribute("name")).Subject;
            Areas(match).Should().BeEquivalentTo(Areas(range));
            foreach (var attribute in range.Attributes().Where(attribute => attribute.Name.LocalName is not "sqref" and not "name"))
                ((string?)match.Attribute(attribute.Name)).Should().Be(attribute.Value);
        }
        saved.Select(element => (string?)element.Attribute("name")).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void AfterARowIsInserted_TheRangesStillHaveUniqueNamesAndKeepTheirPassword()
    {
        var source = Package("<protectedRange " + Hash + " sqref=\"B2:C5 E9\" name=\"Budget\"/><protectedRange sqref=\"E1:E3 G7\" name=\"Open\"/>");
        var workbook = new XlsxFileAdapter().Load(new MemoryStream(source));
        var sheet = workbook.GetSheetAt(0);
        // Unprotected for the insert, as a user would, and protected again.
        sheet.IsProtected = false;
        new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.IsProtected = true;

        var saved = Ranges(Save(workbook));

        saved.Select(element => (string?)element.Attribute("name")).Should().OnlyHaveUniqueItems();
        saved.SelectMany(Areas).Should().BeEquivalentTo(["B3:C6", "E10:E10", "E2:E4", "G8:G8"]);
        saved.Where(element => element.Attribute("hashValue") is not null).SelectMany(Areas).Should().BeEquivalentTo(["B3:C6", "E10:E10"]);
        var reloaded = new XlsxFileAdapter().Load(new MemoryStream(Save(workbook))).GetSheetAt(0);
        reloaded.IsProtected.Should().BeTrue();
        reloaded.AllowEditRanges.Should().HaveCount(4);
    }

    private static IEnumerable<string> Areas(XElement range) =>
        ((string?)range.Attribute("sqref") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(area => area.Contains(':', StringComparison.Ordinal) ? area : area + ":" + area);

    private static List<XElement> Ranges(byte[] package)
    {
        using var archive = new ZipArchive(new MemoryStream(package));
        var sheet = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        sheet.Root!.Element(Ns + "sheetProtection").Should().NotBeNull();
        return sheet.Root.Element(Ns + "protectedRanges")!.Elements(Ns + "protectedRange").ToList();
    }

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    // A protected sheet with the given protectedRange elements, written into a FreeX package.
    private static byte[] Package(string ranges)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument xml;
            using (var read = entry.Open())
                xml = XDocument.Load(read);
            var root = xml.Root!;
            var after = root.Element(root.Name.Namespace + "sheetData")!;
            var protectedRanges = XElement.Parse("<protectedRanges xmlns=\"" + Ns.NamespaceName + "\">" + ranges + "</protectedRanges>");
            after.AddAfterSelf(new XElement(Ns + "sheetProtection", new XAttribute("sheet", 1), new XAttribute("objects", 1), new XAttribute("scenarios", 1)), protectedRanges);
            entry.Delete();
            using var write = archive.CreateEntry("xl/worksheets/sheet1.xml").Open();
            xml.Save(write);
        }
        return stream.ToArray();
    }
}
