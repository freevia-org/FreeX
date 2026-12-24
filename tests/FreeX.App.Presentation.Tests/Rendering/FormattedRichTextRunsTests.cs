using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Rendering;

public sealed class FormattedRichTextRunsTests
{
    [Theory]
    [InlineData("0;[Red]-0;0;\"ID: \"@", "ID: AB")]
    [InlineData("@\" kg\"", "AB kg")]
    [InlineData("\"@ \"@\" / \"@", "@ AB / AB")]
    [InlineData("0;0;0;\\@@", "@AB")]
    public void TextPlaceholdersPreserveCharacterStylesAndLiterals(string format, string display)
    {
        var runs = new[] { Run("A", true), Run("B", false) };
        var result = FormattedRichTextRuns.Resolve(display, format, runs)!;
        Assert.Equal(display, string.Concat(result.Select(run => run.Text)));
        Assert.Contains(result, run => run.Text == "A" && run.Bold);
        Assert.Contains(result, run => run.Text == "B" && !run.Bold);
    }

    [Fact]
    public void HiddenOrUnrelatedDisplayFallsBackToPlainText()
    {
        var runs = new[] { Run("AB", true) };
        Assert.Null(FormattedRichTextRuns.Resolve("", "0;0;0;", runs));
        Assert.Null(FormattedRichTextRuns.Resolve("other", "General", runs));
        Assert.Same(runs, FormattedRichTextRuns.Resolve("AB", "General", runs));
    }

    private static ResolvedCellTextRun Run(string text, bool bold) =>
        new(text, bold, false, false, false, "Arial", 12, 12, CellColor.Black, CellTextRunVertAlign.None);
}
