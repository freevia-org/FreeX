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
        var current = Array.FindIndex(regions, region =>
            ReferenceEquals(region, focused) || focused.GetVisualAncestors().Contains(region));
        var moved = TryFocusNextWindowRegion(regions.Length, current, e.KeyModifiers == KeyModifiers.Shift, index =>
        {
            var region = regions[index];
            var target = region.Focusable && region.IsTabStop ? region :
                region.GetVisualDescendants().OfType<Control>().FirstOrDefault(control =>
                    control.Focusable && control.IsTabStop && control.IsEffectivelyVisible && control.IsEffectivelyEnabled);
            return target?.Focus(NavigationMethod.Tab) == true;
        });
        if (moved)
            e.Handled = true;
        return moved;
    }

    internal static bool TryFocusNextWindowRegion(int count, int current, bool reverse, Func<int, bool> tryFocus)
    {
        if (count <= 0)
            return false;
        var direction = reverse ? -1 : 1;
        var start = current < 0 ? (reverse ? 0 : -1) : current;
        for (var step = 1; step <= count; step++)
        {
            if (tryFocus((start + direction * step + count) % count))
                return true;
        }
        return false;
    }
}
