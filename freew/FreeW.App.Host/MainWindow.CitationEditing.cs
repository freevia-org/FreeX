using FreeW.App.Host.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Host;

public sealed partial class MainWindow
{
    private void OnCitationEditRequested(DocumentView editor, ComplexField field)
    {
        if (!CitationFieldEditing.TryRead(field, out var options))
            return;

        var dialog = new CitationOptionsDialog(this, options);
        dialog.ShowDialog();
        if (dialog.Result is { } result)
            editor.ApplyCitationOptions(field, result);
    }
}
