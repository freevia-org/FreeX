using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Inserts editable gradient text as a WordArt drawing shape.</summary>
public sealed class AddWordArtCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly DrawingShapeModel _shape;
    private bool _added;

    public string Label => "Insert WordArt";
    public Guid ShapeId => _shape.Id;

    /// <summary>
    /// Estimates the size of unwrapped WordArt from its longest line and its line count. Shared with text
    /// edits, so an object still at its estimated size keeps fitting its text.
    /// </summary>
    internal static (double Width, double Height) EstimateSize(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        return (Math.Max(220, 96d + lines.Max(line => line.Length) * 18d), 68d + (lines.Length - 1) * 45d);
    }

    public AddWordArtCommand(
        SheetId sheetId,
        CellAddress anchor,
        string text,
        CellColor startColor,
        CellColor endColor,
        CellColor outlineColor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        _sheetId = sheetId;
        var (width, height) = EstimateSize(text);
        _shape = new DrawingShapeModel
        {
            Anchor = anchor,
            Kind = DrawingShapeKind.Rectangle,
            Width = width,
            Height = height,
            HasFill = false,
            FillColor = null,
            OutlineHasNoFill = true,
            IsWordArt = true,
            ShapeText = text,
            ShapeTextFontSizePoints = 28,
            ShapeTextBold = true,
            ShapeTextColor = startColor,
            ShapeTextGradientEndColor = endColor,
            ShapeTextOutlineColor = outlineColor,
            ShapeTextOutlineWidthPoints = 1.25,
            ShapeTextHAlign = DrawingShapeTextHAlign.Center,
            ShapeTextVAnchor = DrawingShapeTextVAnchor.Middle,
            ShapeTextWrap = false,
            ShapeTextInsets = new DrawingShapeTextInsets(0, 0, 0, 0),
        };
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (_shape.Anchor.Sheet != _sheetId)
            return new CommandOutcome(false, "WordArt anchor must be on the target sheet.");
        if (DrawingShapeCommandGuards.RejectInvalidSize(_shape.Width, _shape.Height) is { } invalidSize)
            return invalidSize;

        var sheet = ctx.GetSheet(_sheetId);
        if (DrawingShapeCommandGuards.RejectIfEditObjectsBlocked(sheet) is { } protectedOutcome)
            return protectedOutcome;

        sheet.DrawingShapes.Add(_shape);
        _added = true;
        return new CommandOutcome(true, AffectedCells: [_shape.Anchor]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_added)
            return;

        ctx.GetSheet(_sheetId).DrawingShapes.Remove(_shape);
        _added = false;
    }
}
