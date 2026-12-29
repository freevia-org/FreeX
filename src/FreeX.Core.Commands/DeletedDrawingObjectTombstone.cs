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
            sheet.DeletedSourceDrawingObjectIds.Add(id);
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
            sheet.DeletedSourceDrawingObjectIds.Remove(id);
    }

    // Another object still on the sheet has this name, now or as loaded from the file.
    private static bool IsNameShared(Sheet sheet, string name) =>
        sheet.Pictures.Any(picture => picture.Name == name || picture.SourceXlsxName == name) ||
        sheet.TextBoxes.Any(textBox => textBox.Name == name || textBox.SourceXlsxName == name) ||
        sheet.DrawingShapes.Any(shape => shape.Name == name || shape.SourceXlsxName == name) ||
        sheet.Charts.Any(chart => chart.Name == name);
}
