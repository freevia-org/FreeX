using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FreeX.App.Presentation.Backstage;

namespace FreeX.App.Host;

/// <summary>
/// Excel's File &gt; New page. Ctrl+N still creates a blank workbook directly; the File &gt; New rail
/// entry lands here, where Blank workbook creates one and each personal template opens as an untitled
/// workbook through the normal open path.
/// </summary>
public partial class MainWindow
{
    // Test seam: the personal templates the New pane lists. Defaults to the folders Excel reads.
    internal Func<IReadOnlyList<FreeXBackstageTemplateEntry>> BackstagePersonalTemplatesProvider { get; set; } =
        FreeXBackstageNewPanePlanner.BuildPersonalTemplates;

    private FrameworkElement BuildBackstageNewPane()
    {
        var plan = FreeXBackstageNewPanePlanner.Build();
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

        content.Children.Add(BuildBackstageNewBlankWorkbookCard(plan, ink));

        content.Children.Add(new TextBlock
        {
            Text = UiText.Get(plan.PersonalTemplatesSectionKey),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = ink,
            Margin = new Thickness(0, 24, 0, 8),
        });

        var list = new StackPanel();
        System.Windows.Automation.AutomationProperties.SetAutomationId(list, plan.PersonalTemplatesListAutomationId);
        var templates = BackstagePersonalTemplatesProvider();
        if (templates.Count == 0)
        {
            var emptyState = new TextBlock
            {
                Text = UiText.Get(plan.NoPersonalTemplatesKey),
                Margin = new Thickness(8, 6, 8, 0),
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(emptyState, plan.EmptyStateAutomationId);
            list.Children.Add(emptyState);
        }

        foreach (var template in templates)
        {
            var button = new Button
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(8, 8, 8, 8),
                ToolTip = template.Path,
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = template.Name, FontSize = 13, Foreground = ink },
                        new TextBlock
                        {
                            Text = Path.GetDirectoryName(template.Path) ?? string.Empty,
                            FontSize = 11,
                            Foreground = muted,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                        },
                    },
                },
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(button, template.AutomationId);
            System.Windows.Automation.AutomationProperties.SetName(button, template.Name);
            var path = template.Path;
            button.Click += (_, _) => RunGuardedUiCommand("New From Template", () => OpenFileAsync(path));
            list.Children.Add(button);
        }

        content.Children.Add(list);
        return new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
    }

    private Button BuildBackstageNewBlankWorkbookCard(FreeXBackstageNewPanePlan plan, Brush ink)
    {
        // Same 144x108 blank-sheet thumbnail and caption as the Home pane's Blank workbook card.
        var thumbnail = new Border
        {
            Width = 144,
            Height = 108,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8)),
            BorderThickness = new Thickness(1),
            Background = Brushes.White,
            Child = new Grid
            {
                Children =
                {
                    new Border
                    {
                        Height = 17,
                        VerticalAlignment = VerticalAlignment.Top,
                        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)),
                    },
                    new Border
                    {
                        Width = 22,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)),
                    },
                },
            },
        };
        var card = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(4),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = UiText.Get(plan.BlankWorkbookTooltipKey),
            Content = new StackPanel
            {
                Width = 144,
                Children =
                {
                    thumbnail,
                    new TextBlock
                    {
                        Text = UiText.Get(plan.BlankWorkbookLabelKey),
                        FontSize = 12,
                        Margin = new Thickness(0, 7, 0, 2),
                        TextAlignment = TextAlignment.Center,
                        Foreground = ink,
                    },
                },
            },
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(card, plan.BlankWorkbookAutomationId);
        System.Windows.Automation.AutomationProperties.SetName(card, UiText.Get(plan.BlankWorkbookLabelKey));
        card.Click += (_, _) => RunGuardedUiCommand("New Workbook", RequestNewWorkbookAsync);
        return card;
    }
}
