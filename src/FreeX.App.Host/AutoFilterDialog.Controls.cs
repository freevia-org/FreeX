using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Free.Shared.Ribbon;
using FreeX.App.Presentation.Filtering;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public sealed partial class AutoFilterDialog
{
    private static Button CreateMenuCommandButton(
        string content,
        RibbonCommandIconKind iconKind,
        Visibility visibility = Visibility.Visible)
    {
        var button = new Button
        {
            Visibility = visibility,
            HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
            Padding = new Thickness(5, 2, 5, 2),
            Margin = new Thickness(0),
            MinHeight = 22,
            Template = CreateMenuCommandButtonTemplate()
        };
        SetMenuCommandButtonContent(button, content, iconKind);
        return button;
    }

    private static void SetMenuCommandButtonContent(
        Button button,
        string content,
        RibbonCommandIconKind iconKind,
        bool hasCascade = false)
    {
        var contentPanel = new Grid();
        contentPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        contentPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        contentPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = RibbonIconFactory.CreateIcon(new RibbonCommandIcon(iconKind), 14, Brushes.Black);
        Grid.SetColumn(icon, 0);
        contentPanel.Children.Add(icon);

        var label = new AccessText
        {
            Text = content,
            Margin = new Thickness(7, 0, hasCascade ? 8 : 0, 0),
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };
        Grid.SetColumn(label, 1);
        contentPanel.Children.Add(label);

        if (hasCascade)
        {
            var cascade = new TextBlock
            {
                Text = "›",
                FontSize = 18,
                Margin = new Thickness(0, -2, 1, 0),
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            };
            Grid.SetColumn(cascade, 2);
            contentPanel.Children.Add(cascade);
        }

        button.Content = contentPanel;
    }

    private static void AddFilterMenuSeparator(Panel stack)
    {
        stack.Children.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });
    }

    private static ControlTemplate CreateMenuCommandButtonTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var chrome = new FrameworkElementFactory(typeof(Border));
        chrome.Name = "AutoFilterMenuCommandChrome";
        chrome.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        chrome.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        chrome.SetValue(Border.BorderThicknessProperty, new Thickness(0));
        chrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        chrome.SetValue(UIElement.SnapsToDevicePixelsProperty, true);

        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.Name = "AutoFilterMenuCommandContent";
        content.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
        content.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(ContentControl.ContentTemplateProperty));
        content.SetValue(ContentPresenter.ContentTemplateSelectorProperty, new TemplateBindingExtension(ContentControl.ContentTemplateSelectorProperty));
        content.SetValue(ContentPresenter.ContentStringFormatProperty, new TemplateBindingExtension(ContentControl.ContentStringFormatProperty));
        content.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
        chrome.AppendChild(content);

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(229, 241, 251)), "AutoFilterMenuCommandChrome"));
        template.Triggers.Add(hoverTrigger);

        var pressedTrigger = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(204, 228, 247)), "AutoFilterMenuCommandChrome"));
        template.Triggers.Add(pressedTrigger);

        var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.48, "AutoFilterMenuCommandContent"));
        template.Triggers.Add(disabledTrigger);

        template.VisualTree = chrome;
        return template;
    }

    private void FocusInitialKeyboardTarget()
    {
        _sortAscendingButton.Focus();
        Keyboard.Focus(_sortAscendingButton);
    }

    private void AutoFilterDialog_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_useModelessFlyoutCommit && e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
            return;
        }

        if (e.Key != Key.F || Keyboard.Modifiers != ModifierKeys.None)
            return;

        if (IsTextInputElement(e.OriginalSource))
            return;

        if (!TryOpenVisibleFilterFamilySubmenu())
            return;

        e.Handled = true;
    }

    private static bool IsTextInputElement(object? originalSource) =>
        originalSource is TextBox ||
        originalSource is ComboBox { IsEditable: true };

    private bool TryOpenVisibleFilterFamilySubmenu()
    {
        var filterButton = FindFirstVisibleFilterFamilyButton();
        return filterButton is not null && TryOpenFilterFamilySubmenu(filterButton);
    }

    private Button? FindFirstVisibleFilterFamilyButton()
    {
        if (_textFiltersButton.Visibility == Visibility.Visible)
            return _textFiltersButton;

        if (_numberFiltersButton.Visibility == Visibility.Visible)
            return _numberFiltersButton;

        return _dateFiltersButton.Visibility == Visibility.Visible
            ? _dateFiltersButton
            : null;
    }

    private bool TryOpenFilterFamilySubmenu(Button filterButton)
    {
        if (filterButton.ContextMenu is { } submenu)
        {
            submenu.PlacementTarget = filterButton;
            submenu.IsOpen = true;
            var firstItem = FindFirstSubmenuItem(submenu);
            if (firstItem is not null)
            {
                firstItem.Focus();
                Keyboard.Focus(firstItem);
            }

            return true;
        }

        _criteriaOperatorBox.Focus();
        Keyboard.Focus(_criteriaOperatorBox);
        ShowCustomFilterPanel();
        UpdateCriteriaTextFromTypedControls();
        return true;
    }

    private static MenuItem? FindFirstSubmenuItem(ContextMenu submenu)
    {
        foreach (var item in submenu.Items)
        {
            if (item is MenuItem menuItem)
                return menuItem;
        }

        return null;
    }

    private void ShowFilterFamilyButton(AutoFilterMenuFilterKind filterKind)
    {
        _textFiltersButton.Visibility = filterKind == AutoFilterMenuFilterKind.Text
            ? Visibility.Visible
            : Visibility.Collapsed;
        SetMenuCommandButtonContent(_textFiltersButton, UiText.Get("AutoFilter_TextFilters"), RibbonCommandIconKind.Filter, hasCascade: true);
        _numberFiltersButton.Visibility = filterKind == AutoFilterMenuFilterKind.Number
            ? Visibility.Visible
            : Visibility.Collapsed;
        SetMenuCommandButtonContent(_numberFiltersButton, UiText.Get("AutoFilter_NumberFilters"), RibbonCommandIconKind.Filter, hasCascade: true);
        _dateFiltersButton.Visibility = filterKind == AutoFilterMenuFilterKind.Date
            ? Visibility.Visible
            : Visibility.Collapsed;
        SetMenuCommandButtonContent(_dateFiltersButton, UiText.Get("AutoFilter_DateFilters"), RibbonCommandIconKind.Filter, hasCascade: true);
    }

    private void ConfigureFilterFamilySubmenu(AutoFilterMenuPlan menuPlan)
    {
        var family = FindFilterFamilyEntry(menuPlan);
        if (family is null || family.Children.Count == 0)
            return;

        var parentButton = GetFilterFamilyButton(menuPlan.FilterKind);
        var submenu = new ContextMenu();
        var usedAccessKeys = new HashSet<char>();
        foreach (var child in family.Children)
        {
            var menuItem = new MenuItem
            {
                Header = AddUniqueAccessKey(child.Header, usedAccessKeys),
                Tag = child
            };
            menuItem.Click += (_, _) => ApplyFilterFamilyChild(child);
            submenu.Items.Add(menuItem);
        }

        parentButton.ContextMenu = submenu;
    }

    private static AutoFilterMenuEntry? FindFilterFamilyEntry(AutoFilterMenuPlan menuPlan)
    {
        var entries = menuPlan.Entries;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.Kind == AutoFilterMenuEntryKind.FilterFamily)
                return entry;
        }

        return null;
    }

    private Button GetFilterFamilyButton(AutoFilterMenuFilterKind filterKind) =>
        filterKind switch
        {
            AutoFilterMenuFilterKind.Number => _numberFiltersButton,
            AutoFilterMenuFilterKind.Date => _dateFiltersButton,
            _ => _textFiltersButton
        };

    private static string AddUniqueAccessKey(string header, HashSet<char> usedAccessKeys)
    {
        if (string.IsNullOrWhiteSpace(header) || header.Contains('_', StringComparison.Ordinal))
            return header;

        for (var i = 0; i < header.Length; i++)
        {
            var ch = header[i];
            if (!char.IsLetterOrDigit(ch) || !usedAccessKeys.Add(char.ToUpperInvariant(ch)))
                continue;

            return string.Concat(header.AsSpan(0, i), "_", header.AsSpan(i));
        }

        return header;
    }

    private void ApplyFilterFamilyChild(AutoFilterMenuEntry child)
    {
        if (child.Kind != AutoFilterMenuEntryKind.FilterFamilyCommand)
            return;

        ShowCustomFilterPanel();
        var option = FindCriteriaOptionByPrefix(child.Value);
        if (option is not null)
            _criteriaOperatorBox.SelectedItem = option;

        _criteriaBox.Text = child.Value;
        UpdateCriteriaTextFromTypedControls();
        if (option?.RequiresValue == false)
            _criteriaBox.Text = child.Value;
        else
            _criteriaValueBox.Focus();
    }

    private AutoFilterCriteriaOption? FindCriteriaOptionByPrefix(string criteriaPrefix)
    {
        var items = _criteriaOperatorBox.Items;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is AutoFilterCriteriaOption option && HasCriteriaPrefix(option, criteriaPrefix))
                return option;
        }

        return null;
    }

    private static bool HasCriteriaPrefix(AutoFilterCriteriaOption option, string criteriaPrefix) =>
        string.Equals(option.CriteriaPrefix, criteriaPrefix, StringComparison.Ordinal);

    private void ShowCustomFilterPanel()
    {
        _customFilterGroup.Visibility = Visibility.Visible;
        UpdateCriteriaTextFromTypedControls();
    }

    private void ApplySortCommand(AutoFilterSortDirection direction)
    {
        CommitResult(AutoFilterDialogCriteriaPlanner.BuildResult(
            direction,
            _allItems,
            string.Empty,
            string.Empty,
            null,
            addCurrentSelectionToFilter: false));
    }

    private void SetSortLabels(AutoFilterMenuPlan menuPlan)
    {
        var ascending = menuPlan.Entries.FirstOrDefault(entry => entry.Kind == AutoFilterMenuEntryKind.SortAscending)?.Header;
        var descending = menuPlan.Entries.FirstOrDefault(entry => entry.Kind == AutoFilterMenuEntryKind.SortDescending)?.Header;
        if (string.IsNullOrWhiteSpace(ascending) || string.IsNullOrWhiteSpace(descending))
        {
            SetSortLabels(menuPlan.FilterKind);
            return;
        }

        SetMenuCommandButtonContent(_sortAscendingButton, ascending, RibbonCommandIconKind.SortAscending);
        SetMenuCommandButtonContent(_sortDescendingButton, descending, RibbonCommandIconKind.SortDescending);
    }

    private void SetSortLabels(AutoFilterMenuFilterKind filterKind)
    {
        var labels = AutoFilterDropdownMenuPlanner.GetSortLabels(
            filterKind,
            WpfResourceKeyTextResolver.Resources.AutoFilter);
        SetMenuCommandButtonContent(_sortAscendingButton, labels.Ascending, RibbonCommandIconKind.SortAscending);
        SetMenuCommandButtonContent(_sortDescendingButton, labels.Descending, RibbonCommandIconKind.SortDescending);
    }

    private StackPanel CreateBetweenCriteriaPanel()
    {
        _betweenMinBox.TextChanged += (_, _) => UpdateCriteriaTextFromTypedControls();
        _betweenMaxBox.TextChanged += (_, _) => UpdateCriteriaTextFromTypedControls();
        var panel = _betweenCriteriaPanel;
        panel.Orientation = Orientation.Horizontal;
        panel.Margin = new Thickness(0, 4, 0, 4);
        panel.Children.Add(new Label { Content = UiText.Get("AutoFilter_MinimumLabel"), Target = _betweenMinBox, Padding = new Thickness(0), Margin = new Thickness(0, 3, 6, 0) });
        panel.Children.Add(_betweenMinBox);
        panel.Children.Add(new Label { Content = UiText.Get("AutoFilter_MaximumLabel"), Target = _betweenMaxBox, Padding = new Thickness(0), Margin = new Thickness(10, 3, 6, 0) });
        panel.Children.Add(_betweenMaxBox);
        return panel;
    }

    private StackPanel CreateTopBottomCriteriaPanel()
    {
        _topBottomCountBox.TextChanged += (_, _) => UpdateCriteriaTextFromTypedControls();
        var panel = _topBottomCriteriaPanel;
        panel.Orientation = Orientation.Horizontal;
        panel.Margin = new Thickness(0, 4, 0, 4);
        panel.Children.Add(new Label { Content = UiText.Get("AutoFilter_ShowLabel"), Target = _topBottomCountBox, Padding = new Thickness(0), Margin = new Thickness(0, 3, 6, 0) });
        panel.Children.Add(_topBottomCountBox);
        panel.Children.Add(_topBottomUnitText);
        return panel;
    }

    private void PopulateColorChoices(IReadOnlyList<AutoFilterColorOption> colorOptions)
    {
        _filterByColorPanel.Children.Clear();
        _colorChoiceButtons.Clear();
        foreach (var section in colorOptions.GroupBy(option => option.Kind == AutoFilterColorFilterKind.FontColor ? UiText.Get("AutoFilter_FontColor") : UiText.Get("AutoFilter_CellColor")))
        {
            _filterByColorPanel.Children.Add(new TextBlock
            {
                Text = section.Key,
                Margin = new Thickness(0, _filterByColorPanel.Children.Count == 0 ? 0 : 8, 0, 4)
            });

            var swatches = new WrapPanel();
            KeyboardNavigation.SetDirectionalNavigation(swatches, KeyboardNavigationMode.Contained);
            foreach (var option in section)
            {
                var button = CreateColorChoiceButton(option);
                _colorChoiceButtons.Add(button);
                swatches.Children.Add(button);
            }

            _filterByColorPanel.Children.Add(swatches);
        }

        _filterByColorGroup.Visibility = Visibility.Visible;
    }

    private void PopulateIconChoices(IReadOnlyList<AutoFilterIconOption> iconOptions)
    {
        _filterByIconPanel.Children.Clear();
        foreach (var option in iconOptions)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(AutoFilterIconGlyphFactory.Create(option));
            content.Children.Add(new TextBlock
            {
                Text = option.Label,
                Margin = new Thickness(7, 0, 0, 0),
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            });
            var button = new Button
            {
                Content = content,
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
                MinHeight = 26,
                Margin = new Thickness(0, 0, 0, 4),
                ToolTip = option.Label
            };
            AutomationProperties.SetName(button, option.Label);
            button.Click += (_, _) => ApplyIconChoice(option);
            _filterByIconPanel.Children.Add(button);
        }

        _filterByIconGroup.Visibility = Visibility.Visible;
    }

    private Button CreateColorChoiceButton(AutoFilterColorOption option)
    {
        var colorFilter = new AutoFilterColorFilter(option.Kind, option.Color);
        var button = new Button
        {
            Width = 92,
            Height = 24,
            Margin = new Thickness(0, 0, 6, 6),
            ToolTip = option.Label
        };
        AutomationProperties.SetName(button, CreateColorChoiceAutomationName(option));
        AutomationProperties.SetHelpText(button, UiText.Get("AutoFilter_ApplyThisColorFilter"));
        button.PreviewKeyDown += ColorChoiceButton_PreviewKeyDown;

        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(CreateColorSwatch(option));
        content.Children.Add(new TextBlock
        {
            Text = option.Kind == AutoFilterColorFilterKind.NoFill ? UiText.Get("AutoFilter_NoFill") : ColorInputParser.FormatHexColor(option.Color!.Value),
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        });
        button.Content = content;
        button.Click += (_, _) => ApplyColorChoice(colorFilter);
        return button;
    }

    private static string CreateColorChoiceAutomationName(AutoFilterColorOption option) =>
        option.Kind switch
        {
            AutoFilterColorFilterKind.FontColor => UiText.Format("AutoFilter_FilterByFontColor", option.Label),
            AutoFilterColorFilterKind.NoFill => UiText.Get("AutoFilter_FilterByNoFill"),
            _ => UiText.Format("AutoFilter_FilterByCellColor", option.Label)
        };

    private void ColorChoiceButton_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not Button button)
            return;

        var currentIndex = _colorChoiceButtons.IndexOf(button);
        if (currentIndex < 0)
            return;

        var targetIndex = e.Key switch
        {
            Key.Left or Key.Up => currentIndex - 1,
            Key.Right or Key.Down => currentIndex + 1,
            Key.Home => 0,
            Key.End => _colorChoiceButtons.Count - 1,
            _ => currentIndex
        };

        if (targetIndex == currentIndex)
            return;

        FocusColorChoiceButton(targetIndex);
        e.Handled = true;
    }

    private void ChecklistBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var handled = e.Key switch
        {
            Key.Space => ToggleFocusedChecklistItem(),
            Key.Right => SetFocusedChecklistGroupExpanded(isExpanded: true),
            Key.Left => SetFocusedChecklistGroupExpanded(isExpanded: false),
            Key.Home => FocusChecklistItem(0),
            Key.End => FocusChecklistItem(_items.Count - 1),
            _ => false
        };

        if (handled)
            e.Handled = true;
    }

    private bool ToggleFocusedChecklistItem()
    {
        var index = _checklistBox.SelectedIndex >= 0 ? _checklistBox.SelectedIndex : 0;
        if (index < 0 || index >= _items.Count)
            return false;

        var row = _items[index];
        if (row.IsGroup)
        {
            ReplaceAllItems(AutoFilterChecklistHierarchyPlanner.SetGroupSelection(
                _allItems, row.Key, _searchBox.Text, row.IsSelected != true));
        }
        else
        {
            var item = _allItems.FirstOrDefault(candidate =>
                string.Equals(candidate.Value, row.Value, StringComparison.OrdinalIgnoreCase));
            if (item is null)
                return false;
            item.IsSelected = !item.IsSelected;
            RefreshChecklistRows();
        }

        FocusChecklistItem(index);
        return true;
    }

    private void ChecklistRowCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox checkBox || checkBox.DataContext is not AutoFilterChecklistRow row)
            return;

        if (row.IsGroup)
        {
            ReplaceAllItems(AutoFilterChecklistHierarchyPlanner.SetGroupSelection(
                _allItems, row.Key, _searchBox.Text, checkBox.IsChecked == true));
            return;
        }

        var item = _allItems.FirstOrDefault(candidate =>
            string.Equals(candidate.Value, row.Value, StringComparison.OrdinalIgnoreCase));
        if (item is null)
            return;

        item.IsSelected = checkBox.IsChecked == true;
        RefreshChecklistRows();
    }

    private void ChecklistRowExpandButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not AutoFilterChecklistRow row || !row.CanExpand)
            return;

        SetChecklistGroupExpanded(row, !row.IsExpanded);
    }

    private bool SetFocusedChecklistGroupExpanded(bool isExpanded)
    {
        var index = _checklistBox.SelectedIndex >= 0 ? _checklistBox.SelectedIndex : 0;
        if (index < 0 || index >= _items.Count || !_items[index].CanExpand)
            return false;

        var row = _items[index];
        if (row.IsExpanded != isExpanded)
            SetChecklistGroupExpanded(row, isExpanded);
        return true;
    }

    private void SetChecklistGroupExpanded(AutoFilterChecklistRow row, bool isExpanded)
    {
        if (isExpanded)
        {
            _expandedChecklistGroups.Add(row.Key);
            _collapsedChecklistGroups.Remove(row.Key);
        }
        else
        {
            _expandedChecklistGroups.Remove(row.Key);
            _collapsedChecklistGroups.Add(row.Key);
        }

        var index = _items.IndexOf(row);
        RefreshChecklistRows();
        FocusChecklistItem(index);
    }

    private bool FocusChecklistItem(int index)
    {
        if (_items.Count == 0)
            return false;

        var row = _items[Math.Clamp(index, 0, _items.Count - 1)];
        _checklistBox.SelectedItem = row;
        _checklistBox.ScrollIntoView(row);
        _checklistBox.UpdateLayout();
        if (_checklistBox.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem container)
        {
            container.Focus();
            Keyboard.Focus(container);
        }

        return true;
    }

    private void FocusColorChoiceButton(int index)
    {
        if (_colorChoiceButtons.Count == 0)
            return;

        var button = _colorChoiceButtons[Math.Clamp(index, 0, _colorChoiceButtons.Count - 1)];
        button.Focus();
        Keyboard.Focus(button);
    }

    private void ApplyColorChoice(AutoFilterColorFilter colorFilter)
    {
        _selectedColorFilter = colorFilter;
        _selectedIconFilter = null;
        CommitResult(AutoFilterDialogCriteriaPlanner.BuildResult(
            AutoFilterSortDirection.None,
            _allItems,
            _searchBox.Text,
            GetCommittedCriteriaText(),
            colorFilter,
            _addCurrentSelectionToFilterBox.IsChecked == true));
    }

    private void ApplyIconChoice(AutoFilterIconOption option)
    {
        _selectedColorFilter = null;
        _selectedIconFilter = new AutoFilterIconFilter(option.IconSet, option.IconId);
        CommitResult(AutoFilterDialogCriteriaPlanner.BuildResult(
            AutoFilterSortDirection.None,
            _allItems,
            _searchBox.Text,
            GetCommittedCriteriaText(),
            addCurrentSelectionToFilter: _addCurrentSelectionToFilterBox.IsChecked == true,
            iconFilter: _selectedIconFilter));
    }

    // R76-render-autofilter-dropdown-4-2: Sort by Color mirrors Excel's swatch picker next to
    // Filter by Color, but moves the matching rows to the top instead of hiding non-matching ones --
    // see AutoFilterDropdownMenuPlanner.CreateSortByColorCommand for the SortCommand it produces.
    private void PopulateSortByColorChoices(IReadOnlyList<AutoFilterColorOption> colorOptions)
    {
        _sortByColorPanel.Children.Clear();
        _sortByColorButtons.Clear();
        foreach (var section in colorOptions.GroupBy(option => option.Kind == AutoFilterColorFilterKind.FontColor ? UiText.Get("AutoFilter_FontColor") : UiText.Get("AutoFilter_CellColor")))
        {
            _sortByColorPanel.Children.Add(new TextBlock
            {
                Text = section.Key,
                Margin = new Thickness(0, _sortByColorPanel.Children.Count == 0 ? 0 : 8, 0, 4)
            });

            var swatches = new WrapPanel();
            KeyboardNavigation.SetDirectionalNavigation(swatches, KeyboardNavigationMode.Contained);
            foreach (var option in section)
            {
                var button = CreateSortByColorChoiceButton(option);
                _sortByColorButtons.Add(button);
                swatches.Children.Add(button);
            }

            _sortByColorPanel.Children.Add(swatches);
        }

        _sortByColorGroup.Visibility = Visibility.Visible;
    }

    private Button CreateSortByColorChoiceButton(AutoFilterColorOption option)
    {
        var colorFilter = new AutoFilterColorFilter(option.Kind, option.Color);
        var button = new Button
        {
            Width = 92,
            Height = 24,
            Margin = new Thickness(0, 0, 6, 6),
            ToolTip = option.Label
        };
        AutomationProperties.SetName(button, option.Kind == AutoFilterColorFilterKind.FontColor
            ? UiText.Format("AutoFilter_SortByFontColor", option.Label)
            : UiText.Format("AutoFilter_SortByCellColor", option.Label));
        AutomationProperties.SetHelpText(button, UiText.Get("AutoFilter_ApplyThisSortByColor"));

        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(CreateColorSwatch(option));
        content.Children.Add(new TextBlock
        {
            Text = option.Kind == AutoFilterColorFilterKind.NoFill
                ? UiText.Get("AutoFilter_NoFill")
                : ColorInputParser.FormatHexColor(option.Color!.Value),
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        });
        button.Content = content;
        button.Click += (_, _) => ApplySortByColorChoice(colorFilter);
        return button;
    }

    private void ApplySortByColorChoice(AutoFilterColorFilter colorFilter) =>
        CommitResult(AutoFilterDialogCriteriaPlanner.BuildSortByColorResult(colorFilter));

    private void ApplySearchTextChange()
    {
        var state = AutoFilterMenuPlanner.PlanChecklistState(_allItems, _searchBox.Text);
        RefreshChecklistRows();

        _addCurrentSelectionToFilterBox.Visibility = state.IsAddCurrentSelectionVisible
            ? Visibility.Visible
            : Visibility.Collapsed;
        _addCurrentSelectionToFilterBox.IsEnabled = state.IsAddCurrentSelectionEnabled;
        if (state.ShouldClearAddCurrentSelection)
            _addCurrentSelectionToFilterBox.IsChecked = false;
    }

    private void SetSelectionForVisibleItems(bool isSelected)
    {
        if (_updatingSelectAllBox)
            return;

        ReplaceAllItems(AutoFilterDialogCriteriaPlanner.SetSelectionForSearch(_allItems, _searchBox.Text, isSelected));
    }

    private void UpdateSelectAllBoxState()
    {
        _updatingSelectAllBox = true;
        try
        {
            var state = AutoFilterMenuPlanner.PlanChecklistState(_allItems, _searchBox.Text);
            _selectAllBox.IsEnabled = state.IsChecklistEnabled;
            _checklistBox.IsEnabled = state.IsChecklistEnabled;
            _addCurrentSelectionToFilterBox.IsEnabled = state.IsAddCurrentSelectionEnabled;
            _selectAllBox.IsChecked = state.SelectAllState;
        }
        finally
        {
            _updatingSelectAllBox = false;
        }
    }

    private static Rectangle CreateColorSwatch(AutoFilterColorOption option)
    {
        var fill = option.Color is { } color
            ? new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B))
            : Brushes.White;
        return new Rectangle
        {
            Width = 14,
            Height = 14,
            Fill = fill,
            Stroke = Brushes.Gray,
            StrokeThickness = 1,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };
    }

    private DataTemplate CreateItemTemplate()
    {
        var rowPanel = new FrameworkElementFactory(typeof(StackPanel));
        rowPanel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        rowPanel.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is FrameworkElement element && element.DataContext is AutoFilterChecklistRow row)
                element.Margin = new Thickness(row.IndentLevel * 14, 0, 0, 0);
        }));

        var expander = new FrameworkElementFactory(typeof(Button));
        expander.SetValue(FrameworkElement.WidthProperty, 22d);
        expander.SetValue(FrameworkElement.HeightProperty, 22d);
        expander.SetValue(Control.PaddingProperty, new Thickness(0));
        expander.SetBinding(UIElement.IsEnabledProperty, new System.Windows.Data.Binding(nameof(AutoFilterChecklistRow.CanExpand)));
        expander.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding(nameof(AutoFilterChecklistRow.ExpandGlyph)));
        expander.SetBinding(AutomationProperties.NameProperty, new System.Windows.Data.Binding(nameof(AutoFilterChecklistRow.ExpandAutomationName)));
        expander.AddHandler(Button.ClickEvent, new RoutedEventHandler(ChecklistRowExpandButton_Click));
        rowPanel.AppendChild(expander);

        var checkBox = new FrameworkElementFactory(typeof(CheckBox));
        checkBox.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding(nameof(AutoFilterChecklistRow.DisplayText)));
        checkBox.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsThreeStateProperty, new System.Windows.Data.Binding(nameof(AutoFilterChecklistRow.IsGroup)));
        checkBox.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new System.Windows.Data.Binding(nameof(AutoFilterChecklistRow.IsSelected))
        {
            Mode = System.Windows.Data.BindingMode.OneWay
        });
        checkBox.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(ChecklistRowCheckBox_Click));
        rowPanel.AppendChild(checkBox);
        return new DataTemplate { VisualTree = rowPanel };
    }
}
