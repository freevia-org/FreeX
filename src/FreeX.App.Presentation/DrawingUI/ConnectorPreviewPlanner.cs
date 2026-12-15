using Free.Shared.Drawing;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.DrawingUI;

/// <summary>
/// Projects the endpoints of a straight connector while its attached shape is being transformed.
/// This is render-only geometry: it never changes either model and leaves unattached endpoints in
/// their committed position.
/// </summary>
public static class ConnectorPreviewPlanner
{
    public static bool TryProject(
        DrawingShapeModel target,
        DrawingShapeModel connector,
        LayoutRect targetCommittedBounds,
        double targetCommittedRotationDegrees,
        bool targetCommittedFlipHorizontal,
        bool targetCommittedFlipVertical,
        LayoutRect targetPreviewBounds,
        double targetPreviewRotationDegrees,
        bool targetPreviewFlipHorizontal,
        bool targetPreviewFlipVertical,
        LayoutPoint committedStart,
        LayoutPoint committedEnd,
        out ConnectorPreviewEndpoints endpoints)
    {
        endpoints = default;
        if (connector.Kind != DrawingShapeKind.Line ||
            target.SourceDrawingObjectId is not { } targetDrawingId ||
            !IsFinitePositive(targetCommittedBounds.Width) ||
            !IsFinitePositive(targetCommittedBounds.Height) ||
            !IsFinitePositive(targetPreviewBounds.Width) ||
            !IsFinitePositive(targetPreviewBounds.Height) ||
            !double.IsFinite(targetCommittedRotationDegrees) ||
            !double.IsFinite(targetPreviewRotationDegrees) ||
            !IsFinite(committedStart) || !IsFinite(committedEnd))
        {
            return false;
        }

        var startAttached = connector.StartConnectedShapeId == targetDrawingId;
        var endAttached = connector.EndConnectedShapeId == targetDrawingId;
        if (!startAttached && !endAttached)
            return false;

        var start = startAttached
            ? ProjectAttachedPoint(
                committedStart,
                targetCommittedBounds,
                targetCommittedRotationDegrees,
                targetCommittedFlipHorizontal,
                targetCommittedFlipVertical,
                targetPreviewBounds,
                targetPreviewRotationDegrees,
                targetPreviewFlipHorizontal,
                targetPreviewFlipVertical)
            : committedStart;
        var end = endAttached
            ? ProjectAttachedPoint(
                committedEnd,
                targetCommittedBounds,
                targetCommittedRotationDegrees,
                targetCommittedFlipHorizontal,
                targetCommittedFlipVertical,
                targetPreviewBounds,
                targetPreviewRotationDegrees,
                targetPreviewFlipHorizontal,
                targetPreviewFlipVertical)
            : committedEnd;

        if (!IsFinite(start) || !IsFinite(end))
            return false;

        endpoints = new ConnectorPreviewEndpoints(start, end);
        return true;
    }

    private static LayoutPoint ProjectAttachedPoint(
        LayoutPoint point,
        LayoutRect committedBounds,
        double committedRotationDegrees,
        bool committedFlipHorizontal,
        bool committedFlipVertical,
        LayoutRect previewBounds,
        double previewRotationDegrees,
        bool previewFlipHorizontal,
        bool previewFlipVertical)
    {
        var local = DrawingObjectInteractionPlanner.RotatePointAroundCenter(
            point, committedBounds, -committedRotationDegrees);
        if (committedFlipHorizontal)
            local = local with { X = committedBounds.Left + committedBounds.Right - local.X };
        if (committedFlipVertical)
            local = local with { Y = committedBounds.Top + committedBounds.Bottom - local.Y };

        var normalizedX = (local.X - committedBounds.Left) / committedBounds.Width;
        var normalizedY = (local.Y - committedBounds.Top) / committedBounds.Height;
        var projected = new LayoutPoint(
            previewBounds.Left + normalizedX * previewBounds.Width,
            previewBounds.Top + normalizedY * previewBounds.Height);
        if (previewFlipHorizontal)
            projected = projected with { X = previewBounds.Left + previewBounds.Right - projected.X };
        if (previewFlipVertical)
            projected = projected with { Y = previewBounds.Top + previewBounds.Bottom - projected.Y };

        return DrawingObjectInteractionPlanner.RotatePointAroundCenter(
            projected, previewBounds, previewRotationDegrees);
    }

    private static bool IsFinitePositive(double value) => double.IsFinite(value) && value > 0;

    private static bool IsFinite(LayoutPoint point) => double.IsFinite(point.X) && double.IsFinite(point.Y);
}

public readonly record struct ConnectorPreviewEndpoints(LayoutPoint Start, LayoutPoint End);
