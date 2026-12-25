using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.Media;
using FreeX.App.Services;
using FreeX.Core.Model;

using AvaloniaHorizontalAlignment = Avalonia.Layout.HorizontalAlignment;

namespace FreeX.App.Avalonia;

/// <summary>
/// Builds the compact Excel-style ribbon color gallery from the same portable palette plan used by
/// the WPF color picker. Only the controls are platform-specific; colors, theme shades, ordering,
/// recent-color behavior, and hex labels remain shared.
/// </summary>
internal static class RibbonColorPaletteFlyout
{
    private const double SwatchSize = 20;
    private const double SwatchGap = 2;

    public static Flyout Create(
        WorkbookTheme theme,
        RecentColorsStore recentColors,
        string topActionLabel,
        Action topAction,
        Action<CellColor, WorkbookThemeColorReference?> applyColor,
        string moreColorsLabel,
        Func<Task<CellColor?>> showMoreColorsAsync)
    {
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(recentColors);
        ArgumentException.ThrowIfNullOrWhiteSpace(topActionLabel);
        ArgumentNullException.ThrowIfNull(topAction);
        ArgumentNullException.ThrowIfNull(applyColor);
        ArgumentException.ThrowIfNullOrWhiteSpace(moreColorsLabel);
        ArgumentNullException.ThrowIfNull(showMoreColorsAsync);

        Flyout? flyout = null;

        // R142-services-theme-colors-1: themeColor is non-null only for an Accent1-6 theme swatch
        // (see CellColorPalettePlanner.ThemeAccentColumn) -- Standard/Recent/Custom swatches and
        // "More Colors..." always pass null, so they keep applying a flat color exactly as before.
        void Apply(CellColor color, WorkbookThemeColorReference? themeColor)
        {
            recentColors.Remember(color);
            applyColor(color, themeColor);
            flyout?.Hide();
        }

        var plan = CellColorPalettePlanner.BuildMenuPlan(
            recentColors.Colors,
            recentColors.Capacity,
            includeCustomSpectrum: false,
            theme);
        var themeSection = plan.Sections.Single(section => section.Kind == CellColorPaletteSectionKind.Theme);
        var standardSection = plan.Sections.Single(section => section.Kind == CellColorPaletteSectionKind.Standard);
        var recentSection = plan.Sections.FirstOrDefault(section => section.Kind == CellColorPaletteSectionKind.Recent);

        var root = new StackPanel
        {
            Width = 238,
            Spacing = 5,
        };

        var top = CreateTextAction(topActionLabel, () =>
        {
            topAction();
            flyout?.Hide();
        }, "RibbonColorPaletteTopAction");
        root.Children.Add(top);
        root.Children.Add(CreateSeparator());
        root.Children.Add(CreateSectionLabel("Theme Colors"));
        var themeGrid = CreateThemeGrid(themeSection.ThemeColumns, Apply);
        root.Children.Add(themeGrid);
        root.Children.Add(CreateSectionLabel("Standard Colors", new Thickness(0, 3, 0, 0)));
        var standardGrid = CreateSwatchRow(standardSection.Swatches, Apply, "RibbonStandardColor");
        root.Children.Add(standardGrid);
        Grid? recentGrid = null;

        if (recentSection is { Swatches.Count: > 0 })
        {
            root.Children.Add(CreateSectionLabel("Recent Colors", new Thickness(0, 3, 0, 0)));
            recentGrid = CreateSwatchRow(recentSection.Swatches, Apply, "RibbonRecentColor");
            root.Children.Add(recentGrid);
        }

        root.Children.Add(CreateSeparator());
        var moreColors = CreateTextAction(moreColorsLabel, async () =>
        {
            flyout?.Hide();
            if (await showMoreColorsAsync() is { } selected)
                Apply(selected, themeColor: null);
        }, "RibbonColorPaletteMoreColors");
        root.Children.Add(moreColors);

        var rows = new List<IReadOnlyList<Button>> { new[] { top } };
        AddGridRows(rows, themeGrid);
        AddGridRows(rows, standardGrid);
        if (recentGrid is not null)
            AddGridRows(rows, recentGrid);
        rows.Add(new[] { moreColors });
        AttachKeyboardNavigation(root, rows);

        flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xA6, 0xA6, 0xA6)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6),
                Child = root,
            },
        };
        flyout.Opened += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (flyout.IsOpen && rows.Count > 1)
                rows[1][0].Focus();
        }, DispatcherPriority.Input);
        return flyout;
    }

    private static void AddGridRows(List<IReadOnlyList<Button>> rows, Grid grid)
    {
        foreach (var row in grid.Children.OfType<Button>().GroupBy(Grid.GetRow).OrderBy(group => group.Key))
            rows.Add(row.OrderBy(Grid.GetColumn).ToArray());
    }

    private static void AttachKeyboardNavigation(StackPanel root, IReadOnlyList<IReadOnlyList<Button>> rows)
    {
        var preferredColumn = 0;
        var moving = false;
        foreach (var row in rows)
        for (var column = 0; column < row.Count; column++)
        {
            var index = column;
            row[column].GotFocus += (_, _) =>
            {
                if (!moving && row.Count > 1)
                    preferredColumn = index;
            };
        }

        root.AddHandler(InputElement.KeyDownEvent, (_, args) =>
        {
            if (args.KeyModifiers != KeyModifiers.None ||
                args.Key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End))
                return;

            var focused = TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement();
            var rowIndex = -1;
            var columnIndex = -1;
            for (var r = 0; r < rows.Count && rowIndex < 0; r++)
            for (var c = 0; c < rows[r].Count; c++)
                if (ReferenceEquals(rows[r][c], focused))
                {
                    rowIndex = r;
                    columnIndex = c;
                    break;
                }
            if (rowIndex < 0)
                return;

            var nextRow = rowIndex;
            var nextColumn = columnIndex;
            switch (args.Key)
            {
                case Key.Left: nextColumn = Math.Max(0, columnIndex - 1); break;
                case Key.Right: nextColumn = Math.Min(rows[rowIndex].Count - 1, columnIndex + 1); break;
                case Key.Up: nextRow = Math.Max(0, rowIndex - 1); break;
                case Key.Down: nextRow = Math.Min(rows.Count - 1, rowIndex + 1); break;
                case Key.Home: nextRow = 0; nextColumn = 0; break;
                case Key.End: nextRow = rows.Count - 1; nextColumn = 0; break;
            }
            if (args.Key is Key.Up or Key.Down)
                nextColumn = Math.Min(preferredColumn, rows[nextRow].Count - 1);
            else if (rows[nextRow].Count > 1)
                preferredColumn = nextColumn;

            moving = true;
            try { rows[nextRow][nextColumn].Focus(); }
            finally { moving = false; }
            args.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    private static Grid CreateThemeGrid(
        IReadOnlyList<CellColorThemeColumn> columns,
        Action<CellColor, WorkbookThemeColorReference?> applyColor)
    {
        var grid = new Grid
        {
            ColumnSpacing = SwatchGap,
            RowSpacing = SwatchGap,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
        };
        for (var col = 0; col < columns.Count; col++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(SwatchSize, GridUnitType.Pixel));
        var rowCount = columns.Count == 0 ? 0 : columns.Max(column => column.Shades.Count);
        for (var row = 0; row < rowCount; row++)
            grid.RowDefinitions.Add(new RowDefinition(SwatchSize, GridUnitType.Pixel));

        for (var col = 0; col < columns.Count; col++)
        {
            var column = columns[col];
            for (var row = 0; row < column.Shades.Count; row++)
            {
                var swatch = CreateSwatchButton(
                    column.Shades[row],
                    applyColor,
                    $"RibbonThemeColor{col}_{row}",
                    $"{column.Name}, {column.Shades[row].Hex}");
                Grid.SetColumn(swatch, col);
                Grid.SetRow(swatch, row);
                grid.Children.Add(swatch);
            }
        }

        return grid;
    }

    private static Grid CreateSwatchRow(
        IReadOnlyList<CellColorSwatch> swatches,
        Action<CellColor, WorkbookThemeColorReference?> applyColor,
        string automationIdPrefix)
    {
        var grid = new Grid
        {
            ColumnSpacing = SwatchGap,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
        };
        for (var i = 0; i < swatches.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(SwatchSize, GridUnitType.Pixel));
            var button = CreateSwatchButton(swatches[i], applyColor, $"{automationIdPrefix}{i}", swatches[i].Hex);
            Grid.SetColumn(button, i);
            grid.Children.Add(button);
        }

        return grid;
    }

    private static Button CreateSwatchButton(
        CellColorSwatch swatch,
        Action<CellColor, WorkbookThemeColorReference?> applyColor,
        string automationId,
        string accessibleName)
    {
        var color = swatch.Color;
        var themeColor = swatch.ThemeColor;
        var button = new Button
        {
            Width = SwatchSize,
            Height = SwatchSize,
            MinWidth = SwatchSize,
            MinHeight = SwatchSize,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xA6, 0xA6, 0xA6)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(0),
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, accessibleName);
        ToolTip.SetTip(button, accessibleName);
        button.Click += (_, _) => applyColor(color, themeColor);
        return button;
    }

    private static Button CreateTextAction(string label, Action action, string automationId)
    {
        var button = new Button
        {
            Content = label,
            Height = 26,
            Padding = new Thickness(5, 2),
            HorizontalContentAlignment = AvaloniaHorizontalAlignment.Left,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Stretch,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            FontSize = 12,
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock CreateSectionLabel(string text, Thickness? margin = null) =>
        new()
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Margin = margin ?? new Thickness(0),
        };

    private static Border CreateSeparator() =>
        new()
        {
            Height = 1,
            Background = new SolidColorBrush(Color.FromRgb(0xD9, 0xD9, 0xD9)),
            Margin = new Thickness(-8, 1),
        };
}
