using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public partial class FormatCellsDialog
{
    private void DlgFontColorPickerButton_Click(object sender, RoutedEventArgs e) =>
        PickColorInto(
            DlgFontColorBox,
            allowNoColor: false,
            UiText.Get("FormatCells_FontColorTitle"),
            dialog =>
            {
                _selectedFontThemeColor = dialog.SelectedThemeColor;
                if (dialog.SelectedColor is { } color)
                    RememberFontColor(color);
            });

    private void DlgFontColorSwatchButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
            return;

        WorkbookThemeColorReference? themeColor = null;
        if (button.Tag is CellColorSwatch swatch)
        {
            DlgFontColorBox.Text = ColorInputParser.FormatRgbColor(swatch.Color);
            themeColor = swatch.ThemeColor;
        }
        else if (button.Tag is string colorText)
            DlgFontColorBox.Text = colorText;

        _selectedFontThemeColor = themeColor;
        if (ColorInputParser.TryParseColorText(DlgFontColorBox.Text, out var selectedColor))
            RememberFontColor(selectedColor);

        DlgFontColorPopup.IsOpen = false;
    }

    private void DlgFontColorPaletteButton_Click(object sender, RoutedEventArgs e) =>
        DlgFontColorPopup.IsOpen = !DlgFontColorPopup.IsOpen;

    private void DlgFontColorMoreColorsButton_Click(object sender, RoutedEventArgs e)
    {
        DlgFontColorPopup.IsOpen = false;
        DlgFontColorPickerButton_Click(sender, e);
    }

    private void DlgFillColorPickerButton_Click(object sender, RoutedEventArgs e) =>
        PickColorInto(DlgFillColorBox, allowNoColor: true, UiText.Get("FormatCells_FillColorTitle"));

    private void DlgFillPatternColorPickerButton_Click(object sender, RoutedEventArgs e) =>
        PickColorInto(DlgFillPatternColorBox, allowNoColor: true, UiText.Get("FormatCells_PatternColorTitle"));

    private void DlgFillSwatchButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string colorText })
        {
            DlgFillColorBox.Text = colorText;
            DlgClearFillCheck.IsChecked = string.IsNullOrEmpty(colorText);
        }
    }

    private void DlgFillPatternSwatchButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string colorText })
            DlgFillPatternColorBox.Text = colorText;
    }

    private void PopulateFillPalettes()
    {
        DlgFillPalettePanel.Children.Clear();
        foreach (var entry in FormatCellsFillPalettePlanner.BackgroundEntries)
        {
            var button = new Button
            {
                Width = 28,
                Height = 20,
                Padding = new Thickness(0),
                Margin = new Thickness(0),
                Content = entry.IsMore ? "..." : null,
                Tag = entry.IsClear ? "" : entry.Color is { } color
                    ? ColorInputParser.FormatRgbColor(color)
                    : null,
                Background = entry.Color is { } rgb
                    ? new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B))
                    : Brushes.White,
                BorderBrush = Brushes.Gray,
            };
            var label = UiText.Get(entry.ResourceKey);
            button.ToolTip = label;
            AutomationProperties.SetName(button, label);
            button.Click += entry.IsMore ? DlgFillColorPickerButton_Click : DlgFillSwatchButton_Click;
            DlgFillPalettePanel.Children.Add(button);
        }

        DlgFillPatternColorPalettePanel.Children.Clear();
        foreach (var entry in FormatCellsFillPalettePlanner.PatternEntries)
        {
            var button = new Button
            {
                Width = 24,
                Height = 19,
                Padding = new Thickness(0),
                Margin = new Thickness(0),
                Content = entry.IsMore ? "..." : null,
                Tag = entry.Color is { } color
                    ? ColorInputParser.FormatRgbColor(color)
                    : null,
                Background = entry.Color is { } rgb
                    ? new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B))
                    : Brushes.White,
                BorderBrush = Brushes.Gray,
            };
            var label = UiText.Get(entry.ResourceKey);
            button.ToolTip = label;
            AutomationProperties.SetName(button, label);
            button.Click += entry.IsMore ? DlgFillPatternColorPickerButton_Click : DlgFillPatternSwatchButton_Click;
            DlgFillPatternColorPalettePanel.Children.Add(button);
        }
    }

    private void PopulateFontColorPalette()
    {
        DlgFontColorThemePalettePanel.Children.Clear();
        foreach (var column in CellColorPalettePlanner.BuildThemePalette(_theme))
        foreach (var swatch in column.Shades)
            DlgFontColorThemePalettePanel.Children.Add(CreateFontColorSwatch(swatch, column.Name));

        DlgFontColorStandardPalettePanel.Children.Clear();
        foreach (var swatch in CellColorPalettePlanner.BuildStandardSwatches())
            DlgFontColorStandardPalettePanel.Children.Add(CreateFontColorSwatch(
                swatch,
                UiText.Get("ColorPicker_StandardColorGroup")));

        PopulateRecentFontColors();
    }

    private void PopulateRecentFontColors()
    {
        DlgFontColorRecentPalettePanel.Children.Clear();
        var recentSwatches = _recentColors.Swatches;
        DlgFontColorRecentPaletteSection.Visibility = recentSwatches.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        foreach (var swatch in recentSwatches)
            DlgFontColorRecentPalettePanel.Children.Add(CreateFontColorSwatch(
                swatch,
                UiText.Get("ColorPicker_RecentColors")));
    }

    private void RememberFontColor(CellColor color)
    {
        _recentColors.Remember(color);
        PopulateRecentFontColors();
    }

    private Button CreateFontColorSwatch(CellColorSwatch swatch, string groupName)
    {
        var color = swatch.Color;
        var button = new Button
        {
            Width = 22,
            Height = 20,
            Margin = new Thickness(1),
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)),
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            Tag = swatch,
            ToolTip = UiText.Format("ColorPicker_GroupSwatchToolTip", groupName, swatch.Hex),
        };
        AutomationProperties.SetName(
            button,
            UiText.Format("ColorPicker_GroupSwatchAutomationName", groupName, swatch.Hex));
        AutomationProperties.SetHelpText(button, UiText.Get("ColorPicker_SwatchHelpText"));
        button.Click += DlgFontColorSwatchButton_Click;
        return button;
    }

    private void PickColorInto(
        TextBox target,
        bool allowNoColor,
        string title,
        Action<ColorPickerDialog>? onSelected = null)
    {
        var initial = TryParseColor(target.Text);
        var dialog = new ColorPickerDialog(initial, allowNoColor, theme: _theme) { Owner = this, Title = title };
        if (dialog.ShowDialog() != true)
            return;

        target.Text = dialog.SelectedColor is { } color ? ColorInputParser.FormatRgbColor(color) : "";
        onSelected?.Invoke(dialog);
    }

    private void UpdateFillPreview()
    {
        if (DlgFillSamplePreview is null)
            return;

        var fillBrush = DlgClearFillCheck.IsChecked == true
            ? Brushes.White
            : BrushForColor(TryParseColor(DlgFillColorBox.Text), Brushes.White);
        var patternStyle = SelectedFillPatternStyle();
        var patternColor = TryParseColor(DlgFillPatternColorBox.Text);

        DlgFillBackgroundPreview.Background = fillBrush;
        DlgFillSamplePreview.Background = fillBrush;
        DlgFillPatternSamplePreview.Background = fillBrush;
        DlgFillSamplePreview.BorderBrush = patternStyle == CellFillPatternStyle.None
            ? SystemColors.ControlDarkBrush
            : BrushForColor(patternColor, Brushes.Black);
        DlgFillPatternSamplePreview.BorderBrush = patternStyle == CellFillPatternStyle.None
            ? SystemColors.ControlDarkBrush
            : BrushForColor(patternColor, Brushes.Black);
        DlgFillPatternSamplePreview.ToolTip = patternStyle == CellFillPatternStyle.None
            ? UiText.Get("FormatCells_NoFillPattern")
            : UiText.Format("FormatCells_FillPatternToolTip", FillPatternLabel(patternStyle));
        DlgFillSamplePreview.ToolTip = patternStyle == CellFillPatternStyle.None
            ? UiText.Get("FormatCells_NoFillPattern")
            : UiText.Format("FormatCells_FillPatternToolTip", FillPatternLabel(patternStyle));
    }

    private static CellColor? TryParseColor(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return ColorInputParser.TryParseColorText(text, out var color)
            ? color
            : null;
    }

    private static Brush BrushForColor(CellColor? color, Brush fallback)
        => color is { } rgb
            ? new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B))
            : fallback;

    private CellFillPatternStyle SelectedFillPatternStyle() =>
        FormatCellsDialogPlanner.ResolveFillPatternStyle(
            DlgFillPatternStyleBox?.SelectedItem as string,
            FillPatternDisplayChoices());

    private static IReadOnlyList<FormatCellsDialogFillPatternDisplayChoice> FillPatternDisplayChoices() =>
        FormatCellsDialogPlanner.CreateFillPatternDisplayChoices(UiText.Get);

    private static string FillPatternLabel(CellFillPatternStyle style) =>
        UiText.Get(FormatCellsDialogPlanner.GetFillPatternResourceKey(style));
}
