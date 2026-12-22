using FreeP.App.Compositor;

namespace FreeP.App.Host;

public sealed partial class SlideShowMediaController
{
    internal string? CaptionTextForTest(uint shapeId) =>
        _slots.FirstOrDefault(slot => slot.CaptionTrack?.ShapeId == shapeId) is { } slot
            ? slot.CaptionViews.OrderBy(view => view.Key).Select(view => view.Value.Text.Text).FirstOrDefault() ?? string.Empty
            : null;

    internal IReadOnlyList<System.Windows.Controls.TextBlock> CaptionViewsForTest(uint shapeId) =>
        _slots.FirstOrDefault(slot => slot.ShapeId == shapeId)?.CaptionViews.OrderBy(view => view.Key)
            .Select(view => view.Value.Text).ToArray() ?? [];

    internal void RefreshCaptionsForTest(TimeSpan? playbackPosition = null) =>
        UpdateCaptions(playbackPosition);

    internal uint? LastMediaClickShapeIdForTest { get; private set; }

    partial void ObserveMediaClick(SlideShowMediaClickPlan click) =>
        LastMediaClickShapeIdForTest = click.Media?.ShapeId;
}
