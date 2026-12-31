using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>
/// Links to other workbooks in .xlsb files: formulas, names and charts that use them, and the
/// values the links keep, must come through an .xlsb save and open as Excel writes them.
/// </summary>
public sealed class XlsbExternalLinkTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string LinkPath = @"file:///C:\Data\Src%20Book.xlsx";

    // Links were left out of an .xlsb save, so every formula that used one became its value.
    [Fact]
    public void LinkedFormulas_AreWrittenToXlsbAndReadBack()
    {
        var (workbook, warnings) = Load(LinkedPackage());
        warnings.Should().BeEmpty();

        var (reloaded, saveWarnings) = SaveAndReload(workbook);

        saveWarnings.Should().BeEmpty();
        var sheet = reloaded.Sheets[0];
        sheet.GetCell(1, 1)!.FormulaText.Should().Be("[1]Data!$A$1");
        sheet.GetValue(1, 1).Should().Be(new NumberValue(42));
        sheet.GetCell(2, 1)!.FormulaText.Should().Be("SUM([1]Data!$A$1:$A$2)");
        sheet.GetCell(3, 1)!.FormulaText.Should().Be("SUM([1]Data:Data2!$A$1)");
        sheet.GetCell(4, 1)!.FormulaText.Should().Be("[1]!Total");
        sheet.GetCell(5, 1)!.FormulaText.Should().Be("[1]Data2!Local");
        sheet.GetCell(6, 1)!.FormulaText.Should().Be("'[1]My Sheet'!$B$2");
        sheet.GetCell(7, 1)!.FormulaText.Should().Be("[1]!Func(1)");
        sheet.GetValue(7, 1).Should().Be(new NumberValue(9));
    }

    // The link's own part: the address, the sheets, the names and their definitions, and the
    // values it keeps, as the externalLink XML an .xlsx save writes from it.
    [Fact]
    public void TheLinkPart_KeepsItsAddressSheetsNamesAndValues()
    {
        var xlsb = ToXlsb(LinkedPackage());

        using var archive = new ZipArchive(new MemoryStream(xlsb));
        archive.GetEntry("xl/externalLinks/externalLink1.bin").Should().NotBeNull();
        Read(archive, "[Content_Types].xml").Should().Contain("/xl/externalLinks/externalLink1.bin\" ContentType=\"application/vnd.ms-excel.externalLink\"");
        Read(archive, "xl/externalLinks/_rels/externalLink1.bin.rels").Should().Contain(LinkPath.Replace(@"\", @"\", StringComparison.Ordinal));
        archive.Entries.Should().NotContain(entry => entry.FullName.EndsWith("externalLink1.xml", StringComparison.Ordinal));

        var book = LinkXml(xlsb).Root!.Element(Main + "externalBook")!;
        book.Element(Main + "sheetNames")!.Elements().Select(e => e.Attribute("val")!.Value)
            .Should().Equal("Data", "Data2", "My Sheet");
        var names = book.Element(Main + "definedNames")!.Elements().ToList();
        names.Select(n => (n.Attribute("name")!.Value, n.Attribute("refersTo")?.Value, n.Attribute("sheetId")?.Value))
            .Should().Equal(("Total", "='Data'!$A$1:$A$2", null), ("Local", "='Data2'!$B$1", "1"), ("Func", null, null));
        var cells = book.Element(Main + "sheetDataSet")!.Elements().First().Descendants(Main + "cell").ToList();
        cells.Select(c => (c.Attribute("r")!.Value, c.Attribute("t")?.Value, c.Element(Main + "v")!.Value))
            .Should().Equal(("A1", null, "42"), ("B1", "str", "text"), ("C1", "b", "1"), ("D1", "e", "#DIV/0!"), ("A2", null, "8"));
    }

    // A linked workbook number that has no link, or a sheet the link does not list, cannot be
    // stored; the save says which cell it is and keeps the value.
    [Fact]
    public void AFormulaForALinkThatIsMissing_IsSavedAsItsValueAndTheCellIsNamed()
    {
        var package = LinkedPackage(extraFormula: ("A8", "[2]Data!$A$1", "5"));

        var warnings = XlsbPackageWriter.Convert(new MemoryStream(package), new MemoryStream());

        warnings.Should().ContainSingle().Which.Should().Contain("Main!A8 (The formula refers to linked workbook [2]");
    }

    // A spilled formula keeps the cell metadata Excel uses for dynamic arrays.
    [Fact]
    public void ASpilledFormula_IsSavedAsASpill_WithoutAWarning()
    {
        var workbook = new Workbook("Spill");
        var sheet = workbook.AddSheet("My Sheet");
        var anchor = Cell.FromFormula("SEQUENCE(3)");
        anchor.ArrayMode = FormulaArrayMode.Dynamic;
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), anchor);
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

        using var stream = new MemoryStream();
        var result = new XlsbFileAdapter().SaveWithWarnings(workbook, stream);

        result.Warnings.Should().BeEmpty();
        stream.Position = 0;
        var reloaded = new XlsbFileAdapter().Load(stream).Sheets[0].GetCell(2, 2)!;
        reloaded.ArrayMode.Should().Be(FormulaArrayMode.Dynamic);
        reloaded.LegacyArrayRows.Should().Be(0u, "a spill is not a fixed Ctrl+Shift+Enter array");
    }

    // One warning lists every cell of its kind, up to ten, then how many more there are.
    [Fact]
    public void CellWarnings_NameTheFirstTenCellsAndCountTheRest()
    {
        var warnings = new XlsbWarnings();
        for (var row = 0; row < 12; row++)
            warnings.AddCell("[xlsb]: Lost", "Main", row, 0, row == 0 ? "why." : null);
        warnings.Add("[xlsb]: Other");
        warnings.Add("[xlsb]: Other");

        warnings.Items.Should().Equal(
            "[xlsb]: Lost: Main!A1 (why), Main!A2, Main!A3, Main!A4, Main!A5, Main!A6, Main!A7, Main!A8, Main!A9, Main!A10 and 2 more.",
            "[xlsb]: Other");
    }

    private static (Workbook Workbook, IReadOnlyList<string> Warnings) Load(byte[] xlsx)
    {
        var result = new XlsxFileAdapter().LoadWithWarnings(new MemoryStream(xlsx));
        return (result.Workbook, result.Warnings);
    }

    private static (Workbook Workbook, IReadOnlyList<string> Warnings) SaveAndReload(Workbook workbook)
    {
        using var saved = new MemoryStream();
        var save = new XlsbFileAdapter().SaveWithWarnings(workbook, saved);
        var reloaded = new XlsbFileAdapter().LoadWithWarnings(new MemoryStream(saved.ToArray()));
        reloaded.Warnings.Should().BeEmpty();
        return (reloaded.Workbook, save.Warnings);
    }

    private static byte[] ToXlsb(byte[] xlsx)
    {
        using var xlsb = new MemoryStream();
        XlsbPackageWriter.Convert(new MemoryStream(xlsx), xlsb).Should().BeEmpty();
        return xlsb.ToArray();
    }

    private static XDocument LinkXml(byte[] xlsb)
    {
        using var xlsx = new MemoryStream();
        XlsbPackageReader.Convert(new MemoryStream(xlsb), xlsx);
        using var archive = new ZipArchive(new MemoryStream(xlsx.ToArray()));
        var entry = archive.Entries.Single(e => e.FullName.StartsWith("xl/externalLinks/externalLink", StringComparison.Ordinal) && !e.FullName.Contains("_rels", StringComparison.Ordinal));
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static string Read(ZipArchive archive, string path)
    {
        using var reader = new StreamReader(archive.GetEntry(path)!.Open());
        return reader.ReadToEnd();
    }

    // A workbook as Excel writes it with a link to C:\Data\Src Book.xlsx: formulas through the
    // link's sheets, a sheet span, its workbook and sheet names, and an add-in style function.
    private static byte[] LinkedPackage((string Cell, string Formula, string Value)? extraFormula = null)
    {
        (string Cell, string Formula, string Value)[] formulas =
        [
            ("A1", "[1]Data!$A$1", "42"),
            ("A2", "SUM([1]Data!$A$1:$A$2)", "50"),
            ("A3", "SUM([1]Data:Data2!$A$1)", "47"),
            ("A4", "[1]!Total", "50"),
            ("A5", "[1]Data2!Local", "5"),
            ("A6", "'[1]My Sheet'!$B$2", "3"),
            ("A7", "[1]!Func(1)", "9"),
        ];
        if (extraFormula is { } extra)
            formulas = [.. formulas, extra];

        var sheet = new XElement(Main + "worksheet",
            new XElement(Main + "sheetData",
                formulas.Select((f, i) => new XElement(Main + "row", new XAttribute("r", i + 1),
                    new XElement(Main + "c", new XAttribute("r", f.Cell),
                        new XElement(Main + "f", f.Formula), new XElement(Main + "v", f.Value))))));

        var link = new XElement(Main + "externalLink", new XAttribute(XNamespace.Xmlns + "r", Rel),
            new XElement(Main + "externalBook", new XAttribute(Rel + "id", "rId1"),
                new XElement(Main + "sheetNames",
                    new XElement(Main + "sheetName", new XAttribute("val", "Data")),
                    new XElement(Main + "sheetName", new XAttribute("val", "Data2")),
                    new XElement(Main + "sheetName", new XAttribute("val", "My Sheet"))),
                new XElement(Main + "definedNames",
                    new XElement(Main + "definedName", new XAttribute("name", "Total"), new XAttribute("refersTo", "='Data'!$A$1:$A$2")),
                    new XElement(Main + "definedName", new XAttribute("name", "Local"), new XAttribute("refersTo", "='Data2'!$B$1"), new XAttribute("sheetId", "1")),
                    new XElement(Main + "definedName", new XAttribute("name", "Func"))),
                new XElement(Main + "sheetDataSet",
                    new XElement(Main + "sheetData", new XAttribute("sheetId", "0"),
                        new XElement(Main + "row", new XAttribute("r", "1"),
                            new XElement(Main + "cell", new XAttribute("r", "A1"), new XElement(Main + "v", "42")),
                            new XElement(Main + "cell", new XAttribute("r", "B1"), new XAttribute("t", "str"), new XElement(Main + "v", "text")),
                            new XElement(Main + "cell", new XAttribute("r", "C1"), new XAttribute("t", "b"), new XElement(Main + "v", "1")),
                            new XElement(Main + "cell", new XAttribute("r", "D1"), new XAttribute("t", "e"), new XElement(Main + "v", "#DIV/0!"))),
                        new XElement(Main + "row", new XAttribute("r", "2"),
                            new XElement(Main + "cell", new XAttribute("r", "A2"), new XElement(Main + "v", "8")))),
                    new XElement(Main + "sheetData", new XAttribute("sheetId", "1")),
                    new XElement(Main + "sheetData", new XAttribute("sheetId", "2")))));

        var parts = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] =
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                "<Override PartName=\"/xl/externalLinks/externalLink1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.externalLink+xml\"/>" +
                "</Types>",
            ["_rels/.rels"] =
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                "</Relationships>",
            ["xl/workbook.xml"] =
                "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                "<sheets><sheet name=\"Main\" sheetId=\"1\" r:id=\"rId1\"/></sheets>" +
                "<externalReferences><externalReference r:id=\"rId2\"/></externalReferences>" +
                "</workbook>",
            ["xl/_rels/workbook.xml.rels"] =
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
                "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/externalLink\" Target=\"externalLinks/externalLink1.xml\"/>" +
                "</Relationships>",
            ["xl/worksheets/sheet1.xml"] = sheet.ToString(SaveOptions.DisableFormatting),
            ["xl/externalLinks/externalLink1.xml"] = link.ToString(SaveOptions.DisableFormatting),
            ["xl/externalLinks/_rels/externalLink1.xml.rels"] =
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                $"<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/externalLinkPath\" Target=\"{LinkPath}\" TargetMode=\"External\"/>" +
                "</Relationships>",
        };

        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, xml) in parts)
            {
                using var writer = new StreamWriter(archive.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(xml);
            }
        }

        return stream.ToArray();
    }
}
