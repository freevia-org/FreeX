using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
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
        if (location is null || location.ParagraphIndex >= _doc.Blocks.Count
            || !ReferenceEquals(_doc.Blocks[location.ParagraphIndex], location.Paragraph)) return false;
        var offset = location.Paragraph.Runs.Take(location.RunIndex).Sum(run => run.Text.Length);
        _cellCaret = null;
        _caret = _equationSelectionCaret = new DocPosition(location.ParagraphIndex, offset);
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
        var hit = _placed.FirstOrDefault(p => p.Equation is not null && p.W > 0
            && new Rect(p.X, p.Y, p.W, p.LineHeight).Contains(point));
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
        if (IsEditingLocked || EquationLocator.Find(_doc, original) is null) return;
        _bus.Execute(new ReplaceEquationCommand(original, replacement));
        SelectEquation(replacement);
    }

    private void InsertEquationAtCaret(Equation equation)
    {
        if (IsEditingLocked) return;
        var index = _caret.Block;
        if (index < 0 || index >= _doc.Blocks.Count || _doc.Blocks[index] is not Paragraph paragraph
            || ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl)
            || HasLockedContentControl(paragraph))
        {
            InsertObjectRun(Run.FromEquation(equation));
            return;
        }

        var offset = Math.Clamp(_caret.Offset, 0, paragraph.PlainText.Length);
        var consumed = 0;
        foreach (var run in paragraph.Runs)
        {
            var end = consumed + run.Text.Length;
            if (offset > consumed && offset < end && RevisionEditPlanner.RunCarriesNonTextContent(run))
            { offset = end; break; }
            consumed = end;
        }

        _bus.BeginUndoGroup();
        try
        {
            _bus.Execute(new ReplaceParagraphRunsCommand(index, target =>
                RevisionEditPlanner.InsertRunAtOffset(target, offset, Run.FromEquation(equation))));
            if (equation.IsDisplayMath) _bus.Execute(new ReplaceEquationCommand(equation, equation));
        }
        finally { _bus.CommitUndoGroup("Insert Equation"); }
        SelectEquation(equation);
    }

    private void OpenEquationEditor(EquationEditorSession session)
    {
        if (IsEditingLocked) return;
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
            var x = 0d;
            foreach (var element in _plan.Elements)
            {
                var size = _view.MeasureEquationVisualElement(element, Format);
                _view.DrawEquationVisualElement(context, element, new Rect(x, 0, size.Width, size.Height), Format);
                x += size.Width;
            }
        }
    }
}
