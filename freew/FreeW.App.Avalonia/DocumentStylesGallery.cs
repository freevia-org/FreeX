using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Free.Shared.Ribbon;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia;

/// <summary>
/// Native Home-tab Quick Styles strip for Avalonia. It uses the shared previewable style commands,
/// so hover, cancellation, and commit have the same document transaction as the WPF gallery.
/// </summary>
internal static class DocumentStylesGallery
{
    private static readonly (string Name, string Id)[] Entries =
    [
        ("Normal", "Normal"), ("No Spacing", "NoSpacing"), ("Heading 1", "Heading1"),
        ("Heading 2", "Heading2"), ("Heading 3", "Heading3"), ("Title", "Title"),
        ("Subtitle", "Subtitle"), ("Quote", "Quote"),
    ];

    public static Control Build(DocumentView editor, IRibbonCommandRegistry registry)
    {
        BuiltInStyles.EnsureSeeded(editor.Document, "Normal");
        BuiltInStyles.EnsureSeeded(editor.Document, "NoSpacing");

        var root = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 1, 2, 0),
        };
        var swatches = new StackPanel { Orientation = Orientation.Horizontal };
        string? signature = null;
        void Refresh()
        {
            var next = StyleGalleryPlanner.Signature(editor.Document);
            if (string.Equals(signature, next, StringComparison.Ordinal))
                return;
            swatches.Children.Clear();
            foreach (var entry in GalleryEntries(editor.Document))
                swatches.Children.Add(BuildStyleButton(editor, registry, entry.Name, entry.Id));
            signature = next;
        }
        Refresh();

        void OnStyleCatalogChanged() => Refresh();
        root.AttachedToVisualTree += (_, _) =>
        {
            editor.StyleCatalogChanged -= OnStyleCatalogChanged;
            editor.StyleCatalogChanged += OnStyleCatalogChanged;
            Refresh();
        };
        root.DetachedFromVisualTree += (_, _) => editor.StyleCatalogChanged -= OnStyleCatalogChanged;
        root.PointerEntered += (_, _) => Refresh();

        root.Children.Add(new Border
        {
            Height = 52,
            Width = 180,
            Background = Brushes.White,
            BorderBrush = Brush("#D0D0D0"),
            BorderThickness = new Thickness(1),
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = swatches,
            },
        });
        root.Children.Add(BuildMoreButton(editor, registry));
        return root;
    }

    internal static IReadOnlyList<(string Name, string Id)> GalleryEntries(TextDocument document)
    {
        var entries = Entries.ToList();
        var builtIns = entries.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var style in StyleGalleryPlanner.CustomEntries(document))
            if (builtIns.Add(style.Id))
                entries.Add((style.Name, style.Id));
        return entries;
    }

    private static Button BuildMoreButton(DocumentView editor, IRibbonCommandRegistry registry)
    {
        var button = new Button
        {
            Content = "▾",
            Width = 20,
            Height = 52,
            Margin = new Thickness(2, 0, 0, 0),
        };
        ToolTip.SetTip(button, FreeWUiTextCatalog.MoreStylesToolTip);
        AutomationProperties.SetName(button, FreeWUiTextCatalog.MoreStylesToolTip);
        button.Click += (_, _) =>
        {
            var flyout = new MenuFlyout();
            foreach (var entry in GalleryEntries(editor.Document))
                flyout.Items.Add(BuildMenuItem(editor, registry, entry.Name, entry.Id));
            flyout.Items.Add(new Separator());
            AddAction(flyout, registry, "Clear Style", "freew.style-clear");
            AddAction(flyout, registry, "New Style…", "freew.new-style");
            AddAction(flyout, registry, "Manage Styles…", "freew.manage-styles");
            flyout.ShowAt(button);
        };
        return button;
    }

    private static MenuItem BuildMenuItem(DocumentView editor, IRibbonCommandRegistry registry, string name, string id)
    {
        var item = new MenuItem { Header = name, ContextMenu = BuildStyleContextMenu(editor, id) };
        item.PointerEntered += (_, _) => BeginPreview(editor, registry, id);
        item.PointerExited += (_, _) => CancelPreview(editor, registry, id);
        item.Click += (_, _) => ApplyStyle(editor, registry, id);
        return item;
    }

    private static ContextMenu BuildStyleContextMenu(DocumentView editor, string styleId)
    {
        var menu = new ContextMenu();
        foreach (var planned in StyleGalleryPlanner.BuildContextMenu(editor.Document, styleId))
        {
            var item = new MenuItem { Header = planned.Label, IsEnabled = planned.IsEnabled };
            AutomationProperties.SetAutomationId(item, planned.AutomationId);
            var command = planned.Command;
            item.Click += async (_, _) =>
            {
                try
                {
                    await RunStyleCommand(editor, styleId, command);
                }
                catch (Exception exception)
                {
                    System.Diagnostics.Trace.TraceError("FreeW style command failed: {0}", exception);
                }
            };
            menu.Items.Add(item);
        }
        return menu;
    }

    internal static async Task RunStyleCommand(DocumentView editor, string styleId, StyleGalleryContextCommand command)
    {
        editor.CancelParagraphStylePreview();
        switch (command)
        {
            case StyleGalleryContextCommand.UpdateToMatchSelection:
                editor.UpdateStyleToMatchSelection(styleId);
                break;
            case StyleGalleryContextCommand.Modify:
                if (editor.Document.Styles.TryGetValue(styleId, out var existing)
                    && global::Avalonia.Controls.TopLevel.GetTopLevel(editor) is Window owner
                    && await StyleDialog.AskModifyAsync(owner, editor.Document, existing) is { } definition)
                {
                    var kind = existing.Type == StyleType.Character ? StyleDefinitionKind.Character
                        : existing.LinkedStyleId is not null ? StyleDefinitionKind.Linked : StyleDefinitionKind.Paragraph;
                    editor.ModifyGalleryStyle(styleId, new StyleDefinition(
                        definition.Name, kind, definition.BasedOnId, definition.NextStyleId,
                        definition.Run, definition.Paragraph, existing.QuickFormat));
                }
                break;
            case StyleGalleryContextCommand.RemoveFromGallery:
                editor.SetStyleGalleryVisibility(styleId, false);
                break;
            case StyleGalleryContextCommand.Delete:
                editor.DeleteParagraphStyle(styleId);
                break;
        }
        editor.Focus();
    }

    private static void AddAction(MenuFlyout flyout, IRibbonCommandRegistry registry, string label, string command)
    {
        var id = new RibbonCommandId(command);
        if (!registry.TryGet(id, out var registered) || registered is null)
            return;
        var item = new MenuItem { Header = label };
        item.Click += (_, _) => registered.Execute(RibbonCommandContext.Empty);
        flyout.Items.Add(item);
    }

    private static Button BuildStyleButton(
        DocumentView editor,
        IRibbonCommandRegistry registry,
        string name,
        string id)
    {
        var run = ResolveRun(editor.Document, id);
        var label = new TextBlock
        {
            Text = name,
            FontFamily = new FontFamily(run.FontFamily ?? "Calibri"),
            FontSize = Math.Min((run.FontSizePt ?? 11) * 96d / 72d, 16),
            FontWeight = run.Bold ? FontWeight.Bold : FontWeight.Normal,
            FontStyle = run.Italic ? global::Avalonia.Media.FontStyle.Italic : global::Avalonia.Media.FontStyle.Normal,
            Foreground = Brush(run.ColorHex ?? "#000000"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (run.Underline)
            label.TextDecorations = TextDecorations.Underline;

        var button = new Button
        {
            Content = label,
            Height = 50,
            MinWidth = 64,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 2),
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        ToolTip.SetTip(button, name);
        AutomationProperties.SetName(button, name);
        button.PointerEntered += (_, _) =>
        {
            button.Background = Brush("#EAF1FB");
            button.BorderBrush = Brush("#2B579A");
            BeginPreview(editor, registry, id);
        };
        button.PointerExited += (_, _) =>
        {
            button.Background = Brushes.Transparent;
            button.BorderBrush = Brushes.Transparent;
            CancelPreview(editor, registry, id);
        };
        button.ContextMenu = BuildStyleContextMenu(editor, id);
        button.Click += (_, _) => ApplyStyle(editor, registry, id);
        return button;
    }

    private static void ApplyStyle(DocumentView editor, IRibbonCommandRegistry registry, string styleId)
    {
        var id = new RibbonCommandId(FormattingGalleryRibbonWorkflow.StyleCommandId(styleId));
        if (registry.TryGet(id, out var command) && command is not null)
            command.Execute(RibbonCommandContext.Empty);
        else if (editor.Document.Styles.TryGetValue(styleId, out var style) && style.Type == StyleType.Character)
            editor.ApplyNamedStyle(styleId);
        else
            editor.CommitParagraphStylePreview(styleId);
    }

    private static void BeginPreview(DocumentView editor, IRibbonCommandRegistry registry, string styleId)
    {
        var id = new RibbonCommandId(FormattingGalleryRibbonWorkflow.StyleCommandId(styleId));
        if (registry.TryGet(id, out var command) && command is IRibbonPreviewCommand preview)
            preview.BeginPreview(RibbonCommandContext.Empty);
        else if (!registry.TryGet(id, out _)
            && editor.Document.Styles.TryGetValue(styleId, out var style) && style.Type == StyleType.Paragraph)
            editor.PreviewParagraphStyle(styleId);
    }

    private static void CancelPreview(DocumentView editor, IRibbonCommandRegistry registry, string styleId)
    {
        var id = new RibbonCommandId(FormattingGalleryRibbonWorkflow.StyleCommandId(styleId));
        if (registry.TryGet(id, out var command) && command is IRibbonPreviewCommand preview)
            preview.CancelPreview();
        else if (!registry.TryGet(id, out _)
            && editor.Document.Styles.TryGetValue(styleId, out var style) && style.Type == StyleType.Paragraph)
            editor.CancelParagraphStylePreview();
    }

    private static RunFormatting ResolveRun(TextDocument document, string id)
    {
        var result = document.DefaultRun;
        var chain = new Stack<DocumentStyle>();
        var seen = new HashSet<string>();
        string? currentId = id;
        while (currentId is not null && seen.Add(currentId) && document.Styles.TryGetValue(currentId, out var style))
        {
            chain.Push(style);
            currentId = style.BasedOnStyleId;
        }
        while (chain.TryPop(out var style))
        {
            result = result with
            {
                Bold = style.Run.Bold || result.Bold,
                Italic = style.Run.Italic || result.Italic,
                Underline = style.Run.Underline || result.Underline,
                FontFamily = style.Run.FontFamily ?? result.FontFamily,
                FontSizePt = style.Run.FontSizePt ?? result.FontSizePt,
                ColorHex = style.Run.ColorHex ?? result.ColorHex,
            };
        }
        return result;
    }

    private static IBrush Brush(string hex)
    {
        try { return new SolidColorBrush(Color.Parse(hex)); }
        catch (FormatException) { return Brushes.Black; }
    }
}
