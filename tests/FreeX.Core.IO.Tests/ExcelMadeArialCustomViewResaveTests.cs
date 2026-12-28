using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An Excel-made workbook whose Normal style is Arial 10 and whose sheet has a custom view with
/// frozen panes. Re-saved in FreeX, Excel refused to open it at all (the custom view's frozen pane
/// had no topLeftCell), and every row became a custom 12.75pt height instead of Excel's natural
/// 12.5pt.
/// </summary>
public sealed class ExcelMadeArialCustomViewResaveTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private const string Guid = "{7D242C0B-5FF5-4F85-ABDC-94B7664DAF8C}";

    private const string Styles = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <fonts count="1"><font><sz val="10"/><name val="Arial"/><family val="2"/></font></fonts>
          <fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>
          <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
          <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
          <cellXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/></cellXfs>
          <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;

    private const string Sheet = $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <dimension ref="A1:B3"/>
          <sheetViews><sheetView tabSelected="1" workbookViewId="0"><pane xSplit="1" ySplit="1" topLeftCell="B2" activePane="bottomRight" state="frozen"/><selection pane="bottomRight" activeCell="B2" sqref="B2"/></sheetView></sheetViews>
          <sheetFormatPr defaultRowHeight="12.5"/>
          <sheetData>
            <row r="1"><c r="A1" t="inlineStr"><is><t>Name</t></is></c><c r="B1" t="inlineStr"><is><t>Score</t></is></c></row>
            <row r="2"><c r="A2" t="inlineStr"><is><t>ann</t></is></c><c r="B2"><v>40</v></c></row>
            <row r="3"><c r="A3" t="inlineStr"><is><t>bob</t></is></c><c r="B3"><v>53</v></c></row>
          </sheetData>
          <customSheetViews><customSheetView guid="{Guid}"><pane xSplit="1" ySplit="1" topLeftCell="B2" activePane="bottomRight" state="frozen"/><selection pane="bottomRight" activeCell="B2" sqref="B2"/><pageMargins left="0.7" right="0.7" top="0.75" bottom="0.75" header="0.3" footer="0.3"/></customSheetView></customSheetViews>
          <pageMargins left="0.7" right="0.7" top="0.75" bottom="0.75" header="0.3" footer="0.3"/>
        </worksheet>
        """;

    private const string WorkbookXml = $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
          <bookViews><workbookView/></bookViews>
          <sheets><sheet name="Data" sheetId="1" r:id="rId1"/></sheets>
          <customWorkbookViews><customWorkbookView name="Plain" guid="{Guid}" maximized="1" windowWidth="2582" windowHeight="1550" activeSheetId="1"/></customWorkbookViews>
        </workbook>
        """;

    [Fact]
    public void CustomViewFrozenPane_NamesTheFirstScrollingCell()
    {
        using var saved = LoadEditAndSave();

        var pane = Worksheet(saved).Element(Ns + "customSheetViews")!.Element(Ns + "customSheetView")!.Element(Ns + "pane")!;
        ((string?)pane.Attribute("state")).Should().Be("frozen");
        ((string?)pane.Attribute("topLeftCell")).Should().Be("B2", "Excel will not open a workbook whose custom view freezes panes without it");
    }

    [Fact]
    public void NaturalDefaultRowHeight_ForAnArialNormalStyle_StaysExcels()
    {
        using var saved = LoadEditAndSave();

        var sheetFormat = Worksheet(saved).Element(Ns + "sheetFormatPr")!;
        ((string?)sheetFormat.Attribute("defaultRowHeight")).Should().Be("12.5");
        sheetFormat.Attribute("customHeight").Should().BeNull("the rows keep Excel's natural height for the font");
    }

    [Fact]
    public void DefaultRowHeight_ChangedInFreeX_IsWrittenAsCustom()
    {
        using var saved = LoadEditAndSave(sheet => sheet.DefaultRowHeight = 30);

        var sheetFormat = Worksheet(saved).Element(Ns + "sheetFormatPr")!;
        ((string?)sheetFormat.Attribute("defaultRowHeight")).Should().Be("22.5");
        ((string?)sheetFormat.Attribute("customHeight")).Should().Be("1");
    }

    private static MemoryStream LoadEditAndSave(Action<Sheet>? edit = null)
    {
        var adapter = new XlsxFileAdapter();
        using var source = CreatePackage();
        var workbook = adapter.Load(source);
        var sheet = workbook.GetSheetAt(0);
        sheet.SetCell(new CellAddress(sheet.Id, 50, 26), new TextValue("edited"));
        edit?.Invoke(sheet);

        var saved = new MemoryStream();
        adapter.Save(workbook, saved);
        saved.Position = 0;
        return saved;
    }

    private static XElement Worksheet(MemoryStream package)
    {
        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(stream).Root!;
    }

    private static MemoryStream CreatePackage()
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
}
