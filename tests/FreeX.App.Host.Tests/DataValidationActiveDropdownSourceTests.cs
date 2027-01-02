using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed class DataValidationActiveDropdownSourceTests
{
    [Fact]
    public void TextEntryPickList_UsesActiveCellForItemsAndPlacement()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.EditingDropdowns.cs");
        var method = SourceMethodExtractor.ExtractMethodSource(source, "private void OpenTextEntryPickListDropdown(");

        method.Should().Contain("GetActiveSelectionCell() is not { } activeCell");
        method.Should().Contain("TryGetCellOverlayRect(activeCell)");
        method.Should().Contain("BuildTextEntryPickListItems(sheet, activeCell)");
        method.Should().NotContain("SelectedRange?.Start");
    }

    [Fact]
    public void ValidationDropdown_UsesActiveCellForPlanningAndPlacement()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.EditingDropdowns.cs");
        var method = SourceMethodExtractor.ExtractMethodSource(source, "private void RefreshValidationDropdown(");

        method.Should().Contain("GetActiveSelectionCell() is not { } activeCell");
        method.Should().Contain("TryGetCellOverlayRect(activeCell)");
        method.Should().Contain("activeCell,");
        method.Should().NotContain("range.Start");
    }

    [Fact]
    public void ValidationDropdown_RejectsWithoutCollapsingSelectionAndRestoresCommittedText()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.EditingDropdowns.cs");
        var method = SourceMethodExtractor.ExtractMethodSource(source, "private void ValidationDropdown_SelectionChanged(");

        method.Should().Contain("if (!CommitEdit())");
        method.Should().Contain("RestoreFormulaBarToCommittedValue(activeCell)");
        method.Should().Contain("RefreshValidationDropdown()");
        method.Should().NotContain("SetActiveCell(");
    }

    [Fact]
    public void ValidationDropdown_ReturnsKeyboardFocusToGridAfterChoiceOrEscape()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.EditingDropdowns.cs");
        var create = SourceMethodExtractor.ExtractMethodSource(source, "private void EnsureValidationDropdown(");
        var choose = SourceMethodExtractor.ExtractMethodSource(source, "private void ValidationDropdown_SelectionChanged(");
        var key = SourceMethodExtractor.ExtractMethodSource(source, "private void ValidationDropdown_PreviewKeyDown(");

        create.Should().Contain("PreviewKeyDown += ValidationDropdown_PreviewKeyDown");
        choose.Should().Contain("SheetGrid.Focus()");
        key.Should().Contain("Key.Escape");
        key.Should().Contain("IsDropDownOpen: true");
        key.Should().Contain("dropdown.IsDropDownOpen = false");
        key.Should().Contain("SheetGrid.Focus()");
        key.Should().Contain("e.Handled = true");
        key.Should().NotContain("CommitEdit()");
    }

    [Fact]
    public void SelectionSynchronization_PromotesAreaContainingActiveCell()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.Selection.cs");
        var method = SourceMethodExtractor.ExtractMethodSource(source, "private void SynchronizeWorkbookSessionSelection(");
        var cycle = SourceMethodExtractor.ExtractMethodSource(source, "private void CycleSelectionCorner(");

        method.Should().Contain("GetActiveSelectionCell() ?? primaryRange.Start");
        method.Should().Contain("range.Contains(activeCell)");
        method.Should().Contain("primaryRange = range");
        cycle.Should().Contain("RefreshValidationDropdown()");
    }
}
