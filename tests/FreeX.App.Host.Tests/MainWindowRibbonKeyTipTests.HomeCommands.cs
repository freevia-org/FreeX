using System.Windows.Input;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed partial class MainWindowRibbonKeyTipTests
{
    [Fact]
    public void HomeWrapTextKeyTip_WrapsTheSelection()
    {
        RunSta(() =>
        {
            using var harness = MainWindowHarness.Create();
            harness.SetNumber(1, 1, 5);
            harness.SelectRange(1, 1, 2, 2);

            harness.EnterKeyTipScope("TopLevel");
            harness.HandleKeyTip(Key.H);
            harness.HandleKeyTip(Key.W);

            harness.CellStyleAt(1, 1).WrapText.Should().BeTrue();
            harness.KeyTipScope.Should().Be("None");
        });
    }

    [Fact]
    public void HomePercentKeyTip_AppliesPercentFormat()
    {
        RunSta(() =>
        {
            using var harness = MainWindowHarness.Create();
            harness.SetNumber(1, 1, 0.5);
            harness.SelectRange(1, 1, 1, 1);

            harness.EnterKeyTipScope("TopLevel");
            harness.HandleKeyTip(Key.H);
            harness.HandleKeyTip(Key.P);

            harness.CellStyleAt(1, 1).NumberFormat.Should().Be("0%");
        });
    }

    [Fact]
    public void HomeAngleCounterclockwiseKeyTip_RotatesAndGrowsTheRowLikeExcel()
    {
        RunSta(() =>
        {
            using var harness = MainWindowHarness.Create();
            harness.SetText(1, 1, "Item");
            harness.SelectRange(1, 1, 1, 1);

            harness.EnterKeyTipScope("TopLevel");
            harness.HandleKeyTip(Key.H);
            harness.HandleKeyTip(Key.F);
            harness.HandleKeyTip(Key.Q);
            harness.HandleKeyTip(Key.O);

            harness.CellStyleAt(1, 1).TextRotation.Should().Be(45);
            // Excel grows row 1 from 15pt to 29pt here.
            harness.RowHeight(1).Should().BeGreaterThan(20);
        });
    }
}
