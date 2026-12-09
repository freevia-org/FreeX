using Free.Shared.Ribbon;
using FreeX.App.Presentation.PageLayout;
using FreeX.Ribbon.Definitions;

namespace FreeX.App.Services.Ribbon;

/// <summary>Applies localized tab presentation and portable semantic combo choices to FreeX ribbon definitions.</summary>
public static class FreeXRibbonCompositionPlanner
{
    /// <param name="localizeText">
    /// Translates the definition's neutral-English group headers, labels, menu items and tooltips
    /// (e.g. FreeX.App.Localization.EnglishUiTextLocalizer.Localize). Null keeps them English.
    /// </param>
    public static RibbonDefinition Compose(
        RibbonDefinition definition,
        Func<string, string?> resourceResolver,
        Func<string, string>? localizeText = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(resourceResolver);

        var tabs = definition.Tabs.Select(tab => tab with
        {
            Header = FreeXRibbonTabPresentationCatalog.Resolve(tab.Id, resourceResolver),
            Groups = tab.Groups.Select(group => LocalizeGroup(group with
            {
                Controls = group.Controls.Select(ApplyChoices).ToArray(),
            }, localizeText)).ToArray(),
        }).ToArray();

        return definition with { Tabs = tabs };
    }

    private static RibbonGroup LocalizeGroup(RibbonGroup group, Func<string, string>? localize)
    {
        if (localize is null)
            return group;

        return group with
        {
            Header = localize(group.Header),
            Launcher = group.Launcher is { } launcher
                ? launcher with
                {
                    TooltipTitle = localize(launcher.TooltipTitle),
                    TooltipDescription = LocalizeOptional(launcher.TooltipDescription, localize),
                }
                : null,
            Controls = group.Controls.Select(control => LocalizeControl(control, localize)).ToArray(),
        };
    }

    private static RibbonControl LocalizeControl(RibbonControl control, Func<string, string> localize)
    {
        if (control is RibbonSeparator or RibbonRowBreak)
            return control;

        var localized = control switch
        {
            RibbonSplitButton split => split with { Label = localize(split.Label), Menu = LocalizeMenu(split.Menu, localize) },
            RibbonDropdown dropdown => dropdown with { Label = localize(dropdown.Label), Menu = LocalizeMenu(dropdown.Menu, localize) },
            RibbonButton button => button with { Label = localize(button.Label) },
            RibbonToggleButton toggle => toggle with { Label = localize(toggle.Label) },
            RibbonCheckBox checkBox => checkBox with { Label = localize(checkBox.Label) },
            RibbonLabel label => label with { Label = localize(label.Label) },
            RibbonComboBox combo => combo with { Label = localize(combo.Label) },
            RibbonGallery gallery => gallery with { Label = localize(gallery.Label) },
            _ => control,
        };

        return localized with
        {
            TooltipTitle = LocalizeOptional(control.TooltipTitle, localize),
            TooltipDescription = LocalizeOptional(control.TooltipDescription, localize),
        };
    }

    private static RibbonMenu LocalizeMenu(RibbonMenu menu, Func<string, string> localize) =>
        menu.Items.Count == 0
            ? menu
            : menu with { Items = menu.Items.Select(item => LocalizeMenuItem(item, localize)).ToArray() };

    private static RibbonMenuItem LocalizeMenuItem(RibbonMenuItem item, Func<string, string> localize) =>
        item.Kind == RibbonMenuItemKind.Separator
            ? item
            : item with
            {
                Header = localize(item.Header),
                Children = item.Children.Select(child => LocalizeMenuItem(child, localize)).ToArray(),
            };

    private static string? LocalizeOptional(string? text, Func<string, string> localize) =>
        string.IsNullOrEmpty(text) ? text : localize(text);

    private static RibbonControl ApplyChoices(RibbonControl control)
    {
        if (control is RibbonDropdown { CommandId.Value: "Cell Styles" } dropdown)
            return dropdown with { PresentationKind = RibbonDropdownPresentationKind.CellStyleGallery };

        if (control is not RibbonComboBox combo)
            return control;

        IReadOnlyList<RibbonComboBoxChoice>? choices = combo.CommandId.Value switch
        {
            "Number Format" => HomeNumberFormatGalleryPlanner.Choices,
            "Scale Width" or "Scale Height" => PageLayoutInputParser.ScalePageCountChoices
                .Select(choice => new RibbonComboBoxChoice(choice.Value, choice.Label)).ToArray(),
            "Scale Percent" => PageLayoutInputParser.ScalePercentChoices
                .Select(choice => new RibbonComboBoxChoice(choice.Value, choice.Label)).ToArray(),
            _ => null,
        };

        return choices is null ? combo : combo with { Choices = choices, Items = Array.Empty<string>() };
    }
}
