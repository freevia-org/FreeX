using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Shapes;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.DrawingUI;

/// <summary>
/// Applies a shape transform and keeps straight-line connector endpoints attached to that shape.
/// The attachment point is captured from the loaded geometry and stored as a normalized local point,
/// so this does not guess DrawingML preset connection-site locations.
/// </summary>
internal sealed class RerouteConnectedLineCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly Guid _shapeId;
    private readonly IWorkbookCommand _shapeCommand;
    private ConnectorState[] _previousConnectors = [];
    private bool _applied;

    public RerouteConnectedLineCommand(SheetId sheetId, Guid shapeId, IWorkbookCommand shapeCommand)
    {
        _sheetId = sheetId;
        _shapeId = shapeId;
        _shapeCommand = shapeCommand;
    }

    public string Label => _shapeCommand.Label;

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        var target = sheet.DrawingShapes.FirstOrDefault(shape => shape.Id == _shapeId);
        if (target is null)
            return _shapeCommand.Apply(ctx);

        var attachments = CaptureAttachments(sheet, target);
        var outcome = _shapeCommand.Apply(ctx);
        if (!outcome.Success || outcome.IsNoOp)
            return outcome;

        var targetBounds = GetBounds(sheet, target);
        _previousConnectors = [];
        var affected = outcome.AffectedCells?.ToList() ?? [];
        foreach (var attachment in attachments)
        {
            var connector = attachment.Connector;
            _previousConnectors = [.. _previousConnectors, ConnectorState.Capture(connector)];

            var start = attachment.Start is { } startLocal
                ? TransformLocalPoint(target, targetBounds, startLocal)
                : attachment.StartPoint;
            var end = attachment.End is { } endLocal
                ? TransformLocalPoint(target, targetBounds, endLocal)
                : attachment.EndPoint;

            SetLineEndpoints(sheet, connector, start, end);
            if (!affected.Contains(connector.Anchor))
                affected.Add(connector.Anchor);
        }

        _applied = true;
        return outcome with { AffectedCells = affected };
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied)
            return;

        _shapeCommand.Revert(ctx);
        foreach (var previous in _previousConnectors)
            previous.Restore();
        _applied = false;
    }

    private static List<ConnectorAttachment> CaptureAttachments(Sheet sheet, DrawingShapeModel target)
    {
        if (target.SourceDrawingObjectId is not { } targetDrawingId ||
            !IsFinitePositive(target.Width) || !IsFinitePositive(target.Height))
        {
            return [];
        }

        var targetBounds = GetBounds(sheet, target);
        var result = new List<ConnectorAttachment>();
        foreach (var connector in sheet.DrawingShapes)
        {
            if (connector.Kind != DrawingShapeKind.Line ||
                (!connector.StartConnectedShapeId.HasValue || connector.StartConnectedShapeId != targetDrawingId) &&
                (!connector.EndConnectedShapeId.HasValue || connector.EndConnectedShapeId != targetDrawingId))
            {
                continue;
            }

            var connectorBounds = GetBounds(sheet, connector);
            var (startPoint, endPoint) = GetLineEndpoints(connector, connectorBounds);
            var start = connector.StartConnectedShapeId == targetDrawingId
                ? TryGetNormalizedLocalPoint(target, targetBounds, startPoint)
                : null;
            var end = connector.EndConnectedShapeId == targetDrawingId
                ? TryGetNormalizedLocalPoint(target, targetBounds, endPoint)
                : null;

            if (connector.StartConnectedShapeId == targetDrawingId && start is null ||
                connector.EndConnectedShapeId == targetDrawingId && end is null)
            {
                continue;
            }

            result.Add(new ConnectorAttachment(connector, start, end, startPoint, endPoint));
        }

        return result;
    }

    private static LayoutPoint? TryGetNormalizedLocalPoint(
        DrawingShapeModel target,
        LayoutRect bounds,
        LayoutPoint worldPoint)
    {
        if (!IsFinitePositive(target.Width) || !IsFinitePositive(target.Height))
            return null;

        var unrotated = DrawingObjectInteractionPlanner.RotatePointAroundCenter(
            worldPoint, bounds, -target.RotationDegrees);
        var localX = target.FlipHorizontal ? bounds.Right - unrotated.X : unrotated.X;
        var localY = target.FlipVertical ? bounds.Bottom - unrotated.Y : unrotated.Y;
        return new LayoutPoint((localX - bounds.Left) / target.Width, (localY - bounds.Top) / target.Height);
    }

    private static LayoutPoint TransformLocalPoint(
        DrawingShapeModel target,
        LayoutRect bounds,
        LayoutPoint normalizedPoint)
    {
        var x = bounds.Left + normalizedPoint.X * target.Width;
        var y = bounds.Top + normalizedPoint.Y * target.Height;
        if (target.FlipHorizontal)
            x = bounds.Left + bounds.Right - x;
        if (target.FlipVertical)
            y = bounds.Top + bounds.Bottom - y;

        return DrawingObjectInteractionPlanner.RotatePointAroundCenter(
            new LayoutPoint(x, y), bounds, target.RotationDegrees);
    }

    private static (LayoutPoint Start, LayoutPoint End) GetLineEndpoints(
        DrawingShapeModel connector,
        LayoutRect bounds)
    {
        var (start, end, _) = ArrowheadGeometry.LineEndpoints(
            bounds.Left,
            bounds.Top,
            connector.Width,
            connector.Height,
            connector.FlipHorizontal,
            connector.FlipVertical,
            connector.Kind);
        return (
            DrawingObjectInteractionPlanner.RotatePointAroundCenter(start, bounds, connector.RotationDegrees),
            DrawingObjectInteractionPlanner.RotatePointAroundCenter(end, bounds, connector.RotationDegrees));
    }

    private static void SetLineEndpoints(
        Sheet sheet,
        DrawingShapeModel connector,
        LayoutPoint start,
        LayoutPoint end)
    {
        var bounds = LayoutRect.FromCorners(start.X, start.Y, end.X, end.Y);
        var anchorLeft = ChartAnchorGeometry.SumColumnPixels(sheet, 1, connector.Anchor.Col - 1);
        var anchorTop = ChartAnchorGeometry.SumRowPixels(sheet, 1, connector.Anchor.Row - 1);

        connector.AnchorOffsetX = bounds.Left - anchorLeft;
        connector.AnchorOffsetY = bounds.Top - anchorTop;
        connector.Width = bounds.Width;
        connector.Height = bounds.Height;
        connector.FlipHorizontal = start.X > end.X;
        connector.FlipVertical = start.Y > end.Y;
        connector.RotationDegrees = 0;
        connector.IsSourceLoaded = false;
    }

    private static LayoutRect GetBounds(Sheet sheet, DrawingShapeModel shape)
    {
        var left = ChartAnchorGeometry.SumColumnPixels(sheet, 1, shape.Anchor.Col - 1) + shape.AnchorOffsetX;
        var top = ChartAnchorGeometry.SumRowPixels(sheet, 1, shape.Anchor.Row - 1) + shape.AnchorOffsetY;
        return new LayoutRect(left, top, shape.Width, shape.Height);
    }

    private static bool IsFinitePositive(double value) => double.IsFinite(value) && value > 0;

    private sealed record ConnectorAttachment(
        DrawingShapeModel Connector,
        LayoutPoint? Start,
        LayoutPoint? End,
        LayoutPoint StartPoint,
        LayoutPoint EndPoint);

    private sealed record ConnectorState(
        DrawingShapeModel Connector,
        CellAddress Anchor,
        double AnchorOffsetX,
        double AnchorOffsetY,
        double Width,
        double Height,
        double RotationDegrees,
        bool FlipHorizontal,
        bool FlipVertical,
        bool IsSourceLoaded)
    {
        public static ConnectorState Capture(DrawingShapeModel connector) => new(
            connector,
            connector.Anchor,
            connector.AnchorOffsetX,
            connector.AnchorOffsetY,
            connector.Width,
            connector.Height,
            connector.RotationDegrees,
            connector.FlipHorizontal,
            connector.FlipVertical,
            connector.IsSourceLoaded);

        public void Restore()
        {
            Connector.Anchor = Anchor;
            Connector.AnchorOffsetX = AnchorOffsetX;
            Connector.AnchorOffsetY = AnchorOffsetY;
            Connector.Width = Width;
            Connector.Height = Height;
            Connector.RotationDegrees = RotationDegrees;
            Connector.FlipHorizontal = FlipHorizontal;
            Connector.FlipVertical = FlipVertical;
            Connector.IsSourceLoaded = IsSourceLoaded;
        }
    }
}
