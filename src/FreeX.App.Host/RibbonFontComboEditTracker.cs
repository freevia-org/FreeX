using System;
using System.Collections.Generic;
using System.Windows.Controls;

namespace FreeX.App.Host;

// A ribbon box can display the active cell's font while other selected cells differ.
// Merely tabbing through the box must not apply that displayed value to the selection.
internal sealed class RibbonFontComboEditTracker
{
    private readonly Dictionary<ComboBox, string> _initialText = new();

    public void Begin(ComboBox combo) => _initialText.TryAdd(combo, combo.Text);

    public void MarkCommitted(ComboBox? combo, string? committedText = null)
    {
        if (combo is not null && _initialText.ContainsKey(combo))
            _initialText[combo] = committedText ?? combo.Text;
    }

    public bool Finish(ComboBox combo) =>
        _initialText.Remove(combo, out var initial) && !string.Equals(initial, combo.Text, StringComparison.Ordinal);
}
