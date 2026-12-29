using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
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
          <fonts count="3">
            <font><sz val="11"/><color theme="1"/><name val="Aptos Narrow"/><family val="2"/><scheme val="minor"/></font>
            <font><i/><sz val="14"/><color rgb="FFFF0000"/><name val="Georgia"/><family val="1"/></font>
            <font><u/><sz val="11"/><color theme="10"/><name val="Aptos Narrow"/><family val="2"/><scheme val="minor"/></font>
          </fonts>
          <fills count="4">
            <fill><patternFill patternType="none"/></fill>
            <fill><patternFill patternType="gray125"/></fill>
            <fill><patternFill patternType="darkGrid"><fgColor rgb="FFFF0000"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FF00C0FF" tint="0.39997558519241921"/><bgColor indexed="64"/></patternFill></fill>
          </fills>
          <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
          <cellStyleXfs count="3">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0"/>
            <xf numFmtId="0" fontId="2" fillId="0" borderId="0" applyNumberFormat="0" applyFill="0" applyBorder="0" applyAlignment="0" applyProtection="0"/>
            <xf numFmtId="0" fontId="0" fillId="3" borderId="0" applyNumberFormat="0" applyFont="0" applyBorder="0" applyAlignment="0" applyProtection="0"/>
          </cellStyleXfs>
          <cellXfs count="5">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
            <xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/>
            <xf numFmtId="0" fontId="0" fillId="2" borderId="0" xfId="0" applyFill="1"/>
            <xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="1"/>
            <xf numFmtId="0" fontId="0" fillId="3" borderId="0" xfId="2" applyFill="1"/>
          </cellXfs>
          <cellStyles count="3"><cellStyle name="Hyperlink" xfId="1" builtinId="8"/><cellStyle name="MyStyle" xfId="2"/><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;

    private const string Sheet = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <dimension ref="A1:A6"/>
          <sheetViews><sheetView workbookViewId="0"/></sheetViews>
          <sheetFormatPr defaultRowHeight="14.5" outlineLevelCol="1"/>
          <cols><col min="3" max="4" width="8.7265625" outlineLevel="1"/></cols>
          <sheetData>
            <row r="1" ht="58"><c r="A1" s="1" t="inlineStr"><is><t>Wrapped long header text</t></is></c></row>
            <row r="2" ht="42" customHeight="1"><c r="A2" s="2" t="inlineStr"><is><t>Pattern</t></is></c></row>
            <row r="3"><c r="A3"><v>10</v></c></row>
            <row r="4"><c r="A4"><f>_xlfn.SINGLE(TaxRate)*A3</f><v>2</v></c></row>
            <row r="5"><c r="A5" s="3" t="inlineStr"><is><t>link</t></is></c></row>
            <row r="6"><c r="A6" s="4" t="inlineStr"><is><t>custom</t></is></c></row>
          </sheetData>
          <hyperlinks><hyperlink ref="A5" location="Data!A1" display="link"/></hyperlinks>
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

    private static (Workbook Workbook, MemoryStream Saved) LoadEditAndSave(Action<Sheet>? edit = null) =>
        LoadEditAndSave((_, sheet) => edit?.Invoke(sheet));

    private static (Workbook Workbook, MemoryStream Saved) LoadEditAndSave(Action<Workbook, Sheet> edit)
    {
        var adapter = new XlsxFileAdapter();
        using var source = CreateExcelMadePackage();
        var workbook = adapter.Load(source);
        var sheet = workbook.GetSheetAt(0);
        sheet.SetCell(new CellAddress(sheet.Id, 50, 26), new TextValue("edited"));
        edit(workbook, sheet);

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
                .ToList();

            // With scheme="minor" Excel shows the cell in the theme's body font, not Georgia.
            georgia.Should().NotBeEmpty();
            georgia.Should().OnlyContain(font => font.Element(Ns + "scheme") == null);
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
            row.Attribute("ht")!.Value.Should().Be("42");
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

    // Excel fitted row 1 to 58pt; FreeX loads that as 56px, the same height fixed row 2 (42pt)
    // loads as. Deleting row 1 moves the fixed row onto row 1, where it must stay fixed.
    [Fact]
    public void FixedRowMovedOntoAnAutoFitRowOfTheSameHeight_StaysFixed()
    {
        var (_, saved) = LoadEditAndSave((workbook, sheet) =>
        {
            sheet.RowHeights[1].Should().Be(sheet.RowHeights[2]);
            new DeleteRowsCommand(sheet.Id, startRow: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        });
        using (saved)
        {
            var row = Row(saved, 1);
            row.Attribute("ht")!.Value.Should().Be("42");
            row.Attribute("customHeight")!.Value.Should().Be("1");
        }
    }

    // Checked in Excel: inserting a row below an auto-fitted row leaves that row auto-fitted at
    // 58pt. FreeX restored auto-fit only while no row had moved, so an insert anywhere below
    // saved the row as a fixed 42pt row and clipped its text.
    [Fact]
    public void AutoFitRowAboveAnInsertedRow_StaysAutoFit()
    {
        var (_, saved) = LoadEditAndSave((workbook, sheet) =>
            new InsertRowsCommand(sheet.Id, beforeRow: 2, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue());
        using (saved)
        {
            var row = Row(saved, 1);
            row.Attribute("ht")!.Value.Should().Be("58");
            row.Attribute("customHeight").Should().BeNull();
            var moved = Row(saved, 3);
            moved.Attribute("ht")!.Value.Should().Be("42");
            moved.Attribute("customHeight")!.Value.Should().Be("1");
        }
    }

    [Fact]
    public void NamedCellStyles_LoadOntoTheirCells()
    {
        using var source = CreateExcelMadePackage();
        var workbook = new XlsxFileAdapter().Load(source);
        var sheet = workbook.GetSheetAt(0);

        workbook.GetStyle(sheet.GetEffectiveStyleId(5, 1)).ParentStyleName.Should().Be("Hyperlink");
        workbook.GetStyle(sheet.GetEffectiveStyleId(6, 1)).ParentStyleName.Should().Be("MyStyle");
        workbook.GetStyle(sheet.GetEffectiveStyleId(3, 1)).ParentStyleName.Should().BeNull();
    }

    [Theory]
    [InlineData("A5", "Hyperlink")]
    [InlineData("A6", "MyStyle")]
    public void NamedCellStyles_StayLinkedAfterASave(string reference, string styleName)
    {
        var (_, saved) = LoadEditAndSave();
        using (saved)
        {
            var styles = ReadPart(saved, "xl/styles.xml").Root!;
            var cellStyleXfId = styles.Element(Ns + "cellStyles")!.Elements(Ns + "cellStyle")
                .Single(style => (string?)style.Attribute("name") == styleName).Attribute("xfId")!.Value;
            var s = int.Parse(ReadPart(saved, "xl/worksheets/sheet1.xml").Descendants(Ns + "c")
                .Single(cell => (string?)cell.Attribute("r") == reference).Attribute("s")!.Value, System.Globalization.CultureInfo.InvariantCulture);

            // Without the link Excel reopens the cell as Normal with the same formatting.
            styles.Element(Ns + "cellXfs")!.Elements(Ns + "xf").ElementAt(s).Attribute("xfId")!.Value.Should().Be(cellStyleXfId);
        }
    }

    [Fact]
    public void RgbFillWithATint_LoadsAsTheTintedColour()
    {
        using var source = CreateExcelMadePackage();
        var workbook = new XlsxFileAdapter().Load(source);
        var sheet = workbook.GetSheetAt(0);

        // Excel shows #00C0FF lightened by 0.4 as RGB(102, 216, 255).
        var fill = workbook.GetStyle(sheet.GetEffectiveStyleId(6, 1)).FillColor!.Value;
        ((int)fill.R).Should().BeCloseTo(102, 2);
        ((int)fill.G).Should().BeCloseTo(216, 2);
        ((int)fill.B).Should().Be(255);
    }

    // Excel's Hyperlink style colours the text with the theme's hyperlink colour; a fixed RGB copy
    // would no longer follow a theme change.
    [Fact]
    public void HyperlinkText_KeepsTheThemesHyperlinkColour()
    {
        var (_, saved) = LoadEditAndSave();
        using (saved)
        {
            var styles = ReadPart(saved, "xl/styles.xml").Root!;
            var s = int.Parse(ReadPart(saved, "xl/worksheets/sheet1.xml").Descendants(Ns + "c")
                .Single(cell => (string?)cell.Attribute("r") == "A5").Attribute("s")!.Value, System.Globalization.CultureInfo.InvariantCulture);
            var fontId = int.Parse(styles.Element(Ns + "cellXfs")!.Elements(Ns + "xf").ElementAt(s).Attribute("fontId")!.Value, System.Globalization.CultureInfo.InvariantCulture);
            var color = styles.Element(Ns + "fonts")!.Elements(Ns + "font").ElementAt(fontId).Element(Ns + "color")!;

            color.Attribute("theme")!.Value.Should().Be("10");
            color.Attribute("rgb").Should().BeNull();
        }
    }

    // ClosedXML writes Calibri as font 0 and gives the sheet its real default through a
    // whole-sheet column carrier with a fixed width. Excel then shows Normal as Calibri and sizes
    // every column to the carrier's width instead of its own default.
    [Fact]
    public void DefaultFormat_IsFormatZeroAndColumnsKeepExcelsDefaultWidth()
    {
        var (_, saved) = LoadEditAndSave();
        using (saved)
        {
            ReadPart(saved, "xl/worksheets/sheet1.xml").Root!.Element(Ns + "cols")!.Elements(Ns + "col")
                .Should().OnlyContain(col => col.Attribute("outlineLevel") != null, "only the grouped columns are the source's own");

            var styles = ReadPart(saved, "xl/styles.xml").Root!;
            var font0 = styles.Element(Ns + "fonts")!.Elements(Ns + "font").First();
            font0.Element(Ns + "name")!.Attribute("val")!.Value.Should().Be("Aptos Narrow");
            styles.Element(Ns + "cellXfs")!.Elements(Ns + "xf").First().Attribute("fontId")!.Value.Should().Be("0");

            var normalXfId = int.Parse(styles.Element(Ns + "cellStyles")!.Elements(Ns + "cellStyle")
                .Single(style => (string?)style.Attribute("name") == "Normal").Attribute("xfId")!.Value, System.Globalization.CultureInfo.InvariantCulture);
            styles.Element(Ns + "cellStyleXfs")!.Elements(Ns + "xf").ElementAt(normalXfId).Attribute("fontId")!.Value.Should().Be("0");
        }
    }

    [Fact]
    public void DefaultFormat_NewWorkbook_IsFormatZeroWithoutAColumnCarrier()
    {
        var workbook = new Workbook("DefaultFormat");
        var sheet = workbook.AddSheet("S1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new TextValue("x")));
        sheet.ColumnWidths[3] = 20;

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;

        var cols = ReadPart(saved, "xl/worksheets/sheet1.xml").Root!.Element(Ns + "cols")!.Elements(Ns + "col").ToList();
        cols.Should().ContainSingle("only the column with its own width is written");
        cols[0].Attribute("min")!.Value.Should().Be("3");
        var font0 = ReadPart(saved, "xl/styles.xml").Root!.Element(Ns + "fonts")!.Elements(Ns + "font").First();
        font0.Element(Ns + "name")!.Attribute("val")!.Value.Should().Be(workbook.GetStyle(StyleId.Default).FontName);

        saved.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(saved);
        reloaded.GetSheetAt(0).ColumnWidths.Keys.Should().Equal(3u);
        reloaded.GetStyle(reloaded.GetSheetAt(0).GetEffectiveStyleId(1, 1)).FontName.Should().Be(workbook.GetStyle(StyleId.Default).FontName);
    }

    // Excel writes a grouped column at the default width with the default width it computed for
    // the font at the display's scaling, and without customWidth. Recomputing it from FreeX's
    // default (8.43 characters) made the grouped columns wider than the rest on a scaled display.
    [Fact]
    public void GroupedColumnAtTheDefaultWidth_KeepsExcelsWidth()
    {
        var (_, saved) = LoadEditAndSave();
        using (saved)
        {
            var cols = ReadPart(saved, "xl/worksheets/sheet1.xml").Root!.Element(Ns + "cols")!.Elements(Ns + "col").ToList();
            var grouped = cols.Where(col => (string?)col.Attribute("outlineLevel") == "1").ToList();
            grouped.Should().NotBeEmpty();
            grouped.Should().OnlyContain(col => (string?)col.Attribute("width") == "8.7265625" && col.Attribute("customWidth") == null);
        }
    }

    [Fact]
    public void GroupedColumn_AfterTheDefaultWidthChanges_UsesTheNewDefault()
    {
        var (_, saved) = LoadEditAndSave(sheet => sheet.DefaultColumnWidth = 12);
        using (saved)
        {
            var grouped = ReadPart(saved, "xl/worksheets/sheet1.xml").Root!.Element(Ns + "cols")!.Elements(Ns + "col")
                .Where(col => (string?)col.Attribute("outlineLevel") == "1").ToList();
            grouped.Should().NotBeEmpty();
            grouped.Should().OnlyContain(col => (string?)col.Attribute("width") != "8.7265625");
        }
    }
}
