using Free.Shared.Ribbon;
using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia.Ribbon;

internal sealed class EquationRibbonContextSource : IRibbonContextSource
{
    internal const string ContextKey = "equation";
    private readonly DocumentView _editor;

    public EquationRibbonContextSource(DocumentView editor)
    {
        _editor = editor;
        _editor.CaretMoved += () => ContextChanged?.Invoke(this, EventArgs.Empty);
    }

    public RibbonContextState Current => !_editor.IsEquationEditorOpen && _editor.SelectedEquation() is null
        ? RibbonContextState.None : RibbonContextState.None.With(ContextKey);

    public event EventHandler? ContextChanged;
}
