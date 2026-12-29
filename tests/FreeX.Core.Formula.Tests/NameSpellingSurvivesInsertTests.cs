using FluentAssertions;
using FreeX.Core.Formula;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Checked in Excel: inserting a row above <c>=LET(x,SUM(A1:A6),x*2)</c> gives
/// <c>=LET(x,SUM(A1:A7),x*2)</c>, and a formula that uses a defined name or calls a LAMBDA name keeps
/// the name as it was spelled. FreeX upper-cased every name and parameter of a formula whose
/// references it adjusted (LET(X,...), SALES, DOUBLE(...)).
/// </summary>
public sealed class NameSpellingSurvivesInsertTests
{
    [Theory]
    [InlineData("LET(x,SUM(A1:A6),x*2)", "LET(x,SUM(A1:A7),x*2)")]
    [InlineData("SUM(Sales)+A5", "SUM(Sales)+A6")]
    [InlineData("Double(A5)", "Double(A6)")]
    [InlineData("sum(A5)", "SUM(A6)")]
    public void InsertRowAbove_KeepsHowNamesAreSpelled(string formula, string expected)
    {
        FormulaRewriter.Rewrite(formula, new InsertRowsOp("Sheet1", BeforeRow: 3, Count: 1), "Sheet1")
            .Should().Be(expected);
    }

    [Fact]
    public void RenamingANameToAnotherSpelling_UsesTheNewSpelling()
    {
        FormulaRewriter.Rewrite("SUM(sales)", new RenameDefinedNameOp("sales", "Sales"), "Sheet1")
            .Should().Be("SUM(Sales)");
    }
}
