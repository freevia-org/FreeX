using System.Globalization;
using FreeX.App.Presentation.FormulaBar;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.FormulaBar;

public sealed class RegionalFormulaPointEntryTests
{
    [Theory]
    [InlineData("en-US", ",")]
    [InlineData("de-DE", ";")]
    public void DisjointPointEntryUsesRegionalSeparatorAndCommitsAsInvariant(string cultureName, string separator)
    {
        using var culture = TestCultureScope.CurrentCulture(cultureName);
        var sheet = SheetId.New();
        var formulaCell = new CellAddress(sheet, 1, 1);
        var selected = new GridRange(new CellAddress(sheet, 2, 2), new CellAddress(sheet, 2, 2));
        Assert.True(FormulaRangeEntryPlanner.TryAppendDisjointRangeSelection(
            "=SUM(A2", 5, 2, selected, formulaCell, false, out var edit));
        Assert.Equal($"=SUM(A2{separator}B2", edit.TextEdit.Text);
        Assert.Equal(7 + separator.Length, edit.ReferenceStart);
        Assert.Equal("=SUM(A2,B2", FormulaTextCultureAdapter.ToInvariantFormulaText(edit.TextEdit.Text));
        Assert.True(FormulaRangeEntryPlanner.TryGetTrailingReferenceSpan(edit.TextEdit.Text, edit.TextEdit.Text.Length,
            out var start, out var length));
        Assert.Equal("B2", edit.TextEdit.Text.Substring(start, length));
    }

    [Theory]
    [InlineData("en-US", "=IF(A1,(B1+C1", "IF", "Value_if_true")]
    [InlineData("de-DE", "=IF(A1;((B1+C1", "IF", "Value_if_true")]
    [InlineData("en-US", "=IF(A1,(SUM(B1,", "SUM", "Number2")]
    [InlineData("en-US", "=IF(A1,(B1,C1),", "IF", "Value_if_false")]
    public void SignatureHelpRetainsEnclosingFunctionInsideGrouping(
        string cultureName, string text, string function, string expected)
    {
        var info = FormulaSignatureHelpPlanner.Resolve(text, text.Length, CultureInfo.GetCultureInfo(cultureName));
        Assert.NotNull(info);
        Assert.Equal(function, info.FunctionName);
        Assert.Equal(expected, Assert.Single(info.Arguments, argument => argument.IsCurrent).Name);
    }

    [Theory]
    [InlineData("en-US", "=IF(1.5,SUM(1,2),", "Value_if_false")]
    [InlineData("de-DE", "=IF(1,5;SUM(1;2);", "Value_if_false")]
    [InlineData("de-DE", "=IF(\"a;\"\"b\";'Sheet;Name'!A1;", "Value_if_false")]
    [InlineData("de-DE", "=IF({1\\2;3\\4};", "Value_if_true")]
    public void SignatureHelpCountsOnlyRegionalArgumentSeparators(string cultureName, string text, string expected)
    {
        var info = FormulaSignatureHelpPlanner.Resolve(text, text.Length, CultureInfo.GetCultureInfo(cultureName));
        Assert.NotNull(info);
        Assert.Equal(expected, Assert.Single(info.Arguments, argument => argument.IsCurrent).Name);
    }
}
