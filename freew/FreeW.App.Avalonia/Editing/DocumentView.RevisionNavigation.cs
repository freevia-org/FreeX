using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // A view-only operation: owner currency, rather than edit/protection permissions, admits it.
    private bool RevisionNavigationCurrent(RevisionNavigationTarget target, TextDocument source, object binding) =>
        ReferenceEquals(_doc, source) && ReferenceEquals(_caretBindingIdentity, binding)
        && (!HasBoundHistory || IsBoundHistoryCurrent) && target.IsCurrent(source);

    private bool TryNavigateBodyRevision(RevisionNavigationTarget target)
    {
        if (!target.IsBody || target.Shape is not null || !target.IsCurrent(_doc)
            || target.RootIndex < 0 || target.RootIndex >= _doc.Blocks.Count) return false;

        var source = _doc;
        var binding = _caretBindingIdentity;
        if (_laidOutWidth < 0) Relayout(FallbackWidth);
        if (!RevisionNavigationCurrent(target, source, binding)) return false;

        if (target.TablePath.Count == 0)
        {
            if (!ReferenceEquals(_doc.Blocks[target.RootIndex], target.Paragraph)) return false;
            ClearRevisionNavigationRegions();
            MoveCaretToBlock(target.RootIndex, 0);
            CaretMoved?.Invoke();
            return RevisionNavigationCurrent(target, source, binding);
        }

        if (_doc.Blocks[target.RootIndex] is not Table root) return false;
        var table = root;
        var ancestors = new List<(int RowIndex, int CellStartColumn, int NestedTableIndex)>();
        for (var index = 0; index < target.TablePath.Count; index++)
        {
            var step = target.TablePath[index];
            if (!ReferenceEquals(table, step.Table) || step.RowIndex < 0 || step.RowIndex >= table.Rows.Count
                || !ReferenceEquals(table.Rows[step.RowIndex], step.Row)
                || step.CellIndex < 0 || step.CellIndex >= step.Row.Cells.Count
                || !ReferenceEquals(step.Row.Cells[step.CellIndex], step.Cell)
                || TableGridProjection.ProjectRow(step.Row)[step.CellIndex].StartColumn != step.LogicalColumn)
                return false;

            if (index + 1 < target.TablePath.Count)
            {
                var child = target.TablePath[index + 1];
                if (child.NestedTableIndex is not { } nested || nested < 0 || nested >= step.Cell.NestedTables.Count
                    || !ReferenceEquals(step.Cell.NestedTables[nested], child.Table)) return false;
                ancestors.Add((step.RowIndex, step.LogicalColumn, nested));
                table = child.Table;
                continue;
            }

            if (target.ParagraphIndex < 0 || target.ParagraphIndex >= step.Cell.Paragraphs.Count
                || !ReferenceEquals(step.Cell.Paragraphs[target.ParagraphIndex], target.Paragraph)) return false;
            var nestedTarget = CaptureBodyNestedParagraph(target.RootIndex, table, step.Cell,
                step.RowIndex, step.LogicalColumn, target.ParagraphIndex, ancestors.AsReadOnly());
            if (!BodyNestedCurrent(nestedTarget) || !RevisionNavigationCurrent(target, source, binding)) return false;

            ClearRevisionNavigationRegions();
            if (ContainsBodyNestedTable(root))
                PlaceBodyNestedCaret(nestedTarget, 0);
            else
                PlaceCaretInCell(target.RootIndex, step.RowIndex, step.LogicalColumn, target.ParagraphIndex, 0);
            return RevisionNavigationCurrent(target, source, binding);
        }
        return false;
    }

    private void ClearRevisionNavigationRegions()
    {
        ClearHeaderFooterShapeCaret();
        ClearBodyNestedCaret();
        ClearNativeNoteCaret();
        _hfCaret = null; _hfSelectionAnchor = null; _shapeCaret = null;
        _cellCaret = null; _cellAnchor = null; _cellBlockAnchor = null; _cellBlockFocus = null;
        _selectedFloating = null; _selectedInlineObject = null; _selectedFloatingGroupChild = null;
        _selectedFloatingObjects.Clear();
        _findNested = null; FindNestedMatch = null; _findMark = null; _bodyFindCueEndpoint = null;
        ClearPendingFontFormatting();
    }
}
