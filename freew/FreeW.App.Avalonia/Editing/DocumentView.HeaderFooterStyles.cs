using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private ((HfTarget Target, int Offset) Caret, (HfTarget Target, int Offset)? Anchor)?
        _hfStylePreviewSelection;
    private (Paragraph Paragraph, int Start, int End, bool CanFormat)[] _hfStylePreviewRanges = [];
    private bool _hfStylePreviewHasSelection;

    private HfTarget[] HeaderFooterStyleTargets()
    {
        if (_hfCaret is not { } caret || IsEditingLocked)
            return [];

        var selection = NormalizedHfSelection();
        var first = selection?.Start.ParagraphIndex ?? caret.Target.ParaIdx;
        var last = selection?.End.ParagraphIndex ?? first;
        return Enumerable.Range(first, last - first + 1)
            .Select(index => caret.Target with { ParaIdx = index })
            .Where(target => GetHfParagraph(target) is not { } paragraph
                || (!ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl)
                    && !HasLockedContentControl(paragraph)))
            .ToArray();
    }

    private string? ApplyHeaderFooterNamedStyle(string styleId)
    {
        if (IsEditingLocked || _hfCaret is null)
            return null;

        _session.BeginMutation(this);
        BuiltInStyles.EnsureSeeded(_doc, styleId);
        var plan = NamedStyleApplicationPlanner.Resolve(_doc, styleId, NormalizedHfSelection() is not null);
        var targets = HeaderFooterStyleTargets();
        if (plan is null || targets.Length == 0)
            return null;

        if (plan.Kind == NamedStyleApplicationKind.Character)
        {
            FormatHfRuns(format => NamedStyleApplicationPlanner.OverlayCharacterStyle(format, plan.EffectiveStyle.Run),
                plan.EffectiveStyle.Id);
            return plan.RequestedStyleId;
        }

        ApplyHeaderFooterParagraphStyle(targets, plan.EffectiveStyle.Id);
        return plan.RequestedStyleId;
    }

    private void ApplyHeaderFooterParagraphStyle(HfTarget[] targets, string? styleId)
    {
        var caret = _hfCaret;
        var anchor = _hfSelectionAnchor;
        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            foreach (var target in targets)
            {
                if (GetHfParagraph(target) is { } paragraph && paragraph.StyleId == styleId)
                    continue;
                HfEditParagraphModel(target, p => p.StyleId = styleId, 0);
            }
            if (ownsGroup) MutationBus.CommitUndoGroup("Apply header/footer style");
        }
        catch
        {
            if (ownsGroup) MutationBus.RollbackUndoGroup();
            throw;
        }
        finally
        {
            _hfCaret = caret;
            _hfSelectionAnchor = anchor;
            InvalidateVisual();
        }
    }

    private void PreviewHeaderFooterStyle(string styleId)
    {
        if (IsEditingLocked || _hfCaret is not { } caret)
            return;

        var previews = ParagraphStylePreviews;
        var firstHover = !previews.HasExternalPreview;
        if (firstHover && previews.HasActivePreview)
            previews.Cancel();

        var existingStyles = _doc.Styles.Keys.ToHashSet(StringComparer.Ordinal);
        BuiltInStyles.EnsureSeeded(_doc, styleId);
        var seeded = _doc.Styles.Keys.Where(key => !existingStyles.Contains(key)).ToArray();
        var selection = NormalizedHfSelection();
        var hasSelection = firstHover ? selection is not null : _hfStylePreviewHasSelection;
        var plan = NamedStyleApplicationPlanner.Resolve(_doc, styleId, hasSelection);
        if (plan is null)
        {
            foreach (var key in seeded) _doc.Styles.Remove(key);
            return;
        }

        if (firstHover)
        {
            _hfStylePreviewRanges = HeaderFooterStyleTargets()
                .Select(target =>
                {
                    var paragraph = GetHfParagraph(target);
                    var start = selection is { } span && target.ParaIdx == span.Start.ParagraphIndex
                        ? span.Start.Offset : 0;
                    var end = selection is { } endSpan && target.ParaIdx == endSpan.End.ParagraphIndex
                        ? endSpan.End.Offset : paragraph?.PlainText.Length ?? 0;
                    return (Paragraph: paragraph, Start: start, End: end,
                        CanFormat: end > start && HfEditIsAllowed(target, start, end));
                })
                .Where(range => range.Paragraph is not null)
                .Select(range => (range.Paragraph!, range.Start, range.End, range.CanFormat))
                .ToArray();
        }

        var paragraphs = _hfStylePreviewRanges.Select(range => range.Paragraph).ToArray();
        var applied = previews.PreviewExternal(styleId, paragraphs, () =>
        {
            foreach (var range in _hfStylePreviewRanges)
            {
                if (plan.Kind == NamedStyleApplicationKind.Paragraph)
                    range.Paragraph.StyleId = plan.EffectiveStyle.Id;
                else if (range.CanFormat)
                {
                    RevisionEditPlanner.ApplyFormattingRange(range.Paragraph, range.Start, range.End,
                        format => NamedStyleApplicationPlanner.OverlayCharacterStyle(format, plan.EffectiveStyle.Run));
                    SetHeaderFooterRunStyle(range.Paragraph, range.Start, range.End, plan.EffectiveStyle.Id);
                }
            }
        });
        if (!applied)
        {
            foreach (var key in seeded) _doc.Styles.Remove(key);
            return;
        }

        previews.RegisterExternalSeededStyles(seeded);
        if (firstHover)
        {
            _hfStylePreviewSelection = (caret, _hfSelectionAnchor);
            _hfStylePreviewHasSelection = hasSelection;
        }
        ClearBitmapCache();
        InvalidateLayoutAndVisual();
    }

    private static void SetHeaderFooterRunStyle(Paragraph paragraph, int start, int end, string styleId)
    {
        var offset = 0;
        foreach (var run in paragraph.Runs)
        {
            var next = offset + run.Text.Length;
            if (next > offset && offset >= start && next <= end)
                run.StyleId = styleId;
            offset = next;
        }
    }
}
