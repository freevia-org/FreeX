using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed class DataValidationActivePromptSourceTests
{
    [Fact]
    public void InputPrompt_UsesActiveCellForLookupAndPlacement()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.EditingDropdowns.cs");
        var method = SourceMethodExtractor.ExtractMethodSource(source, "private void RefreshDvInputMessage(");

        method.Should().Contain("GetActiveSelectionCell() is not { } activeCell");
        method.Should().Contain("GetInputMessagePrompt(sheet, activeCell)");
        method.Should().Contain("TryGetCellOverlayRect(activeCell)");
        method.Should().NotContain("range.Start");
    }

    [Fact]
    public void CyclingSelectionCorner_RefreshesInputPromptAfterChangingActiveCell()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.Selection.cs");
        var method = SourceMethodExtractor.ExtractMethodSource(source, "private void CycleSelectionCorner(");

        method.Should().Contain("_selectionAnchor = nextCorner;");
        method.Should().Contain("RefreshDvInputMessage();");
        method.IndexOf("_selectionAnchor = nextCorner;", StringComparison.Ordinal)
            .Should().BeLessThan(method.IndexOf("RefreshDvInputMessage();", StringComparison.Ordinal));
    }
}
