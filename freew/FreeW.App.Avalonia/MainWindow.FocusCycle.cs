using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    internal static bool IsWindowFocusCycleKey(Key key, KeyModifiers modifiers) =>
        key == Key.F6 && modifiers is KeyModifiers.None or KeyModifiers.Shift;

    private bool TryCycleWindowFocus(KeyEventArgs e)
    {
        if (!IsWindowFocusCycleKey(e.Key, e.KeyModifiers)
            || FocusManager?.GetFocusedElement() is not Visual focused
            || TopLevel.GetTopLevel(focused) != this)
            return false;

        var regions = new Control?[]
        {
            _editor, _ribbonControl, _navPane, _selectionPane, _reviewingPane,
            _reviewBalloonsPane, _revealPane, _thesaurusPane, _spellingGrammarPane,
            _notesPane, _statusBar
        }.Where(region => region is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true })
            .Cast<Control>().ToArray();
        if (regions.Length == 0)
            return false;

        var current = Array.FindIndex(regions, region =>
            ReferenceEquals(region, focused) || focused.GetVisualAncestors().Contains(region));
        var direction = e.KeyModifiers == KeyModifiers.Shift ? -1 : 1;
        var start = current < 0 ? (direction > 0 ? -1 : 0) : current;
        for (var step = 1; step <= regions.Length; step++)
        {
            var region = regions[(start + direction * step + regions.Length) % regions.Length];
            var target = region.Focusable && region.IsTabStop ? region :
                region.GetVisualDescendants().OfType<Control>().FirstOrDefault(control =>
                    control.Focusable && control.IsTabStop && control.IsEffectivelyVisible && control.IsEffectivelyEnabled);
            if (target?.Focus(NavigationMethod.Tab) == true)
            {
                e.Handled = true;
                return true;
            }
        }
        return false;
    }
}
