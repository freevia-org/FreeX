using System.Windows.Input;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed partial class MainWindowRibbonKeyTipTests
{
    [Fact]
    public void ViewZoomCommandKeyTips_FitSelectionAndReset()
    {
        RunSta(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.StatusZoomText.Should().Be("100%");

            harness.SelectRange(1, 1, 12, 6);
            var expectedFitPercent = harness.ExpectedZoomSelectionPercent;

            // Excel: Alt W G is Zoom to Selection, Alt W J is 100%.
            harness.EnterKeyTipScope("TopLevel");
            harness.HandleKeyTip(Key.W);
            harness.HandleKeyTip(Key.G);

            harness.StatusZoomText.Should().Be($"{expectedFitPercent}%");
            harness.KeyTipScope.Should().Be("None");
            harness.OverlayBadgeTexts.Should().BeEmpty();

            harness.EnterKeyTipScope("TopLevel");
            harness.HandleKeyTip(Key.W);
            harness.HandleKeyTip(Key.J);

            harness.StatusZoomText.Should().Be("100%");
            harness.KeyTipScope.Should().Be("None");
            harness.OverlayBadgeTexts.Should().BeEmpty();

            harness.OpenRibbonMenu(Key.H, Key.B);
            harness.HandleKeyTip(Key.Y);

            harness.KeyTipScope.Should().Be("Menu");
            harness.ActiveMenuItemSubmenuIsOpen("Line Style").Should().BeTrue();
            harness.ActiveMenuItemGestureText("Dashed").Should().Be("D");

            harness.HandleKeyTip(Key.D);

            harness.KeyTipScope.Should().Be("None");
            harness.OverlayBadgeTexts.Should().BeEmpty();
        });
    }

    [Fact]
    public void ZoomCustomDialogCancel_ReturnsFocusToWorksheet()
    {
        RunSta(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.OpenCustomZoomDialogAndCancel();

            harness.FocusedElementIsWorksheet.Should().BeTrue();
        });
    }
}
