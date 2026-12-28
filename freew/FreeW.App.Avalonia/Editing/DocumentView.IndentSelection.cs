using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    /// <summary>Indent each selected paragraph, or the caret paragraph when collapsed.</summary>
    public void IncreaseIndent() => ChangeSelectedIndent(increase: true);

    /// <summary>Outdent each selected paragraph, or the caret paragraph when collapsed.</summary>
    public void DecreaseIndent() => ChangeSelectedIndent(increase: false);

    private void ChangeSelectedIndent(bool increase)
    {
        if (IsEditingLocked) return;

        FormatSelectedParagraphs(formatting =>
        {
            if (formatting.ListKind != ListKind.None)
                return formatting with
                {
                    ListLevel = increase ? Math.Min(formatting.ListLevel + 1, 8)
                        : Math.Max(formatting.ListLevel - 1, 0)
                };

            return increase ? Indentation.IncreaseIndent(formatting)
                : Indentation.DecreaseIndent(formatting);
        });
    }
}
