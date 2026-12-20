using Avalonia.Headless;
using Free.Shared.Drawing.Avalonia;
using FreeX.App.Avalonia;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaDrawingShapeGeometryFactoryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    private static Task RunOnUiThread(Action action) =>
        Session.Dispatch(action, CancellationToken.None);

    [Fact]
    public Task CreateGeometry_ReturnsSharedBuilderGeometryForAutoShapes() => RunOnUiThread(() =>
    {
        var geometry = AvaloniaDrawingShapeGeometryFactory.CreateGeometry(DrawingShapeKind.RightArrow, 120, 80);

        geometry.Should().NotBeNull();
        geometry!.Bounds.Width.Should().BeGreaterThan(0);
        geometry.Bounds.Height.Should().BeGreaterThan(0);
    });

    [Theory]
    [InlineData(DrawingShapeKind.Rectangle)]
    [InlineData(DrawingShapeKind.Ellipse)]
    public Task CreateGeometry_KeepsDedicatedPrimitivePath(DrawingShapeKind kind) => RunOnUiThread(() =>
    {
        AvaloniaDrawingShapeGeometryFactory.CreateGeometry(kind, 120, 80).Should().BeNull();
    });

    [Fact]
    public Task SharedAdapter_ProjectsPortableContours() => RunOnUiThread(() =>
    {
        var shape = ShapeGeometryBuilder.Build(DrawingShapeKind.RightArrow, new LayoutRect(0, 0, 120, 80));

        var geometry = AvaloniaShapeGeometryAdapter.ToGeometry(shape);

        geometry.Should().NotBeNull();
        geometry!.Bounds.Width.Should().BeGreaterThan(0);
        geometry.Bounds.Height.Should().BeGreaterThan(0);
    });

    private static ShapeGeometry OverlappingSquares()
    {
        static ShapeContour Square(double left, double top, double size) => new(
            new LayoutPoint(left, top),
            [
                ShapeSegment.LineTo(new LayoutPoint(left + size, top)),
                ShapeSegment.LineTo(new LayoutPoint(left + size, top + size)),
                ShapeSegment.LineTo(new LayoutPoint(left, top + size))
            ],
            Closed: true,
            Filled: true);

        // Same winding direction, overlapping on (10..20, 10..20).
        return new ShapeGeometry([Square(0, 0, 20), Square(10, 10, 20)]);
    }

    [Theory]
    [InlineData(global::Avalonia.Media.FillRule.EvenOdd)]
    [InlineData(global::Avalonia.Media.FillRule.NonZero)]
    public Task SharedAdapter_AcceptsEitherFillRule(global::Avalonia.Media.FillRule rule) => RunOnUiThread(() =>
    {
        // The headless stub geometry does not retain the rule, so the rule itself is pinned by the
        // source-contract test below; this proves both overloads build a geometry.
        AvaloniaShapeGeometryAdapter.ToGeometry(OverlappingSquares(), rule)!.Bounds.Width.Should().Be(30);
        AvaloniaShapeGeometryAdapter.ToGeometry(OverlappingSquares())!.Bounds.Width.Should().Be(30);
    });

    [Fact]
    public void SharedAdapter_ForwardsFillRuleAndDefaultsToEvenOdd()
    {
        var source = File.ReadAllText(Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx"),
            "shared", "Free.Shared.Drawing.Avalonia", "AvaloniaShapeGeometryAdapter.cs"));

        source.Should().Contain("ToGeometry(ShapeGeometry shape, FillRule fillRule = FillRule.EvenOdd)");
        source.Should().Contain("context.SetFillRule(fillRule);");
    }
    [Theory]
    [InlineData("AvaloniaDrawingShapeGeometryFactory.cs", 1)]
    // Print preview builds the shape, its effect copy, and each arrowhead with nonzero fill.
    [InlineData("MainWindow.PrintPreview.cs", 3)]
    public void FreeXAvaloniaCallSites_UseNonZeroLikeTheWpfAdapter(string file, int expectedCalls)
    {
        var source = File.ReadAllText(Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx"),
            "src", "FreeX.App.Avalonia", file));

        System.Text.RegularExpressions.Regex.Matches(source, @"AvaloniaShapeGeometryAdapter\s*\.ToGeometry\(")
            .Count.Should().Be(expectedCalls);
        System.Text.RegularExpressions.Regex.Matches(source, @"FillRule\.NonZero\)")
            .Count.Should().Be(expectedCalls);
    }
}
