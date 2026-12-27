using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public readonly record struct PictureInsertionSize(double Width, double Height);

/// <summary>
/// Shared picture placement planning. Platform shells own file picking and native image decoding; this
/// planner owns the size fallback and the Core command that places the picture on the worksheet.
/// </summary>
public static class PictureInsertionPlacementPlanner
{
    public const double DefaultPictureWidth = InsertPictureCommandFactory.DefaultWidth;
    public const double DefaultPictureHeight = InsertPictureCommandFactory.DefaultHeight;

    public static PictureInsertionSize DefaultSize { get; } = new(DefaultPictureWidth, DefaultPictureHeight);

    public static PictureInsertionSize? NormalizeSize(double width, double height) =>
        double.IsFinite(width) && width > 0 &&
        double.IsFinite(height) && height > 0
            ? new PictureInsertionSize(width, height)
            : null;

    /// <summary>Creates one undoable object-picture insertion across the selected worksheets.</summary>
    public static IWorkbookCommand CreateInsertObjectPictureCommand(
        CellAddress anchor,
        IEnumerable<SheetId> sheetIds,
        byte[] imageBytes,
        string contentType,
        PictureInsertionSize? nativeSize,
        string displayName,
        string altText,
        string? linkedFilePath = null,
        PictureEmbeddedFile? embeddedFile = null,
        bool linkImage = false)
    {
        var size = nativeSize is { } decoded
            ? NormalizeSize(decoded.Width, decoded.Height) ?? DefaultSize
            : DefaultSize;
        var commands = sheetIds.Distinct().OrderBy(id => id == anchor.Sheet ? 0 : 1)
            .Select(id => (IWorkbookCommand)new InsertPictureCommand(
                id, new CellAddress(id, anchor.Row, anchor.Col), imageBytes, contentType,
                size.Width, size.Height, displayName, displayName, altText,
                linkImage || string.IsNullOrWhiteSpace(linkedFilePath) ? null : new DrawingObjectHyperlink(linkedFilePath, "External"),
                embeddedFile,
                linkImage && !string.IsNullOrWhiteSpace(linkedFilePath) ? new Uri(Path.GetFullPath(linkedFilePath)).AbsoluteUri : null))
            .ToArray();
        if (commands.Length == 0)
            throw new ArgumentException("At least one worksheet is required.", nameof(sheetIds));
        return commands.Length == 1 ? commands[0] : new CompositeWorkbookCommand("Insert Object", commands);
    }

    public static InsertPictureCommand CreateInsertPictureCommand(
        SheetId sheetId,
        CellAddress anchor,
        byte[] imageBytes,
        string contentType,
        PictureInsertionSize? nativeSize = null,
        byte[]? svgImageBytes = null)
    {
        var size = nativeSize is { } decoded
            ? NormalizeSize(decoded.Width, decoded.Height) ?? DefaultSize
            : DefaultSize;

        return InsertPictureCommandFactory.Build(
            sheetId,
            anchor,
            imageBytes,
            contentType,
            size.Width,
            size.Height,
            svgImageBytes);
    }
}
