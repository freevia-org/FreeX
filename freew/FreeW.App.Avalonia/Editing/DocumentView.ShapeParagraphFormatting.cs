using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Returning true means the shape editor owned the command, even when it could not mutate.
    private bool TryFormatShapeParagraphs(
        Func<IReadOnlyList<Paragraph>, int, int, int, ParagraphFormatting> transform,
        Func<ParagraphFormatting, string?>? linkedStyle = null,
        Action? onValidated = null)
    {
        if (_shapeCaret is not { } caret)
            return false;
        if (IsEditingLocked
            || !TryGetShapeTextTarget(caret.BlockIndex, caret.RunIndex, _activeShapeTextChildPath, out _, out var shape))
            return true;

        var selection = CurrentShapeTextSelection;
        if (selection is { } range)
        {
            if (!IsValidShapeTextSelection(shape, range, caret.BlockIndex, caret.RunIndex)
                || !CanEditShapeTextSelection(shape, range))
                return true;
        }
        else if (!TryGetShapeTextRun(caret.BlockIndex, caret.RunIndex, caret.TextParagraphIndex,
                     caret.TextRunIndex, out var run) || !IsShapeTextRunEditable(run))
            return true;

        var first = selection?.Start.TextParagraphIndex ?? caret.TextParagraphIndex;
        var last = selection?.End.TextParagraphIndex ?? caret.TextParagraphIndex;
        if (first < 0 || last >= shape.TextParagraphs.Count || first > last)
            return true;

        onValidated?.Invoke();
        var formats = new ParagraphFormatting[last - first + 1];
        var styles = new string?[formats.Length];
        var changed = false;
        for (var i = first; i <= last; i++)
        {
            formats[i - first] = transform(shape.TextParagraphs, i, first, last);
            changed |= formats[i - first] != shape.TextParagraphs[i].Formatting;
            var style = linkedStyle?.Invoke(formats[i - first]);
            if (style is not null && _doc.Styles.ContainsKey(style))
            {
                styles[i - first] = style;
                changed |= shape.TextParagraphs[i].StyleId != style;
            }
        }
        if (!changed)
            return true;

        var paragraphs = shape.TextParagraphs.Select(p => (Paragraph)DocumentMerge.CloneBlock(p)).ToList();
        for (var i = first; i <= last; i++)
        {
            var paragraph = paragraphs[i];
            var formatting = formats[i - first];
            var styleChanged = styles[i - first] is { } nextStyle && paragraph.StyleId != nextStyle;
            if (TrackChangesEnabled && TrackFormattingEnabled && (paragraph.Formatting != formatting || styleChanged))
            {
                var revision = paragraph.ParagraphFormatRevision ?? TrackedFormattingRevisionFactory.ForParagraph(
                    paragraph.Formatting, RevisionAuthor, paragraph.PreservedNumbering) with
                {
                    DateXml = _editingSession.RevisionDateXmlForEdit()
                };
                if (styleChanged && !revision.HasPreviousStyleId)
                    revision = revision with { HasPreviousStyleId = true, PreviousStyleId = paragraph.StyleId };
                paragraph.ParagraphFormatRevision = revision;
            }
            if (paragraph.Formatting.ListKind != formatting.ListKind)
                paragraph.PreservedNumbering = null;
            paragraph.Formatting = formatting;
            if (styles[i - first] is { } style)
                paragraph.StyleId = style;
        }
        var anchor = _shapeSelectionAnchor;
        MutationBus.Execute(new ReplaceShapeTextParagraphsCommand(
            caret.BlockIndex, caret.RunIndex, paragraphs, _activeShapeTextChildPath));
        _shapeCaret = caret;
        _shapeSelectionAnchor = anchor;
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
        return true;
    }

    private bool TryFormatShapeParagraphs(Func<ParagraphFormatting, ParagraphFormatting> transform) =>
        TryFormatShapeParagraphs((paragraphs, index, _, _) => transform(paragraphs[index].Formatting));

    private bool TryToggleShapeParagraphFlag(
        Func<ParagraphFormatting, bool> get,
        Func<ParagraphFormatting, bool, ParagraphFormatting> set) =>
        TryFormatShapeParagraphs((paragraphs, index, first, last) =>
            set(paragraphs[index].Formatting,
                Enumerable.Range(first, last - first + 1).Any(i => !get(paragraphs[i].Formatting))));

    private bool TryToggleShapeList(ListKind kind)
    {
        if (kind == ListKind.None)
            throw new ArgumentOutOfRangeException(nameof(kind));
        return TryFormatShapeParagraphs((paragraphs, index, first, last) =>
        {
            var enable = Enumerable.Range(first, last - first + 1)
                .Any(i => paragraphs[i].Formatting.ListKind != kind);
            var formatting = paragraphs[index].Formatting;
            if (!enable)
                return formatting with { ListKind = ListKind.None, ListLevel = 0, ListStartOverride = null };
            var restart = kind == ListKind.Number && index == first
                && (first == 0 || paragraphs[first - 1].Formatting.ListKind != ListKind.Number);
            return formatting with
            {
                ListKind = kind,
                ListStartOverride = formatting.ListKind == kind
                    ? formatting.ListStartOverride : restart ? 1 : null
            };
        });
    }

    private void ShapeTextTab(bool reverse)
    {
        if (_shapeCaret is not { } caret
            || !TryGetShapeTextTarget(caret.BlockIndex, caret.RunIndex, _activeShapeTextChildPath, out _, out var shape))
            return;
        if (RestrictEditingPolicy.IsFormFieldEditingOnly)
        {
            NavigateProtectedShapeControl(shape, reverse);
            return;
        }
        var selection = CurrentShapeTextSelection;
        var first = selection?.Start.TextParagraphIndex ?? caret.TextParagraphIndex;
        var last = selection?.End.TextParagraphIndex ?? caret.TextParagraphIndex;
        if (first >= 0 && last < shape.TextParagraphs.Count
            && (selection is not null || ShapeTextOffset(shape, caret) == 0)
            && Enumerable.Range(first, last - first + 1).Any(i => shape.TextParagraphs[i].Formatting.ListKind != ListKind.None))
        {
            TryFormatShapeParagraphs(f => f.ListKind == ListKind.None ? f
                : reverse
                    ? f.ListLevel == 0
                        ? f with { ListKind = ListKind.None, ListLevel = 0, ListStartOverride = null }
                        : f with { ListLevel = f.ListLevel - 1 }
                    : f with { ListLevel = Math.Min(8, f.ListLevel + 1) });
        }
        else if (!reverse)
            InsertText("\t");
    }
}
