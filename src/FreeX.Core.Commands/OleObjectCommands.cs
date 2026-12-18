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
        string previewContentType = "image/png",
        bool displayAsIcon = true)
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
            DisplayAsIcon = displayAsIcon,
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
            sheet.DeletedOleObjectShapeIds.Remove(shapeId);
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
            sheet.DeletedOleObjectShapeIds.Add(shapeId);
        _added = false;
    }
}

/// <summary>Changes the worksheet anchor of an OLE object without changing its payload.</summary>
public sealed class SetOleObjectAnchorCommand(SheetId sheetId, Guid objectId, DrawingAnchorRange anchor) : IWorkbookCommand
{
    private DrawingAnchorRange? _previous;
    private bool _applied;

    public string Label => "Move or Resize Object";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(sheetId);
        if (PictureCommandGuards.RejectIfEditObjectsBlocked(sheet) is { } blocked)
            return blocked;
        var item = sheet.OleObjects.Find(o => o.Id == objectId);
        if (item is null)
            return new CommandOutcome(false, "Object not found.");
        if (!IsValid(anchor))
            return new CommandOutcome(false, "Invalid object anchor.");
        if (item.Anchor == anchor)
            return new CommandOutcome(true, IsNoOp: true);

        _previous = item.Anchor;
        item.Anchor = anchor;
        item.IsAnchorDirty = true;
        _applied = true;
        return new CommandOutcome(true);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied)
            return;
        var item = ctx.GetSheet(sheetId).OleObjects.Find(o => o.Id == objectId);
        if (item is not null)
        {
            item.Anchor = _previous;
            item.IsAnchorDirty = true;
        }
        _applied = false;
    }

    private static bool IsValid(DrawingAnchorRange? range) =>
        range is not null &&
        IsPointValid(range.From) && IsPointValid(range.To) &&
        (range.To.Column > range.From.Column ||
         range.To.Column == range.From.Column && range.To.ColumnOffsetEmu > range.From.ColumnOffsetEmu) &&
        (range.To.Row > range.From.Row ||
         range.To.Row == range.From.Row && range.To.RowOffsetEmu > range.From.RowOffsetEmu);

    private static bool IsPointValid(DrawingAnchorPoint point) =>
        point.Column < CellAddress.MaxCol && point.Row < CellAddress.MaxRow &&
        point.ColumnOffsetEmu >= 0 && point.RowOffsetEmu >= 0;
}
