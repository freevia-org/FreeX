using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxStyledCustomColumnWidthTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("0", "1.71")]
    [InlineData("4", "1.71")]
    [InlineData("0", "8.43")]
    [InlineData("4", "8.71")]
    [InlineData("4", "12.75")]
    public void Read_ExplicitCustomWidthIsIndependentOfColumnStyle(string style, string width)
    {
        var layout = Read(style, width, "1");
        var expected = ExcelColumnWidthConverter.FileWidthToColumnWidth(double.Parse(width, System.Globalization.CultureInfo.InvariantCulture));
        layout.ColumnWidths[2].Should().BeApproximately(expected, 1e-8);
        layout.ColumnWidths[3].Should().BeApproximately(expected, 1e-8);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    public void Read_StyleWithoutCustomWidthDoesNotCreateManualWidth(string? customWidth)
    {
        Read("4", "8.43", customWidth).ColumnWidths.Should().BeEmpty();
    }

    private static XlsxWorksheetRowColumnLayout Read(string style, string width, string? customWidth)
    {
        var col = new XElement(Ns + "col", new XAttribute("min", "2"), new XAttribute("max", "3"),
            new XAttribute("style", style), new XAttribute("width", width));
        if (customWidth is not null)
            col.Add(new XAttribute("customWidth", customWidth));
        var sheet = new XDocument(new XElement(Ns + "worksheet", new XElement(Ns + "cols", col), new XElement(Ns + "sheetData")));
        return XlsxWorksheetRowColumnLayoutReader.ReadSheetDataLayout(sheet, Ns).RowColumnLayout;
    }
}
