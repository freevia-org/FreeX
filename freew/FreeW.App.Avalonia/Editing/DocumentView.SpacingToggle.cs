using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    public void ToggleSpaceBefore(double spacePt = 12) => ToggleParagraphSpacing(true, spacePt);

    public void ToggleSpaceAfter(double spacePt = 12) => ToggleParagraphSpacing(false, spacePt);

    private void ToggleParagraphSpacing(bool before, double spacePt)
    {
        static double Value(ParagraphFormatting f, bool before) => before ? f.SpaceBeforePt : f.SpaceAfterPt;
        ParagraphFormatting Set(ParagraphFormatting f, bool enable) => before
            ? f with { SpaceBeforePt = enable ? Math.Max(0, spacePt) : 0, SpaceBeforeIsSet = true, BeforeAutoSpacing = false }
            : f with { SpaceAfterPt = enable ? Math.Max(0, spacePt) : 0, SpaceAfterIsSet = true, AfterAutoSpacing = false };

        if (IsEditingLocked) return;
        if (HasTableParagraphTarget)
        {
            bool enable;
            if (_nestedCaret is { } nested)
            {
                var ranges = NestedFormattingRanges();
                if (ranges.Any(r => !IsTableListPathUnlocked(nested.Block, r.Address))) return;
                enable = ranges.Any(r => Value(r.Paragraph.Formatting, before) <= 0);
            }
            else
            {
                var targets = CellParagraphTargets();
                if (targets.Any(t => !IsTableListPathUnlocked(t.Block, null))) return;
                enable = targets.Any(t => Value(t.Paragraph.Formatting, before) <= 0);
            }
            FormatSelectedParagraphs(f => Set(f, enable));
            return;
        }
        if (_hfCaret is { } caret)
        {
            var selection = NormalizedHfSelection();
            var first = selection?.Start.ParagraphIndex ?? caret.Target.ParaIdx;
            var last = selection?.End.ParagraphIndex ?? first;
            var enable = Enumerable.Range(first, last - first + 1).Any(index =>
                GetHfParagraph(caret.Target with { ParaIdx = index }) is { } p && Value(p.Formatting, before) <= 0);
            FormatSelectedParagraphs(f => Set(f, enable));
            return;
        }

        if (TryFormatShapeParagraphs((paragraphs, index, first, last) =>
            Set(paragraphs[index].Formatting, Enumerable.Range(first, last - first + 1)
                .Any(i => Value(paragraphs[i].Formatting, before) <= 0)))) return;

        var indices = SelectedParagraphIndices();
        if (indices.Count == 0) return;
        var add = indices.Any(index => Value(((Paragraph)_doc.Blocks[index]).Formatting, before) <= 0);
        MutationSession.FormatParagraphs(indices, f => Set(f, add));
    }
}
