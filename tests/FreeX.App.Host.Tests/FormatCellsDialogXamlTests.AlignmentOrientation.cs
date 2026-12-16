using System.Windows;
using System.Windows.Controls;
using FreeX.App.Host;
using FreeX.App.Services;
using FreeX.Core.Model;
using FluentAssertions;
using static FreeX.App.Host.Tests.DispatcherTestPump;

namespace FreeX.App.Host.Tests;

public sealed partial class FormatCellsDialogXamlTests
{
    [Fact]
    public void FormatCellsDialog_TextDirectionUsesExcelLabelsAndPreservesSelectedReadingOrder()
    {
        StaTestRunner.Run(() =>
        {
            var dialog = ShowDialogForTest(
                new CellStyle { ReadingOrder = CellReadingOrder.RightToLeft },
                FormatCellsDialogTab.Alignment);
            try
            {
                var readingOrder = GetControl<ComboBox>(dialog, "DlgReadingOrderBox");
                var choices = readingOrder.Items
                    .OfType<FormatCellsDialogReadingOrderDisplayChoice>()
                    .ToArray();

                choices.Select(choice => choice.Value).Should().Equal(
                    CellReadingOrder.Context,
                    CellReadingOrder.LeftToRight,
                    CellReadingOrder.RightToLeft);
                choices.Select(choice => choice.Label).Should().Equal(
                    "Context",
                    "Left-to-right",
                    "Right-to-left");
                readingOrder.SelectedValue.Should().Be(CellReadingOrder.RightToLeft);

                readingOrder.SelectedValue = CellReadingOrder.Context;
                ClickOkForTest(dialog);

                dialog.ResultDiff.Should().NotBeNull();
                dialog.ResultDiff!.ReadingOrder.Should().Be(CellReadingOrder.Context);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Theory]
    [InlineData(0, 86, 220, 100, -90)]
    [InlineData(110, 0, 220, 100, 0)]
    [InlineData(220, 86, 220, 100, 90)]
    [InlineData(165, 31, 220, 100, 45)]
    public void OrientationDial_MapsArcPointsToExcelRotationDegrees(
        double x,
        double y,
        double width,
        double height,
        double expectedAngle)
    {
        OrientationDial.AngleForPoint(new Point(x, y), width, height)
            .Should().BeApproximately(expectedAngle, 0.1);
    }

    [Fact]
    public void FormatCellsDialog_OrientationDialAndVerticalTextStaySynchronizedWithPlannerInput()
    {
        StaTestRunner.Run(() =>
        {
            var current = new CellStyle
            {
                TextRotation = 12,
                ReadingOrder = CellReadingOrder.RightToLeft
            };
            var dialog = ShowDialogForTest(current, FormatCellsDialogTab.Alignment);
            try
            {
                var dial = GetControl<OrientationDial>(dialog, "DlgTextOrientationDial");
                var slider = GetControl<Slider>(dialog, "DlgTextRotationSlider");
                var rotationBox = GetControl<TextBox>(dialog, "DlgTextRotationBox");
                var verticalText = GetControl<CheckBox>(dialog, "DlgVerticalTextCheck");

                rotationBox.Text = "27";
                dial.Value.Should().Be(27);
                slider.Value.Should().Be(27);

                slider.Value = -18;
                rotationBox.Text.Should().Be("-18");
                dial.Value.Should().Be(-18);

                dial.Value = 45;
                rotationBox.Text.Should().Be("45");
                slider.Value.Should().Be(45);

                verticalText.IsChecked = true;
                rotationBox.Text.Should().Be("255");
                dial.IsEnabled.Should().BeFalse();
                slider.IsEnabled.Should().BeFalse();

                ClickOkForTest(dialog);

                dialog.ResultDiff.Should().NotBeNull();
                dialog.ResultDiff!.TextRotation.Should().Be(255);
                dialog.ResultDiff.ReadingOrder.Should().BeNull();
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void FormatCellsDialog_ExistingVerticalTextSentinelCanBeClearedWithoutChangingReadingOrder()
    {
        StaTestRunner.Run(() =>
        {
            var current = new CellStyle
            {
                TextRotation = 255,
                ReadingOrder = CellReadingOrder.LeftToRight
            };
            var dialog = ShowDialogForTest(current, FormatCellsDialogTab.Alignment);
            try
            {
                var dial = GetControl<OrientationDial>(dialog, "DlgTextOrientationDial");
                var rotationBox = GetControl<TextBox>(dialog, "DlgTextRotationBox");
                var verticalText = GetControl<CheckBox>(dialog, "DlgVerticalTextCheck");

                verticalText.IsChecked.Should().BeTrue();
                rotationBox.Text.Should().Be("255");
                dial.IsEnabled.Should().BeFalse();

                verticalText.IsChecked = false;
                rotationBox.Text.Should().Be("0");
                dial.IsEnabled.Should().BeTrue();
                dial.Value.Should().Be(0);

                ClickOkForTest(dialog);

                dialog.ResultDiff.Should().NotBeNull();
                dialog.ResultDiff!.TextRotation.Should().Be(0);
                dialog.ResultDiff.ReadingOrder.Should().BeNull();
            }
            finally
            {
                dialog.Close();
            }
        });
    }
}
