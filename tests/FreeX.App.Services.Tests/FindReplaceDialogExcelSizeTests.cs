using FluentAssertions;
using FreeX.App.Services;

namespace FreeX.App.Services.Tests;

public sealed class FindReplaceDialogExcelSizeTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Options_DefaultExpandedStateMatchesExcelOpenMode(bool replaceMode, bool expectedExpanded)
    {
        FindReplaceDialogPlanner.OptionsExpandedAtOpen(replaceMode).Should().Be(expectedExpanded);
    }

    [Fact]
    public void CollapsedDialog_MatchesExcelsVisibleSize()
    {
        // UXQA-20261116-01: Excel's collapsed Find and Replace is 440 x 194 visible px; FreeX's was
        // 528 x 160. WPF outer sizes add the invisible resize frame (540 outer showed 528 visible).
        (FindReplaceDialogPlanner.WpfCompactWidth - FindReplaceDialogPlanner.WpfInvisibleFrameWidth)
            .Should().Be(440);
        (FindReplaceDialogPlanner.WpfCompactMinimumHeight - FindReplaceDialogPlanner.WpfInvisibleFrameBottom)
            .Should().Be(194);
    }

    [Fact]
    public void CommandButtons_UseExcelsButtonSizeAndFitTheCompactReplaceRow()
    {
        FindReplaceDialogPlanner.WpfCompactActionButtonWidth.Should().Be(75);
        FindReplaceDialogPlanner.WpfCompactActionButtonSpacing.Should().Be(6);

        // Replace tab: Replace All, Replace, Find All, Find Next, Close inside the 10 px dialog margin.
        var replaceRow = 5 * FindReplaceDialogPlanner.WpfCompactActionButtonWidth
            + 4 * FindReplaceDialogPlanner.WpfCompactActionButtonSpacing;
        var available = FindReplaceDialogPlanner.ExcelCollapsedVisibleWidth - 2 * 10;
        replaceRow.Should().BeLessThanOrEqualTo(available);

        // The Find what / Replace with rows also fit while the format controls stay hidden.
        (FindReplaceDialogPlanner.FieldLabelColumnWidth + FindReplaceDialogPlanner.FieldMinWidth
            + 2 * FindReplaceDialogPlanner.TabContentMargin)
            .Should().BeLessThanOrEqualTo(available);
    }

    [Theory]
    [InlineData(false, false, FindReplaceDialogPlanner.WpfCompactWidth)]
    [InlineData(true, false, FindReplaceDialogPlanner.WpfExpandedWidth)]
    [InlineData(false, true, FindReplaceDialogPlanner.WpfExpandedWidth)]
    [InlineData(true, true, FindReplaceDialogPlanner.WpfExpandedWidth)]
    public void Width_StaysCompactUntilOptionsOrResultsNeedRoom(bool optionsExpanded, bool resultsVisible, double expected)
    {
        FindReplaceDialogPlanner.ResolveWpfWidth(optionsExpanded, resultsVisible).Should().Be(expected);
    }
}
