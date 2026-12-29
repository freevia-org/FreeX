using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel: the @ operator is not written into the file. Excel stores it as
/// <c>_xlfn.SINGLE(...)</c> (or drops it where the old implicit intersection already applies),
/// and shows a stored SINGLE as @ when it opens the file. FreeX wrote the @ as typed, and showed
/// an Excel-saved formula as <c>SUM(SINGLE(B3:B4))</c> instead of <c>SUM(@B3:B4)</c>.
/// </summary>
public sealed class ImplicitIntersectionSaveTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("@B3:B4*2", "_xlfn.SINGLE(B3:B4)*2")]
    [InlineData("SUM(@B3:B4)", "SUM(_xlfn.SINGLE(B3:B4))")]
    [InlineData("@INDEX(B3:B4,1)", "_xlfn.SINGLE(INDEX(B3:B4,1))")]
    [InlineData("SUM(@INDEX(B3:B4,0))", "SUM(_xlfn.SINGLE(INDEX(B3:B4,0)))")]
    [InlineData("IF(@B3:B4>1,1,0)", "IF(_xlfn.SINGLE(B3:B4)>1,1,0)")]
    [InlineData("@Sheet1!B3:B4+@C1", "_xlfn.SINGLE(Sheet1!B3:B4)+_xlfn.SINGLE(C1)")]
    [InlineData("\"@B3\"&@B3:B4", "\"@B3\"&_xlfn.SINGLE(B3:B4)")]
    public void AtFormula_IsStoredAsExcelDoes_AndReadsBackWithTheAt(string typed, string stored)
    {
        var workbook = new Workbook("at");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetFormula(new CellAddress(sheet.Id, 5, 4), typed);

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var formula = XDocument.Load(stream).Descendants(Ns + "f").Single();
            formula.Value.Should().Be(stored);
            ((string?)formula.Attribute("t")).Should().BeNull("Excel saves these as ordinary formulas");
        }

        saved.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(saved).GetSheetAt(0);
        reloaded.GetCell(new CellAddress(reloaded.Id, 5, 4))!.FormulaText.Should().Be(typed);
    }

    [Theory]
    [InlineData("SINGLE(1+2)")]
    [InlineData("SINGLE(B3:B4)*SEQUENCE(2)")]
    public void StoredSingle_ShowsAsAtOnlyAroundOneReferenceOrCall(string loaded)
    {
        var shown = XlsxFutureFunctionPrefixer.ShowImplicitIntersections(loaded);
        shown.Should().Be(loaded.StartsWith("SINGLE(1", StringComparison.Ordinal) ? loaded : "@B3:B4*SEQUENCE(2)");
    }

    [Fact]
    public void AtBeforeAUserFunction_IsDropped_AsExcelSavesIt()
    {
        XlsxFutureFunctionPrefixer.StoreImplicitIntersections("@Double(21)+1").Should().Be("Double(21)+1");
    }
}
