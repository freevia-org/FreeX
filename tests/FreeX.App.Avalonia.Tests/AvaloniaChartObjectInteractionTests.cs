using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

using Avalonia.Controls;
using Avalonia.Headless;

using FluentAssertions;

using FreeX.App.Presentation.DrawingInteraction;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Focused headless proof for the Avalonia chart object interaction surface: visible resize handles
/// and the single undoable SetChartBoundsCommand used by move and resize release.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartObjectInteractionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ChartSelectionAdorner_RendersEightResizeHandlesAtCornersAndEdges()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var adorner = InvokePrivate(window, "CreateChartSelectionAdorner", 200d, 100d)
                    .Should().BeOfType<Canvas>().Subject;

                adorner.Children.Should().HaveCount(9, "the border plus eight chart resize handles must be rendered");
                var expectedCenters = new[]
                {
                    (0d, 0d), (100d, 0d), (200d, 0d),
                    (0d, 50d), (200d, 50d),
                    (0d, 100d), (100d, 100d), (200d, 100d),
                };

                for (var index = 0; index < expectedCenters.Length; index++)
                {
                    var handle = adorner.Children[index + 1].Should().BeOfType<Border>().Subject;
                    handle.Width.Should().Be(8, "WPF draws chart handles at 8 DIP");
                    handle.Height.Should().Be(8, "WPF draws chart handles at 8 DIP");
                    Canvas.GetLeft(handle).Should().BeApproximately(expectedCenters[index].Item1 - 4, 0.001);
                    Canvas.GetTop(handle).Should().BeApproximately(expectedCenters[index].Item2 - 4, 0.001);
                }
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();

                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(200)]
    public async Task ChartDragCommit_UpdatesBoundsAndUndoRestoresPreviousBounds(int zoom)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                window.Session.SetShowHeadings(false).Success.Should().BeTrue();
                window.Session.SetZoomPercent(zoom).Success.Should().BeTrue();
                var chart = new ChartModel
                {
                    Type = ChartType.Column,
                    DataRange = new GridRange(
                        new CellAddress(sheet.Id, 1, 1),
                        new CellAddress(sheet.Id, 4, 2)),
                    Left = 20,
                    Top = 30,
                    Width = 400,
                    Height = 300,
                };
                sheet.Charts.Add(chart);

                var scale = zoom / 100d;
                var container = new Grid { Width = 480 * scale, Height = 270 * scale };
                Canvas.SetLeft(container, 72 * scale);
                Canvas.SetTop(container, 96 * scale);
                var session = CreateChartDragSession(chart, container, ObjectDragKind.ResizeSE);

                InvokePrivate(window, "CommitChartDrag", session, container);

                chart.Left.Should().Be(72);
                chart.Top.Should().Be(96);
                chart.Width.Should().Be(480);
                chart.Height.Should().Be(270);
                window.Session.CanUndo.Should().BeTrue("a chart drag release must execute one undoable bounds command");

                window.Session.UndoLastEdit().Success.Should().BeTrue();
                chart.Left.Should().Be(20);
                chart.Top.Should().Be(30);
                chart.Width.Should().Be(400);
                chart.Height.Should().Be(300);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();

                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(0, 0, ObjectDragKind.ResizeNW)]
    [InlineData(100, 0, ObjectDragKind.ResizeN)]
    [InlineData(200, 0, ObjectDragKind.ResizeNE)]
    [InlineData(200, 50, ObjectDragKind.ResizeE)]
    [InlineData(200, 100, ObjectDragKind.ResizeSE)]
    [InlineData(100, 100, ObjectDragKind.ResizeS)]
    [InlineData(0, 100, ObjectDragKind.ResizeSW)]
    [InlineData(0, 50, ObjectDragKind.ResizeW)]
    public void ChartHoverCursor_UsesDirectionalResizeKindAtEachHandle(
        double x,
        double y,
        ObjectDragKind expected)
    {
        MainWindow.ResolveChartHoverDragKind(true, new LayoutPoint(x, y), 200, 100)
            .Should().Be(expected);
    }

    [Fact]
    public void ChartHoverCursor_UsesMoveForBodyAndUnselectedChart_AndClearsOutside()
    {
        MainWindow.ResolveChartHoverDragKind(true, new LayoutPoint(100, 50), 200, 100)
            .Should().Be(ObjectDragKind.Move);
        MainWindow.ResolveChartHoverDragKind(false, new LayoutPoint(100, 50), 200, 100)
            .Should().Be(ObjectDragKind.Move);
        MainWindow.ResolveChartHoverDragKind(true, new LayoutPoint(-20, 50), 200, 100)
            .Should().Be(ObjectDragKind.None);
        MainWindow.ResolveChartHoverDragKind(true, new LayoutPoint(100, 50), 0, 100)
            .Should().Be(ObjectDragKind.None);
    }

    private static object CreateChartDragSession(
        ChartModel chart,
        Control container,
        ObjectDragKind kind)
    {
        var type = typeof(MainWindow).GetNestedType("ChartDragSession", BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("ChartDragSession was not found");
        var session = RuntimeHelpers.GetUninitializedObject(type);

        SetProperty(session, "Chart", chart);
        SetProperty(session, "Container", container);
        SetProperty(session, "Kind", kind);
        SetProperty(session, "StartCanvasRect", new LayoutRect(20, 30, 400, 300));
        SetProperty(session, "StartPointerInCanvas", new global::Avalonia.Point(0, 0));
        return session;
    }

    private static void SetProperty(object target, string name, object value) =>
        target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.SetValue(target, value);

    private static object? InvokePrivate(MainWindow window, string methodName, params object[] args) =>
        typeof(MainWindow)
            .GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?.Invoke(window, args);
}
