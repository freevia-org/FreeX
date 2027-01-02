using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ClosedXML.Excel;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.IO.Xlsb;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel 4.0 macro sheets in .xlsm and .xlsb files. FreeX does not show them, but keeps them, with
/// their formulas, in .xlsm and .xlsb saves, and says so when a save in another format leaves one
/// out. What each save keeps was checked in Excel 365 with macro sheets Excel made: Excel opens the
/// .xlsm and .xlsb saves with the macro sheet (type xlExcel4MacroSheet) and its names, refuses an
/// .xlsx that still has one ("a macro-free file, but contains macro-enabled content"), and its own
/// Save As .xlsx leaves the macro sheet out.
/// </summary>
public sealed class MacroSheetFileFormatTests
{
    private static readonly XNamespace ContentTypeNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    // A macro function (PtgFuncVar 81), a macro function of fixed arity (PtgFunc 95), a command
    // equivalent (PtgFuncVar with the 0x8000 bit: ALERT is 0x8000 | 118) and RETURN (55), as Excel
    // writes them in a macro sheet.
    private static readonly string[] MacroFormulas =
    [
        "ARGUMENT(\"x\",1)",
        "RETURN(x*2)",
        "ALERT(\"Done\",2)",
        "SELECTION()",
    ];

    [Fact]
    public void Load_Xlsm_WithMacroSheetAndNameScopedToIt_OpensAndWarnsTheMacroSheetIsNotShown()
    {
        // XlsmFileAdapter.Load goes through this same .xlsx load.
        var result = new XlsxFileAdapter().LoadWithWarnings(new MemoryStream(CreateXlsmWithMacroSheet()));

        result.Workbook.Sheets.Select(sheet => sheet.Name).Should().Equal("Data");
        result.Warnings.Should().ContainSingle(warning => warning.StartsWith("[macro-sheet]") && warning.Contains("'Macro1'"));
    }

    [Fact]
    public void Save_XlsmAsXlsb_KeepsTheMacroSheetAndItsMacroFormulas()
    {
        var workbook = new XlsmFileAdapter().Load(new MemoryStream(CreateXlsmWithMacroSheet()));
        using var xlsb = new MemoryStream();
        new XlsbFileAdapter().SaveWithWarnings(workbook, xlsb).Warnings.Should().BeEmpty();

        // Read back as the reader sees it: every formula decodes, with no warning.
        using var converted = new MemoryStream();
        xlsb.Position = 0;
        XlsbPackageReader.Convert(xlsb, converted).Should().BeEmpty();
        MacroSheetFormulas(converted.ToArray()).Should().Equal(MacroFormulas);

        // And again through a second .xlsb save.
        xlsb.Position = 0;
        var reloaded = new XlsbFileAdapter().LoadWithWarnings(xlsb);
        reloaded.Warnings.Should().ContainSingle(warning => warning.StartsWith("[macro-sheet]"));
        using var again = new MemoryStream();
        new XlsbFileAdapter().SaveWithWarnings(reloaded.Workbook, again).Warnings.Should().BeEmpty();
        using var convertedAgain = new MemoryStream();
        again.Position = 0;
        XlsbPackageReader.Convert(again, convertedAgain).Should().BeEmpty();
        MacroSheetFormulas(convertedAgain.ToArray()).Should().Equal(MacroFormulas);
    }

    [Fact]
    public void Save_XlsmAsXlsx_LeavesTheMacroSheetOutAndSaysSo()
    {
        var workbook = new XlsmFileAdapter().Load(new MemoryStream(CreateXlsmWithMacroSheet()));
        using var xlsx = new MemoryStream();
        var result = new XlsxFileAdapter().SaveWithWarnings(workbook, xlsx);

        result.Warnings.Should().ContainSingle(warning => warning.StartsWith("[macro-sheet]") && warning.Contains("'Macro1'"));
        using var archive = new ZipArchive(new MemoryStream(xlsx.ToArray()), ZipArchiveMode.Read);
        archive.Entries.Should().NotContain(entry => entry.FullName.Contains("macrosheet", StringComparison.OrdinalIgnoreCase));
        var contentTypes = XDocument.Load(archive.GetEntry("[Content_Types].xml")!.Open());
        contentTypes.Root!.Elements(ContentTypeNs + "Override")
            .Select(element => (string?)element.Attribute("ContentType"))
            .Should().NotContain(type => type != null && (type.Contains("macrosheet") || type.Contains("macroEnabled")));
        var workbookXml = XDocument.Load(archive.GetEntry("xl/workbook.xml")!.Open());
        workbookXml.Descendants(MainNs + "sheet").Select(sheet => (string?)sheet.Attribute("name")).Should().Equal("Data");

        xlsx.Position = 0;
        new XlsxFileAdapter().LoadWithWarnings(xlsx).Warnings.Should().NotContain(warning => warning.StartsWith("[macro-sheet]"));
    }

    [Fact]
    public void Save_XlsmAsXls_SaysTheMacroSheetIsLeftOut()
    {
        var workbook = new XlsmFileAdapter().Load(new MemoryStream(CreateXlsmWithMacroSheet()));
        using var xls = new MemoryStream();

        new LegacyXlsFileAdapter().SaveWithWarnings(workbook, xls).Warnings
            .Should().ContainSingle(warning => warning.StartsWith("[macro-sheet]") && warning.Contains("'Macro1'"));
    }

    [Fact]
    public void MacroFunctionTable_CommandEquivalentIsNotTheWorksheetFunctionOfTheSameLowIndex()
    {
        // SELECT is 0x8000 | 109; 109 alone is LOG.
        XlsbMacroFunctionTable.TryGetByIndex(0x8000 | 109, out var select).Should().BeTrue();
        select.Name.Should().Be("SELECT");
        XlsbFunctionTable.TryGetByIndex(109, out var log).Should().BeTrue();
        log.Name.Should().Be("LOG");
    }

    private static IReadOnlyList<string> MacroSheetFormulas(byte[] package)
    {
        using var archive = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        var part = archive.Entries.Single(entry =>
            entry.FullName.Contains("macrosheet", StringComparison.OrdinalIgnoreCase) &&
            entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
            !entry.FullName.Contains("_rels", StringComparison.Ordinal));
        var xml = XDocument.Load(part.Open());
        return xml.Descendants(MainNs + "f").Select(formula => formula.Value).ToList();
    }

    private static byte[] CreateXlsmWithMacroSheet()
    {
        using var source = new MemoryStream();
        using (var workbook = new XLWorkbook())
        {
            var data = workbook.Worksheets.Add("Data");
            data.Cell(1, 1).Value = 5;
            workbook.SaveAs(source);
        }

        var package = new MemoryStream();
        package.Write(source.ToArray());
        package.Position = 0;
        using (var archive = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
        {
            var contentTypes = Load(archive, "[Content_Types].xml");
            contentTypes.Root!.Elements(ContentTypeNs + "Override")
                .Where(element => (string?)element.Attribute("PartName") == "/xl/workbook.xml")
                .Remove();
            contentTypes.Root.Add(new XElement(ContentTypeNs + "Override",
                new XAttribute("PartName", "/xl/workbook.xml"),
                new XAttribute("ContentType", "application/vnd.ms-excel.sheet.macroEnabled.main+xml")));
            contentTypes.Root.Add(new XElement(ContentTypeNs + "Override",
                new XAttribute("PartName", "/xl/macrosheets/sheet1.xml"),
                new XAttribute("ContentType", "application/vnd.ms-excel.macrosheet+xml")));
            Replace(archive, "[Content_Types].xml", contentTypes);

            var rels = Load(archive, "xl/_rels/workbook.xml.rels");
            rels.Root!.Add(new XElement(PackageRelNs + "Relationship",
                new XAttribute("Id", "rIdMacro1"),
                new XAttribute("Type", "http://schemas.microsoft.com/office/2006/relationships/xlMacrosheet"),
                new XAttribute("Target", "macrosheets/sheet1.xml")));
            Replace(archive, "xl/_rels/workbook.xml.rels", rels);

            var cells = string.Concat(MacroFormulas.Select((formula, row) =>
                $"<row r=\"{row + 1}\"><c r=\"A{row + 1}\"><f>{System.Security.SecurityElement.Escape(formula)}</f></c></row>"));
            WriteText(archive, "xl/macrosheets/sheet1.xml",
                "<xm:macrosheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" " +
                "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" " +
                "xmlns:xm=\"http://schemas.microsoft.com/office/excel/2006/main\">" +
                $"<dimension ref=\"A1:A{MacroFormulas.Length}\"/><sheetData>{cells}</sheetData></xm:macrosheet>");

            // The name ARGUMENT defines is scoped to the macro sheet, which ClosedXML has no sheet for.
            var workbookXml = Load(archive, "xl/workbook.xml");
            workbookXml.Root!.Element(MainNs + "sheets")!.Add(new XElement(MainNs + "sheet",
                new XAttribute("name", "Macro1"),
                new XAttribute("sheetId", "2"),
                new XAttribute(RelNs + "id", "rIdMacro1")));
            var names = workbookXml.Root.Element(MainNs + "definedNames");
            if (names is null)
            {
                names = new XElement(MainNs + "definedNames");
                workbookXml.Root.Element(MainNs + "sheets")!.AddAfterSelf(names);
            }
            names.Add(
                new XElement(MainNs + "definedName", new XAttribute("name", "Double"), "Macro1!$A$1"),
                new XElement(MainNs + "definedName", new XAttribute("name", "x"), new XAttribute("localSheetId", "1"),
                    new XAttribute("hidden", "1"), "Macro1!$A$1"));
            Replace(archive, "xl/workbook.xml", workbookXml);
        }

        return package.ToArray();
    }

    private static XDocument Load(ZipArchive archive, string path)
    {
        using var stream = archive.GetEntry(path)!.Open();
        return XDocument.Load(stream);
    }

    private static void Replace(ZipArchive archive, string path, XDocument xml)
    {
        archive.GetEntry(path)?.Delete();
        using var writer = new StreamWriter(archive.CreateEntry(path).Open(), Encoding.UTF8);
        xml.Save(writer, System.Xml.Linq.SaveOptions.DisableFormatting);
    }

    private static void WriteText(ZipArchive archive, string path, string content)
    {
        archive.GetEntry(path)?.Delete();
        using var writer = new StreamWriter(archive.CreateEntry(path).Open(), Encoding.UTF8);
        writer.Write(content);
    }
}
