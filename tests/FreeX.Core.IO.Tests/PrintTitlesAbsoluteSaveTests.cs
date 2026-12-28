using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>Print titles are saved as absolute references, as Excel writes them.</summary>
public sealed class PrintTitlesAbsoluteSaveTests
{
    [Theory]
    [InlineData("Data!A:A,Data!1:1", "Data!$A:$A,Data!$1:$1")]
    [InlineData("'My Sheet'!$2:$3", "'My Sheet'!$2:$3")]
    [InlineData("'It''s'!B:C", "'It''s'!$B:$C")]
    public void MakeAbsolute(string input, string expected) =>
        XlsxPrintTitlesAbsoluteWriter.MakeAbsolute(input).Should().Be(expected);

    [Fact]
    public void SavedPrintTitles_AreAbsolute()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("x"));
        sheet.PrintTitleRows = new WorksheetRepeatRange(1, 1);
        sheet.PrintTitleColumns = new WorksheetRepeatRange(1, 1);

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        using var entry = archive.GetEntry("xl/workbook.xml")!.Open();
        var text = XDocument.Load(entry).Descendants().Single(e => e.Name.LocalName == "definedName" &&
            e.Attribute("name")!.Value == "_xlnm.Print_Titles").Value;
        text.Should().Be("Data!$A:$A,Data!$1:$1");
    }
}

