using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private void OnCitationEditRequested(DocumentView editor, ComplexField field) =>
        RunUiTask(async () =>
        {
            if (!CitationFieldEditing.TryRead(field, out var options))
                return;

            var dialog = new CitationOptionsDialog(options);
            await dialog.ShowDialog(this);
            if (dialog.Result is { } result)
                editor.ApplyCitationOptions(field, result);
        });
}
