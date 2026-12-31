using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    public SectionBreakKind CurrentSectionStart()
    {
        var index = CurrentPageSettingsSectionIndex();
        return index > 0 ? _doc.Sections[index - 1].BreakKind : SectionBreakKind.NextPage;
    }

    public void ApplyPageSetup(PageSetupDialogResult result, bool wholeDocument)
    {
        if (!AllowsRestrictEditingOperation(RestrictEditingOperationKind.BodyFormatting))
            return;
        DesignEdits.ApplyPageSetup(result, CurrentPageSettingsSectionIndex(), wholeDocument);
    }
}
