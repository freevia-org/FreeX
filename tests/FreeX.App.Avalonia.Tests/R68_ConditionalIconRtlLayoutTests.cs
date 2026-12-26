using Free.Shared.Drawing.ConditionalFormatting;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.App.Presentation.ConditionalFormatting;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class R68_ConditionalIconRtlLayoutTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
    private static readonly MethodInfo CreateLayer = typeof(MainWindow).GetMethod(
        "CreateConditionalIconLayer", BindingFlags.Static | BindingFlags.NonPublic)!;

    [Theory]
    [InlineData(false, 80, 20, 1)]
    [InlineData(true, 80, 20, 1)]
    [InlineData(false, 14, 12, 1)]
    [InlineData(true, 14, 12, 1)]
    [InlineData(false, 28, 24, 2)]
    [InlineData(true, 28, 24, 2)]
    [InlineData(true, 4, 4, 1)]
    public async Task IconUsesSharedGeometryWithinArrangedCell(bool rtl, double width, double height, double zoom)
    {
        await Session.Dispatch(() =>
        {
        var icon = new CfIconRenderInstruction(
            ConditionalIconGlyphKind.Arrow, 1, 3, "#C00000", true, 20);
        var panel = (Panel)CreateLayer.Invoke(null, [icon, zoom, rtl])!;
        panel.Measure(new Size(width, height));
        panel.Arrange(new Rect(0, 0, width, height));

        var layout = ConditionalIconCellLayoutPlanner.CalculateCellLayout(
            0, 0, width / zoom, height / zoom, false, rtl);
        var glyph = panel.Children.Single();
        glyph.Bounds.X.Should().BeApproximately(layout.IconLeft * zoom, 0.001);
        glyph.Bounds.Y.Should().BeApproximately(layout.IconTop * zoom, 0.001);
        glyph.Bounds.Width.Should().BeApproximately(layout.IconSize * zoom, 0.001);
        glyph.Bounds.Height.Should().BeApproximately(layout.IconSize * zoom, 0.001);
        panel.IsHitTestVisible.Should().BeFalse();
        }, CancellationToken.None);
    }

    [Fact]
    public void IconLayerDefaultsToLeftToRight()
    {
        var parameters = CreateLayer.GetParameters();
        parameters.Should().HaveCount(3);
        parameters[2].Name.Should().Be("isRightToLeft");
        parameters[2].DefaultValue.Should().Be(false);
    }
}
