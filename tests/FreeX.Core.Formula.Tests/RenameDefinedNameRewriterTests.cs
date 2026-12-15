using FluentAssertions;
using FreeX.Core.Formula;

namespace FreeX.Core.Formula.Tests;

public sealed class RenameDefinedNameRewriterTests
{
    [Fact]
    public void RewritesBareAndSheetQualifiedReferencesButNotTextLiterals()
    {
        var op = new RenameDefinedNameOp("Revenue", "GrossSales");

        FormulaRewriter.Rewrite("SUM(Revenue,Data!Revenue,\"Revenue\")", op, "Report")
            .Should().Be("SUM(GrossSales,Data!GrossSales,\"Revenue\")");
    }

    [Fact]
    public void SheetScopedRenameTouchesOnlyReferencesResolvingToThatSheet()
    {
        var op = new RenameDefinedNameOp("Revenue", "GrossSales", ScopeSheetName: "Data");

        FormulaRewriter.Rewrite("Revenue+Data!Revenue+Report!Revenue", op, "Data")
            .Should().Be("GrossSales+Data!GrossSales+Report!REVENUE");
        FormulaRewriter.Rewrite("Revenue", op, "Report").Should().BeNull();
    }

    [Fact]
    public void WorkbookRenameLeavesReferencesShadowedByLocalDefinitionsUntouched()
    {
        var op = new RenameDefinedNameOp("Revenue", "GrossSales", ShadowedSheetNames: ["Data"]);

        FormulaRewriter.Rewrite("Revenue+Data!Revenue+Report!Revenue", op, "Report")
            .Should().Be("GrossSales+Data!REVENUE+Report!GrossSales");
    }

    [Theory]
    [InlineData("LET(Revenue,1,Revenue+Tax)", "LET(REVENUE,1,REVENUE+Rate)")]
    [InlineData("LAMBDA(Revenue,Revenue+Tax)", "LAMBDA(REVENUE,REVENUE+Rate)")]
    public void DoesNotRenameLetOrLambdaBoundNames(string formula, string expected)
    {
        FormulaRewriter.Rewrite(formula, new RenameDefinedNameOp("Tax", "Rate"), "Sheet1")
            .Should().Be(expected);
    }
}
