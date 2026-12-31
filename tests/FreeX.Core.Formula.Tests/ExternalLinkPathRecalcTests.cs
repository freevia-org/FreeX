using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;
using Xunit;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// A link to a workbook named by its path, as .xls keeps it ('[E:\Data\Src Book.xlsx]Data'!A1, or
/// a path relative to the workbook's folder), evaluates from the link's cached values like the
/// numbered .xlsx form. The drive letter's colon was taken for a 3-D sheet span, so the link and
/// everything using it became #VALUE! after a recalculation, and a range of a link not found in
/// the workbook's links became #REF! instead of keeping the value Excel saved.
/// </summary>
public sealed class ExternalLinkPathRecalcTests
{
    [Theory]
    [InlineData(@"E:\Data\Src Book.xlsx", @"'[E:\Data\Src Book.xlsx]Data'")]
    [InlineData(@"E:\Data\Src Book.xlsx", @"'E:\Data\[Src Book.xlsx]Data'")]
    [InlineData(@"\\server\share\Src Book.xlsx", @"'[\\server\share\Src Book.xlsx]Data'")]
    [InlineData(@"lsrc\Src Book.xlsx", @"'[lsrc\Src Book.xlsx]Data'")]
    [InlineData("https://example.com/f/Src%20Book.xlsx", "'[https://example.com/f/Src%20Book.xlsx]Data'")]
    public void ALinkNamedByItsPath_EvaluatesFromTheLinkCache(string target, string qualifier)
    {
        var (workbook, sheet) = Build(target);
        Set(sheet, 1, $"={qualifier}!$A$1", 0);
        Set(sheet, 2, "=A1*2", 0);
        Set(sheet, 3, $"=SUM({qualifier}!$A$1:$A$2)", 0);
        Set(sheet, 4, $"={qualifier}!$A$2+1", 0);

        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

        Values(sheet).Should().Equal(42d, 84d, 50d, 9d);
    }

    [Theory]
    [InlineData(@"'[E:\Data\Src Book.xlsx]Data'")]
    [InlineData(@"'[lsrc\Src Book.xlsx]Data'")]
    public void ALinkTheWorkbookHasNoCacheFor_KeepsItsLastValue(string qualifier)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Local");
        Set(sheet, 1, $"={qualifier}!$A$1", 42);
        Set(sheet, 2, "=A1*2", 84);
        Set(sheet, 3, $"=SUM({qualifier}!$A$1:$A$2)", 50);
        Set(sheet, 4, $"={qualifier}!$A$2+1", 9);

        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

        Values(sheet).Should().Equal(42d, 84d, 50d, 9d);
    }

    [Fact]
    public void TwoBooksWithOneFileName_NeverLendEachOtherTheirValues()
    {
        var (workbook, sheet) = Build(@"C:\A\Book.xlsx");
        var other = new ExternalLinkModel { PackagePart = "xl/externalLinks/externalLink2.xml", TargetUri = @"C:\B\Book.xlsx", TargetMode = "External" };
        other.SheetNames.Add("Data");
        var cache = new ExternalCachedSheetModel { SheetId = 0 };
        cache.Values[(1, 1)] = new NumberValue(1000);
        other.CachedSheetData.Add(cache);
        workbook.ExternalLinks.Add(other);
        Set(sheet, 1, @"='[C:\A\Book.xlsx]Data'!$A$1", 0);
        Set(sheet, 2, @"='[C:\B\Book.xlsx]Data'!$A$1", 0);
        Set(sheet, 3, @"='[C:\C\Book.xlsx]Data'!$A$1", 7);
        Set(sheet, 4, "='[Book.xlsx]Data'!$A$1", 7);

        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

        Values(sheet).Should().Equal(42d, 1000d, 7d, 7d);
    }

    private static (Workbook Workbook, Sheet Sheet) Build(string target)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Local");
        var link = new ExternalLinkModel { PackagePart = "xl/externalLinks/externalLink1.xml", TargetUri = target, TargetMode = "External" };
        link.SheetNames.Add("Data");
        var cache = new ExternalCachedSheetModel { SheetId = 0 };
        cache.Values[(1, 1)] = new NumberValue(42);
        cache.Values[(2, 1)] = new NumberValue(8);
        link.CachedSheetData.Add(cache);
        workbook.ExternalLinks.Add(link);
        return (workbook, sheet);
    }

    private static void Set(Sheet sheet, uint row, string formula, double value) =>
        sheet.SetCell(new CellAddress(sheet.Id, row, 1), new Cell { FormulaText = formula.TrimStart('='), Value = new NumberValue(value) });

    private static double[] Values(Sheet sheet) =>
        Enumerable.Range(1, 4)
            .Select(row => sheet.GetValue((uint)row, 1) is NumberValue number ? number.Value : double.NaN)
            .ToArray();
}
