using FreeX.App.Presentation;
using FreeX.App.Presentation.FormulaBar;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class FormulaFunctionReferenceTests
{
    [Fact]
    public void FunctionNamesThatResembleAddressesAreNotReferences()
    {
        const string formula = "=LOG10(A1)+LOG10(B2)";
        var highlights = FormulaReferenceHighlightPlanner.GetHighlights(formula, SheetId.New(), null);
        Assert.Equal(new[] { "A1", "B2" }, highlights.Select(item => item.Text));
        Assert.False(ExcelTextEditorPlanner.TryCycleFormulaReference(
            formula, "=LOG10".Length, null, false, out var functionEdit));
        Assert.Equal(formula, functionEdit.Text);
        Assert.True(ExcelTextEditorPlanner.TryCycleFormulaReference(
            formula, formula.IndexOf("B2", StringComparison.Ordinal) + 2, null, false, out var cellEdit));
        Assert.Equal("=LOG10(A1)+LOG10($B$2)", cellEdit.Text);
    }

    [Fact]
    public void QualifiedAddressNamedLikeAFunctionStillCycles()
    {
        const string formula = "=Sheet1!LOG10";
        Assert.True(ExcelTextEditorPlanner.TryCycleFormulaReference(
            formula, formula.Length, null, false, out var edit));
        Assert.Equal("=Sheet1!$LOG$10", edit.Text);
    }
}
