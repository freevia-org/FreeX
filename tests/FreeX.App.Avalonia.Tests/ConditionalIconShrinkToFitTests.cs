using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media;
using Free.Shared.Drawing.ConditionalFormatting;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ConditionalIconShrinkToFitTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    public async Task ShrinkUsesSpaceRemainingAfterIcon(bool rtl, int rotation)
    {
        await Session.Dispatch(() =>
        {
            const string text = "12345678";
            var style = new CellStyle { ShrinkToFit = true };
            var icon = new CfIconRenderInstruction(ConditionalIconGlyphKind.Arrow, 1, 3, "#C00000", true, 28);

            Border Render(CfIconRenderInstruction? conditionalIcon) => MainWindow.CreateCellBorder(
                text, null, Brushes.Black, TextAlignment.Left, global::Avalonia.Layout.VerticalAlignment.Center,
                TextWrapping.NoWrap, FontWeight.Normal, FontStyle.Normal, 24, null, false,
                textRotation: rotation, style: style, cellWidth: 110, cellHeight: 50,
                conditionalIcon: conditionalIcon, isSheetRightToLeft: rtl);

            static IEnumerable<Control> Descendants(Control root)
            {
                yield return root;
                if (root is Border { Child: Control child })
                    foreach (var descendant in Descendants(child))
                        yield return descendant;
                if (root is Panel panel)
                    foreach (var item in panel.Children)
                        foreach (var descendant in Descendants(item))
                            yield return descendant;
            }

            var plain = Descendants(Render(null)).OfType<TextBlock>().Single();
            var withIcon = Descendants(Render(icon)).OfType<TextBlock>().Single();
            Assert.True(withIcon.FontSize < plain.FontSize,
                $"Expected icon gutter to reduce font size. Plain {plain.FontSize}, icon {withIcon.FontSize}.");

            var iconOnly = icon with { ShowValue = false, TextGutter = 0 };
            Assert.Empty(Descendants(Render(iconOnly)).OfType<TextBlock>());
        }, CancellationToken.None);
    }
}
