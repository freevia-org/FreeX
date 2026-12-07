using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FreeX.App.Presentation.Backstage;
using FreeX.App.Services;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using AvaloniaHorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private static readonly FreeXBackstageNewPanePlan LiveBackstageNewPanePlan =
        FreeXBackstageNewPanePlanner.Build();

    private PersonalTemplatesLocationStore? _personalTemplatesLocationStore;
    private bool _personalTemplatesLibraryOperationInProgress;
    private Button? _personalTemplatesFolderChooser;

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

        var defaultTemplates = LiveBackstagePersonalTemplatesProvider();
        var list = new StackPanel();
        AutomationProperties.SetAutomationId(list, plan.PersonalTemplatesListAutomationId);
        var choose = new Button
        {
            Content = UiText.Get("Backstage_New_ChooseTemplatesFolder"),
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
            Margin = new Thickness(8, 0, 0, 8),
        };
        AutomationProperties.SetAutomationId(choose, "BackstageNewChooseTemplatesFolderButton");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        AutomationProperties.SetAutomationId(status, "BackstageNewTemplateFolderStatus");
        content.Children.Add(choose);
        content.Children.Add(status);
        var attached = false;
        var revision = 0;
        var store = _personalTemplatesLocationStore ??= new PersonalTemplatesLocationStore();

        void RenderTemplates(IReadOnlyList<FreeXBackstageTemplateEntry> templates, PersonalTemplatesLocation? location = null)
        {
            list.Children.Clear();
            var entries = templates.Select(template => (Template: template, Location: location)).ToList();
            if (location is not null)
            {
                foreach (var template in defaultTemplates)
                {
                    if (!entries.Any(entry => PlatformPathIdentityComparer.Current.Equals(entry.Template.Path, template.Path)))
                        entries.Add((template, null));
                }
            }
            if (entries.Count == 0)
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

            foreach (var (template, entryLocation) in entries
                .OrderBy(entry => entry.Template.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(entry => entry.Template.Path, StringComparer.OrdinalIgnoreCase)
                .Take(FreeXBackstageNewPanePlanner.MaximumTemplates))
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
                    if (_personalTemplatesLibraryOperationInProgress || _isOpening || _isSaving)
                        return;
                    _personalTemplatesLibraryOperationInProgress = true;
                    choose.IsEnabled = false;
                    revision++;
                    try
                    {
                        if (entryLocation is null)
                        {
                            HideBackstageOverlay();
                            await OpenWorkbookPathAsync(path);
                        }
                        else if (!await PersonalTemplatesFolderLibrary.OpenTemplateAsync(StorageProvider, entryLocation, path, async child =>
                        {
                            var fileIdentity = await _workbookFileAccessService.CreateIdentityAsync(path, child);
                            HideBackstageOverlay();
                            await OpenWorkbookPathAsync(path, fileIdentity);
                        }))
                        {
                            ShowUnavailable();
                            await WarnAsync();
                        }
                    }
                    finally
                    {
                        _personalTemplatesLibraryOperationInProgress = false;
                        if (_personalTemplatesFolderChooser is { } currentChooser)
                            currentChooser.IsEnabled = StorageProvider.CanPickFolder;
                        if (attached && status.IsVisible && choose.IsEffectivelyVisible && choose.IsEnabled)
                            choose.Focus();
                    }
                });
                list.Children.Add(button);
            }

        }

        void ShowUnavailable()
        {
            status.Text = UiText.Get("Backstage_New_TemplateFolderUnavailable");
            status.IsVisible = true;
        }

        async Task WarnAsync()
        {
            if (!IsVisible) return;
            var owner = FindTopmostOpenModalDialog() ?? this;
            try
            {
                await AvaloniaUserMessageDialog.ShowWarningAsync(owner,
                    UiText.Get("Backstage_New_TemplateFolderUnavailable"),
                    UiText.Get("Backstage_New_ChooseTemplatesFolderTitle"));
            }
            catch (InvalidOperationException) when (!owner.IsVisible) { }
        }

        async Task RestoreAsync()
        {
            var current = ++revision;
            var location = store.Load(out var unavailable);
            if (unavailable)
            {
                RenderTemplates(defaultTemplates);
                ShowUnavailable();
                return;
            }
            if (location is null) return;
            var restored = await PersonalTemplatesFolderLibrary.ReadAsync(StorageProvider, location);
            if (!attached || !content.IsEffectivelyVisible || current != revision) return;
            RenderTemplates(restored.Unavailable ? defaultTemplates : restored.Templates, restored.Location);
            if (restored.Unavailable) ShowUnavailable();
        }

        choose.Click += (_, _) => RunGuarded(async () =>
        {
            if (_personalTemplatesLibraryOperationInProgress || _isOpening || _isSaving) return;
            _personalTemplatesLibraryOperationInProgress = true;
            choose.IsEnabled = false;
            var current = ++revision;
            try
            {
                var chosen = await PersonalTemplatesFolderLibrary.ChooseAsync(StorageProvider,
                    UiText.Get("Backstage_New_ChooseTemplatesFolderTitle"));
                if (!attached || !content.IsEffectivelyVisible || current != revision || chosen.Canceled) return;
                if (chosen.Unavailable || chosen.Location is null || !store.Save(chosen.Location))
                {
                    ShowUnavailable();
                    await WarnAsync();
                    return;
                }
                status.IsVisible = false;
                RenderTemplates(chosen.Templates, chosen.Location);
            }
            finally
            {
                _personalTemplatesLibraryOperationInProgress = false;
                if (_personalTemplatesFolderChooser is { } currentChooser)
                    currentChooser.IsEnabled = StorageProvider.CanPickFolder;
                if (attached && status.IsVisible && choose.IsEffectivelyVisible && choose.IsEnabled)
                    choose.Focus();
            }
        });
        content.AttachedToVisualTree += (_, _) =>
        {
            attached = true;
            _personalTemplatesFolderChooser = choose;
            choose.IsEnabled = StorageProvider.CanPickFolder && !_personalTemplatesLibraryOperationInProgress;
            RunGuarded(RestoreAsync);
        };
        content.DetachedFromVisualTree += (_, _) =>
        {
            attached = false;
            revision++;
            if (ReferenceEquals(_personalTemplatesFolderChooser, choose))
                _personalTemplatesFolderChooser = null;
        };
        RenderTemplates(defaultTemplates);

        content.Children.Add(list);
        return content;
    }
}
