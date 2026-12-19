using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>
/// Builds the cell and table formatting commands for a cell inside a nested table, addressed by
/// its outer block and <see cref="TableParagraphAddress"/>. Renderers pass the resulting command
/// to their command bus rather than constructing table commands themselves.
/// </summary>
public static class DocumentNestedTableCommandFactory
{
    public static IDocumentCommand CellShading(int block, TableParagraphAddress address, string? colorHex) =>
        new SetCellShadingCommand(block, 0, 0, colorHex, address);

    public static IDocumentCommand CellBorders(
        int block,
        TableParagraphAddress address,
        CellBorderEdges edges,
        BorderLineStyle style,
        string colorHex,
        double widthPt,
        bool clearEdges) =>
        new SetCellBordersCommand(block, 0, 0, edges, style, colorHex, widthPt, clearEdges, address);

    public static IDocumentCommand CellAlignment(
        int block,
        TableParagraphAddress address,
        TableCellVerticalAlignment verticalAlignment,
        TextAlignment horizontalAlignment) =>
        new SetCellAlignmentCommand(block, 0, 0, verticalAlignment, horizontalAlignment, address);

    public static IDocumentCommand CellTextDirection(int block, TableParagraphAddress address, CellTextDirection direction) =>
        new SetCellTextDirectionCommand(block, 0, 0, direction, address);

    public static IDocumentCommand TableFormatting(int block, TableParagraphAddress address, TableFormatting formatting) =>
        new SetTableFormattingCommand(block, formatting, address);

    public static IDocumentCommand TableStyle(int block, TableParagraphAddress address, DocumentTableStyle style) =>
        new ApplyTableStyleCommand(block, style, address);
}
