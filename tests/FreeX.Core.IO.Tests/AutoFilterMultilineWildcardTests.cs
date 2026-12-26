using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class AutoFilterMultilineWildcardTests
{
    [Theory]
    [InlineData("a?b", "a\nb", true)]
    [InlineData("a*b", "a\r\nmore\nb", true)]
    [InlineData("a~?b", "a?b", true)]
    [InlineData("a~*b", "a*b", true)]
    [InlineData("a", "a\n", false)]
    [InlineData("a?", "a\nb", false)]
    public void ImportedCustomFilter_MatchesLikeInteractiveReapply(string pattern, string value, bool expected)
    {
        var filters = new WorksheetAutoFilterColumnModel(0, [])
        {
            CustomFilters = [new WorksheetAutoFilterCustomFilterModel(null, pattern)]
        };
        Assert.True(XlsxWorksheetAutoFilterCustomFilterMatcher.TryCreate(filters, out var matcher));
        var reconstructed = CustomFilterModelReconstructor.Reconstruct(filters.CustomFilters, useAnd: false);
        Assert.NotNull(reconstructed);

        var cell = new TextValue(value);
        Assert.Equal(expected, matcher!(cell));
        Assert.Equal(expected, reconstructed.Matches(cell));
    }

    [Fact]
    public void MaterializingCustomFilter_KeepsMatchingMultilineRowsVisible()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Text"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("a\nb"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("acb"));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("ab"));
        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:A4", null);
        sheet.AutoFilter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, [])
        {
            CustomFilters = [new WorksheetAutoFilterCustomFilterModel(null, "a?b")]
        });

        XlsxWorksheetAutoFilterMaterializer.MaterializeFilters(sheet);

        Assert.Equal([4u], sheet.FilterHiddenRows.OrderBy(row => row).ToArray());
    }
}
