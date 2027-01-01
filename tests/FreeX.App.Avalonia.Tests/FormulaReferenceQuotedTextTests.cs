using FreeX.App.Presentation.FormulaBar;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class FormulaReferenceQuotedTextTests
{
    [Theory]
    [InlineData("=IF(A1,\"B2", "B2", false)]
    [InlineData("=SUM(\"A:C", "A:C", false)]
    [InlineData("=SUM(\"1:3", "1:3", false)]
    [InlineData("=\"text \"\"B2", "B2", false)]
    [InlineData("=IF(R1C1,\"R2C2", "R2C2", true)]
    public void F4DoesNotCycleReferencesInsideUnfinishedText(string formula, string reference, bool r1c1)
    {
        var caret = formula.LastIndexOf(reference, StringComparison.Ordinal) + reference.Length;
        var anchor = new CellAddress(SheetId.New(), 3, 3);
        Assert.False(ExcelTextEditorPlanner.TryCycleFormulaReference(formula, caret, anchor, r1c1, out var edit));
        Assert.Equal(formula, edit.Text);
    }

    [Fact]
    public void F4StillCyclesReferencesAfterClosedText()
    {
        const string formula = "=\"text \"\"quoted\"\"\"&B2";
        Assert.True(ExcelTextEditorPlanner.TryCycleFormulaReference(
            formula, formula.Length, null, false, out var edit));
        Assert.Equal("=\"text \"\"quoted\"\"\"&$B$2", edit.Text);
    }
}
