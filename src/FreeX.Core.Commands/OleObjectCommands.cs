using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Inserts a fully embedded worksheet OLE Package and supports undo.</summary>
public sealed class InsertOleObjectCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly OleObjectModel _object;
    private bool _added;

    public string Label => "Insert Object";
    public Guid ObjectId => _object.Id;

    public InsertOleObjectCommand(
        SheetId sheetId,
        CellAddress anchor,
        DrawingAnchorRange anchorRange,
        string fileName,
        byte[] packageBytes,
        byte[] previewImageBytes,
        string previewContentType = "image/png")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(packageBytes);
        ArgumentNullException.ThrowIfNull(previewImageBytes);
        _sheetId = sheetId;
        _object = new OleObjectModel
        {
            ProgId = "Package",
            FileName = Path.GetFileName(fileName.Replace('\\', '/')),
            EmbeddedPackageBytes = packageBytes.ToArray(),
            PreviewImageBytes = previewImageBytes.ToArray(),
            PreviewContentType = previewContentType,
            DisplayAsIcon = true,
            Anchor = anchorRange,
        };
        Anchor = anchor;
    }

    public CellAddress Anchor { get; }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (Anchor.Sheet != _sheetId)
            return new CommandOutcome(false, "Object anchor must be on the target sheet.");
        if (_object.EmbeddedPackageBytes is not { Length: > 0 })
            return new CommandOutcome(false, "Embedded object data cannot be empty.");
        if (_object.PreviewImageBytes is not { Length: > 0 })
            return new CommandOutcome(false, "Object preview image cannot be empty.");

        var sheet = ctx.GetSheet(_sheetId);
        if (PictureCommandGuards.RejectIfEditObjectsBlocked(sheet) is { } protectedOutcome)
            return protectedOutcome;

        if (sheet.OleObjects.Contains(_object))
            return new CommandOutcome(true, IsNoOp: true);

        if (_object.ShapeId is { } shapeId)
            sheet.DeletedAuthoredOleObjectShapeIds.Remove(shapeId);
        _object.IsSourceLoaded = false;
        sheet.OleObjects.Add(_object);
        _added = true;
        return new CommandOutcome(true, AffectedCells: [Anchor]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_added)
            return;
        var sheet = ctx.GetSheet(_sheetId);
        sheet.OleObjects.Remove(_object);
        if (_object.ShapeId is { } shapeId)
            sheet.DeletedAuthoredOleObjectShapeIds.Add(shapeId);
        _added = false;
    }
}
