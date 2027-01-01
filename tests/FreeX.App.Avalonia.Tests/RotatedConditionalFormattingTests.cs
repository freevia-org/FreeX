using Free.Shared.Drawing.ConditionalFormatting;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FluentAssertions;
using FreeX.App.Presentation.ConditionalFormatting;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class RotatedConditionalFormattingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CellPatternIsBelowSparklineAndDataBar(bool rotated)
    {
        await Session.Dispatch(() =>
        {
            var text = new TextBlock { Text = "42" };
            var sparkline = new Border();
            var bar = new CfDataBarRenderInstruction(0, 0.6, new PresentationRgb(30, 100, 200),
                true, false, 2, 2);
            Grid content;
            if (rotated)
                content = MainWindow.CreateOrientedCellContent(
                    text, 120, 80, FreeX.Core.Model.HorizontalAlignment.General, null, false, 0, 45,
                    TextWrapping.NoWrap, null, conditionalDataBar: bar,
                    sparklineLayer: sparkline, patternBrush: Brushes.Gray);
            else
            {
                var method = typeof(MainWindow).GetMethod("CreateDefaultCellContent",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
                var args = method.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
                args[0] = text;
                args[2] = bar;
                args[6] = sparkline;
                args[7] = Brushes.Gray;
                content = (Grid)method.Invoke(null, args)!;
            }

            var layers = content.Children.ToArray();
            layers[0].Should().BeOfType<global::Avalonia.Controls.Shapes.Rectangle>();
            layers[1].Should().BeSameAs(sparkline);
            layers[2].Should().BeOfType<ConditionalDataBarPanel>();
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DataBarShowValueControlsTextForBothCellLayouts(bool rotated, bool showValue)
    {
        await Session.Dispatch(() =>
        {
            var text = new TextBlock { Text = "42" };
            var bar = new CfDataBarRenderInstruction(0, 0.6, new PresentationRgb(30, 100, 200),
                true, false, 2, 2, ShowValue: showValue);
            Grid content;
            if (rotated)
                content = MainWindow.CreateOrientedCellContent(
                    text, 120, 80, FreeX.Core.Model.HorizontalAlignment.General, null, false, 0, 45,
                    TextWrapping.NoWrap, null, conditionalDataBar: bar);
            else
            {
                var method = typeof(MainWindow).GetMethod("CreateDefaultCellContent",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
                var args = method.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
                args[0] = text;
                args[2] = bar;
                content = (Grid)method.Invoke(null, args)!;
            }

            var visible = content.Children.Contains(text) ||
                content.Children.OfType<Canvas>().Any(canvas => canvas.Children.Contains(text));
            visible.Should().Be(showValue);
            content.Children.OfType<ConditionalDataBarPanel>().Should().ContainSingle();
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RotatedCells_PreserveConditionalLayersAndIconGutter(bool rtl, bool showValue)
    {
        await Session.Dispatch(() =>
        {
            var text = new TextBlock { Text = "42" };
            var icon = new CfIconRenderInstruction(ConditionalIconGlyphKind.Arrow, 1, 3, "#C00000", showValue, showValue ? 20 : 0);
            var bar = new CfDataBarRenderInstruction(0, 0.6, new PresentationRgb(30, 100, 200), true, false, 2, 2);
            var sparkline = new Border();
            var content = MainWindow.CreateOrientedCellContent(
                text, 120, 80, FreeX.Core.Model.HorizontalAlignment.General, null, false, 0, 45,
                TextWrapping.NoWrap, null, isEffectivelyRightToLeft: rtl,
                conditionalDataBar: bar, conditionalIcon: icon, sparklineLayer: sparkline,
                patternBrush: Brushes.Gray, isSheetRightToLeft: !rtl);

            content.Children[0].Should().BeOfType<global::Avalonia.Controls.Shapes.Rectangle>();
            content.Children[1].Should().BeSameAs(sparkline);
            content.Children.OfType<ConditionalDataBarPanel>().Should().ContainSingle();
            var canvases = content.Children.OfType<Canvas>().ToArray();
            if (showValue)
            {
                var canvas = canvases.Should().ContainSingle().Which;
                canvas.Children.Should().Contain(text);
                canvas.Margin.Should().Be(rtl ? new Thickness(20, 0, 0, 0) : new Thickness(0, 0, 20, 0));
            }
            else
                canvases.Should().BeEmpty("show-icon-only hides the rotated value");

            content.Children.OfType<ConditionalIconCellPanel>().Should().ContainSingle("the icon remains visible");
        }, CancellationToken.None);
    }
}
