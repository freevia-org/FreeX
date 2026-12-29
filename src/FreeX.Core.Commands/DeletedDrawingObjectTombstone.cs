using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Records a deleted picture, text box or shape so the next save leaves its anchor out of the
/// drawing it was loaded from. The record is by name, except when another object on the sheet has
/// the same name: a name would then drop that object's anchor too, so an object still kept as the
/// file had it is recorded by its <c>cNvPr</c> id instead.
/// </summary>
internal static class DeletedDrawingObjectTombstone
{
    public static (string? Name, int? Id) Record(Sheet sheet, string? name, int? sourceObjectId, bool isSourceLoaded)
    {
        if (string.IsNullOrWhiteSpace(name))
            return (null, null);

        if (isSourceLoaded && sourceObjectId is { } id && IsNameShared(sheet, name))
        {
            sheet.DeletedSourceDrawingObjectIds.Add(new DeletedDrawingObjectId(id, name));
            return (null, id);
        }

        sheet.DeletedSourceDrawingObjectNames.Add(name);
        return (name, null);
    }

    public static (string? Name, int? Id) Record(Sheet sheet, PictureModel picture) =>
        Record(sheet, picture.SourceXlsxName ?? picture.Name, picture.SourceXlsxObjectId, picture.IsSourceLoaded);

    public static (string? Name, int? Id) Record(Sheet sheet, TextBoxModel textBox) =>
        Record(sheet, textBox.Name, textBox.SourceXlsxObjectId, textBox.IsSourceLoaded);

    public static (string? Name, int? Id) Record(Sheet sheet, DrawingShapeModel shape) =>
        Record(sheet, shape.Name, shape.SourceDrawingObjectId, shape.IsSourceLoaded);

    public static void Remove(Sheet sheet, (string? Name, int? Id) record)
    {
        if (record.Name is { } name)
            sheet.DeletedSourceDrawingObjectNames.Remove(name);
        if (record.Id is { } id)
        {
            var index = sheet.DeletedSourceDrawingObjectIds.FindIndex(item => item.Id == id);
            if (index >= 0)
                sheet.DeletedSourceDrawingObjectIds.RemoveAt(index);
        }
    }

    /// <summary>
    /// A renamed object that was loaded with a cNvPr id and whose old name another object on the sheet
    /// has: the save writes it with that id and replaces the anchor with that id, so its old name must
    /// not be recorded (that would leave out the other object's anchor too).
    /// </summary>
    public static bool IsReplacedById(Sheet sheet, SelectionPaneObjectKind kind, Guid objectId, string name)
    {
        int? id = kind switch
        {
            SelectionPaneObjectKind.Picture => sheet.Pictures.Find(item => item.Id == objectId)?.SourceXlsxObjectId,
            SelectionPaneObjectKind.TextBox => sheet.TextBoxes.Find(item => item.Id == objectId)?.SourceXlsxObjectId,
            SelectionPaneObjectKind.Shape => sheet.DrawingShapes.Find(item => item.Id == objectId)?.SourceDrawingObjectId,
            _ => null,
        };
        return id is not null &&
            (sheet.DeletedSourceDrawingObjectIds.Any(item => item.Name == name) ||
             sheet.Pictures.Any(item => item.Id != objectId && (item.Name == name || item.SourceXlsxName == name)) ||
             sheet.TextBoxes.Any(item => item.Id != objectId && (item.Name == name || item.SourceXlsxName == name)) ||
             sheet.DrawingShapes.Any(item => item.Id != objectId && (item.Name == name || item.SourceXlsxName == name)) ||
             sheet.Charts.Any(chart => chart.Name == name));
    }

    // Another object still on the sheet has this name, now or as loaded from the file, or one
    // already deleted with this name was recorded by id (deleting both of two same-named objects
    // records both by id; a name would also take out any other anchor with it).
    private static bool IsNameShared(Sheet sheet, string name) =>
        sheet.DeletedSourceDrawingObjectIds.Any(item => item.Name == name) ||
        sheet.Pictures.Any(picture => picture.Name == name || picture.SourceXlsxName == name) ||
        sheet.TextBoxes.Any(textBox => textBox.Name == name || textBox.SourceXlsxName == name) ||
        sheet.DrawingShapes.Any(shape => shape.Name == name || shape.SourceXlsxName == name) ||
        sheet.Charts.Any(chart => chart.Name == name);
}
