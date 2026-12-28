using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private ImportedTableStyle? ResolveImportedTableStyle(Table table) =>
        ImportedTableStyle.TryResolve(_doc.Styles, table.TableStyleId);

    private static ImportedTableStyleCellFormat? ResolveImportedCellStyle(
        ImportedTableStyle? style, Table table, int row, int column, int span, int columnCount) =>
        style?.ResolveCell(table.Formatting, row, table.Rows.Count, column, span, columnCount);
}
