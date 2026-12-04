using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.IO;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Load-side Excel-parity probes (round probes-cf-dv): the OOXML defaults of the data-validation flags, and the
/// x14-only conditional-format rules Excel writes for cell-reference and cross-sheet operands.
/// </summary>
public sealed class ExcelProbeConditionalFormatDataValidationLoadTests
{
    private const string Sheet1Path = "xl/worksheets/sheet1.xml";
    private static readonly XNamespace WorksheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace X14Ns = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private static readonly XNamespace XmNs = "http://schemas.microsoft.com/office/excel/2006/main";
    private const string X14CfUri = "{78C0D931-6437-407d-A8EE-F0AAD7539E65}";

    private static MemoryStream SaveWorkbook(Workbook wb)
    {
        var stream = new MemoryStream();
        new XlsxFileAdapter().Save(wb, stream);
        stream.Position = 0;
        return stream;
    }

    private static void PatchSheet1(MemoryStream stream, Action<XDocument> patch)
    {
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry(Sheet1Path)!;
            XDocument doc;
            using (var xmlStream = entry.Open())
                doc = XDocument.Load(xmlStream);
            patch(doc);
            entry.Delete();
            var replacement = archive.CreateEntry(Sheet1Path);
            using var writer = new StreamWriter(replacement.Open());
            doc.Save(writer);
        }

        stream.Position = 0;
    }

    [Fact]
    public void DataValidation_WithoutAllowBlankOrMessageFlags_LoadsWithTheOoxmlDefaultsOfOff()
    {
        // A <dataValidation> with none of allowBlank/showInputMessage/showErrorMessage/showDropDown has "Ignore
        // blank" unchecked, no input message and no error alert (the arrow shown) -- ClosedXML reports them all
        // as on, which made a blank cell pass a rule Excel rejects it for.
        var wb = new Workbook("dv");
        var sheet = wb.AddSheet("Sheet1");
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 1)),
            Type = DvType.WholeNumber,
            Operator = DvOperator.Between,
            Formula1 = "1",
            Formula2 = "10",
            AllowBlank = true,
            ShowErrorMessage = true,
            ShowInputMessage = true,
        });

        using var stream = SaveWorkbook(wb);
        PatchSheet1(stream, doc =>
        {
            var element = doc.Root!.Element(WorksheetNs + "dataValidations")!.Element(WorksheetNs + "dataValidation")!;
            element.Attribute("allowBlank")?.Remove();
            element.Attribute("showErrorMessage")?.Remove();
            element.Attribute("showInputMessage")?.Remove();
            element.Attribute("showDropDown")?.Remove();
        });

        var loaded = new XlsxFileAdapter().Load(stream).Sheets.Single().DataValidations.Single();

        loaded.AllowBlank.Should().BeFalse();
        loaded.ShowErrorMessage.Should().BeFalse();
        loaded.ShowInputMessage.Should().BeFalse();
        loaded.ShowDropdown.Should().BeTrue();
    }

    [Fact]
    public void DataValidation_WithExplicitFlags_KeepsThem()
    {
        var wb = new Workbook("dv");
        var sheet = wb.AddSheet("Sheet1");
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 1)),
            Type = DvType.List,
            Formula1 = "a,b",
            AllowBlank = true,
            ShowErrorMessage = true,
            ShowInputMessage = false,
            ShowDropdown = false,
        });

        using var stream = SaveWorkbook(wb);
        var loaded = new XlsxFileAdapter().Load(stream).Sheets.Single().DataValidations.Single();

        loaded.AllowBlank.Should().BeTrue();
        loaded.ShowErrorMessage.Should().BeTrue();
        loaded.ShowInputMessage.Should().BeFalse();
        loaded.ShowDropdown.Should().BeFalse();
    }

    private static MemoryStream BuildPackageWithX14Rules(params XElement[] cfRulesAndRanges)
    {
        // cfRulesAndRanges: alternating <x14:cfRule> and its sqref text carried as an XElement(xm:sqref).
        var wb = new Workbook("X14Rules");
        var sheet1 = wb.AddSheet("Sheet1");
        var sheet2 = wb.AddSheet("Sheet2");
        for (uint row = 1; row <= 10; row++)
        {
            sheet1.SetCell(new CellAddress(sheet1.Id, row, 1), new NumberValue(row));
            sheet1.SetCell(new CellAddress(sheet1.Id, row, 3), new TextValue(row % 2 == 0 ? "apple pie" : "banana"));
        }

        sheet2.SetCell(new CellAddress(sheet2.Id, 1, 1), new NumberValue(5));
        sheet2.SetCell(new CellAddress(sheet2.Id, 1, 2), new TextValue("app"));

        var stream = SaveWorkbook(wb);
        PatchSheet1(stream, doc =>
        {
            var formattings = new XElement(X14Ns + "conditionalFormattings");
            for (var i = 0; i + 1 < cfRulesAndRanges.Length; i += 2)
                formattings.Add(new XElement(X14Ns + "conditionalFormatting", cfRulesAndRanges[i], cfRulesAndRanges[i + 1]));

            doc.Root!.Add(new XElement(
                WorksheetNs + "extLst",
                new XElement(
                    WorksheetNs + "ext",
                    new XAttribute(XNamespace.Xmlns + "x14", X14Ns.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "xm", XmNs.NamespaceName),
                    new XAttribute("uri", X14CfUri),
                    formattings)));
        });
        return stream;
    }

    private static XElement RedDxf() =>
        new(X14Ns + "dxf", new XElement(WorksheetNs + "fill", new XElement(
            WorksheetNs + "patternFill", new XElement(WorksheetNs + "bgColor", new XAttribute("rgb", "FFFF0000")))));

    private static XElement X14Rule(string type, string id, string priority, params object[] children)
    {
        var rule = new XElement(X14Ns + "cfRule",
            new XAttribute("type", type), new XAttribute("id", id), new XAttribute("priority", priority));
        foreach (var child in children)
            rule.Add(child);
        return rule;
    }

    [Fact]
    public void X14OnlyCrossSheetRules_FormatCellsLikeExcel()
    {
        // The rules Excel stores only in the x14 extension: a cross-sheet "cellIs" rule (value > Sheet2!$A$1),
        // a cross-sheet expression rule, and a "contains text" rule whose text is a cell reference.
        using var stream = BuildPackageWithX14Rules(
            X14Rule("cellIs", "{00000000-0000-0000-0000-000000000001}", "1",
                new XAttribute("operator", "greaterThan"), new XElement(XmNs + "f", "Sheet2!$A$1"), RedDxf()),
            new XElement(XmNs + "sqref", "A1:A10"),
            X14Rule("expression", "{00000000-0000-0000-0000-000000000002}", "2",
                new XElement(XmNs + "f", "B1>Sheet2!$A$1"), RedDxf()),
            new XElement(XmNs + "sqref", "B1:B10"),
            X14Rule("containsText", "{00000000-0000-0000-0000-000000000003}", "3",
                new XAttribute("operator", "containsText"),
                new XElement(XmNs + "f", "NOT(ISERROR(SEARCH(Sheet2!$B$1,C1)))"),
                new XElement(XmNs + "f", "Sheet2!$B$1"), RedDxf()),
            new XElement(XmNs + "sqref", "C1:C10"));

        var wb = new XlsxFileAdapter().Load(stream);
        var sheet = wb.Sheets.Single(s => s.Name == "Sheet1");
        for (uint row = 1; row <= 10; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));

        var vp = new ViewportService().GetViewport(wb, sheet.Id, new ViewportRequest(1, 1, 500, 500));
        var red = new CellColor(255, 0, 0);
        CellColor? Fill(uint row, uint col) => vp.Cells.Single(c => c.Row == row && c.Col == col).Style?.FillColor;

        Fill(5, 1).Should().BeNull("5 is not greater than Sheet2!A1 (5)");
        Fill(6, 1).Should().Be(red);
        Fill(5, 2).Should().BeNull();
        Fill(6, 2).Should().Be(red);
        Fill(2, 3).Should().Be(red, "\"apple pie\" contains Sheet2!B1 (\"app\")");
        Fill(1, 3).Should().BeNull("\"banana\" does not");
    }

    [Fact]
    public void X14OnlyRules_StillRoundTripTheirRawXml()
    {
        using var stream = BuildPackageWithX14Rules(
            X14Rule("expression", "{00000000-0000-0000-0000-000000000009}", "1",
                new XElement(XmNs + "f", "A1>Sheet2!$A$1"), RedDxf()),
            new XElement(XmNs + "sqref", "A1:A10"));

        var wb = new XlsxFileAdapter().Load(stream);
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(wb, saved);
        saved.Position = 0;

        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
        using var reader = new StreamReader(archive.GetEntry(Sheet1Path)!.Open());
        var xml = reader.ReadToEnd();

        xml.Should().Contain("A1&gt;Sheet2!$A$1", "the cross-sheet rule is written back as the x14 payload");
        xml.Should().NotContain("<cfRule type=\"expression\"", "it must not also be fabricated as a classic rule, whose formula cannot reference another sheet");
    }
}
