using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// "Autofit column widths on update" for a command that re-renders a pivot, with the widths it
/// replaced kept so the command's Revert can put them back.
/// </summary>
internal sealed class PivotColumnAutofitUndo
{
    private GridRange? _range;
    private Dictionary<uint, double>? _widths;

    public void Apply(Workbook workbook, Sheet sheet, PivotTableModel pivotTable)
    {
        Clear();
        if (!pivotTable.AutofitColumnsOnUpdate || pivotTable.LastRenderedRange is not { } range)
            return;

        _range = range;
        _widths = RangeSnapshot.Capture(sheet.ColumnWidths, range.Start.Col, range.End.Col);
        PivotTableRefreshService.AutofitColumns(workbook, sheet, pivotTable);
    }

    /// <summary>True when the autofit left every width as it found it.</summary>
    public bool Unchanged(Sheet sheet)
    {
        if (_range is not { } range || _widths is null)
            return true;

        var current = RangeSnapshot.Capture(sheet.ColumnWidths, range.Start.Col, range.End.Col);
        return current.Count == _widths.Count &&
            _widths.All(entry => current.TryGetValue(entry.Key, out var width) && width == entry.Value);
    }

    public void Revert(Sheet sheet)
    {
        if (_range is { } range && _widths is not null)
            RangeSnapshot.Restore(sheet.ColumnWidths, range.Start.Col, range.End.Col, _widths);
        Clear();
    }

    public void Clear()
    {
        _range = null;
        _widths = null;
    }
}
