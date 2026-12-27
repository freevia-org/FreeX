using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Workbooks holding LET and LAMBDA formulas save as Excel writes them, with every parameter stored
/// as _xlpm.name (Excel refuses to open the file otherwise), and reload with the formula unchanged.
/// </summary>
public sealed class LambdaFormulaSaveTests
{
    [Theory]
    [InlineData("LET(q,B2,p,C2,q*p+1)", "_xlfn.LET(_xlpm.q,B2,_xlpm.p,C2,_xlpm.q*_xlpm.p+1)")]
    [InlineData("LAMBDA(x,y,x*y)(B3,C3)", "_xlfn.LAMBDA(_xlpm.x,_xlpm.y,_xlpm.x*_xlpm.y)(B3,C3)")]
    [InlineData("MAP(B2:B4,LAMBDA(v,v*2))", "_xlfn.MAP(B2:B4,_xlfn.LAMBDA(_xlpm.v,_xlpm.v*2))")]
    [InlineData("REDUCE(0,B2:B4,LAMBDA(a,b,a+b))", "_xlfn.REDUCE(0,B2:B4,_xlfn.LAMBDA(_xlpm.a,_xlpm.b,_xlpm.a+_xlpm.b))")]
    [InlineData("BYROW(B2:C4,LAMBDA(rw,SUM(rw)))", "_xlfn.BYROW(B2:C4,_xlfn.LAMBDA(_xlpm.rw,SUM(_xlpm.rw)))")]
    [InlineData("LET(x,1,y,x+B2,LET(x,5,x+y))", "_xlfn.LET(_xlpm.x,1,_xlpm.y,_xlpm.x+B2,_xlfn.LET(_xlpm.x,5,_xlpm.x+_xlpm.y))")]
    [InlineData("LET(a,\"a\",Sheet1!B2&a)", "_xlfn.LET(_xlpm.a,\"a\",Sheet1!B2&_xlpm.a)")]
    public void FormulaSaves_AsExcelWritesIt_AndReloads(string formula, string expectedXml)
    {
        var workbook = new Workbook("Lambda");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(10));
        }
        sheet.SetCell(new CellAddress(sheet.Id, 1, 6), Cell.FromFormula(formula));

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        SheetFormula(stream).Should().Be(expectedXml);
        stream.Position = 0;
        var loaded = new XlsxFileAdapter().Load(stream).GetSheet("Sheet1")!;
        loaded.GetCell(1, 6)!.FormulaText.Should().Be(formula);
    }

    private static string SheetFormula(MemoryStream stream)
    {
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        using var reader = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var ns = XNamespace.Get("http://schemas.openxmlformats.org/spreadsheetml/2006/main");
        return XDocument.Load(reader).Descendants(ns + "f").Single().Value;
    }
}
