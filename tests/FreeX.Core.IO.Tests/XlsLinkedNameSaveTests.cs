using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Saving as .xls a formula that uses a name in a linked workbook ([1]!Total) failed with a
/// NullReferenceException from NPOI's formula parser, so the whole save failed. The formula is
/// now kept as its value, with the warning other formulas .xls cannot hold get.
/// </summary>
public sealed class XlsLinkedNameSaveTests
{
    [Theory]
    [InlineData("[1]!Total")]
    [InlineData("[1]!Total*2")]
    public void AFormulaUsingANameInALinkedWorkbook_IsSavedAsItsValue(string formula)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Main");
        var link = new ExternalLinkModel { PackagePart = "xl/externalLinks/externalLink1.xml", TargetUri = @"C:\Data\Src.xlsx", TargetMode = "External" };
        link.SheetNames.Add("Data");
        workbook.ExternalLinks.Add(link);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = formula, Value = new NumberValue(50) });
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new Cell { FormulaText = "[1]Data!$A$1", Value = new NumberValue(42) });

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);

        result.Warnings.Should().NotBeEmpty();
        var loaded = new LegacyXlsFileAdapter().Load(new MemoryStream(stream.ToArray()));
        loaded.Sheets[0].GetValue(1, 1).Should().Be(new NumberValue(50));
        loaded.Sheets[0].GetValue(2, 1).Should().Be(new NumberValue(42));
    }
}
