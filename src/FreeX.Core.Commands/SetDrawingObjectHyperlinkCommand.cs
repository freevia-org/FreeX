using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class SetDrawingObjectHyperlinkCommand(
    SheetId sheetId, SelectionPaneObjectKind kind, Guid objectId, DrawingObjectHyperlink? hyperlink) : IWorkbookCommand
{
    private DrawingObjectHyperlink? _previous;
    private bool _previousIsSourceLoaded;
    private bool _applied;

    public string Label => hyperlink is null ? "Remove Drawing Hyperlink" : "Set Drawing Hyperlink";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(sheetId);
        var target = FindTarget(sheet);
        if (target is null)
            return new CommandOutcome(false, "Drawing object was not found.");
        if (target.Value.Blocked is { } blocked)
            return blocked;
        if (hyperlink is not null && string.IsNullOrWhiteSpace(hyperlink.Target))
            return new CommandOutcome(false, "Hyperlink target is required.");
        if (target.Value.Link == hyperlink)
            return new CommandOutcome(true, AffectedCells: [], IsNoOp: true);

        _previous = target.Value.Link;
        _previousIsSourceLoaded = target.Value.IsSourceLoaded;
        // The XLSX writer preserves source XML verbatim until an object is marked edited.
        target.Value.Set(hyperlink, false);
        _applied = true;
        return new CommandOutcome(true, AffectedCells: []);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_applied && FindTarget(ctx.GetSheet(sheetId)) is { } target)
        {
            target.Set(_previous, _previousIsSourceLoaded);
            _applied = false;
        }
    }

    private (DrawingObjectHyperlink? Link, bool IsSourceLoaded, CommandOutcome? Blocked, Action<DrawingObjectHyperlink?, bool> Set)? FindTarget(Sheet sheet)
    {
        if (kind == SelectionPaneObjectKind.Shape && DrawingShapeCommandGuards.TryFindShape(sheet, objectId, out var shape))
            return (shape.Hyperlink, shape.IsSourceLoaded, DrawingShapeCommandGuards.RejectIfEditObjectsBlocked(sheet, shape),
                (value, sourceLoaded) => { shape.Hyperlink = value; shape.IsSourceLoaded = sourceLoaded; });
        if (kind == SelectionPaneObjectKind.Picture && PictureCommandGuards.TryFindPicture(sheet, objectId, out var picture))
            return (picture.Hyperlink, picture.IsSourceLoaded, PictureCommandGuards.RejectIfEditObjectsBlocked(sheet, picture),
                (value, sourceLoaded) => { picture.Hyperlink = value; picture.IsSourceLoaded = sourceLoaded; });
        if (kind == SelectionPaneObjectKind.TextBox && TextBoxCommandGuards.TryFindTextBox(sheet, objectId, out var textBox))
            return (textBox.Hyperlink, textBox.IsSourceLoaded, TextBoxCommandGuards.RejectIfEditObjectsBlocked(sheet, textBox),
                (value, sourceLoaded) => { textBox.Hyperlink = value; textBox.IsSourceLoaded = sourceLoaded; });
        return null;
    }
}
