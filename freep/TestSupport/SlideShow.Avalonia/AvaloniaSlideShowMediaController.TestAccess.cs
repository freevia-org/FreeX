namespace FreeP.App.Avalonia;

internal sealed partial class AvaloniaSlideShowMediaController
{
    internal string? CaptionTextForTest(uint shapeId) =>
        _slots.FirstOrDefault(slot => slot.ShapeId == shapeId) is { CaptionTrack: not null } slot
            ? slot.CaptionViews.OrderBy(view => view.Key).Select(view => view.Value.Text.Text).FirstOrDefault() ?? string.Empty
            : null;

    internal IReadOnlyList<global::Avalonia.Controls.TextBlock> CaptionViewsForTest(uint shapeId) =>
        _slots.FirstOrDefault(slot => slot.ShapeId == shapeId)?.CaptionViews.OrderBy(view => view.Key)
            .Select(view => view.Value.Text).ToArray() ?? [];

    internal void RefreshCaptionsForTest() => UpdateCaptions();
}
