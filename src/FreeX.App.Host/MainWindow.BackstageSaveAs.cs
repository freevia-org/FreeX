using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FreeX.App.Presentation.Backstage;

namespace FreeX.App.Host;

/// <summary>
/// Excel's File &gt; Save As page: Browse plus the current and recent folders, each opening the Save As
/// dialog in that folder. F12 still opens the dialog directly (KeyboardCommandShortcut.SaveAs).
/// </summary>
public partial class MainWindow
{
    private FrameworkElement BuildBackstageSaveAsPane()
    {
        var plan = FreeXBackstageSaveAsPanePlanner.Build();
        var ink = new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x1F));
        var muted = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88));
        var content = new StackPanel { Margin = new Thickness(40, 30, 40, 24) };
        content.Children.Add(new TextBlock
        {
            Text = UiText.Get(plan.TitleKey),
            FontSize = 28,
            FontWeight = FontWeights.Light,
            Foreground = ink,
            Margin = new Thickness(0, 0, 0, 18),
        });

        var browse = new Button
        {
            Content = UiText.Get(plan.BrowseLabelKey),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(18, 9, 18, 9),
            Margin = new Thickness(0, 0, 0, 22),
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(browse, plan.BrowseAutomationId);
        browse.Click += (_, _) => RunGuardedUiCommand("Save Workbook As", () => SaveAsFromBackstageAsync(null));
        content.Children.Add(browse);

        var list = new StackPanel();
        System.Windows.Automation.AutomationProperties.SetAutomationId(list, plan.FolderListAutomationId);
        var folders = FreeXBackstageSaveAsPanePlanner.BuildFolders(
            _currentFilePath,
            ReloadRecentFilesStore().Snapshot(),
            _recentFilePathExistenceCache.Exists);
        if (folders.Count == 0)
        {
            var emptyState = new TextBlock
            {
                Text = UiText.Get(plan.NoFoldersKey),
                Margin = new Thickness(8, 6, 8, 0),
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(emptyState, plan.EmptyStateAutomationId);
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
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ink,
                    Margin = new Thickness(0, previousWasCurrent is null ? 0 : 16, 0, 6),
                });
                previousWasCurrent = folder.IsCurrentFolder;
            }

            var button = new Button
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(8, 8, 8, 8),
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock
                        {
                            Text = System.IO.Path.GetFileName(folder.Path.TrimEnd(System.IO.Path.DirectorySeparatorChar)) is { Length: > 0 } name
                                ? name
                                : folder.Path,
                            FontSize = 13,
                            Foreground = ink,
                        },
                        new TextBlock
                        {
                            Text = folder.Path,
                            FontSize = 11,
                            Foreground = muted,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                        },
                    },
                },
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(button, folder.AutomationId);
            System.Windows.Automation.AutomationProperties.SetName(button, folder.Path);
            var path = folder.Path;
            button.Click += (_, _) => RunGuardedUiCommand("Save Workbook As", () => SaveAsFromBackstageAsync(path));
            list.Children.Add(button);
        }

        content.Children.Add(list);
        return new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
    }
}
