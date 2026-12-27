using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using FreeX.Core.Commands;
using FreeX.Core.Model;

using AvaloniaHorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using AvaloniaVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private sealed record WordArtStylePreset(string NameKey, CellColor Start, CellColor End, CellColor Outline)
    {
        public override string ToString() => UiText.Get(NameKey);
    }

    private static readonly WordArtStylePreset[] WordArtStylePresets =
    [
        new("DrawingInteract_WordArtStyleOcean", new(0, 112, 192), new(0, 176, 160), new(0, 63, 105)),
        new("DrawingInteract_WordArtStyleSunset", new(237, 86, 59), new(255, 174, 66), new(133, 43, 27)),
        new("DrawingInteract_WordArtStyleViolet", new(112, 48, 160), new(226, 80, 190), new(69, 26, 108)),
        new("DrawingInteract_WordArtStyleGold", new(191, 144, 0), new(255, 214, 80), new(105, 73, 0)),
    ];

    private async Task InsertWordArtAsync()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;

        var session = _session;
        var sheet = session.ActiveSheet;
        var dialog = new FreeXDialogWindow(DrawingDialogChromeStyle)
        {
            Title = UiText.Get("DrawingInteract_InsertWordArt"),
            Width = 430 - WpfNoResizeFrameWidth,
            Height = 300 - WpfNoResizeClientFrameHeight,
            MinWidth = 430 - WpfNoResizeFrameWidth,
            MinHeight = 300 - WpfNoResizeClientFrameHeight,
            MaxWidth = 430 - WpfNoResizeFrameWidth,
            MaxHeight = 300 - WpfNoResizeClientFrameHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
        };
        AutomationProperties.SetAutomationId(dialog, "InsertWordArtDialog");

        var textBox = new TextBox
        {
            Text = UiText.Get("DrawingInteract_WordArtDefaultText"),
            PlaceholderText = UiText.Get("DrawingInteract_WordArtText"),
            MinHeight = 54,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
        };
        ApplyDrawingTextBoxChrome(textBox);
        AutomationProperties.SetAutomationId(textBox, "WordArtTextBox");
        AutomationProperties.SetName(textBox, UiText.Get("DrawingInteract_WordArtText"));

        var styleBox = new ComboBox
        {
            ItemsSource = WordArtStylePresets,
            SelectedIndex = 0,
            MinWidth = 150,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
        };
        ApplyDrawingComboBoxChrome(styleBox);
        AutomationProperties.SetAutomationId(styleBox, "WordArtStylePicker");
        AutomationProperties.SetName(styleBox, UiText.Get("DrawingInteract_WordArtStyle"));

        var preview = new TextBlock
        {
            Text = textBox.Text,
            FontSize = 30,
            FontWeight = FontWeight.Bold,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Center,
            VerticalAlignment = AvaloniaVerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 78,
        };
        AutomationProperties.SetAutomationId(preview, "WordArtPreview");

        void UpdatePreview()
        {
            preview.Text = string.IsNullOrWhiteSpace(textBox.Text) ? "WordArt" : textBox.Text;
            var preset = styleBox.SelectedItem as WordArtStylePreset ?? WordArtStylePresets[0];
            preview.Foreground = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(ToAvaloniaColor(preset.Start), 0),
                    new GradientStop(ToAvaloniaColor(preset.End), 1),
                },
            };
        }

        textBox.TextChanged += (_, _) => UpdatePreview();
        styleBox.SelectionChanged += (_, _) => UpdatePreview();
        UpdatePreview();

        var ok = new Button { Content = UiText.Get("Common_Ok"), IsDefault = true, MinWidth = 72 };
        ApplyDrawingButtonChrome(ok, 72, isDefault: true);
        ok.Click += (_, _) => dialog.Close(true);
        var cancel = new Button { Content = UiText.Get("Common_Cancel"), IsCancel = true, MinWidth = 72 };
        ApplyDrawingButtonChrome(cancel, 72);
        cancel.Click += (_, _) => dialog.Close(false);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { ok, cancel },
        };
        var content = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        content.Children.Add(buttons);
        content.Children.Add(new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = UiText.Get("DrawingInteract_WordArtText") },
                textBox,
                new TextBlock { Text = UiText.Get("DrawingInteract_WordArtStyle"), Margin = new Thickness(0, 6, 0, 0) },
                styleBox,
                new Border
                {
                    BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(213, 218, 223)),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(8),
                    Margin = new Thickness(0, 4, 0, 0),
                    Child = preview,
                },
            },
        });
        dialog.Content = content;
        dialog.Opened += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            textBox.Focus();
            textBox.SelectAll();
        });

        if (!await dialog.ShowDialog<bool>(this))
            return;
        if (_isOpening || _isSaving || !ReferenceEquals(_session, session) || !ReferenceEquals(session.ActiveSheet, sheet))
            return;

        var text = textBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text))
            return;

        var selectedStyle = styleBox.SelectedItem as WordArtStylePreset ?? WordArtStylePresets[0];
        AddWordArtCommand? activeCommand = null;
        var result = session.ExecuteRepeatableCommandPreservingSelection(() =>
        {
            var anchor = session.SelectedRange.Start;
            var commands = session.GetCurrentGroupedEditSheetIds()
                .OrderBy(id => id == anchor.Sheet ? 0 : 1)
                .Select(id => new AddWordArtCommand(
                    id, new CellAddress(id, anchor.Row, anchor.Col), text,
                    selectedStyle.Start, selectedStyle.End, selectedStyle.Outline))
                .ToArray();
            activeCommand = commands[0];
            return commands.Length == 1 ? commands[0] : new CompositeWorkbookCommand("Insert WordArt", commands);
        });
        if (!result.Success)
        {
            ShowEditIssue(result.ErrorMessage ?? UiText.Get("DrawingInteract_InsertWordArt"));
            return;
        }

        ClearSelectedDrawingObject();
        _selectedDrawingObjectKind = SelectionPaneObjectKind.Shape;
        _selectedDrawingObjectId = activeCommand!.ShapeId;
        _ribbonContextSource.OnDrawingObjectSelected(SelectionPaneObjectKind.Shape);
        RefreshTableContextualTab();
        RefreshPivotContextualTab();
        RefreshShell(UiText.Get("MainLoc_Ready"));
    }

    private static Color ToAvaloniaColor(CellColor color) => Color.FromRgb(color.R, color.G, color.B);
}
