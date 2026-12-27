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
    [InlineData("MyFn(2)+1", "Better(2)+1")]
    [InlineData("myfn(MyFn(2))", "Better(Better(2))")]
    [InlineData("SUM(MyFn(A1),MyFn)", "SUM(Better(A1),Better)")]
    [InlineData("LET(MyFn,MyFn(2),MyFn)", "LET(MYFN,Better(2),MYFN)")]
    public void RenamesCallsToANamedLambda(string formula, string expected)
    {
        FormulaRewriter.Rewrite(formula, new RenameDefinedNameOp("MyFn", "Better"), "Sheet1")
            .Should().Be(expected);
    }

    [Theory]
    [InlineData("LET(MyFn,LAMBDA(x,x),MyFn(1))", "MyFn")]
    [InlineData("LAMBDA(MyFn,MyFn(1))", "MyFn")]
    [InlineData("SUM(1,2)", "Sum")]
    public void LeavesCallsBoundLocallyOrToABuiltInFunction(string formula, string oldName)
    {
        FormulaRewriter.Rewrite(formula, new RenameDefinedNameOp(oldName, "Better"), "Sheet1")
            .Should().BeNull();
    }

    [Fact]
    public void LambdaCallsHonorTheRenamedScope()
    {
        var local = new RenameDefinedNameOp("MyFn", "Better", ScopeSheetName: "Data");
        FormulaRewriter.Rewrite("MyFn(2)", local, "Data").Should().Be("Better(2)");
        FormulaRewriter.Rewrite("MyFn(2)", local, "Report").Should().BeNull();

        var shadowed = new RenameDefinedNameOp("MyFn", "Better", ShadowedSheetNames: ["Data"]);
        FormulaRewriter.Rewrite("MyFn(2)", shadowed, "Data").Should().BeNull();
        FormulaRewriter.Rewrite("MyFn(2)", shadowed, "Report").Should().Be("Better(2)");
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
