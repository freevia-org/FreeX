using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel: the check box Excel drew over A1:C2 ("move but don't size with cells", its
/// default) keeps its size when a column is inserted at B, so both its anchors still end in column
/// C. FreeX widened it to D, and rewrote the VML anchor's offsets at 96 DPI (20 became 13) although
/// the file was saved at 150% scaling and the offsets had not changed.
/// </summary>
public sealed class FormControlKeepsItsSizeOnColumnInsertTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    [Fact]
    public void ColumnInsertedInsideTheCheckBox_KeepsItsSizeAndTheFilesVmlOffsets()
    {
        using var source = ExcelMadeFormControlResaveTests.CreateExcelMadePackage();
        var workbook = new XlsxFileAdapter().Load(source);
        var sheet = workbook.GetSheetAt(0);
        sheet.FormControls.Should().ContainSingle().Which.SizesWithCells.Should().BeFalse();

        new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
        XElement worksheet;
        using (var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open())
            worksheet = XDocument.Load(stream).Root!;
        string vml;
        using (var reader = new StreamReader(archive.GetEntry("xl/drawings/vmlDrawing1.vml")!.Open()))
            vml = reader.ReadToEnd();

        var to = worksheet.Descendants(Ns + "anchor").Single().Element(Ns + "to")!;
        to.Element(Xdr + "col")!.Value.Should().Be("2", "the check box still ends in column C");
        to.Element(Xdr + "colOff")!.Value.Should().Be("177800");

        var anchor = Regex.Match(vml, @"<x:Anchor>\s*([^<]*)</x:Anchor>").Groups[1].Value;
        anchor.Replace(" ", "").Should().Be("0,20,0,20,2,28,1,27", "nothing about the check box changed");
    }
}
