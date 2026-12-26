using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;

using FreeX.Core.Model;

using ModelHorizontalAlignment = FreeX.Core.Model.HorizontalAlignment;
using ModelVerticalAlignment = FreeX.Core.Model.VerticalAlignment;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PictureSnapshotCellTextLayoutTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    private static readonly MethodInfo RenderSnapshot = typeof(MainWindow).GetMethod(
        "CreateDrawingCellRangeSnapshotVisual", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static Control Snapshot(PictureCellSnapshot cell, double width = 140, double height = 80, bool rtl = false)
    {
        var bounds = new DrawingObjectBounds(
            SelectionPaneObjectKind.Picture, System.Guid.NewGuid(), "Picture 1", 1, 1, 0, 0, width, height,
            PictureKind: PictureKind.CellRangeSnapshot);
        var plan = new DrawingObjectRenderPlan(bounds, DrawingObjectRenderPrimitiveKind.CellRangeSnapshot,
            PictureGrid: new DrawingPictureGrid(1, 1, [cell]));
        return (Control)RenderSnapshot.Invoke(null, [plan, width, height, WorkbookTheme.Office, rtl])!;
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        if (root is Decorator { Child: { } child })
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
        else if (root is Panel panel)
        {
            foreach (var item in panel.Children)
            {
                yield return item;
                foreach (var descendant in Descendants(item))
                    yield return descendant;
            }
        }
        else if (root is ContentControl { Content: Control content })
        {
            yield return content;
            foreach (var descendant in Descendants(content))
                yield return descendant;
        }
    }

    private static TextBlock Text(Control visual) => Descendants(visual).OfType<TextBlock>().Single();

    [Fact]
    public async Task SnapshotUsesCellFontAlignmentWrappingAndIndent()
    {
        await Session.Dispatch(() =>
        {
            var style = new CellStyle
            {
                FontName = "Arial", FontSize = 18, Bold = true, Italic = true,
                HorizontalAlignment = ModelHorizontalAlignment.Left,
                VerticalAlignment = ModelVerticalAlignment.Top, WrapText = true, IndentLevel = 2
            };
            var cell = new PictureCellSnapshot(0, 0, "Several words to wrap", style);
            var text = Text(Snapshot(cell));
            Assert.Contains("Arial", text.FontFamily.ToString());
            Assert.Equal(FontWeight.Bold, text.FontWeight);
            Assert.Equal(FontStyle.Italic, text.FontStyle);
            Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
            Assert.Equal(global::Avalonia.Layout.VerticalAlignment.Top, text.VerticalAlignment);

            var unindented = Text(Snapshot(cell with { Style = new CellStyle
            {
                HorizontalAlignment = ModelHorizontalAlignment.Left,
                VerticalAlignment = ModelVerticalAlignment.Top, WrapText = true
            } }));
            Assert.True(text.Margin.Left > unindented.Margin.Left);
        }, System.Threading.CancellationToken.None);
    }

    [Fact]
    public async Task SnapshotRotatesTextAndShrinksWhenRequested()
    {
        await Session.Dispatch(() =>
        {
            var rotated = Text(Snapshot(new PictureCellSnapshot(0, 0, "Rotated",
                new CellStyle { TextRotation = 45, FontSize = 14 })));
            Assert.NotNull(rotated.RenderTransform);

            var style = new CellStyle { FontSize = 30 };
            var cell = new PictureCellSnapshot(0, 0, "A long value that must shrink", style);
            var normal = Text(Snapshot(cell, 90, 50));
            var shrunk = Text(Snapshot(cell with { Style = new CellStyle { FontSize = 30, ShrinkToFit = true } }, 90, 50));
            Assert.True(shrunk.FontSize < normal.FontSize);
        }, System.Threading.CancellationToken.None);
    }

    [Fact]
    public async Task SnapshotKeepsConditionalIconAndRespectsHiddenValue()
    {
        await Session.Dispatch(() =>
        {
            var cell = new PictureCellSnapshot(0, 0, "12345", IsNumericOrDate: true)
            {
                ConditionalIcon = new("3TrafficLights1", 2, 3, false)
            };
            var visual = Snapshot(cell);
            Assert.Contains(Descendants(visual), control => control.GetType().Name == "ConditionalIconCellPanel");
            Assert.Empty(Descendants(visual).OfType<TextBlock>());
        }, System.Threading.CancellationToken.None);
    }
}
