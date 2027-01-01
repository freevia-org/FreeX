using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private Equation? _selectedEquation;
    private DocPosition _equationSelectionCaret;
    private EquationEditorWindow? _equationWindow;
    internal bool IsEquationEditorOpen => _equationWindow is not null;

    public Equation? SelectedEquation() => _selectedEquation is { } equation && _caret == _equationSelectionCaret
        && EquationLocator.Find(_doc, equation) is not null ? equation : null;

    public bool SelectEquation(Equation equation)
    {
        var location = EquationLocator.Find(_doc, equation);
        if (location is null) return false;
        var offset = location.Paragraph.Runs.Take(location.RunIndex).Sum(run => run.Text.Length);
        if (location.ParagraphIndex < _doc.Blocks.Count
            && ReferenceEquals(_doc.Blocks[location.ParagraphIndex], location.Paragraph))
        {
            _nestedCaret = null;
            _cellCaret = null;
            _caret = new DocPosition(location.ParagraphIndex, offset);
        }
        else
        {
            var nested = FindNestedParagraph(location.Paragraph, offset);
            if (nested is not null)
            {
                _cellCaret = null;
                _nestedCaret = nested;
                _nestedAnchor = offset;
                _nestedAnchorParagraph = null;
                _nestedBlockAnchor = null;
                _caret = new DocPosition(nested.Block, offset);
            }
            else
            {
            var found = false;
            for (var block = 0; block < _doc.Blocks.Count && !found; block++)
            {
                if (_doc.Blocks[block] is not Table table) continue;
                for (var row = 0; row < table.Rows.Count && !found; row++)
                foreach (var projected in TableGridProjection.ProjectRow(table.Rows[row]))
                {
                    if (!projected.Cell.Paragraphs.Contains(location.Paragraph)) continue;
                    PrepareCellCaretPlacement();
                    StoreCellCaret((block, row, projected.StartColumn, location.ParagraphIndex, offset));
                    _caret = new DocPosition(block, FindCellGlyphOffset(block, row, projected.StartColumn, location.ParagraphIndex, offset));
                    found = true;
                    break;
                }
            }
            if (!found) return false;
            _nestedCaret = null;
            }
        }
        _equationSelectionCaret = _caret;
        _selectionAnchor = _caret;
        _selectedEquation = equation;
        InvalidateVisual();
        CaretMoved?.Invoke();
        return true;
    }

    private void ClearEquationSelection()
    {
        if (_selectedEquation is null) return;
        _selectedEquation = null;
        InvalidateVisual();
        CaretMoved?.Invoke();
    }

    internal bool TrySelectEquation(Point point, bool edit)
    {
        var nested = _nestedEquationVisuals.FirstOrDefault(v => v.Cell.Contains(point) && v.Bounds.Contains(point));
        if (nested is not null && SelectEquation(nested.Equation))
        {
            if (edit) BeginEditEquation();
            return true;
        }
        var hit = _placed.FirstOrDefault(p => p.Equation is not null && p.W > 0
            && (p.CellTextClip is not { } clip || clip.Contains(point))
            && new Rect(p.X, p.Y, p.W, p.LineHeight).Contains(UnrotateCellTextPoint(point, p)));
        if (hit.Equation is not { } equation || !SelectEquation(equation)) return false;
        if (edit) BeginEditEquation();
        return true;
    }

    public void BeginNewEquation() => OpenEquationEditor(EquationEditorSession.ForNew());

    public void BeginEditEquation()
    {
        if (SelectedEquation() is { } equation) OpenEquationEditor(EquationEditorSession.ForExisting(equation));
    }

    public void InsertEquationLinearText(string text)
    {
        if (_equationWindow is null)
        {
            if (SelectedEquation() is not null) BeginEditEquation();
            else BeginNewEquation();
        }
        _equationWindow?.InsertText(text);
    }

    public void ReplaceEquation(Equation original, Equation replacement)
    {
        if (ReferenceEquals(original, replacement) || !CanEditEquation(original)) return;
        if (TrackChangesEnabled)
        {
            if (_bus.IsUndoGroupOpen) return;
            MutationBus.BeginUndoGroup();
            try
            {
                MutationBus.Execute(new TrackEquationEditCommand(original, replacement, RevisionAuthor,
                    _editingSession.RevisionDateXmlForEdit()));
                if (replacement.IsDisplayMath && EquationLocator.Find(_doc, replacement) is not null)
                    MutationBus.Execute(new ReplaceEquationCommand(replacement, replacement));
                MutationBus.CommitUndoGroup("Edit Equation");
            }
            catch
            {
                if (_bus.IsUndoGroupOpen) MutationBus.RollbackUndoGroup();
                throw;
            }
        }
        else MutationBus.Execute(new ReplaceEquationCommand(original, replacement));
        SelectEquation(replacement);
    }

    private bool CanEditEquation(Equation equation)
    {
        var permission = GetRestrictEditingDecision(RestrictEditingOperationKind.BodyTextEdit);
        return !IsEditingLocked && permission.IsAllowed && (!permission.RequiresTrackedChanges || TrackChangesEnabled)
            && EquationLocator.Find(_doc, equation) is { } location
            && location.Paragraph.Runs[location.RunIndex].Revision != RevisionKind.Deleted
            && (!TrackChangesEnabled || location.Paragraph.Runs[location.RunIndex].Text.Length > 0)
            && !ContentControlInteractionPlanner.IsBlockContentControlLocked(location.Paragraph.BlockContentControl)
            && !_doc.Blocks.OfType<Table>().Any(table => IsEquationInLockedTable(table, location.Paragraph))
            && location.Paragraph.Runs[location.RunIndex].Control is not
                { LockMode: ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked };
    }

    private static bool IsEquationInLockedTable(Table table, Paragraph paragraph, bool locked = false, int depth = 0)
    {
        if (depth > 64) return true;
        locked |= ContentControlInteractionPlanner.IsBlockContentControlLocked(table.BlockContentControl);
        foreach (var row in table.Rows)
            foreach (var cell in row.Cells)
            {
                if (locked && cell.Paragraphs.Any(candidate => ReferenceEquals(candidate, paragraph)))
                    return true;
                if (cell.NestedTables.Any(nested => IsEquationInLockedTable(nested, paragraph, locked, depth + 1)))
                    return true;
            }
        return false;
    }

    private void InsertEquationAtCaret(Equation equation)
    {
        var permission = GetRestrictEditingDecision(RestrictEditingOperationKind.BodyTextEdit);
        if (IsEditingLocked || !permission.IsAllowed || permission.RequiresTrackedChanges && !TrackChangesEnabled) return;
        var equationRun = Run.FromEquation(equation);
        if (TrackChangesEnabled)
        {
            equationRun.Revision = RevisionKind.Inserted;
            equationRun.RevisionAuthor = RevisionAuthor;
            equationRun.RevisionDateXml = _editingSession.RevisionDateXmlForEdit();
        }
        if (_nestedCaret is null && _cellCaret is null && _hfCaret is null && _shapeCaret is null
            && NormalizedSelection() is { } selection)
        {
            if (SelectionReachesLockedContentControl(selection)
                || selection.Start.Block < 0 || selection.End.Block >= _doc.Blocks.Count
                || _doc.Blocks[selection.Start.Block] is not Paragraph destination || !IsTextReplaceable(destination)
                || _doc.Blocks.Skip(selection.Start.Block).Take(selection.End.Block - selection.Start.Block + 1)
                    .Any(block => block is not Paragraph))
                return;

            var caret = _caret;
            var anchor = _selectionAnchor;
            if (_bus.IsUndoGroupOpen) return;
            MutationBus.BeginUndoGroup();
            try
            {
                DeleteSelection();
                if (NormalizedSelection() is not null || CurrentParagraph() is not { } target || !IsTextReplaceable(target))
                {
                    MutationBus.RollbackUndoGroup();
                    _caret = caret;
                    _selectionAnchor = anchor;
                    return;
                }
                InsertEquationAtCaret(equation);
                if (EquationLocator.Find(_doc, equation) is null)
                {
                    MutationBus.RollbackUndoGroup();
                    _caret = caret;
                    _selectionAnchor = anchor;
                    return;
                }
                MutationBus.CommitUndoGroup("Insert Equation");
            }
            catch
            {
                if (_bus.IsUndoGroupOpen) MutationBus.RollbackUndoGroup();
                _caret = caret;
                _selectionAnchor = anchor;
                throw;
            }
            return;
        }
        if (_nestedCaret is { } nested && ResolveNestedParagraph(nested) is { } nestedParagraph
            && IsEditableCellParagraph(nestedParagraph) && IsNestedTextParagraph(nestedParagraph))
        {
            var nestedOffset = SnapEquationInsertionOffset(nestedParagraph, nested.Offset);
            MutationBus.BeginUndoGroup();
            try
            {
                MutationBus.Execute(new ReplaceTableCellParagraphRunsCommand(nested.Block, nested.Address, target =>
                    RevisionEditPlanner.InsertRunAtOffset(target, nestedOffset, equationRun)));
                if (equation.IsDisplayMath) MutationBus.Execute(new ReplaceEquationCommand(equation, equation));
            }
            finally { MutationBus.CommitUndoGroup("Insert Equation"); }
            SelectEquation(equation);
            return;
        }
        if (_cellCaret is { } cell && cell.TableBlock >= 0 && cell.TableBlock < _doc.Blocks.Count
            && _doc.Blocks[cell.TableBlock] is Table table && cell.Row >= 0 && cell.Row < table.Rows.Count)
        {
            var projected = TableGridProjection.ProjectRow(table.Rows[cell.Row])
                .Where(item => item.StartColumn == cell.Col).ToArray();
            if (projected.Length != 1 || cell.ParaIdx < 0 || cell.ParaIdx >= projected[0].Cell.Paragraphs.Count) return;
            var cellParagraph = projected[0].Cell.Paragraphs[cell.ParaIdx];
            if (ContentControlInteractionPlanner.IsBlockContentControlLocked(cellParagraph.BlockContentControl)
                || HasLockedContentControl(cellParagraph)) return;
            var cellOffset = SnapEquationInsertionOffset(cellParagraph, cell.Offset);
            MutationBus.BeginUndoGroup();
            try
            {
                MutationBus.Execute(new ReplaceTableCellParagraphRunsCommand(cell.TableBlock,
                    new TableParagraphAddress(cell.Row, projected[0].CellIndex, cell.ParaIdx), target =>
                    RevisionEditPlanner.InsertRunAtOffset(target, cellOffset, equationRun)));
                if (equation.IsDisplayMath) MutationBus.Execute(new ReplaceEquationCommand(equation, equation));
            }
            finally { MutationBus.CommitUndoGroup("Insert Equation"); }
            SelectEquation(equation);
            return;
        }
        var index = _caret.Block;
        if (index < 0 || index >= _doc.Blocks.Count || _doc.Blocks[index] is not Paragraph paragraph
            || ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl)
            || HasLockedContentControl(paragraph))
        {
            if (!TrackChangesEnabled) InsertObjectRun(equationRun);
            return;
        }

        var offset = SnapEquationInsertionOffset(paragraph, _caret.Offset);

        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            MutationBus.Execute(new ReplaceParagraphRunsCommand(index, target =>
                RevisionEditPlanner.InsertRunAtOffset(target, offset, equationRun)));
            if (equation.IsDisplayMath) MutationBus.Execute(new ReplaceEquationCommand(equation, equation));
            if (ownsGroup) MutationBus.CommitUndoGroup("Insert Equation");
        }
        catch
        {
            if (ownsGroup && _bus.IsUndoGroupOpen) MutationBus.RollbackUndoGroup();
            throw;
        }
        SelectEquation(equation);
    }

    private static int SnapEquationInsertionOffset(Paragraph paragraph, int offset)
        => SnapEquationCaretOffset(paragraph, offset, backward: false);

    private static int SnapEquationCaretOffset(Paragraph paragraph, int offset, bool backward)
    {
        offset = Math.Clamp(offset, 0, paragraph.PlainText.Length);
        var consumed = 0;
        foreach (var run in paragraph.Runs)
        {
            var end = consumed + run.Text.Length;
            if (offset > consumed && offset < end && run.Equation is not null) return backward ? consumed : end;
            if (offset > consumed && offset < end && RevisionEditPlanner.RunCarriesNonTextContent(run)) return end;
            consumed = end;
        }
        return offset;
    }

    private void OpenEquationEditor(EquationEditorSession session)
    {
        if (IsEditingLocked || (session.Original is { } original && !CanEditEquation(original))) return;
        _equationWindow?.Close();
        var window = new EquationEditorWindow(session, CreateEquationPreview);
        _equationWindow = window;
        window.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_equationWindow, window)) return;
            _equationWindow = null;
            CaretMoved?.Invoke();
        };
        window.Committed += commit =>
        {
            if (commit.Original is { } original) ReplaceEquation(original, commit.Equation);
            else
            {
                InsertEquation(commit.Equation);
                SelectEquation(commit.Equation);
            }
        };
        if (TopLevel.GetTopLevel(this) is Window owner) window.Show(owner);
        else window.Show();
        CaretMoved?.Invoke();
    }

    private Control CreateEquationPreview(Equation equation) => new EquationPreview(this, equation);

    private void DrawEquationPlan(DrawingContext context, EquationVisualPlan plan, Point origin, RunFormatting format)
    {
        var x = origin.X;
        foreach (var element in plan.Elements)
        {
            var size = MeasureEquationVisualElement(element, format);
            DrawEquationVisualElement(context, element, new Rect(x, origin.Y, size.Width, size.Height), format);
            x += size.Width;
        }
    }

    private sealed class EquationPreview : Control
    {
        private readonly DocumentView _view;
        private readonly EquationVisualPlan _plan;
        private static readonly RunFormatting Format = RunFormatting.Default with { FontSizePt = 15 };

        public EquationPreview(DocumentView view, Equation equation)
        {
            _view = view;
            _plan = EquationVisualPlanner.Build(equation);
        }

        protected override Size MeasureOverride(Size availableSize) => _view.MeasureEquationPlan(_plan, Format);

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            _view.DrawEquationPlan(context, _plan, new Point(), Format);
        }
    }
}
