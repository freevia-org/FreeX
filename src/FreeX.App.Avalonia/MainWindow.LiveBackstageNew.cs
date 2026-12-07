using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FreeX.App.Presentation.Backstage;
using AvaloniaHorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private static readonly FreeXBackstageNewPanePlan LiveBackstageNewPanePlan =
        FreeXBackstageNewPanePlanner.Build();

    // Test seam: the personal templates the New pane lists. Defaults to the folders Excel reads.
    internal Func<IReadOnlyList<FreeXBackstageTemplateEntry>> LiveBackstagePersonalTemplatesProvider { get; set; } =
        FreeXBackstageNewPanePlanner.BuildPersonalTemplates;

    // Excel's File > New page (WPF BuildBackstageNewPane): heading, the same Blank workbook card as Home,
    // then the Personal templates list. Choosing a template opens an untitled copy of it.
    private Control BuildLiveBackstageNewPane()
    {
        var plan = LiveBackstageNewPanePlan;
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

        var blankCard = BuildLiveBackstageBlankWorkbookCard();
        AutomationProperties.SetAutomationId(blankCard, plan.BlankWorkbookAutomationId);
        blankCard.HorizontalAlignment = AvaloniaHorizontalAlignment.Left;
        content.Children.Add(blankCard);

        content.Children.Add(new TextBlock
        {
            Text = UiText.Get(plan.PersonalTemplatesSectionKey),
            FontFamily = FormulaBarFontFamily,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = LiveBackstageInk,
            Margin = new Thickness(0, 24, 0, 8),
        });

        var list = new StackPanel();
        AutomationProperties.SetAutomationId(list, plan.PersonalTemplatesListAutomationId);
        var templates = LiveBackstagePersonalTemplatesProvider();
        if (templates.Count == 0)
        {
            var emptyState = new TextBlock
            {
                Text = UiText.Get(plan.NoPersonalTemplatesKey),
                FontFamily = FormulaBarFontFamily,
                FontSize = 12,
                Foreground = LiveBackstageMutedInk,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(8, 6, 8, 0),
            };
            AutomationProperties.SetAutomationId(emptyState, plan.EmptyStateAutomationId);
            list.Children.Add(emptyState);
        }

        foreach (var template in templates)
        {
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
                            Text = template.Name,
                            FontFamily = FormulaBarFontFamily,
                            FontSize = 13,
                            Foreground = LiveBackstageInk,
                        },
                        new TextBlock
                        {
                            Text = Path.GetDirectoryName(template.Path) ?? string.Empty,
                            FontFamily = FormulaBarFontFamily,
                            FontSize = 11,
                            Foreground = LiveBackstageMutedInk,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                        },
                    },
                },
            };
            ApplyLiveBackstageHoverPlate(button, "live-backstage-template", LiveBackstageCardHoverBrush);
            AutomationProperties.SetAutomationId(button, template.AutomationId);
            AutomationProperties.SetName(button, template.Name);
            ToolTip.SetTip(button, template.Path);
            var path = template.Path;
            button.Click += (_, _) => RunGuarded(async () =>
            {
                HideBackstageOverlay();
                await OpenWorkbookPathAsync(path);
            });
            list.Children.Add(button);
        }

        content.Children.Add(list);
        return content;
    }
}
