using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A workbook whose default format is Arial 10, with columns B and XFD (the last one) bold and row 3
/// hidden at a custom height. Checked in Excel on FreeX's saved file: Normal is Arial 10, not bold;
/// B and XFD are bold in every row, the hidden one too; the other cells are Arial 10.
/// </summary>
public sealed class DefaultFormatWithLastColumnFormattedTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void AFormattedLastColumn_KeepsTheDefaultFormatAsFormatZero_AndAddsNoCellsToAHiddenRow()
    {
        var workbook = new Workbook("Arial", new CellStyle { FontName = "Arial", FontSize = 10 });
        var sheet = workbook.AddSheet("Sheet1");
        var bold = workbook.RegisterStyle(new CellStyle { FontName = "Arial", FontSize = 10, Bold = true });
        sheet.ColumnStyles[2] = bold;
        sheet.ColumnStyles[16384] = bold;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(3));
        sheet.RowHeights[3] = 30;
        sheet.HiddenRows.Add(3);

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            XDocument Part(string path)
            {
                using var stream = archive.GetEntry(path)!.Open();
                return XDocument.Load(stream);
            }

            // Format 0 is the workbook's default, Arial 10 and not bold.
            var styles = Part("xl/styles.xml");
            var fontId = int.Parse(styles.Descendants(Main + "cellXfs").Single().Elements(Main + "xf").First().Attribute("fontId")!.Value);
            var font = styles.Descendants(Main + "fonts").Single().Elements(Main + "font").ElementAt(fontId);
            font.Element(Main + "name")!.Attribute("val")!.Value.Should().Be("Arial");
            font.Element(Main + "b").Should().BeNull();

            // Columns B and XFD keep their bold format; row 3 holds only A3, as Excel writes it.
            var worksheet = Part("xl/worksheets/sheet1.xml");
            worksheet.Descendants(Main + "col").Select(col => col.Attribute("min")!.Value).Should().BeEquivalentTo(["2", "16384"]);
            worksheet.Descendants(Main + "row").Single(row => row.Attribute("r")!.Value == "3")
                .Elements(Main + "c").Select(cell => cell.Attribute("r")!.Value).Should().Equal("A3");
        }

        saved.Position = 0;
        var reopened = new XlsxFileAdapter().Load(saved);
        var reopenedSheet = reopened.GetSheetAt(0);
        Font(reopened, reopenedSheet, 1, 1).Should().Be(("Arial", 10, false));
        Font(reopened, reopenedSheet, 3, 2).Should().Be(("Arial", 10, true));
        Font(reopened, reopenedSheet, 3, 16384).Should().Be(("Arial", 10, true));
        Font(reopened, reopenedSheet, 5, 3).Should().Be(("Arial", 10, false));
        reopenedSheet.HiddenRows.Should().Contain(3u);
        reopenedSheet.RowHeights[3].Should().BeApproximately(30, 0.5);
    }

    private static (string Name, double Size, bool Bold) Font(Workbook workbook, Sheet sheet, uint row, uint col)
    {
        var style = workbook.GetStyle(sheet.GetEffectiveStyleId(row, col));
        return (style.FontName, style.FontSize, style.Bold);
    }
}
