using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls;
using FluentAssertions;
using FreeX.App.Host;
using FreeX.App.Services;

namespace FreeX.App.Host.Tests;

public sealed class RecommendedPivotTablesDialogTests
{
    [Fact]
    public void RecommendationCards_ExposeSelectionIdentityAndKeepBlankCreateSecondary()
    {
        StaTestRunner.Run(() =>
        {
            var dialog = new RecommendedPivotTablesDialog(
            [
                new RecommendedPivotTableDialogOption("Sum of Sales by Region", "Rows: Region   Values: Sales"),
                new RecommendedPivotTableDialogOption("Sum of Sales by Store", "Rows: Store   Values: Sales")
            ]);

            var cards = WpfTestTree.FindLogicalDescendants<Button>(dialog)
                .Where(button => AutomationProperties.GetAutomationId(button)
                    .StartsWith(RecommendedPivotTablesDialogPlanner.RecommendationButtonAutomationIdPrefix))
                .ToArray();
            var blankButton = WpfTestTree.FindLogicalDescendants<Button>(dialog)
                .Single(button => AutomationProperties.GetAutomationId(button) ==
                    RecommendedPivotTablesDialogPlanner.BlankPivotTableAutomationId);

            cards.Should().HaveCount(2);
            AutomationProperties.GetAutomationId(cards[0]).Should().Be("RecommendedPivotTablesRecommendation1Button");
            AutomationProperties.GetName(cards[0]).Should().Be("Sum of Sales by Region");
            AutomationProperties.GetHelpText(cards[0]).Should().Be("Rows: Region   Values: Sales");
            cards[0].IsDefault.Should().BeTrue();
            cards[1].IsDefault.Should().BeFalse();
            blankButton.IsDefault.Should().BeFalse();
            dialog.SelectedRecommendationIndex.Should().BeNull();
            dialog.Result.Should().Be(RecommendedPivotTablesDialogResult.None);
        });
    }
}
