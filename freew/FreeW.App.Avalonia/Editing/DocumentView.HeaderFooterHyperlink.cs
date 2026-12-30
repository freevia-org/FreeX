using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private void InsertHeaderFooterHyperlink(string displayText, string fallbackText, LinkInfo link)
    {
        if (IsEditingLocked || _hfCaret is not { } caret)
            return;

        var selection = NormalizedHfSelection();
        if (selection is { } range && range.Start.ParagraphIndex != range.End.ParagraphIndex)
            return;

        var target = caret.Target with { ParaIdx = selection?.Start.ParagraphIndex ?? caret.Target.ParaIdx };
        var paragraph = GetHfParagraph(target);
        var length = paragraph?.PlainText.Length ?? 0;
        var start = Math.Clamp(selection?.Start.Offset ?? caret.Offset, 0, length);
        var end = Math.Clamp(selection?.End.Offset ?? caret.Offset, start, length);
        if (!HfEditIsAllowed(target, start, end) || !HfTypingIsAllowed(target, start))
            return;

        // A field or drawing is indivisible. Do not split it or replace its payload with link text.
        var position = 0;
        foreach (var run in paragraph?.Runs ?? [])
        {
            var next = position + run.Text.Length;
            if (HeaderFooterTextEditPlanner.IsAtomicRun(run)
                && (start == end ? start > position && start < next
                    : start < next && end > position))
                return;
            position = next;
        }

        var selectedText = paragraph is null ? string.Empty : paragraph.PlainText.Substring(start, end - start);
        var replace = start == end || (!string.IsNullOrEmpty(displayText) && displayText != selectedText);
        var replacement = string.IsNullOrEmpty(displayText) ? fallbackText : displayText;
        var newOffset = replace ? start + replacement.Length : end;

        HfEditParagraphModel(target, p =>
        {
            var result = new List<Run>();
            var offset = 0;
            var inserted = false;
            var atoms = HfAtoms(p);
            var (atomIndex, _) = HfAtomIndexForOffset(atoms, start);
            var formatting = _pendingHfRunFmt ?? HfActiveFormatting(atoms, start);
            var control = HfActiveContentControl(atoms, atomIndex);

            void InsertReplacement(Run? source)
            {
                if (inserted) return;
                inserted = true;
                var run = source is null
                    ? new Run(replacement, formatting) { Control = control }
                    : DocumentModelCloner.CloneRun(source, RevisionClonePolicy.Preserve);
                run.Text = replacement;
                run.HyperlinkUrl = link.Url;
                run.HyperlinkAnchor = link.Anchor;
                run.HyperlinkTooltip = link.Tooltip;
                if (run.Text.Length > 0) result.Add(run);
            }

            foreach (var run in p.Runs)
            {
                var next = offset + run.Text.Length;
                if (run.Text.Length == 0 || HeaderFooterTextEditPlanner.IsAtomicRun(run))
                {
                    if (replace && !inserted && start <= offset) InsertReplacement(null);
                    result.Add(run);
                    offset = next;
                    continue;
                }

                void AddSlice(int from, int to, bool linked)
                {
                    if (to <= from) return;
                    var slice = DocumentModelCloner.CloneRun(run, RevisionClonePolicy.Preserve);
                    slice.Text = run.Text.Substring(from, to - from);
                    if (linked)
                    {
                        slice.HyperlinkUrl = link.Url;
                        slice.HyperlinkAnchor = link.Anchor;
                        slice.HyperlinkTooltip = link.Tooltip;
                    }
                    result.Add(slice);
                }

                var localStart = Math.Clamp(start - offset, 0, run.Text.Length);
                var localEnd = Math.Clamp(end - offset, 0, run.Text.Length);
                AddSlice(0, localStart, false);
                if (replace && !inserted && start <= next)
                    InsertReplacement(start < end && localStart < run.Text.Length ? run : null);
                if (!replace) AddSlice(localStart, localEnd, true);
                AddSlice(localEnd, run.Text.Length, false);
                offset = next;
            }
            if (replace && !inserted) InsertReplacement(null);
            p.Runs.Clear();
            p.Runs.AddRange(result);
        }, newOffset);
        Focus();
    }
}
