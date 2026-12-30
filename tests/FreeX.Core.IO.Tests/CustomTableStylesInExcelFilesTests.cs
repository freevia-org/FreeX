using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Custom table styles as Excel writes them. Checked in Excel over COM on a style with a red
/// header row, a bold total row and a two-row green stripe, on a table A1:B4:
/// <list type="bullet">
/// <item>An .xlsb save wrote an empty table style list, so the style was gone and the table drawn
/// plain. The records Excel writes (BrtBeginTableStyle 0x01FE, BrtTableStyleElement 0x0200,
/// BrtEndTableStyle 0x01FF) are now read and written; FreeX's .xlsb opens in Excel with the
/// style and the same colours.</item>
/// <item>Both of a style's flags default to true, and Excel leaves them out when they are, so a
/// style made in Excel was skipped as pivot-only and its tables were drawn in FreeX's default gray,
/// in the grid and in an .xls save. A style with table="0" (as TableStyles.Add makes it) still
/// draws a table that names it in Excel, so it is loaded too.</item>
/// </list>
/// </summary>
public sealed class CustomTableStylesInExcelFilesTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static XDocument Styles(string tableStyleAttributes) => XDocument.Parse(
        $"""
         <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
           <dxfs count="2">
             <dxf><fill><patternFill><bgColor rgb="FF00FF00"/></patternFill></fill></dxf>
             <dxf><fill><patternFill><bgColor rgb="FFFF0000"/></patternFill></fill></dxf>
           </dxfs>
           <tableStyles count="1" defaultTableStyle="TableStyleMedium2" defaultPivotStyle="PivotStyleLight16">
             <tableStyle name="MyStyle"{tableStyleAttributes} count="2">
               <tableStyleElement type="headerRow" dxfId="1"/>
               <tableStyleElement type="firstRowStripe" size="2" dxfId="0"/>
             </tableStyle>
           </tableStyles>
         </styleSheet>
         """);

    [Theory]
    [InlineData("")]
    [InlineData(" table=\"1\"")]
    [InlineData(" pivot=\"0\" table=\"0\"")]
    public void AStyleMadeInExcel_IsLoaded(string attributes)
    {
        var styles = XlsxStructuredTableStyleMetadataReader.Load(Styles(attributes), WorkbookTheme.Office, new WorkbookIndexedColorPalette());

        var style = styles.Should().ContainSingle().Subject;
        style.Name.Should().Be("MyStyle");
        style.AppliesToTables.Should().Be(!attributes.Contains("table=\"0\"", StringComparison.Ordinal));
        style.Elements.Single(element => element.Type == "headerRow").Format!.FillColor.Should().Be(new CellColor(0xFF, 0, 0));
    }

    [Fact]
    public void APivotOnlyStyle_IsLeftToThePivotTableStyles()
    {
        var styles = Styles(" table=\"0\"");

        XlsxStructuredTableStyleMetadataReader.Load(styles, WorkbookTheme.Office, new WorkbookIndexedColorPalette()).Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" pivot=\"0\" table=\"0\"")]
    public void AnXlsbStylesPart_KeepsCustomTableStyles(string attributes)
    {
        var source = Styles(attributes);

        var bytes = new XlsbStylesWriter(source).Write();
        var read = new XlsbStylesReader().Read(bytes);

        var tableStyles = read.Root!.Element(Main + "tableStyles")!;
        tableStyles.Attribute("count")!.Value.Should().Be("1");
        var style = tableStyles.Element(Main + "tableStyle")!;
        style.Attribute("name")!.Value.Should().Be("MyStyle");
        style.Attribute("pivot")?.Value.Should().Be(attributes.Length == 0 ? null : "0");
        style.Attribute("table")?.Value.Should().Be(attributes.Length == 0 ? null : "0");
        style.Elements(Main + "tableStyleElement")
            .Select(element => $"{element.Attribute("type")!.Value}/{element.Attribute("size")?.Value}/{element.Attribute("dxfId")!.Value}")
            .Should().Equal("headerRow//1", "firstRowStripe/2/0");
    }

    [Fact]
    public void ATableInACustomStyle_IsDrawnInIt_AfterAnXlsbRoundTrip()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("h1"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("h2"));
        for (var row = 2u; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
        }

        workbook.StructuredTableStyles.AddRange(
            XlsxStructuredTableStyleMetadataReader.Load(Styles(""), WorkbookTheme.Office, new WorkbookIndexedColorPalette()));
        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Table1",
            DisplayName = "Table1",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
            StyleName = "MyStyle",
            ShowRowStripes = true,
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "h1"));
        table.Columns.Add(new StructuredTableColumnModel(2, "h2"));
        sheet.StructuredTables.Add(table);

        var stream = new MemoryStream();
        new XlsbFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        var reloaded = new XlsbFileAdapter().Load(stream);

        reloaded.StructuredTableStyles.Should().ContainSingle(style => style.Name == "MyStyle");
        var reloadedSheet = reloaded.Sheets[0];
        reloaded.GetStyle(reloadedSheet.GetCell(1, 1)!.StyleId).FillColor.Should().Be(new CellColor(0xFF, 0, 0));
        reloaded.GetStyle(reloadedSheet.GetCell(3, 1)!.StyleId).FillColor.Should().Be(new CellColor(0, 0xFF, 0));
        reloaded.GetStyle(reloadedSheet.GetCell(4, 1)!.StyleId).FillColor.Should().BeNull();
    }
}
