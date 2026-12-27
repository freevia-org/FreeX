using System.IO;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Free.Shared.Ribbon.Avalonia;
using FreeX.App.Services;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private const double InsertedIconMaximumDimension = 96;
    private sealed record BundledSheetIcon(string Name, string Path);

    private async Task InsertIconGalleryAsync()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;

        using var ownerLifetime = new InsertObjectPickerLifetime(this);
        var session = _session;
        var target = new PicturePickerTarget(
            session, session.ActiveSheet, session.SelectedRange.Start,
            session.GetCurrentGroupedEditSheetIds().ToArray(), ownerLifetime);
        if (!IsPicturePickerTargetCurrent(target))
            return;

        var entries = LoadBundledSheetIcons();
        if (entries.Count == 0)
        {
            ShowEditIssue(UiText.Get("InsertLoc_IconsUnavailable"));
            return;
        }

        byte[]? chosenSvg = null;
        // Parsed once per dialog: the search box rebuilds the tiles on every keystroke.
        var drawings = new Dictionary<string, DrawingImage>(StringComparer.Ordinal);
        var query = new TextBox { PlaceholderText = UiText.Get("InsertLoc_SearchIcons"), Margin = new Thickness(0, 0, 0, 8) };
        var iconTiles = new WrapPanel { Margin = new Thickness(2) };
        var results = new ScrollViewer
        {
            MinWidth = 250,
            Content = iconTiles,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var preview = new Image { Width = 104, Height = 104, Stretch = Stretch.Uniform };
        var previewFrame = new Border
        {
            Width = 144,
            Height = 144,
            BorderThickness = new Thickness(1),
            BorderBrush = Brush(205, 205, 205),
            Background = Brushes.White,
            Child = preview,
        };
        var selectedLabel = new TextBlock
        {
            Text = UiText.Get("InsertLoc_SelectAnIcon"),
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8),
        };
        var current = new List<BundledSheetIcon>();
        var dialog = new FreeXDialogWindow(DrawingDialogChromeStyle);
        AutomationProperties.SetAutomationId(dialog, "InsertIconsDialog");
        ApplyDrawingTextBoxChrome(query);
        AutomationProperties.SetAutomationId(query, "InsertIconsSearchBox");
        AutomationProperties.SetName(query, UiText.Get("InsertLoc_SearchIcons"));

        void RefreshResults()
        {
            var needle = query.Text?.Trim() ?? string.Empty;
            current = entries
                .Where(entry => needle.Length == 0 || entry.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))
                .ToList();
            chosenSvg = null;
            preview.Source = null;
            selectedLabel.Text = current.Count == 0
                ? UiText.Get("InsertLoc_NoMatchingIcons")
                : UiText.Get("InsertLoc_SelectAnIcon");
            iconTiles.Children.Clear();

            foreach (var icon in current)
            {
                try
                {
                    if (!drawings.TryGetValue(icon.Path, out var drawing))
                        drawings[icon.Path] = drawing = SvgIconRasterizer.LoadFile(icon.Path);
                    var tile = new Button
                    {
                        Width = 48,
                        Height = 48,
                        MinWidth = 48,
                        Padding = new Thickness(5),
                        Margin = new Thickness(3),
                        Background = Brushes.Transparent,
                    };
                    ToolTip.SetTip(tile, icon.Name);
                    AutomationProperties.SetName(tile, icon.Name);
                    tile.Content = new Image
                    {
                        Source = drawing,
                        Width = 32,
                        Height = 32,
                        Stretch = Stretch.Uniform,
                    };
                    tile.Click += (_, _) => SelectIcon(icon);
                    tile.DoubleTapped += (_, _) =>
                    {
                        if (chosenSvg is not null)
                            dialog.Close(true);
                    };
                    iconTiles.Children.Add(tile);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                {
                    // Skip an unreadable or unsupported resource so the rest of the library remains usable.
                }
            }
        }

        void SelectIcon(BundledSheetIcon icon)
        {
            try
            {
                var svg = File.ReadAllBytes(icon.Path);
                var png = SvgIconRasterizer.RasterizeBytesToPng(svg);
                using var stream = new MemoryStream(png, writable: false);
                preview.Source = new Bitmap(stream);
                selectedLabel.Text = icon.Name;
                chosenSvg = svg;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                preview.Source = null;
                selectedLabel.Text = UiText.Get("InsertLoc_IconPreviewFailed");
            }
        }

        query.TextChanged += (_, _) => RefreshResults();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
        };
        var insert = new Button { Content = UiText.Get("SymbolPicker_InsertButton"), MinWidth = 84, IsDefault = true };
        ApplyDrawingButtonChrome(insert, 84, isDefault: true);
        var cancel = new Button { Content = UiText.Get("InsertLoc_CancelButton"), MinWidth = 84, IsCancel = true };
        ApplyDrawingButtonChrome(cancel, 84);
        insert.Click += (_, _) =>
        {
            if (chosenSvg is not null)
                dialog.Close(true);
        };
        cancel.Click += (_, _) => dialog.Close(false);
        buttons.Children.Add(insert);
        buttons.Children.Add(cancel);

        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,180"),
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Margin = new Thickness(16),
            RowSpacing = 8,
            ColumnSpacing = 16,
        };
        Grid.SetColumnSpan(query, 2);
        body.Children.Add(query);
        Grid.SetRow(results, 1);
        body.Children.Add(results);
        var previewPanel = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { previewFrame, selectedLabel },
        };
        Grid.SetRow(previewPanel, 1);
        Grid.SetColumn(previewPanel, 1);
        body.Children.Add(previewPanel);
        Grid.SetRow(buttons, 2);
        Grid.SetColumnSpan(buttons, 2);
        body.Children.Add(buttons);

        dialog.Title = UiText.Get("InsertLoc_InsertIconsTitle");
        dialog.Width = 560;
        dialog.Height = 480;
        dialog.MinWidth = 460;
        dialog.MinHeight = 360;
        dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        dialog.ShowInTaskbar = false;
        dialog.Content = body;

        RefreshResults();
        if (await dialog.ShowDialog<bool>(this) != true || chosenSvg is null || !IsPicturePickerTargetCurrent(target))
            return;

        InsertSvgPicture(target, chosenSvg, InsertedIconMaximumDimension);
    }

    private static IReadOnlyList<BundledSheetIcon> LoadBundledSheetIcons()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Resources", "CommandIconsSvg");
        if (!Directory.Exists(directory))
            return [];

        return Directory.EnumerateFiles(directory, "*.svg", SearchOption.TopDirectoryOnly)
            .Where(static path => !Path.GetFileNameWithoutExtension(path).EndsWith("-small", StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileNameWithoutExtension(path).EndsWith("-large", StringComparison.OrdinalIgnoreCase))
            .Select(static path => new BundledSheetIcon(
                string.Join(" ", Path.GetFileNameWithoutExtension(path)
                    .Split('-', StringSplitOptions.RemoveEmptyEntries)
                    .Select(static part => part.Length == 0 ? part : char.ToUpperInvariant(part[0]) + part[1..])),
                path))
            .OrderBy(static entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }
}
