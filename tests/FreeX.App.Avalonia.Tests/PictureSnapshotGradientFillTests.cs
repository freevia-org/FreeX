using System.Linq;
using System.Reflection;

using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;

using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PictureSnapshotGradientFillTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    private static readonly MethodInfo RenderSnapshot = typeof(MainWindow).GetMethod(
        "CreateDrawingCellRangeSnapshotVisual", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static Rectangle[] FillVisuals(CellStyle style)
    {
        var bounds = new DrawingObjectBounds(
            SelectionPaneObjectKind.Picture, System.Guid.NewGuid(), "Picture 1", 1, 1, 0, 0, 140, 80,
            PictureKind: PictureKind.CellRangeSnapshot);
        var cell = new PictureCellSnapshot(0, 0, "", style);
        var plan = new DrawingObjectRenderPlan(bounds, DrawingObjectRenderPrimitiveKind.CellRangeSnapshot,
            PictureGrid: new DrawingPictureGrid(1, 1, [cell]));
        var visual = (Border)RenderSnapshot.Invoke(null, [plan, 140d, 80d, WorkbookTheme.Office, false])!;
        return ((Canvas)visual.Child!).Children.OfType<Rectangle>().ToArray();
    }

    private static CellGradientFill Gradient(CellGradientFillType type) => new()
    {
        Type = type, Degree = 90, Left = .2, Right = .4, Top = .1, Bottom = .3,
        Stops = [new(0, new CellColor(255, 0, 0)), new(1, new CellColor(0, 0, 255))]
    };

    [Theory]
    [InlineData(CellGradientFillType.Linear)]
    [InlineData(CellGradientFillType.Path)]
    public async Task SnapshotPaintsGradientInsteadOfSolidFallback(CellGradientFillType type)
    {
        await Session.Dispatch(() =>
        {
            var fills = FillVisuals(new CellStyle
            {
                FillColor = new CellColor(12, 34, 56),
                GradientFill = Gradient(type)
            }).Select(rect => rect.Fill).ToArray();
            var gradient = Assert.Single(fills.OfType<IGradientBrush>());
            if (type == CellGradientFillType.Linear)
                Assert.IsType<LinearGradientBrush>(gradient);
            else
                Assert.IsType<RadialGradientBrush>(gradient);
            Assert.Equal(2, gradient.GradientStops.Count);
            Assert.Equal(Color.FromRgb(255, 0, 0), gradient.GradientStops[0].Color);
            Assert.Equal(Color.FromRgb(0, 0, 255), gradient.GradientStops[1].Color);
            Assert.DoesNotContain(fills, fill => fill is ISolidColorBrush solid && solid.Color == Color.FromRgb(12, 34, 56));
        }, System.Threading.CancellationToken.None);
    }

    [Fact]
    public async Task SnapshotFallsBackToSolidWhenGradientHasNoStops()
    {
        await Session.Dispatch(() =>
        {
            var fills = FillVisuals(new CellStyle
            {
                FillColor = new CellColor(12, 34, 56),
                GradientFill = new CellGradientFill()
            }).Select(rect => rect.Fill).ToArray();
            Assert.DoesNotContain(fills, fill => fill is IGradientBrush);
            Assert.Contains(fills, fill => fill is ISolidColorBrush solid && solid.Color == Color.FromRgb(12, 34, 56));
        }, System.Threading.CancellationToken.None);
    }

    [Fact]
    public async Task SnapshotLayersPatternAboveGradient()
    {
        await Session.Dispatch(() =>
        {
            var fills = FillVisuals(new CellStyle
            {
                GradientFill = Gradient(CellGradientFillType.Linear),
                FillPatternStyle = CellFillPatternStyle.LightTrellis,
                FillPatternColor = new CellColor(30, 60, 90)
            }).Select(rect => rect.Fill).ToList();
            var gradientIndex = fills.FindIndex(fill => fill is LinearGradientBrush);
            var patternIndex = fills.FindIndex(fill => fill is DrawingBrush);
            Assert.True(gradientIndex >= 0);
            Assert.True(patternIndex > gradientIndex);
        }, System.Threading.CancellationToken.None);
    }
}
