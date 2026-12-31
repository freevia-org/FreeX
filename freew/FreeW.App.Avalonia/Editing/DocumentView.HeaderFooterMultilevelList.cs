using FreeW.App.Presentation.Dialogs;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private void ApplyHeaderFooterMultilevelListDefinition(MultilevelListDefinition definition)
    {
        if (IsEditingLocked || _hfCaret is null)
            return;

        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            var applied = false;
            FormatHfParagraphs(paragraph =>
            {
                var formatting = MultilevelListDialogPlanner.ApplyDefinition(paragraph.Formatting, definition);
                paragraph.Formatting = formatting;
                var styleId = MultilevelListDialogPlanner.ResolveLinkedHeadingStyleId(formatting.ListLevel, definition);
                if (styleId is not null && _doc.Styles.ContainsKey(styleId))
                    paragraph.StyleId = styleId;
                applied = true;
            });
            if (applied)
                MutationSession.SetMultiLevelNumberFormats(definition.NumberFormats);
            if (ownsGroup) MutationBus.CommitUndoGroup("Define Multilevel List");
        }
        catch
        {
            if (ownsGroup) MutationBus.RollbackUndoGroup();
            throw;
        }
    }
}
