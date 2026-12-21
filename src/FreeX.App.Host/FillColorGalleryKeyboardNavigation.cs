using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FreeX.App.Host;

/// <summary>Routes keyboard input through the embedded swatch grid and its two menu actions.</summary>
internal sealed class FillColorGalleryKeyboardNavigation
{
    private const int Columns = 10;
    private readonly MenuItem _palette;
    private readonly IReadOnlyList<Button> _swatches;
    private readonly MenuItem _noFill;
    private readonly MenuItem _moreColors;
    private int _lastColumn;

    private FillColorGalleryKeyboardNavigation(MenuItem palette, IReadOnlyList<Button> swatches,
        MenuItem noFill, MenuItem moreColors, int initial)
    {
        _palette = palette;
        _swatches = swatches;
        _noFill = noFill;
        _moreColors = moreColors;
        Select(initial, focus: false);
    }

    internal int CurrentIndex { get; private set; }

    internal static void Attach(ContextMenu menu, MenuItem palette, IReadOnlyList<Button> swatches,
        MenuItem noFill, MenuItem moreColors, int initial)
    {
        menu.Tag = new FillColorGalleryKeyboardNavigation(palette, swatches, noFill, moreColors, initial);
        menu.PreviewKeyDown -= OnPreviewKeyDown;
        menu.PreviewKeyDown += OnPreviewKeyDown;
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is ContextMenu menu && Keyboard.Modifiers == ModifierKeys.None && TryHandleKey(menu, e.Key))
            e.Handled = true;
    }

    internal static bool TryHandleKey(ContextMenu menu, Key key)
    {
        if (menu.Tag is not FillColorGalleryKeyboardNavigation navigation)
            return false;

        var index = navigation.CurrentIndex;
        var count = navigation._swatches.Count;
        var next = key switch
        {
            Key.Home => 0,
            Key.End => count + 1,
            Key.Left when index < count && index % Columns > 0 => index - 1,
            Key.Right when index < count - 1 && index % Columns < Columns - 1 => index + 1,
            Key.Up when index == count + 1 => count,
            Key.Up when index == count => Math.Max(0, count - Columns + navigation._lastColumn),
            Key.Up when index < count && index >= Columns => index - Columns,
            Key.Down when index < count - Columns => index + Columns,
            Key.Down when index < count => count,
            Key.Down when index == count => count + 1,
            Key.Enter or Key.Space => -1,
            Key.Left or Key.Right or Key.Up or Key.Down => index,
            _ => -2
        };
        if (next == -2)
            return false;
        if (next == -1)
        {
            navigation.Activate(menu);
            return true;
        }

        navigation.Select(next, focus: true);
        return true;
    }

    private void Select(int index, bool focus)
    {
        foreach (var swatch in _swatches)
        {
            swatch.BorderBrush = Brushes.Gray;
            swatch.BorderThickness = new Thickness(1);
        }

        CurrentIndex = index;
        if (index < _swatches.Count)
        {
            _lastColumn = index % Columns;
            _swatches[index].BorderBrush = SystemColors.HighlightBrush;
            _swatches[index].BorderThickness = new Thickness(2);
        }

        if (focus)
        {
            var item = index < _swatches.Count ? _palette : index == _swatches.Count ? _noFill : _moreColors;
            if (item.IsVisible)
                item.Focus();
        }
    }

    private void Activate(ContextMenu menu)
    {
        if (CurrentIndex < _swatches.Count)
        {
            _swatches[CurrentIndex].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return;
        }

        var item = CurrentIndex == _swatches.Count ? _noFill : _moreColors;
        menu.IsOpen = false;
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
}
