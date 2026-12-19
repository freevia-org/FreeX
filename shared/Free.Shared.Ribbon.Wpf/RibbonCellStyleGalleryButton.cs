using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace Free.Shared.Ribbon.Wpf;

/// <summary>
/// Excel-style Cell Styles gallery: a compact ribbon button opens categorized live style previews
/// instead of a long text-only menu. The host still owns the actual style commands.
/// </summary>
public sealed class RibbonCellStyleGalleryButton : Button
{
    private readonly Popup _popup;
    private readonly StackPanel _sections = new();
    private Action<RibbonCommandId, object?>? _execute;
    private IReadOnlyList<string> _itemHeaders = Array.Empty<string>();
    // The tiles row by row, as Excel's arrow keys walk them: Right and Left move along a row,
    // Up and Down move between rows (across sections) keeping the column.
    private readonly List<List<Button>> _rows = [];
    private int _row;
    private int _column;
    private Window? _keyboardWindow;
    private const int TileColumns = 6;

    public RibbonCellStyleGalleryButton()
    {
        _popup = new Popup
        {
            AllowsTransparency = true,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            Child = new Border
            {
                Width = 780,
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(92, 92, 92)),
                BorderThickness = new Thickness(1),
                Child = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    MaxHeight = 620,
                    Content = _sections,
                },
            },
        };
        _popup.Closed += (_, _) => DetachKeyboard();
        Unloaded += (_, _) => CloseGallery();
    }

    /// <summary>The style tile the arrow keys have reached, or null when the gallery is closed.</summary>
    public string? HighlightedHeader =>
        _popup.IsOpen && _row < _rows.Count && _column < _rows[_row].Count
            ? AutomationProperties.GetName(_rows[_row][_column])
            : null;

    /// <summary>Handles a key while the gallery is open, as Excel's gallery does. Returns true when handled.</summary>
    public bool HandleGalleryKey(Key key)
    {
        if (!_popup.IsOpen || _rows.Count == 0)
            return false;

        switch (key)
        {
            case Key.Right:
                if (_column + 1 < _rows[_row].Count)
                    _column++;
                else if (_row + 1 < _rows.Count)
                {
                    _row++;
                    _column = 0;
                }
                break;
            case Key.Left:
                if (_column > 0)
                    _column--;
                else if (_row > 0)
                {
                    _row--;
                    _column = _rows[_row].Count - 1;
                }
                break;
            case Key.Down:
                if (_row + 1 < _rows.Count)
                {
                    _row++;
                    _column = Math.Min(_column, _rows[_row].Count - 1);
                }
                break;
            case Key.Up:
                if (_row > 0)
                {
                    _row--;
                    _column = Math.Min(_column, _rows[_row].Count - 1);
                }
                break;
            case Key.Enter:
            case Key.Space:
                Invoke(_rows[_row][_column]);
                return true;
            case Key.Escape:
                CloseGallery();
                return true;
            default:
                return false;
        }

        UpdateHighlight();
        return true;
    }

    public bool IsGalleryOpen => _popup.IsOpen;

    public FrameworkElement GalleryPopupChild => (FrameworkElement)_popup.Child;

    public IReadOnlyList<string> ItemHeaders => _itemHeaders;

    public void SetMenu(RibbonMenu menu, Action<RibbonCommandId, object?> execute)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(execute);

        _execute = execute;
        _sections.Children.Clear();
        _rows.Clear();
        var choices = menu.Items.Where(item => item.Kind == RibbonMenuItemKind.Command && item.CommandId is not null)
            .ToArray();
        _itemHeaders = choices.Select(item => item.Header).ToArray();
        foreach (var section in CellStyleSections)
        {
            var items = section.Headers
                .Select(header => choices.FirstOrDefault(item => string.Equals(item.Header, header, StringComparison.Ordinal)))
                .OfType<RibbonMenuItem>()
                .ToArray();
            if (items.Length > 0)
                _sections.Children.Add(CreateSection(section.Title, items));
        }

        var assignedHeaders = CellStyleSections.SelectMany(section => section.Headers).ToHashSet(StringComparer.Ordinal);
        var remaining = choices.Where(item => !assignedHeaders.Contains(item.Header)).ToArray();
        if (remaining.Length > 0)
            _sections.Children.Add(CreateSection("Number Format", remaining));
    }

    public void OpenGallery()
    {
        if (!IsEnabled || _sections.Children.Count == 0)
            return;

        _popup.PlacementTarget = this;
        _row = 0;
        _column = 0;
        _popup.IsOpen = true;
        UpdateHighlight();
        AttachKeyboard();
    }

    public void CloseGallery() => _popup.IsOpen = false;

    private void AttachKeyboard()
    {
        DetachKeyboard();
        _keyboardWindow = Window.GetWindow(this);
        if (_keyboardWindow is not null)
            _keyboardWindow.PreviewKeyDown += Window_PreviewKeyDown;
    }

    private void DetachKeyboard()
    {
        if (_keyboardWindow is not null)
            _keyboardWindow.PreviewKeyDown -= Window_PreviewKeyDown;
        _keyboardWindow = null;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers is ModifierKeys.None && HandleGalleryKey(e.Key))
            e.Handled = true;
    }

    private void UpdateHighlight()
    {
        for (var r = 0; r < _rows.Count; r++)
        {
            for (var c = 0; c < _rows[r].Count; c++)
            {
                var tile = _rows[r][c];
                var visual = CellStyleTileVisual.For(AutomationProperties.GetName(tile));
                var highlighted = r == _row && c == _column;
                tile.BorderBrush = highlighted ? HighlightBrush : visual.Border;
                tile.BorderThickness = highlighted ? new Thickness(2) : visual.BorderThickness;
            }
        }
    }

    private static readonly Brush HighlightBrush = CreateFrozenBrush(Color.FromRgb(242, 148, 0));

    private static Brush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void Invoke(Button tile)
    {
        CloseGallery();
        if (tile.Tag is RibbonCommandId commandId)
            _execute?.Invoke(commandId, tile);
    }

    private FrameworkElement CreateSection(string title, IReadOnlyList<RibbonMenuItem> items)
    {
        var section = new StackPanel { Margin = new Thickness(8, 6, 8, 2) };
        section.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(45, 45, 45)),
            Margin = new Thickness(4, 0, 0, 4),
        });

        var tiles = new UniformGrid { Columns = TileColumns };
        List<Button>? row = null;
        foreach (var item in items)
        {
            var tile = CreateTile(item);
            tiles.Children.Add(tile);
            if (row is null || row.Count == TileColumns)
            {
                row = [];
                _rows.Add(row);
            }

            row.Add(tile);
        }
        section.Children.Add(tiles);
        return section;
    }

    private Button CreateTile(RibbonMenuItem item)
    {
        var visual = CellStyleTileVisual.For(item.Header);
        var label = new TextBlock
        {
            Text = item.Header,
            FontSize = visual.FontSize - 2,
            FontWeight = visual.Bold ? FontWeights.SemiBold : FontWeights.Normal,
            FontStyle = visual.Italic ? FontStyles.Italic : FontStyles.Normal,
            Foreground = visual.Foreground,
            TextDecorations = visual.Underline ? TextDecorations.Underline : null,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(8, 0, 8, 0),
        };
        var tile = new Button
        {
            Content = label,
            Height = titleHeight(item.Header),
            Margin = new Thickness(3),
            Background = visual.Background,
            BorderBrush = visual.Border,
            BorderThickness = visual.BorderThickness,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Tag = item.CommandId,
            ToolTip = item.Header,
        };
        AutomationProperties.SetName(tile, item.Header);
        tile.Click += (_, _) => Invoke(tile);
        return tile;

        static double titleHeight(string header) =>
            header is "Heading 1" or "Heading 2" ? 44 : 34;
    }

    private sealed record CellStyleSection(string Title, IReadOnlyList<string> Headers);

    private static readonly IReadOnlyList<CellStyleSection> CellStyleSections =
    [
        // Excel's order and grouping, six to a row.
        new("Good, Bad and Neutral", ["Normal", "Bad", "Good", "Neutral"]),
        new("Data and Model", ["Calculation", "Check Cell", "Explanatory Text", "Input", "Linked Cell", "Note", "Output", "Warning Text"]),
        new("Titles and Headings", ["Heading 1", "Heading 2", "Heading 3", "Heading 4", "Title", "Total"]),
        new("Themed Cell Styles", [
            "20% - Accent 1", "20% - Accent 2", "20% - Accent 3", "20% - Accent 4", "20% - Accent 5", "20% - Accent 6",
            "40% - Accent 1", "40% - Accent 2", "40% - Accent 3", "40% - Accent 4", "40% - Accent 5", "40% - Accent 6",
            "60% - Accent 1", "60% - Accent 2", "60% - Accent 3", "60% - Accent 4", "60% - Accent 5", "60% - Accent 6"]),
        new("Number Format", ["Comma", "Comma [0]", "Currency", "Currency [0]", "Percent"]),
        new("Hyperlink", ["Hyperlink", "Followed Hyperlink"]),
    ];
}

internal sealed record CellStyleTileVisual(
    Brush Background,
    Brush Foreground,
    Brush Border,
    Thickness BorderThickness,
    bool Bold = false,
    bool Italic = false,
    bool Underline = false,
    double FontSize = 14)
{
    public static CellStyleTileVisual For(string header)
    {
        var black = Brushes.Black;
        var muted = new SolidColorBrush(Color.FromRgb(89, 89, 89));
        var defaultBorder = new SolidColorBrush(Color.FromRgb(166, 166, 166));
        return header switch
        {
            "Normal" => new(Brushes.White, black, Brushes.Black, new Thickness(2)),
            "Good" => new(Brush("C6EFCE"), Brush("006100"), defaultBorder, new Thickness(1)),
            "Bad" => new(Brush("FFC7CE"), Brush("9C0006"), defaultBorder, new Thickness(1)),
            "Neutral" => new(Brush("FFEB9C"), Brush("9C5700"), defaultBorder, new Thickness(1)),
            "Input" => new(Brush("FFCC99"), Brush("3F3F76"), Brush("7F7F7F"), new Thickness(1)),
            "Output" => new(Brush("F2F2F2"), Brush("3F3F3F"), Brush("3F3F3F"), new Thickness(1), Bold: true),
            "Calculation" => new(Brush("F2F2F2"), Brush("FA7D00"), Brush("7F7F7F"), new Thickness(1), Bold: true),
            "Check Cell" => new(Brush("A5A5A5"), Brushes.White, Brush("3F3F3F"), new Thickness(3), Bold: true),
            "Linked Cell" => new(Brushes.White, Brush("FA7D00"), Brush("FF8001"), new Thickness(0, 0, 0, 3)),
            "Explanatory Text" => new(Brushes.White, Brush("7F7F7F"), Brushes.Transparent, new Thickness(0), Italic: true),
            "Heading 1" => new(Brushes.White, Brush("17365D"), Brush("5B9BD5"), new Thickness(0, 0, 0, 2), Bold: true, FontSize: 19),
            "Heading 2" => new(Brushes.White, Brush("1F4E79"), Brush("5B9BD5"), new Thickness(0, 0, 0, 2), Bold: true, FontSize: 16),
            "Heading 3" => new(Brushes.White, Brush("1F4E79"), Brush("5B9BD5"), new Thickness(0, 0, 0, 1), Bold: true),
            "Heading 4" => new(Brushes.White, Brush("1F4E79"), defaultBorder, new Thickness(0, 0, 0, 1), Bold: true),
            "Title" => new(Brushes.White, Brush("17365D"), Brushes.Transparent, new Thickness(0), Bold: true, FontSize: 18),
            "Note" => new(Brush("FFFFCC"), black, Brush("B2B2B2"), new Thickness(1)),
            "Warning Text" => new(Brushes.White, Brush("FF0000"), Brushes.Transparent, new Thickness(0)),
            "Total" => new(Brushes.White, black, Brushes.Black, new Thickness(0, 1, 0, 2), Bold: true),
            "Hyperlink" => new(Brushes.White, Brush("0563C1"), defaultBorder, new Thickness(1), Underline: true),
            "Followed Hyperlink" => new(Brushes.White, Brush("954F72"), defaultBorder, new Thickness(1), Underline: true),
            _ when header.Contains("Accent", StringComparison.Ordinal) => Accent(header, defaultBorder),
            _ => new(Brushes.White, black, defaultBorder, new Thickness(1)),
        };
    }

    private static CellStyleTileVisual Accent(string header, Brush border)
    {
        var index = int.TryParse(header[^1..], out var parsed) ? parsed : 1;
        var accent = index switch
        {
            1 => Color.FromRgb(91, 155, 213),
            2 => Color.FromRgb(237, 125, 49),
            3 => Color.FromRgb(165, 165, 165),
            4 => Color.FromRgb(255, 192, 0),
            5 => Color.FromRgb(68, 114, 196),
            _ => Color.FromRgb(112, 173, 71),
        };
        var mix = header.StartsWith("20%", StringComparison.Ordinal) ? .80 :
            header.StartsWith("40%", StringComparison.Ordinal) ? .60 : .40;
        var background = Color.FromRgb(
            (byte)(255 - ((255 - accent.R) * mix)),
            (byte)(255 - ((255 - accent.G) * mix)),
            (byte)(255 - ((255 - accent.B) * mix)));
        return new CellStyleTileVisual(new SolidColorBrush(background), Brushes.Black, border, new Thickness(1));
    }

    private static Brush Brush(string hex) =>
        new SolidColorBrush((Color)ColorConverter.ConvertFromString($"#{hex}")!);
}
