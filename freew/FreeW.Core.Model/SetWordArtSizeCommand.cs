namespace FreeW.Core.Model;

/// <summary>Sets authored WordArt bounds, restoring absent dimensions on undo.</summary>
public sealed class SetWordArtSizeCommand(int paragraphIndex, int runIndex, double widthPt, double heightPt)
    : IDocumentCommand
{
    private double? _previousWidth;
    private double? _previousHeight;
    private WordArt? _target;

    public string Label => "Resize WordArt";

    public bool HasEffect(IDocumentCommandContext context) =>
        widthPt > 0 && heightPt > 0 && double.IsFinite(widthPt) && double.IsFinite(heightPt)
        && Find(context) is { } art && (art.WidthPt != widthPt || art.HeightPt != heightPt);

    public void Apply(IDocumentCommandContext context)
    {
        if (!HasEffect(context) || Find(context) is not { } art)
            return;
        _target = art;
        _previousWidth = art.WidthPt;
        _previousHeight = art.HeightPt;
        art.WidthPt = widthPt;
        art.HeightPt = heightPt;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_target is not { } art)
            return;
        art.WidthPt = _previousWidth;
        art.HeightPt = _previousHeight;
        _target = null;
    }

    private WordArt? Find(IDocumentCommandContext context) =>
        paragraphIndex >= 0 && paragraphIndex < context.Document.Blocks.Count
        && context.Document.Blocks[paragraphIndex] is Paragraph paragraph
        && runIndex >= 0 && runIndex < paragraph.Runs.Count
            ? paragraph.Runs[runIndex].WordArt : null;
}
