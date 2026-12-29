using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class SetSelectionPaneObjectVisibilityCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly SelectionPaneObjectKind _kind;
    private readonly Guid _objectId;
    private readonly bool _isVisible;
    private bool _previous;
    private bool _applied;

    public string Label => "Object Visibility";

    public SetSelectionPaneObjectVisibilityCommand(
        SheetId sheetId,
        SelectionPaneObjectKind kind,
        Guid objectId,
        bool isVisible)
    {
        _sheetId = sheetId;
        _kind = kind;
        _objectId = objectId;
        _isVisible = isVisible;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        var target = SelectionPaneObjectAccess.Find(sheet, _kind, _objectId);
        if (target is null)
            return SelectionPaneObjectAccess.ObjectNotFound();

        if (SelectionPaneObjectAccess.RejectIfEditObjectsBlocked(sheet, target) is { } protectedOutcome)
            return protectedOutcome;

        if (!target.SupportsVisibility)
            return new CommandOutcome(false, "Object visibility cannot be edited for this object.");

        // r228: an equal-value setter with an eye icon on top of it. The Selection pane shows each
        // object's current visibility, and the shells also drive this from a Show All / Hide All
        // sweep that sets every object to the same value -- so the objects already in that state
        // reach here unchanged, one wasted undo entry each.
        if (target.IsVisible == _isVisible)
            return new CommandOutcome(true, AffectedCells: [target.Anchor], IsNoOp: true);

        _previous = target.IsVisible;
        target.IsVisible = _isVisible;
        _applied = true;
        return new CommandOutcome(true, AffectedCells: [target.Anchor]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied)
            return;

        var target = SelectionPaneObjectAccess.Find(ctx.GetSheet(_sheetId), _kind, _objectId);
        if (target is null)
            return;

        target.IsVisible = _previous;
        _applied = false;
    }
}

public sealed class MoveSelectionPaneObjectCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly SelectionPaneObjectKind _kind;
    private readonly Guid _objectId;
    private readonly bool _forward;
    private List<DrawingObjectZOrderEntry>? _previousDrawingOrder;
    private bool _hadExplicitDrawingOrder;

    public string Label => _forward ? "Bring Forward" : "Send Backward";

    public MoveSelectionPaneObjectCommand(SheetId sheetId, SelectionPaneObjectKind kind, Guid objectId, bool forward)
    {
        _sheetId = sheetId;
        _kind = kind;
        _objectId = objectId;
        _forward = forward;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);

        // R62-meta-1: every supported kind moves through the same DrawingObjectZOrder-backed path.
        // The old behaviour swapped the object inside its own per-kind list (sheet.Charts,
        // sheet.Pictures, ...) and never touched DrawingObjectZOrder, so Bring Forward/Send
        // Backward had zero effect on an object's position relative to the other kinds sharing the
        // same drawing stack. That per-list routing has no callers left and is gone (r227); the
        // per-kind Revert that undid those list swaps went with it.
        return _kind switch
        {
            SelectionPaneObjectKind.Chart or
                SelectionPaneObjectKind.Picture or
                SelectionPaneObjectKind.TextBox or
                SelectionPaneObjectKind.Shape or SelectionPaneObjectKind.OleObject => MoveDrawingObject(sheet),
            // R113-model-drawing-object-lock-1-1: the per-object Locked check lives inside
            // MoveDrawingObject (it needs the resolved object); an unsupported kind has no object to
            // consult, so it keeps the original sheet-only protection check ahead of its error.
            _ => SelectionPaneObjectAccess.RejectIfEditObjectsBlocked(sheet)
                ?? new CommandOutcome(false, "Selection pane object kind is not supported.")
        };
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previousDrawingOrder is not null)
        {
            var drawingSheet = ctx.GetSheet(_sheetId);
            drawingSheet.DrawingObjectZOrder.Clear();
            if (_hadExplicitDrawingOrder)
                drawingSheet.DrawingObjectZOrder.AddRange(_previousDrawingOrder);
            _previousDrawingOrder = null;
            _hadExplicitDrawingOrder = false;
            return;
        }
    }

    private CommandOutcome MoveDrawingObject(Sheet sheet)
    {
        var target = SelectionPaneObjectAccess.Find(sheet, _kind, _objectId);
        if (target is null)
            return SelectionPaneObjectAccess.ObjectNotFound();

        if (SelectionPaneObjectAccess.RejectIfEditObjectsBlocked(sheet, target) is { } protectedOutcome)
            return protectedOutcome;

        var entry = new DrawingObjectZOrderEntry(_kind, _objectId);
        if (!DrawingObjectZOrder.ContainsObject(sheet, entry))
            return SelectionPaneObjectAccess.ObjectNotFound();

        var normalizedOrder = DrawingObjectZOrder.GetNormalizedOrder(sheet);
        var index = FindDrawingOrderIndex(normalizedOrder, entry);
        if (index < 0)
            return SelectionPaneObjectAccess.ObjectNotFound();

        var toIndex = _forward ? index + 1 : index - 1;
        if (toIndex < 0 || toIndex >= normalizedOrder.Count)
            return new CommandOutcome(true, IsNoOp: true); // already at the front/back: no undo entry, so redo survives

        var adjacent = normalizedOrder[toIndex];
        if (!DrawingObjectZOrder.CanExchangeAdjacent(sheet, entry, adjacent))
            return new CommandOutcome(false, "This OLE object's drawing order cannot be changed.");

        _hadExplicitDrawingOrder = sheet.DrawingObjectZOrder.Count > 0;
        _previousDrawingOrder = sheet.DrawingObjectZOrder.ToList();
        sheet.DrawingObjectZOrder.Clear();
        sheet.DrawingObjectZOrder.AddRange(normalizedOrder);
        (sheet.DrawingObjectZOrder[index], sheet.DrawingObjectZOrder[toIndex]) =
            (sheet.DrawingObjectZOrder[toIndex], sheet.DrawingObjectZOrder[index]);
        return new CommandOutcome(true, AffectedCells: GetAffectedCells(sheet));
    }

    private static int FindDrawingOrderIndex(
        IReadOnlyList<DrawingObjectZOrderEntry> order,
        DrawingObjectZOrderEntry entry)
    {
        for (var index = 0; index < order.Count; index++)
        {
            if (order[index] == entry)
                return index;
        }

        return -1;
    }

    private IReadOnlyList<CellAddress> GetAffectedCells(Sheet sheet) =>
        SelectionPaneObjectAccess.Find(sheet, _kind, _objectId) is { } target
            ? [target.Anchor]
            : [];
}

public sealed class RenameSelectionPaneObjectCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly SelectionPaneObjectKind _kind;
    private readonly Guid _objectId;
    private readonly string _newName;
    private string? _previousName;
    private bool _previousIsSourceLoaded;
    // r320: the source anchor name this rename superseded, so Revert can un-supersede it.
    private string? _supersededSourceName;
    private bool _applied;

    public string Label => "Rename Object";

    public RenameSelectionPaneObjectCommand(
        SheetId sheetId,
        SelectionPaneObjectKind kind,
        Guid objectId,
        string newName)
    {
        _sheetId = sheetId;
        _kind = kind;
        _objectId = objectId;
        _newName = newName.Trim();
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (string.IsNullOrWhiteSpace(_newName))
            return new CommandOutcome(false, "Object name cannot be blank.");

        var sheet = ctx.GetSheet(_sheetId);
        var target = SelectionPaneObjectAccess.Find(sheet, _kind, _objectId);
        if (target is null)
            return SelectionPaneObjectAccess.ObjectNotFound();

        if (SelectionPaneObjectAccess.RejectIfEditObjectsBlocked(sheet, target) is { } protectedOutcome)
            return protectedOutcome;

        if (_kind == SelectionPaneObjectKind.OleObject)
        {
            var ole = sheet.OleObjects.Find(item => item.Id == _objectId)!;
            if (!ole.CanRename)
                return new CommandOutcome(false, "Object renaming is not supported.");
            if (string.Equals(ole.ShapeName, _newName, StringComparison.Ordinal))
                return new CommandOutcome(true, AffectedCells: [target.Anchor], IsNoOp: true);
            _previousName = ole.ShapeName;
            ole.ShapeName = _newName;
            ole.IsNameDirty = true;
            _applied = true;
            return new CommandOutcome(true, AffectedCells: [target.Anchor]);
        }

        // r217: this one is worse than a phantom undo entry. The R124 comment below deliberately
        // clears IsSourceLoaded so the writer regenerates the anchor under the new name -- correct
        // for a real rename, but on a rename to the SAME name (the pane edits in place, so pressing
        // Enter on an unchanged label lands here) it throws away a loaded object's original anchor
        // XML and re-synthesises it for no reason. Compared ordinal against the already-trimmed
        // _newName; a case-only rename is a real rename and still takes the path below.
        if (string.Equals(target.Name, _newName, StringComparison.Ordinal))
            return new CommandOutcome(true, AffectedCells: [target.Anchor], IsNoOp: true);

        _previousName = target.Name;
        _previousIsSourceLoaded = target.IsSourceLoaded;
        target.Name = _newName;
        // R124-selection-pane-rename-1-1: GetRewrittenSourceObjectNames's own doc comment
        // (XlsxWorksheetDrawingObjectWriter.cs) says no edit that keeps IsSourceLoaded set may
        // also rename the object, because the writer's name-based classification then puts the
        // NEW name into sourceLoadedNames while the merger copies the anchor bearing the OLD name
        // through verbatim (XlsxWorksheetDrawingPartMerger.MergeDrawingPart) -- silently discarding
        // the rename on save. Clear the gate so the writer regenerates a fresh anchor carrying the
        // new name, mirroring what DrawingShapeFormatCommands/TextBoxCommands already do for
        // format edits. Chart's IsSourceLoaded is a permanent no-op (see the property doc), so this
        // is scoped to Picture/TextBox/Shape exactly as the defect requires.
        target.IsSourceLoaded = false;

        // r320: clearing the gate above makes the writer emit a fresh anchor under the NEW name, but
        // it does not tell the merger to drop the original anchor, which still bears the OLD one.
        // GetRewrittenSourceObjectNames supersedes a source anchor by matching the model's CURRENT
        // name, so after a rename nothing matches the original and it is copied through beside the
        // regenerated object: renaming a loaded picture, text box or shape DUPLICATED it, and again
        // on every subsequent rename. R124 fixed the rename being discarded and turned it into this.
        // DeletedSourceDrawingObjectNames is exactly the channel for "keep this original anchor out
        // of the merge", so the old name goes there.
        // When another object has the old name, the save tells the two apart by id instead.
        if (_previousIsSourceLoaded && !string.IsNullOrWhiteSpace(_previousName) &&
            !DeletedDrawingObjectTombstone.IsReplacedById(sheet, _kind, _objectId, _previousName))
        {
            sheet.DeletedSourceDrawingObjectNames.Add(_previousName);
            _supersededSourceName = _previousName;
        }

        _applied = true;
        return new CommandOutcome(true, AffectedCells: [target.Anchor]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied)
            return;

        var sheet = ctx.GetSheet(_sheetId);
        var target = SelectionPaneObjectAccess.Find(sheet, _kind, _objectId);
        if (target is null)
            return;

        if (_kind == SelectionPaneObjectKind.OleObject)
        {
            var ole = sheet.OleObjects.Find(item => item.Id == _objectId)!;
            ole.ShapeName = _previousName;
            ole.IsNameDirty = true;
            _applied = false;
            return;
        }

        // Undo restores the original name, so the original anchor must stop being superseded --
        // otherwise undoing a rename would delete the object's source XML instead of restoring it.
        if (_supersededSourceName is { } supersededName)
        {
            sheet.DeletedSourceDrawingObjectNames.Remove(supersededName);
            _supersededSourceName = null;
        }

        target.Name = _previousName;
        // One of two same-named objects is written again with its loaded id under the new name, and a
        // save may already have put that anchor in the file; it stays written from the model (now with
        // the old name again) rather than going back to a kept anchor that has the new name.
        target.IsSourceLoaded = _previousIsSourceLoaded &&
            (_previousName is null || !DeletedDrawingObjectTombstone.IsReplacedById(sheet, _kind, _objectId, _previousName));
        _previousName = null;
        _applied = false;
    }
}

internal static class SelectionPaneObjectAccess
{
    private const string ObjectNotFoundMessage = "Selection pane object was not found.";

    public static CommandOutcome? RejectIfEditObjectsBlocked(Sheet sheet) =>
        CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.EditObjects);

    /// <summary>
    /// R113-model-drawing-object-lock-1-1: object-aware companion to
    /// <see cref="RejectIfEditObjectsBlocked(Sheet)"/>, mirroring the per-object overloads R111/R112
    /// added to <see cref="PictureCommandGuards"/>, <see cref="ChartCommandGuards"/>,
    /// <see cref="DrawingShapeCommandGuards"/> and <see cref="TextBoxCommandGuards"/>. The selection
    /// pane commands operate on one already-resolved object, so they must honour that object's
    /// author-set Locked flag: an unlocked object (<c>Locked == false</c>) stays showable/hideable,
    /// re-orderable and renameable even while the sheet blocks "Edit objects", matching Excel's
    /// Format Object &gt; Properties &gt; Locked checkbox. A locked object (the default) is rejected
    /// exactly like the sheet-only overload.
    /// </summary>
    public static CommandOutcome? RejectIfEditObjectsBlocked(Sheet sheet, SelectionPaneObjectRef target) =>
        target.Locked ? RejectIfEditObjectsBlocked(sheet) : null;

    public static CommandOutcome ObjectNotFound() =>
        new(false, ObjectNotFoundMessage);

    public static List<SelectionPaneObjectRef> GetList(Sheet sheet, SelectionPaneObjectKind kind) =>
        kind switch
        {
            SelectionPaneObjectKind.OleObject => sheet.OleObjects
                .Select(item => new SelectionPaneObjectRef(
                    item.Id,
                    item.Anchor is { } anchor
                        ? new CellAddress(sheet.Id, Math.Min(anchor.From.Row, CellAddress.MaxRow - 1) + 1,
                            Math.Min(anchor.From.Column, CellAddress.MaxCol - 1) + 1)
                        : new CellAddress(sheet.Id, 1, 1),
                    () => item.IsVisible,
                    value => { item.IsVisible = value; item.IsVisibilityDirty = true; },
                    () => null,
                    _ => { },
                    () => true,
                    null,
                    null,
                    () => item.CanSetVisibility))
                .ToList(),
            SelectionPaneObjectKind.Chart => sheet.Charts
                .Select(chart => new SelectionPaneObjectRef(
                    chart.Id,
                    chart.DataRange.Start,
                    () => chart.IsVisible,
                    value => chart.IsVisible = value,
                    () => chart.Name,
                    value => chart.Name = value,
                    () => chart.Locked,
                    // R124-selection-pane-rename-1-1: Chart has no IsSourceLoaded gate --
                    // XlsxWorksheetChartWriter always fully regenerates chart anchors from the
                    // model, so there is nothing to invalidate here.
                    null,
                    null))
                .ToList(),
            SelectionPaneObjectKind.Picture => sheet.Pictures
                .Select(picture => new SelectionPaneObjectRef(
                    picture.Id,
                    picture.Anchor,
                    () => picture.IsVisible,
                    value => picture.IsVisible = value,
                    () => picture.Name,
                    value => picture.Name = value,
                    () => picture.Locked,
                    () => picture.IsSourceLoaded,
                    value => picture.IsSourceLoaded = value))
                .ToList(),
            SelectionPaneObjectKind.TextBox => sheet.TextBoxes
                .Select(textBox => new SelectionPaneObjectRef(
                    textBox.Id,
                    textBox.Anchor,
                    () => textBox.IsVisible,
                    value => textBox.IsVisible = value,
                    () => textBox.Name,
                    value => textBox.Name = value,
                    () => textBox.Locked,
                    () => textBox.IsSourceLoaded,
                    value => textBox.IsSourceLoaded = value))
                .ToList(),
            SelectionPaneObjectKind.Shape => sheet.DrawingShapes
                .Select(shape => new SelectionPaneObjectRef(
                    shape.Id,
                    shape.Anchor,
                    () => shape.IsVisible,
                    value => shape.IsVisible = value,
                    () => shape.Name,
                    value => shape.Name = value,
                    () => shape.Locked,
                    () => shape.IsSourceLoaded,
                    value => shape.IsSourceLoaded = value))
                .ToList(),
            _ => []
        };

    public static SelectionPaneObjectRef? Find(Sheet sheet, SelectionPaneObjectKind kind, Guid objectId)
    {
        foreach (var item in GetList(sheet, kind))
        {
            if (item.Id == objectId)
                return item;
        }

        return null;
    }
}

internal sealed record SelectionPaneObjectRef(
    Guid Id,
    CellAddress Anchor,
    Func<bool> GetVisibility,
    Action<bool> SetVisibility,
    Func<string?> GetName,
    Action<string?> SetName,
    Func<bool> GetLocked,
    Func<bool>? GetIsSourceLoaded,
    Action<bool>? SetIsSourceLoaded,
    Func<bool>? GetCanSetVisibility = null)
{
    /// <summary>
    /// R113-model-drawing-object-lock-1-1: the underlying model's per-object Locked flag, so the
    /// selection pane commands can use
    /// <see cref="SelectionPaneObjectAccess.RejectIfEditObjectsBlocked(Sheet, SelectionPaneObjectRef)"/>.
    /// </summary>
    public bool Locked => GetLocked();

    public bool SupportsVisibility => GetCanSetVisibility?.Invoke() ?? true;

    public bool IsVisible
    {
        get => GetVisibility();
        set => SetVisibility(value);
    }

    public string? Name
    {
        get => GetName();
        set => SetName(value);
    }

    /// <summary>
    /// R124-selection-pane-rename-1-1: the object's IsSourceLoaded gate (Picture/TextBox/Shape
    /// only -- null accessors for Chart, which has no such flag; reads as <c>false</c> there).
    /// Any command that mutates something the writer keys off of while a source-loaded anchor
    /// would otherwise be copied verbatim (see
    /// XlsxWorksheetDrawingObjectWriter.GetRewrittenSourceObjectNames's doc comment) must clear
    /// this so the writer regenerates a fresh anchor instead of silently discarding the edit on
    /// save.
    /// </summary>
    public bool IsSourceLoaded
    {
        get => GetIsSourceLoaded?.Invoke() ?? false;
        set => SetIsSourceLoaded?.Invoke(value);
    }
}
