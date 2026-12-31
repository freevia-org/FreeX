using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private ((HfTarget Target, int Offset) Caret, (HfTarget Target, int Offset)? Anchor)?
        _hfStylePreviewSelection;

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

        if (!ParagraphStylePreviews.HasExternalPreview)
        {
            if (ParagraphStylePreviews.HasActivePreview)
                ParagraphStylePreviews.Cancel();
            BuiltInStyles.EnsureSeeded(_doc, styleId);
            var paragraphs = HeaderFooterStyleTargets()
                .Select(GetHfParagraph)
                .OfType<Paragraph>()
                .ToArray();
            if (!ParagraphStylePreviews.PreviewExternal(styleId, paragraphs))
                return;
            _hfStylePreviewSelection = (caret, _hfSelectionAnchor);
        }
        else
        {
            BuiltInStyles.EnsureSeeded(_doc, styleId);
            // The first hover owns the target even when the selection has since moved.
            if (!ParagraphStylePreviews.PreviewExternal(styleId, []))
                return;
        }

        ClearBitmapCache();
        InvalidateLayoutAndVisual();
    }
}
