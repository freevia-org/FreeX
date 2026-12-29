using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxExtendedErrorValueRoundTripTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("#SPILL!")]
    [InlineData("#CALC!")]
    [InlineData("#FIELD!")]
    [InlineData("#CONNECT!")]
    [InlineData("#UNKNOWN!")]
    [InlineData("#BLOCKED!")]
    [InlineData("#GETTING_DATA")]
    public void PlainExtendedError_RemainsAnErrorInThePackageAndAfterReload(string code)
    {
        var adapter = new XlsxFileAdapter();
        var book = new Workbook();
        var sheet = book.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new ErrorValue(code));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue(code));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), ErrorValue.DivByZero);

        using var output = new MemoryStream();
        adapter.Save(book, output);
        var cells = ReadCells(output);
        ShouldBeStoredAsExcelDoes(cells["A1"], code);
        cells["B1"].Attribute("t")!.Value.Should().NotBe("e");
        cells["C1"].Attribute("t")!.Value.Should().Be("e");

        output.Position = 0;
        var loaded = adapter.Load(output).Sheets[0];
        loaded.GetCell(1, 1)!.Value.Should().Be(new ErrorValue(code));
        loaded.GetCell(1, 2)!.Value.Should().Be(new TextValue(code));
        loaded.GetCell(1, 3)!.Value.Should().Be(ErrorValue.DivByZero);
    }

    [Fact]
    public void ImportedExtendedError_SurvivesAnUnrelatedEditAndFullRebuild()
    {
        var adapter = new XlsxFileAdapter();
        var book = new Workbook();
        var sheet = book.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("placeholder"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("#SPILL!"));
        using var source = new MemoryStream();
        adapter.Save(book, source);
        source.Position = 0;
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument xml;
            using (var stream = entry.Open())
                xml = XDocument.Load(stream);
            var cell = xml.Descendants(Ns + "c").Single(c => (string?)c.Attribute("r") == "A1");
            cell.SetAttributeValue("t", "e");
            cell.Elements().Remove();
            cell.Add(new XElement(Ns + "v", "#SPILL!"));
            entry.Delete();
            using var replacement = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
            xml.Save(replacement);
        }

        source.Position = 0;
        var loaded = adapter.Load(source);
        var loadedSheet = loaded.Sheets[0];
        loadedSheet.GetCell(1, 1)!.Value.Should().Be(ErrorValue.Spill);
        loadedSheet.GetCell(1, 2)!.Value.Should().Be(new TextValue("#SPILL!"));
        loadedSheet.SetCell(new CellAddress(loadedSheet.Id, 2, 1), new NumberValue(42));
        // A structural model change forces the full rebuild rather than a source-cell patch.
        loaded.AddSheet("Other");
        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);
        var cells = ReadCells(saved);
        ShouldBeStoredAsExcelDoes(cells["A1"], "#SPILL!");
        cells["B1"].Attribute("t")!.Value.Should().NotBe("e");
        saved.Position = 0;
        adapter.Load(saved).Sheets[0].GetCell(1, 1)!.Value.Should().Be(ErrorValue.Spill);
    }

    [Fact]
    public void SourcePatch_PreservesAnEditedExtendedErrorAndItsLiteralNeighbor()
    {
        var adapter = new XlsxFileAdapter();
        var book = new Workbook();
        var sheet = book.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("old"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("#FIELD!"));
        using var source = new MemoryStream();
        adapter.Save(book, source);
        source.Position = 0;
        var loaded = adapter.Load(source);
        var loadedSheet = loaded.Sheets[0];
        loadedSheet.SetCell(new CellAddress(loadedSheet.Id, 1, 1), new ErrorValue("#FIELD!"));
        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);
        var cells = ReadCells(saved);
        ShouldBeStoredAsExcelDoes(cells["A1"], "#FIELD!");
        cells["B1"].Attribute("t")!.Value.Should().NotBe("e");
        saved.Position = 0;
        var reloaded = adapter.Load(saved).Sheets[0];
        reloaded.GetCell(1, 1)!.Value.Should().Be(new ErrorValue("#FIELD!"));
        reloaded.GetCell(1, 2)!.Value.Should().Be(new TextValue("#FIELD!"));
    }

    // Excel refuses a file with a plain cached #SPILL!, #CALC!, #FIELD!, #CONNECT!, #UNKNOWN! or
    // #BLOCKED!: it stores them as #VALUE! bound (vm) to an _error rich value. #GETTING_DATA is one
    // of the classic codes and stays as it is.
    private static void ShouldBeStoredAsExcelDoes(XElement cell, string code)
    {
        cell.Attribute("t")!.Value.Should().Be("e");
        if (code == "#GETTING_DATA")
        {
            cell.Element(Ns + "v")!.Value.Should().Be(code);
            cell.Attribute("vm").Should().BeNull();
            return;
        }

        cell.Element(Ns + "v")!.Value.Should().Be("#VALUE!");
        cell.Attribute("vm").Should().NotBeNull();
    }

    private static Dictionary<string, XElement> ReadCells(Stream stream)
    {
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        using var entry = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(entry).Descendants(Ns + "c")
            .ToDictionary(c => (string)c.Attribute("r")!, c => c);
    }
}
