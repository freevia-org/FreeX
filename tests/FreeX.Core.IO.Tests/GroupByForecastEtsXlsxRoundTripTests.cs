using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// GROUPBY, PIVOTBY, PERCENTOF and the FORECAST.ETS family are "future functions" in OOXML: Excel only
/// recognises them in a saved file as _xlfn.NAME, and an eta-reduced function argument as _xleta.NAME.
/// Without those prefixes Excel shows #NAME? for the cell.
/// </summary>
public class GroupByForecastEtsXlsxRoundTripTests
{
    [Theory]
    [InlineData("GROUPBY(A1:A3,B1:B3,SUM)", "_xlfn.GROUPBY(A1:A3,B1:B3,_xleta.SUM)")]
    [InlineData("PIVOTBY(A1:A3,A1:A3,B1:B3,PERCENTOF)", "_xlfn.PIVOTBY(A1:A3,A1:A3,B1:B3,_xleta.PERCENTOF)")]
    [InlineData("GROUPBY(A1:A3,B1:B3,HSTACK(SUM,AVERAGE))", "_xlfn.GROUPBY(A1:A3,B1:B3,_xlfn.HSTACK(_xleta.SUM,_xleta.AVERAGE))")]
    [InlineData("BYROW(A1:B3,SUM)", "_xlfn.BYROW(A1:B3,_xleta.SUM)")]
    [InlineData("GROUPBY(A1:A3,B1:B3,LAMBDA(x,SUM(x)&\"SUM\"))", "_xlfn.GROUPBY(A1:A3,B1:B3,_xlfn.LAMBDA(_xlpm.x,SUM(_xlpm.x)&\"SUM\"))")]
    // Lambda parameters named like built-in functions (row, value, n) are not eta-reduced functions.
    [InlineData("BYROW(A1:B3,LAMBDA(row,SUM(row)))", "_xlfn.BYROW(A1:B3,_xlfn.LAMBDA(_xlpm.row,SUM(_xlpm.row)))")]
    [InlineData("MAP(A1:A3,LAMBDA(value,value*2))", "_xlfn.MAP(A1:A3,_xlfn.LAMBDA(_xlpm.value,_xlpm.value*2))")]
    [InlineData("REDUCE(0,A1:A3,LAMBDA(n,x,n+x))", "_xlfn.REDUCE(0,A1:A3,_xlfn.LAMBDA(_xlpm.n,_xlpm.x,_xlpm.n+_xlpm.x))")]
    [InlineData("FORECAST.ETS(4,B1:B3,A1:A3)", "_xlfn.FORECAST.ETS(4,B1:B3,A1:A3)")]
    [InlineData("FORECAST.ETS.CONFINT(4,B1:B3,A1:A3)", "_xlfn.FORECAST.ETS.CONFINT(4,B1:B3,A1:A3)")]
    [InlineData("FORECAST.ETS.SEASONALITY(B1:B3,A1:A3)", "_xlfn.FORECAST.ETS.SEASONALITY(B1:B3,A1:A3)")]
    [InlineData("FORECAST.ETS.STAT(B1:B3,A1:A3,1)", "_xlfn.FORECAST.ETS.STAT(B1:B3,A1:A3,1)")]
    public void Save_WritesFutureFunctionPrefixes_AndLoadReadsThemBack(string formula, string expectedStored)
    {
        var workbook = new Workbook("FutureFunctions");
        var sheet = workbook.AddSheet("S1");
        for (uint r = 1; r <= 3; r++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, r, 1), new NumberValue(r));
            sheet.SetCell(new CellAddress(sheet.Id, r, 2), new NumberValue(r * 10));
        }
        var target = new CellAddress(sheet.Id, 1, 5);
        sheet.SetFormula(target, formula);

        var adapter = new XlsxFileAdapter();
        var saved = new MemoryStream();
        adapter.Save(workbook, saved);

        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var xml = System.Xml.Linq.XDocument.Load(stream);
            System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            xml.Descendants(ns + "f").Single().Value.Should().Be(expectedStored);
        }

        saved.Position = 0;
        var loaded = adapter.Load(saved);
        var loadedSheet = loaded.GetSheetAt(0);
        loadedSheet.GetCell(new CellAddress(loadedSheet.Id, 1, 5))!.FormulaText.Should().Be(formula);
    }
}
