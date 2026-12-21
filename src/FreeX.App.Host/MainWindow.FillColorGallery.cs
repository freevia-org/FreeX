using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public partial class MainWindow
{
    private ContextMenu? _fillColorGallery;

    private void AttachFillColorGallery(IReadOnlyDictionary<string, Control> rendered)
    {
        if (!rendered.TryGetValue("Fill Color", out var control) || control is not ButtonBase button)
            return;

        var menu = _fillColorGallery = new ContextMenu();
        PopulateFillColorGallery(menu);
        // The workbook theme can change after the ribbon has been constructed.
        menu.Opened += (_, _) => PopulateFillColorGallery(menu);
        button.ContextMenu = menu;
    }

    private void FillColorBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is ButtonBase button && _fillColorGallery is { } menu)
            OpenRibbonContextMenu(button, menu);
        else
            FillColorPickerBtn_Click(sender, e);
    }

    private void PopulateFillColorGallery(ContextMenu menu) =>
        FillColorGalleryBuilder.Populate(menu, _workbook.Theme,
            swatch => ApplyFillColorSwatch(swatch, menu),
            (sender, args) => FillColorPickerBtn_Click(sender, args));

    private void ApplyFillColorSwatch(CellColorSwatch? swatch, ContextMenu menu)
    {
        menu.IsOpen = false;
        _selectedFillColor = swatch?.Color;
        _selectedFillThemeColor = swatch?.ThemeColor;
        UpdateFillColorButtonSwatch();
        ApplySelectedFillColor();
    }
}

internal static class FillColorGalleryBuilder
{
    internal static void Populate(ContextMenu menu, WorkbookTheme theme, Action<CellColorSwatch?> apply,
        RoutedEventHandler moreColors)
    {
        menu.Items.Clear();
        var palette = new StackPanel { Margin = new Thickness(6, 4, 6, 4) };
        var columns = CellColorPalettePlanner.BuildThemePalette(theme);
        AddFillColorGallerySection(palette, UiText.Get("ColorPicker_ThemeColors"),
            Enumerable.Range(0, columns[0].Shades.Count)
                .SelectMany(row => columns.Select(column => column.Shades[row])), apply);
        AddFillColorGallerySection(palette, UiText.Get("ColorPicker_StandardColors"),
            CellColorPalettePlanner.BuildStandardSwatches(), apply);

        menu.Items.Add(new MenuItem { Header = palette, Padding = new Thickness(0), StaysOpenOnClick = true, Focusable = false });
        var noFill = new MenuItem { Header = UiText.Get("FormatCells_NoFill") };
        noFill.Click += (_, _) => apply(null);
        menu.Items.Add(noFill);
        var more = new MenuItem { Header = UiText.Get("ColorPicker_MoreColorsEllipsis") };
        more.Click += moreColors;
        menu.Items.Add(more);
    }

    private static void AddFillColorGallerySection(Panel panel, string title, IEnumerable<CellColorSwatch> swatches,
        Action<CellColorSwatch?> apply)
    {
        panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 3, 0, 3) });
        var grid = new UniformGrid { Columns = 10 };
        foreach (var swatch in swatches)
        {
            var button = new Button
            {
                Width = 18, Height = 18, Margin = new Thickness(1), Padding = new Thickness(0),
                Background = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(swatch.Color.R, swatch.Color.G, swatch.Color.B)),
                ToolTip = UiText.Format("ColorPicker_GroupSwatchToolTip", title, swatch.Hex)
            };
            AutomationProperties.SetName(button, UiText.Format("ColorPicker_GroupSwatchAutomationName", title, swatch.Hex));
            button.Click += (_, args) =>
            {
                apply(swatch);
                args.Handled = true;
            };
            grid.Children.Add(button);
        }
        panel.Children.Add(grid);
    }

}
