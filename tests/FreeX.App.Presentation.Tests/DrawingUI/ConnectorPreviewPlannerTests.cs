using FluentAssertions;
using Free.Shared.Drawing;
using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.DrawingUI;

public sealed class ConnectorPreviewPlannerTests
{
    [Fact]
    public void TryProject_MoveKeepsFreeEndpointAndMovesAttachedEndpointWithoutMutatingModels()
    {
        var target = new DrawingShapeModel { SourceDrawingObjectId = 12 };
        var connector = new DrawingShapeModel
        {
            Kind = DrawingShapeKind.Line,
            StartConnectedShapeId = 12,
        };

        var projected = ConnectorPreviewPlanner.TryProject(
            target,
            connector,
            new LayoutRect(10, 20, 100, 60), 0, false, false,
            new LayoutRect(30, 45, 100, 60), 0, false, false,
            new LayoutPoint(110, 50),
            new LayoutPoint(240, 90),
            out var endpoints);

        projected.Should().BeTrue();
        endpoints.Start.Should().Be(new LayoutPoint(130, 75));
        endpoints.End.Should().Be(new LayoutPoint(240, 90));
        target.SourceDrawingObjectId.Should().Be(12);
        connector.StartConnectedShapeId.Should().Be(12);
        connector.Width.Should().Be(120);
        connector.AnchorOffsetX.Should().Be(0);
    }

    [Fact]
    public void TryProject_BothEndpointsAttached_ProjectsBothThroughResizeFlipAndRotation()
    {
        var target = new DrawingShapeModel { SourceDrawingObjectId = 7 };
        var connector = new DrawingShapeModel
        {
            Kind = DrawingShapeKind.Line,
            StartConnectedShapeId = 7,
            EndConnectedShapeId = 7,
        };

        var projected = ConnectorPreviewPlanner.TryProject(
            target,
            connector,
            new LayoutRect(0, 0, 100, 50), 0, false, false,
            new LayoutRect(200, 80, 200, 100), 90, true, false,
            new LayoutPoint(10, 10),
            new LayoutPoint(80, 40),
            out var endpoints);

        projected.Should().BeTrue();
        endpoints.Start.X.Should().BeApproximately(330, 0.0001);
        endpoints.Start.Y.Should().BeApproximately(210, 0.0001);
        endpoints.End.X.Should().BeApproximately(270, 0.0001);
        endpoints.End.Y.Should().BeApproximately(70, 0.0001);
    }

    [Fact]
    public void TryProject_RejectsUnmatchedTargetsCurvedConnectorsAndDegenerateBounds()
    {
        var target = new DrawingShapeModel { SourceDrawingObjectId = 7 };
        var connector = new DrawingShapeModel { Kind = DrawingShapeKind.Line, StartConnectedShapeId = 8 };
        var committed = new LayoutRect(0, 0, 100, 50);
        var preview = new LayoutRect(20, 30, 100, 50);
        var start = new LayoutPoint(0, 0);
        var end = new LayoutPoint(100, 50);

        ConnectorPreviewPlanner.TryProject(target, connector, committed, 0, false, false,
            preview, 0, false, false, start, end, out _).Should().BeFalse();

        connector.StartConnectedShapeId = 7;
        connector.Kind = DrawingShapeKind.CurvedConnector;
        ConnectorPreviewPlanner.TryProject(target, connector, committed, 0, false, false,
            preview, 0, false, false, start, end, out _).Should().BeFalse();

        connector.Kind = DrawingShapeKind.Line;
        ConnectorPreviewPlanner.TryProject(target, connector, new LayoutRect(0, 0, 0, 50), 0, false, false,
            preview, 0, false, false, start, end, out _).Should().BeFalse();
    }
}
