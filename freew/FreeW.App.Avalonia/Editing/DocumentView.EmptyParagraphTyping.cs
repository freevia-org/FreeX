using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool ShapeTextParagraphAllowsEditing(int block, int run, Paragraph paragraph, IReadOnlyList<int>? path)
    {
        // Global document protection remains at each gesture's established form-field boundary.
        return TryGetShapeTextTarget(block, run, path, out var owner, out var shape)
            && shape.TextParagraphs.Contains(paragraph)
            && block >= 0 && block < _doc.Blocks.Count && _doc.Blocks[block] is Paragraph anchor
            && !ContentControlInteractionPlanner.IsBlockContentControlLocked(anchor.BlockContentControl)
            && (owner.Control is null || ContentControlInteractionPlanner.CanEditContentControlText(owner, RestrictEditingPolicy))
            && !ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl);
    }

    private bool IsReadOnlyShapeTextCaret => _shapeCaret is { } caret
        && (!TryGetShapeTextTarget(caret.BlockIndex, caret.RunIndex, _activeShapeTextChildPath, out _, out var shape)
            || !IsValidShapeTextPosition(shape, caret)
            || !ShapeTextParagraphAllowsEditing(caret.BlockIndex, caret.RunIndex,
                shape.TextParagraphs[caret.TextParagraphIndex], _activeShapeTextChildPath));

    private DrawingObjectTextPlan ShapeEmptyMarkVisualPlan(DrawingObjectTextPlan plan, Shape? shape)
    {
        if (shape is null || !shape.TextParagraphs.Any(paragraph => paragraph.MarkFormatting is not null
                && ParagraphMarkFormatting.IsOrdinaryEmpty(paragraph))) return plan;

        // A visual-only empty run supplies the actual caret metrics. It never enters the model,
        // the command bus, clipboard source, or saved shape text.
        var paragraphs = shape.TextParagraphs.Select((paragraph, index) =>
            index < plan.Paragraphs.Count ? plan.Paragraphs[index] : new DrawingObjectTextParagraphPlan(
                paragraph.Formatting.Alignment,
                paragraph.Runs.Select((run, runIndex) => new DrawingObjectTextRunPlan(run.Text, run.Formatting, index, runIndex)).ToArray(),
                paragraph.Formatting.ListKind, paragraph.Formatting.ListLevel)).ToArray();
        for (var index = 0; index < paragraphs.Length; index++)
        {
            var source = shape.TextParagraphs[index];
            if (source.MarkFormatting is null || !ParagraphMarkFormatting.IsOrdinaryEmpty(source)) continue;
            paragraphs[index] = paragraphs[index] with
            {
                Runs = [new DrawingObjectTextRunPlan(string.Empty,
                    ResolveRunFmt(ParagraphMarkFormatting.GetRawSeed(source), source, null), index, 0)]
            };
        }
        return plan with { Paragraphs = paragraphs };
    }

    private bool TrySplitVirtualShapeParagraph(
        (int BlockIndex, int RunIndex, int TextParagraphIndex, int TextRunIndex, int Offset) caret)
    {
        if (!TryGetShapeTextTarget(caret.BlockIndex, caret.RunIndex, _activeShapeTextChildPath, out _, out var shape)
            || !IsValidShapeTextPosition(shape, caret)
            || shape.TextParagraphs[caret.TextParagraphIndex].Runs.Count != 0) return false;
        var source = shape.TextParagraphs[caret.TextParagraphIndex];
        var split = StoryParagraphRunEditPlanner.PlanSplit(source, 0);
        if (split is null) return true; // Recognized source refuses the split, not a stale body edit.
        var paragraphs = shape.TextParagraphs.ToList();
        paragraphs.RemoveAt(caret.TextParagraphIndex);
        paragraphs.InsertRange(caret.TextParagraphIndex, split);
        _bus.Execute(new ReplaceShapeTextParagraphsCommand(caret.BlockIndex, caret.RunIndex, paragraphs, _activeShapeTextChildPath));
        _shapeCaret = (caret.BlockIndex, caret.RunIndex, caret.TextParagraphIndex + 1, 0, 0);
        _shapeSelectionAnchor = _shapeCaret;
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
        return true;
    }
}
