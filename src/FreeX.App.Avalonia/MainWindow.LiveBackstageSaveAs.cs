using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using FreeX.App.Presentation.Backstage;
using AvaloniaHorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private static readonly FreeXBackstageSaveAsPanePlan LiveBackstageSaveAsPanePlan =
        FreeXBackstageSaveAsPanePlanner.Build();

    // Excel's File > Save As page (WPF BuildBackstageSaveAsPane): Browse plus the current and recent
    // folders, each opening the Save As picker in that folder. F12 still opens the picker directly.
    private Control BuildLiveBackstageSaveAsPane()
    {
        var plan = LiveBackstageSaveAsPanePlan;
        var content = CreateLiveBackstagePaneStack(LiveBackstagePaneTopInset);
        content.Children.Add(new TextBlock
        {
            Text = UiText.Get(plan.TitleKey),
            FontFamily = FormulaBarFontFamily,
            FontSize = 28,
            FontWeight = FontWeight.Light,
            Foreground = LiveBackstageInk,
            Margin = new Thickness(0, 0, 0, 18),
        });

        var browse = new Button
        {
            Content = UiText.Get(plan.BrowseLabelKey),
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
            Padding = new Thickness(18, 9),
            Margin = new Thickness(0, 0, 0, 22),
        };
        AutomationProperties.SetAutomationId(browse, plan.BrowseAutomationId);
        browse.Click += (_, _) => RunGuarded(() => SaveAsFromLiveBackstageAsync(null));
        content.Children.Add(browse);

        var list = new StackPanel();
        AutomationProperties.SetAutomationId(list, plan.FolderListAutomationId);
        var folders = FreeXBackstageSaveAsPanePlanner.BuildFolders(
            _session.CurrentFilePath,
            ReloadRecentFilesStore().Snapshot());
        if (folders.Count == 0)
        {
            var emptyState = new TextBlock
            {
                Text = UiText.Get(plan.NoFoldersKey),
                FontFamily = FormulaBarFontFamily,
                FontSize = 12,
                Foreground = LiveBackstageMutedInk,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(8, 6, 8, 0),
            };
            AutomationProperties.SetAutomationId(emptyState, plan.EmptyStateAutomationId);
            list.Children.Add(emptyState);
        }

        bool? previousWasCurrent = null;
        foreach (var folder in folders)
        {
            if (previousWasCurrent != folder.IsCurrentFolder)
            {
                list.Children.Add(new TextBlock
                {
                    Text = UiText.Get(folder.IsCurrentFolder ? plan.CurrentFolderSectionKey : plan.RecentFoldersSectionKey),
                    FontFamily = FormulaBarFontFamily,
                    FontSize = 14,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = LiveBackstageInk,
                    Margin = new Thickness(0, previousWasCurrent is null ? 0 : 16, 0, 6),
                });
                previousWasCurrent = folder.IsCurrentFolder;
            }

            var name = Path.GetFileName(folder.Path.TrimEnd(Path.DirectorySeparatorChar));
            var button = new Button
            {
                Template = LiveBackstageFlatButtonTemplate,
                HorizontalAlignment = AvaloniaHorizontalAlignment.Stretch,
                HorizontalContentAlignment = AvaloniaHorizontalAlignment.Left,
                Padding = new Thickness(8, 8),
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock
                        {
                            Text = string.IsNullOrEmpty(name) ? folder.Path : name,
                            FontFamily = FormulaBarFontFamily,
                            FontSize = 13,
                            Foreground = LiveBackstageInk,
                        },
                        new TextBlock
                        {
                            Text = folder.Path,
                            FontFamily = FormulaBarFontFamily,
                            FontSize = 11,
                            Foreground = LiveBackstageMutedInk,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                        },
                    },
                },
            };
            ApplyLiveBackstageHoverPlate(button, "live-backstage-saveas-folder", LiveBackstageCardHoverBrush);
            AutomationProperties.SetAutomationId(button, folder.AutomationId);
            AutomationProperties.SetName(button, folder.Path);
            var path = folder.Path;
            button.Click += (_, _) => RunGuarded(() => SaveAsFromLiveBackstageAsync(path));
            list.Children.Add(button);
        }

        content.Children.Add(list);
        return content;
    }

    // Test seam: replaces the picker-backed Save As so headless tests can see the requested folder.
    internal Func<string?, Task<bool>>? LiveBackstageSaveAsOverride { get; set; }

    private async Task SaveAsFromLiveBackstageAsync(string? initialDirectory)
    {
        var saved = LiveBackstageSaveAsOverride is { } overrideSaveAs
            ? await overrideSaveAs(initialDirectory)
            : await SaveWorkbookAsAsync(initialDirectory);
        if (saved)
            HideBackstageOverlay();
    }
}
