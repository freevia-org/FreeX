using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The spill operator (F1#) has no file syntax. Excel stores it as _xlfn.ANCHORARRAY(F1), and it
/// refuses to open a file whose formula has a bare '#'.
/// </summary>
public sealed class SpillReferenceSaveTests
{
    [Theory]
    [InlineData("SUM(F1#)", "SUM(_xlfn.ANCHORARRAY(F1))")]
    [InlineData("SUM($F$1#)", "SUM(_xlfn.ANCHORARRAY($F$1))")]
    [InlineData("SUM(Sheet2!F1#)", "SUM(_xlfn.ANCHORARRAY(Sheet2!F1))")]
    [InlineData("SUM('My Sheet'!F1#)", "SUM(_xlfn.ANCHORARRAY('My Sheet'!F1))")]
    [InlineData("SUM('It''s'!F1#)", "SUM(_xlfn.ANCHORARRAY('It''s'!F1))")]
    [InlineData("SUM(F1#:G9)", "SUM(_xlfn.ANCHORARRAY(F1):G9)")]
    [InlineData("IFERROR(A1,#N/A)&\"F1#\"", "IFERROR(A1,#N/A)&\"F1#\"")]
    [InlineData("SUM(Table1[[#Headers],[Qty]])", "SUM(Table1[[#Headers],[Qty]])")]
    [InlineData("ISREF(#REF!)", "ISREF(#REF!)")]
    public void SpillReferences_AreWrittenAsAnchorArray(string formula, string expected) =>
        XlsxFutureFunctionPrefixer.AddPrefixes(formula).Should().Be(expected);

    [Fact]
    public void SpillReference_SavesAsAnchorArray_AndReloadsAsSpillOperator()
    {
        var workbook = new Workbook("Spill");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 6), Cell.FromFormula("SEQUENCE(4)"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 7), Cell.FromFormula("SUM(F1#)"));

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var reader = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var ns = XNamespace.Get("http://schemas.openxmlformats.org/spreadsheetml/2006/main");
            var formula = XDocument.Load(reader).Descendants(ns + "c")
                .Single(c => (string?)c.Attribute("r") == "G1").Element(ns + "f")!.Value;
            formula.Should().Be("SUM(_xlfn.ANCHORARRAY(F1))");
        }

        stream.Position = 0;
        var loaded = new XlsxFileAdapter().Load(stream).GetSheet("Sheet1")!;
        loaded.GetCell(1, 7)!.FormulaText.Should().Be("SUM(F1#)");
    }
}
