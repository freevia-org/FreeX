using FreeX.App.Presentation.GridInteraction;

namespace FreeX.App.Host;

public partial class MainWindow
{
    private void MoveToSelectionArea(bool forward)
    {
        if (SheetGrid.SelectedRange is not { } primary)
            return;

        var current = _selectionAnchor ?? primary.Start;
        var move = SelectionAreaNavigator.GetAdjacent(
            _workbook, _workbook.GetSheet(_currentSheetId), primary, SheetGrid.SelectedRanges, current, forward);
        if (move is not { } destination)
            return;

        SheetGrid.SelectedRange = destination.Area;
        _selectionCursor = destination.Target;
        MoveActiveCellWithinSelection(destination.Target);
        EnsureCellVisible(destination.Target);
    }
}
