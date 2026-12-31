using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel refused to open (even with Repair) any workbook FreeX saved with a cached #SPILL! or
/// #CALC! result: FreeX wrote the code as a plain error value, which only the classic codes may
/// be. Excel stores these as #VALUE! with a vm index into value metadata that points at an
/// _error rich value holding the real error type (8 for #SPILL!, 13 for #CALC!).
/// </summary>
public sealed class XlsxRichErrorValueTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rd = "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Pr = "http://schemas.openxmlformats.org/package/2006/relationships";

    [Fact]
    public void SpillAndCalcResults_AreStoredAsRichErrorValues()
    {
        var book = new Workbook();
        var sheet = book.AddSheet("Sheet1");
        sheet.SetFormula(new CellAddress(sheet.Id, 1, 1), "SEQUENCE(3)");
        sheet.GetCell(1, 1)!.Value = ErrorValue.Spill;
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("block"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), ErrorValue.Calc);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), ErrorValue.Spill);

        using var saved = Save(book);
        using var zip = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Ns + "c").ToDictionary(c => (string)c.Attribute("r")!);

        foreach (var reference in new[] { "A1", "B1", "C1" })
        {
            ((string?)cells[reference].Attribute("t")).Should().Be("e");
            cells[reference].Element(Ns + "v")!.Value.Should().Be("#VALUE!");
        }
        ((string?)cells["A1"].Attribute("vm")).Should().Be((string?)cells["C1"].Attribute("vm"), "one rich value per error type");
        ((string?)cells["B1"].Attribute("vm")).Should().NotBe((string?)cells["A1"].Attribute("vm"));

        var metadata = Read(zip, "xl/metadata.xml").Root!;
        var richValues = Read(zip, "xl/richData/rdrichvalue.xml").Root!.Elements(Rd + "rv").ToList();
        var structures = Read(zip, "xl/richData/rdrichvaluestructure.xml").Root!.Elements(Rd + "s").ToList();
        ErrorTypeOf(cells["A1"], metadata, richValues, structures).Should().Be(8);
        ErrorTypeOf(cells["B1"], metadata, richValues, structures).Should().Be(13);

        var overrides = Read(zip, "[Content_Types].xml").Root!.Elements(Ct + "Override").Select(o => (string?)o.Attribute("PartName")).ToList();
        overrides.Should().Contain(["/xl/metadata.xml", "/xl/richData/rdrichvalue.xml", "/xl/richData/rdrichvaluestructure.xml"]);
        var relTypes = Read(zip, "xl/_rels/workbook.xml.rels").Root!.Elements(Pr + "Relationship").Select(r => (string?)r.Attribute("Type")).ToList();
        relTypes.Should().Contain([
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sheetMetadata",
            "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValue",
            "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValueStructure"]);
    }

    [Fact]
    public void RichErrorValues_ReloadAsTheirRealErrors()
    {
        var book = new Workbook();
        var sheet = book.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), ErrorValue.Spill);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), ErrorValue.Calc);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), ErrorValue.Value);

        using var saved = Save(book);
        var loaded = new XlsxFileAdapter().Load(saved).Sheets[0];

        loaded.GetCell(1, 1)!.Value.Should().Be(ErrorValue.Spill);
        loaded.GetCell(1, 2)!.Value.Should().Be(ErrorValue.Calc);
        loaded.GetCell(1, 3)!.Value.Should().Be(ErrorValue.Value, "a plain #VALUE! has no rich value");
    }

    [Fact]
    public void ResaveOfALoadedWorkbook_KeepsOneValidRichErrorPerCell()
    {
        var book = new Workbook();
        var sheet = book.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), ErrorValue.Spill);
        using var first = Save(book);
        var loaded = new XlsxFileAdapter().Load(first);
        var loadedSheet = loaded.Sheets[0];
        loadedSheet.SetCell(new CellAddress(loadedSheet.Id, 2, 1), ErrorValue.Calc);

        using var second = Save(loaded);
        using var zip = new ZipArchive(second, ZipArchiveMode.Read, leaveOpen: true);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Ns + "c").ToDictionary(c => (string)c.Attribute("r")!);
        var metadata = Read(zip, "xl/metadata.xml").Root!;
        var richValues = Read(zip, "xl/richData/rdrichvalue.xml").Root!.Elements(Rd + "rv").ToList();
        var structures = Read(zip, "xl/richData/rdrichvaluestructure.xml").Root!.Elements(Rd + "s").ToList();

        ErrorTypeOf(cells["A1"], metadata, richValues, structures).Should().Be(8);
        ErrorTypeOf(cells["A2"], metadata, richValues, structures).Should().Be(13);
        second.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(second).Sheets[0];
        reloaded.GetCell(1, 1)!.Value.Should().Be(ErrorValue.Spill);
        reloaded.GetCell(2, 1)!.Value.Should().Be(ErrorValue.Calc);
    }

    // Excel's own file for a blocked SEQUENCE: #VALUE! with vm (the #SPILL! rich value) and cm (the
    // dynamic-array marker). Re-saved after an edit, the cell must keep both; losing cm on the
    // second save turned it into a legacy CSE array, which Excel then showed as 1 instead of #SPILL!.
    [Fact]
    public void ExcelMadeBlockedSpill_KeepsItsDynamicArrayMarkerAndError()
    {
        using var source = ExcelMadeBlockedSpillPackage();
        var loaded = new XlsxFileAdapter().Load(source);
        var sheet = loaded.Sheets[0];
        sheet.GetCell(1, 1)!.Value.Should().Be(ErrorValue.Spill);
        sheet.GetCell(1, 3)!.Value.Should().Be(ErrorValue.Calc);
        sheet.GetCell(1, 4)!.Value.Should().Be(ErrorValue.Calc);
        sheet.SetCell(new CellAddress(sheet.Id, 50, 26), new TextValue("edited"));

        // Saved twice, as a user does: the second save starts from the first one's package.
        using var first = Save(loaded);
        using var saved = Save(loaded);
        using var zip = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true);
        var a1 = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Ns + "c").Single(c => (string?)c.Attribute("r") == "A1");
        a1.Attribute("cm").Should().NotBeNull("the formula is still a dynamic array");
        ((string?)a1.Element(Ns + "f")!.Attribute("t")).Should().Be("array");
        a1.Element(Ns + "v")!.Value.Should().Be("#VALUE!");
        ErrorTypeOf(a1, Read(zip, "xl/metadata.xml").Root!,
            Read(zip, "xl/richData/rdrichvalue.xml").Root!.Elements(Rd + "rv").ToList(),
            Read(zip, "xl/richData/rdrichvaluestructure.xml").Root!.Elements(Rd + "s").ToList()).Should().Be(8);
        Read(zip, "xl/richData/rdrichvalue.xml").Root!.Elements(Rd + "rv").Should().HaveCount(3, "saving again reuses the rich values already there");
    }

    // An empty FILTER (D1, #CALC!) has no extent to save, so it was written as a plain formula, lost
    // its dynamic-array marker, and got its t="array" back from the source: Excel then read a
    // Ctrl+Shift+Enter array that never spills when a match is entered.
    [Fact]
    public void ExcelMadeEmptyFilter_StaysADynamicArrayAfterAnEdit()
    {
        using var source = ExcelMadeBlockedSpillPackage();
        var loaded = new XlsxFileAdapter().Load(source);
        var sheet = loaded.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 50, 26), new TextValue("edited"));

        var d1 = Cell(Save(loaded), "D1");

        d1.Attribute("cm").Should().NotBeNull("the formula is still a dynamic array");
        ((string?)d1.Element(Ns + "f")!.Attribute("t")).Should().Be("array");
        ((string?)d1.Element(Ns + "f")!.Attribute("ref")).Should().Be("D1");
        d1.Element(Ns + "v")!.Value.Should().Be("#VALUE!");
    }

    // The same FILTER finds matches and spills, then finds none again.
    [Fact]
    public void ExcelMadeEmptyFilter_SpillsWhenItFindsMatchesAndStaysDynamicWhenEmptyAgain()
    {
        using var source = ExcelMadeBlockedSpillPackage();
        var loaded = new XlsxFileAdapter().Load(source);
        var sheet = loaded.Sheets[0];
        var recalc = new FreeX.Core.Calc.RecalcEngine(new FreeX.Core.Calc.DependencyGraph(), new FreeX.Core.Formula.FormulaEvaluator());
        sheet.SetCell(new CellAddress(sheet.Id, 2, 5), new NumberValue(7));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 5), new NumberValue(8));
        recalc.RecalculateAllFormulas(loaded);

        var spilled = Cell(Save(loaded), "D1");

        spilled.Attribute("cm").Should().NotBeNull();
        ((string?)spilled.Element(Ns + "f")!.Attribute("t")).Should().Be("array");
        ((string?)spilled.Element(Ns + "f")!.Attribute("ref")).Should().Be("D1:D2");
        spilled.Element(Ns + "v")!.Value.Should().Be("7");

        sheet.SetCell(new CellAddress(sheet.Id, 2, 5), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 5), new NumberValue(1));
        recalc.RecalculateAllFormulas(loaded);

        var empty = Cell(Save(loaded), "D1");

        empty.Attribute("cm").Should().NotBeNull();
        ((string?)empty.Element(Ns + "f")!.Attribute("t")).Should().Be("array");
        ((string?)empty.Element(Ns + "f")!.Attribute("ref")).Should().BeOneOf("D1", "D1:D1");
        empty.Element(Ns + "v")!.Value.Should().Be("#VALUE!");
    }

    // A one-cell Ctrl+Shift+Enter array with an error result has no marker, and gets none.
    [Fact]
    public void OneCellLegacyArrayWithAnError_StaysALegacyArray()
    {
        using var source = WithCell(ExcelMadeBlockedSpillPackage(), """<c r="F1" t="e" vm="3"><f t="array" ref="F1">_xlfn._xlws.FILTER(E1:E3,E1:E3&gt;5)</f><v>#VALUE!</v></c>""");
        var loaded = new XlsxFileAdapter().Load(source);
        var sheet = loaded.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 50, 26), new TextValue("edited"));

        var f1 = Cell(Save(loaded), "F1");

        f1.Attribute("cm").Should().BeNull();
        ((string?)f1.Element(Ns + "f")!.Attribute("t")).Should().Be("array");
        ((string?)f1.Element(Ns + "f")!.Attribute("ref")).Should().Be("F1");
    }

    private static XElement Cell(MemoryStream saved, string reference)
    {
        using (saved)
        using (var zip = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
            return Read(zip, "xl/worksheets/sheet1.xml").Descendants(Ns + "c").Single(c => (string?)c.Attribute("r") == reference);
    }

    // The package with one more cell after E1.
    private static MemoryStream WithCell(MemoryStream package, string cell)
    {
        using (var zip = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            string xml;
            using (var reader = new StreamReader(entry.Open()))
                xml = reader.ReadToEnd();
            entry.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open(), new System.Text.UTF8Encoding(false));
            writer.Write(xml.Replace("<c r=\"E1\"><v>1</v></c>", "<c r=\"E1\"><v>1</v></c>" + cell, StringComparison.Ordinal));
        }

        package.Position = 0;
        return package;
    }

    // The parts of a workbook Excel saved with a blocked SEQUENCE (A1, #SPILL!), a LAMBDA (C1, #CALC!)
    // and an empty FILTER (D1, #CALC!); only the theme, calc chain and document properties are left out.
    private static MemoryStream ExcelMadeBlockedSpillPackage()
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/><Override PartName="/xl/sharedStrings.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"/><Override PartName="/xl/metadata.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml"/><Override PartName="/xl/richData/rdrichvalue.xml" ContentType="application/vnd.ms-excel.rdrichvalue+xml"/><Override PartName="/xl/richData/rdrichvaluestructure.xml" ContentType="application/vnd.ms-excel.rdrichvaluestructure+xml"/></Types>
                """);
            Add(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>
                """);
            Add(zip, "xl/workbook.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="x15 xr xr6 xr10 xr2" xmlns:x15="http://schemas.microsoft.com/office/spreadsheetml/2010/11/main" xmlns:xr="http://schemas.microsoft.com/office/spreadsheetml/2014/revision" xmlns:xr6="http://schemas.microsoft.com/office/spreadsheetml/2016/revision6" xmlns:xr10="http://schemas.microsoft.com/office/spreadsheetml/2016/revision10" xmlns:xr2="http://schemas.microsoft.com/office/spreadsheetml/2015/revision2"><fileVersion appName="xl" lastEdited="7" lowestEdited="7" rupBuild="30729"/><workbookPr defaultThemeVersion="202300"/><xr:revisionPtr revIDLastSave="0" documentId="8_{DCF07E1B-1CE9-435A-B761-C5C9A259B32B}" xr6:coauthVersionLast="47" xr6:coauthVersionMax="47" xr10:uidLastSave="{00000000-0000-0000-0000-000000000000}"/><bookViews><workbookView xWindow="-110" yWindow="-110" windowWidth="25820" windowHeight="15500" xr2:uid="{B88C9196-A3E7-48B9-917F-AD8B72400DE1}"/></bookViews><sheets><sheet name="Sheet1" sheetId="1" r:id="rId1"/></sheets><calcPr calcId="191029"/><extLst><ext uri="{140A7094-0E35-4892-8432-C4D2E57EDEB5}" xmlns:x15="http://schemas.microsoft.com/office/spreadsheetml/2010/11/main"><x15:workbookPr chartTrackingRefBase="1"/></ext><ext uri="{B58B0392-4F1F-4190-BB64-5DF3571DCE5F}" xmlns:xcalcf="http://schemas.microsoft.com/office/spreadsheetml/2018/calcfeatures"><xcalcf:calcFeatures><xcalcf:feature name="microsoft.com:RD"/><xcalcf:feature name="microsoft.com:Single"/><xcalcf:feature name="microsoft.com:FV"/><xcalcf:feature name="microsoft.com:CNMTM"/><xcalcf:feature name="microsoft.com:LET_WF"/><xcalcf:feature name="microsoft.com:LAMBDA_WF"/><xcalcf:feature name="microsoft.com:ARRAYTEXT_WF"/></xcalcf:calcFeatures></ext><ext uri="{D14903EA-33C4-47F7-8F05-3474C54BE107}" xmlns:xlwcv="http://schemas.microsoft.com/office/spreadsheetml/2024/workbookCompatibilityVersion"><xlwcv:version setVersion="2"/></ext></extLst></workbook>
                """);
            Add(zip, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/><Relationship Id="rId7" Type="http://schemas.microsoft.com/office/2017/06/relationships/rdRichValueStructure" Target="richData/rdrichvaluestructure.xml"/><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId6" Type="http://schemas.microsoft.com/office/2017/06/relationships/rdRichValue" Target="richData/rdrichvalue.xml"/><Relationship Id="rId5" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/sheetMetadata" Target="metadata.xml"/><Relationship Id="rId4" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings" Target="sharedStrings.xml"/></Relationships>
                """);
            Add(zip, "xl/worksheets/sheet1.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="x14ac xr xr2 xr3" xmlns:x14ac="http://schemas.microsoft.com/office/spreadsheetml/2009/9/ac" xmlns:xr="http://schemas.microsoft.com/office/spreadsheetml/2014/revision" xmlns:xr2="http://schemas.microsoft.com/office/spreadsheetml/2015/revision2" xmlns:xr3="http://schemas.microsoft.com/office/spreadsheetml/2016/revision3" ><dimension ref="A1:E2"/><sheetViews><sheetView tabSelected="1" workbookViewId="0"/></sheetViews><sheetFormatPr defaultRowHeight="14.5" x14ac:dyDescent="0.35"/><sheetData><row r="1" spans="1:5" x14ac:dyDescent="0.35"><c r="A1" t="e" cm="1" vm="1"><f t="array" aca="1" ref="A1" ca="1">_xlfn.SEQUENCE(3)</f><v>#VALUE!</v></c><c r="C1" t="e" vm="2"><f>_xlfn.LAMBDA(_xlpm.x,_xlpm.x)</f><v>#VALUE!</v></c><c r="D1" t="e" cm="1" vm="3"><f t="array" ref="D1">_xlfn._xlws.FILTER(E1:E3,E1:E3&gt;5)</f><v>#VALUE!</v></c><c r="E1"><v>1</v></c></row><row r="2" spans="1:5" x14ac:dyDescent="0.35"><c r="A2" t="s"><v>0</v></c></row></sheetData><pageMargins left="0.7" right="0.7" top="0.75" bottom="0.75" header="0.3" footer="0.3"/></worksheet>
                """);
            Add(zip, "xl/styles.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="x14ac x16r2 xr" xmlns:x14ac="http://schemas.microsoft.com/office/spreadsheetml/2009/9/ac" xmlns:x16r2="http://schemas.microsoft.com/office/spreadsheetml/2015/02/main" xmlns:xr="http://schemas.microsoft.com/office/spreadsheetml/2014/revision"><fonts count="1" x14ac:knownFonts="1"><font><sz val="11"/><color theme="1"/><name val="Aptos Narrow"/><family val="2"/><scheme val="minor"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles><dxfs count="0"/><tableStyles count="0" defaultTableStyle="TableStyleMedium2" defaultPivotStyle="PivotStyleLight16"/><extLst><ext uri="{EB79DEF2-80B8-43e5-95BD-54CBDDF9020C}" xmlns:x14="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main"><x14:slicerStyles defaultSlicerStyle="SlicerStyleLight1"/></ext><ext uri="{9260A510-F301-46a8-8635-F512D64BE5F5}" xmlns:x15="http://schemas.microsoft.com/office/spreadsheetml/2010/11/main"><x15:timelineStyles defaultTimelineStyle="TimeSlicerStyleLight1"/></ext></extLst></styleSheet>
                """);
            Add(zip, "xl/sharedStrings.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="1" uniqueCount="1"><si><t>block</t></si></sst>
                """);
            Add(zip, "xl/metadata.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <metadata xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:xlrd="http://schemas.microsoft.com/office/spreadsheetml/2017/richdata" xmlns:xda="http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray"><metadataTypes count="2"><metadataType name="XLDAPR" minSupportedVersion="120000" copy="1" pasteAll="1" pasteValues="1" merge="1" splitFirst="1" rowColShift="1" clearFormats="1" clearComments="1" assign="1" coerce="1" cellMeta="1"/><metadataType name="XLRICHVALUE" minSupportedVersion="120000" copy="1" pasteAll="1" pasteValues="1" merge="1" splitFirst="1" rowColShift="1" clearFormats="1" clearComments="1" assign="1" coerce="1"/></metadataTypes><futureMetadata name="XLDAPR" count="1"><bk><extLst><ext uri="{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}"><xda:dynamicArrayProperties fDynamic="1" fCollapsed="0"/></ext></extLst></bk></futureMetadata><futureMetadata name="XLRICHVALUE" count="3"><bk><extLst><ext uri="{3e2802c4-a4d2-4d8b-9148-e3be6c30e623}"><xlrd:rvb i="0"/></ext></extLst></bk><bk><extLst><ext uri="{3e2802c4-a4d2-4d8b-9148-e3be6c30e623}"><xlrd:rvb i="1"/></ext></extLst></bk><bk><extLst><ext uri="{3e2802c4-a4d2-4d8b-9148-e3be6c30e623}"><xlrd:rvb i="2"/></ext></extLst></bk></futureMetadata><cellMetadata count="1"><bk><rc t="1" v="0"/></bk></cellMetadata><valueMetadata count="3"><bk><rc t="2" v="0"/></bk><bk><rc t="2" v="1"/></bk><bk><rc t="2" v="2"/></bk></valueMetadata></metadata>
                """);
            Add(zip, "xl/richData/rdrichvalue.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <rvData xmlns="http://schemas.microsoft.com/office/spreadsheetml/2017/richdata" count="3"><rv s="0"><v>0</v><v>8</v><v>2</v><v>1</v></rv><rv s="1"><v>13</v><v>24</v></rv><rv s="1"><v>13</v><v>3</v></rv></rvData>
                """);
            Add(zip, "xl/richData/rdrichvaluestructure.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <rvStructures xmlns="http://schemas.microsoft.com/office/spreadsheetml/2017/richdata" count="2"><s t="_error"><k n="colOffset" t="i"/><k n="errorType" t="i"/><k n="rwOffset" t="i"/><k n="subType" t="i"/></s><s t="_error"><k n="errorType" t="i"/><k n="subType" t="i"/></s></rvStructures>
                """);
        }

        stream.Position = 0;
        return stream;

        static void Add(ZipArchive zip, string path, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new System.Text.UTF8Encoding(false));
            writer.Write(content.Trim());
        }
    }

    private static int ErrorTypeOf(XElement cell, XElement metadata, List<XElement> richValues, List<XElement> structures)
    {
        var vm = int.Parse((string)cell.Attribute("vm")!, System.Globalization.CultureInfo.InvariantCulture);
        var rc = metadata.Element(Ns + "valueMetadata")!.Elements(Ns + "bk").ElementAt(vm - 1).Element(Ns + "rc")!;
        var type = metadata.Element(Ns + "metadataTypes")!.Elements(Ns + "metadataType").ElementAt((int)rc.Attribute("t")! - 1);
        ((string?)type.Attribute("name")).Should().Be("XLRICHVALUE");
        var future = metadata.Elements(Ns + "futureMetadata").Single(f => (string?)f.Attribute("name") == "XLRICHVALUE");
        var rvb = future.Elements(Ns + "bk").ElementAt((int)rc.Attribute("v")!).Descendants(Rd + "rvb").Single();
        var richValue = richValues[(int)rvb.Attribute("i")!];
        var structure = structures[(int)richValue.Attribute("s")!];
        ((string?)structure.Attribute("t")).Should().Be("_error");
        var key = structure.Elements(Rd + "k").Select(k => (string?)k.Attribute("n")).ToList().IndexOf("errorType");
        return int.Parse(richValue.Elements(Rd + "v").ElementAt(key).Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static MemoryStream Save(Workbook book)
    {
        var stream = new MemoryStream();
        new XlsxFileAdapter().Save(book, stream);
        stream.Position = 0;
        return stream;
    }

    private static XDocument Read(ZipArchive zip, string path)
    {
        using var stream = zip.GetEntry(path)!.Open();
        return XDocument.Load(stream);
    }
}
