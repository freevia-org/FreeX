using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An Excel-made workbook that FreeX opens, edits and saves must reopen in Excel the way it was
/// saved. Each case below was found by building the file in Excel, re-saving it in FreeX and
/// reading both copies back through Excel: a non-theme font shown in the theme font, a patterned
/// fill drawn on black, auto-fitted rows reopened at a fixed, shorter height, and @name formulas
/// turned into an unknown function.
/// </summary>
public sealed class ExcelMadeWorkbookResaveParityTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private const string Styles = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <fonts count="2">
            <font><sz val="11"/><color theme="1"/><name val="Aptos Narrow"/><family val="2"/><scheme val="minor"/></font>
            <font><i/><sz val="14"/><color rgb="FFFF0000"/><name val="Georgia"/><family val="1"/></font>
          </fonts>
          <fills count="3">
            <fill><patternFill patternType="none"/></fill>
            <fill><patternFill patternType="gray125"/></fill>
            <fill><patternFill patternType="darkGrid"><fgColor rgb="FFFF0000"/></patternFill></fill>
          </fills>
          <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
          <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
          <cellXfs count="3">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
            <xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/>
            <xf numFmtId="0" fontId="0" fillId="2" borderId="0" xfId="0" applyFill="1"/>
          </cellXfs>
          <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;

    private const string Sheet = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <dimension ref="A1:A4"/>
          <sheetViews><sheetView workbookViewId="0"/></sheetViews>
          <sheetFormatPr defaultRowHeight="14.5"/>
          <sheetData>
            <row r="1" ht="58"><c r="A1" s="1" t="inlineStr"><is><t>Wrapped long header text</t></is></c></row>
            <row r="2" ht="30" customHeight="1"><c r="A2" s="2" t="inlineStr"><is><t>Pattern</t></is></c></row>
            <row r="3"><c r="A3"><v>10</v></c></row>
            <row r="4"><c r="A4"><f>_xlfn.SINGLE(TaxRate)*A3</f><v>2</v></c></row>
          </sheetData>
          <pageMargins left="0.7" right="0.7" top="0.75" bottom="0.75" header="0.3" footer="0.3"/>
        </worksheet>
        """;

    private const string WorkbookXml = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
          <bookViews><workbookView/></bookViews>
          <sheets><sheet name="Data" sheetId="1" r:id="rId1"/></sheets>
          <definedNames><definedName name="TaxRate">0.2</definedName></definedNames>
        </workbook>
        """;

    private static MemoryStream CreateExcelMadePackage()
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                  <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
                </Types>
                """);
            Add(archive, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            Add(archive, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
                </Relationships>
                """);
            Add(archive, "xl/workbook.xml", WorkbookXml);
            Add(archive, "xl/styles.xml", Styles);
            Add(archive, "xl/worksheets/sheet1.xml", Sheet);
        }

        stream.Position = 0;
        return stream;

        static void Add(ZipArchive archive, string path, string content)
        {
            using var writer = new StreamWriter(archive.CreateEntry(path).Open(), new UTF8Encoding(false));
            writer.Write(content.Trim());
        }
    }

    private static (Workbook Workbook, MemoryStream Saved) LoadEditAndSave(Action<Sheet>? edit = null)
    {
        var adapter = new XlsxFileAdapter();
        using var source = CreateExcelMadePackage();
        var workbook = adapter.Load(source);
        var sheet = workbook.GetSheetAt(0);
        sheet.SetCell(new CellAddress(sheet.Id, 50, 26), new TextValue("edited"));
        edit?.Invoke(sheet);

        var saved = new MemoryStream();
        adapter.Save(workbook, saved);
        saved.Position = 0;
        return (workbook, saved);
    }

    private static XDocument ReadPart(MemoryStream package, string path)
    {
        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        using var stream = archive.GetEntry(path)!.Open();
        return XDocument.Load(stream);
    }

    private static XElement Row(MemoryStream package, int number) =>
        ReadPart(package, "xl/worksheets/sheet1.xml").Descendants(Ns + "row")
            .Single(row => (string?)row.Attribute("r") == number.ToString(System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void NonThemeFont_IsNotSavedWithTheThemeFontScheme()
    {
        var (_, saved) = LoadEditAndSave();
        using (saved)
        {
            var georgia = ReadPart(saved, "xl/styles.xml").Descendants(Ns + "font")
                .Where(font => (string?)font.Element(Ns + "name")?.Attribute("val") == "Georgia")
                .Should().ContainSingle().Subject;

            // With scheme="minor" Excel shows the cell in the theme's body font, not Georgia.
            georgia.Element(Ns + "scheme").Should().BeNull();
        }
    }

    [Fact]
    public void PatternFillWithAutomaticBackground_LoadsWithoutABackgroundColour()
    {
        using var source = CreateExcelMadePackage();
        var workbook = new XlsxFileAdapter().Load(source);
        var sheet = workbook.GetSheetAt(0);
        var style = workbook.GetStyle(sheet.GetEffectiveStyleId(2, 1));

        style.FillPatternStyle.Should().Be(CellFillPatternStyle.DarkGrid);
        style.FillPatternColor.Should().Be(new CellColor(255, 0, 0));
        style.FillColor.Should().BeNull("Excel draws this pattern on white, not black");
    }

    [Fact]
    public void PatternFillWithAutomaticBackground_IsSavedWithoutABackgroundColour()
    {
        var (_, saved) = LoadEditAndSave();
        using (saved)
        {
            var pattern = ReadPart(saved, "xl/styles.xml").Descendants(Ns + "patternFill")
                .Where(fill => (string?)fill.Attribute("patternType") == "darkGrid")
                .Should().ContainSingle().Subject;

            pattern.Element(Ns + "fgColor")!.Attribute("rgb")!.Value.Should().Be("FFFF0000");
            // Excel reads both ClosedXML's default bgColor theme="1" and indexed="64" as black.
            pattern.Element(Ns + "bgColor").Should().BeNull();
        }
    }

    [Fact]
    public void AutoFitRow_KeepsExcelsHeightAndStaysAutoFit()
    {
        var (_, saved) = LoadEditAndSave();
        using (saved)
        {
            var row = Row(saved, 1);
            row.Attribute("ht")!.Value.Should().Be("58");
            row.Attribute("customHeight").Should().BeNull("Excel re-fits a row it sized itself");
        }
    }

    [Fact]
    public void CustomHeightRow_StaysCustom()
    {
        var (_, saved) = LoadEditAndSave();
        using (saved)
        {
            var row = Row(saved, 2);
            row.Attribute("ht")!.Value.Should().Be("30");
            row.Attribute("customHeight")!.Value.Should().Be("1");
        }
    }

    [Fact]
    public void AutoFitRow_ResizedInFreeX_IsSavedAsACustomHeight()
    {
        var (_, saved) = LoadEditAndSave(sheet => sheet.RowHeights[1] = 100);
        using (saved)
        {
            var row = Row(saved, 1);
            double.Parse(row.Attribute("ht")!.Value, System.Globalization.CultureInfo.InvariantCulture)
                .Should().BeApproximately(75, 0.001);
            row.Attribute("customHeight")!.Value.Should().Be("1");
        }
    }

    [Fact]
    public void ImplicitIntersectionOfAName_KeepsItsFutureFunctionPrefix()
    {
        var (_, saved) = LoadEditAndSave();
        using (saved)
        {
            var formula = ReadPart(saved, "xl/worksheets/sheet1.xml").Descendants(Ns + "c")
                .Single(cell => (string?)cell.Attribute("r") == "A4")
                .Element(Ns + "f")!.Value;

            // Without the prefix Excel reads SINGLE as an unknown function: =@SINGLE(TaxRate)*A3, #NAME?.
            formula.Should().Be("_xlfn.SINGLE(TaxRate)*A3");
        }
    }

    [Fact]
    public void SpillReference_KeepsItsFutureFunctionPrefix()
    {
        XlsxFutureFunctionPrefixer.AddPrefixes("SUM(ANCHORARRAY(A1))").Should().Be("SUM(_xlfn.ANCHORARRAY(A1))");
        XlsxFutureFunctionPrefixer.AddPrefixes("_xlfn.SINGLE(TaxRate)").Should().Be("_xlfn.SINGLE(TaxRate)");
    }
}
