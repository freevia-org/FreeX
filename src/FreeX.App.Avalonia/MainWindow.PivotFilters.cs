using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Model;
using Free.Shared.Shell.Avalonia;

using AvaloniaHorizontalAlignment = Avalonia.Layout.HorizontalAlignment;

namespace FreeX.App.Avalonia;

/// <summary>
/// Windows-parity PivotTable field-filter dialogs for the Avalonia/macOS shell. The field-pane header
/// dropdown (built in <see cref="BuildPivotFieldChip"/> / <see cref="ShowPivotHeaderDropdown"/>) exposes
/// "Label Filters…", "Value Filters…" and a manual item (checkbox) filter; each opens a modal dialog and
/// applies the result through a shared plan carrying the row/column/page field lists (for manual
/// <see cref="PivotFieldModel.SelectedItems"/>),
/// the <see cref="PivotLabelFilterModel"/> list and the <see cref="PivotValueFilterModel"/> list together.
/// Member text for the checkbox list comes from the shared Pivot application session, so both renderers
/// present the same distinct, sorted source items that the refresh service consumes.
/// </summary>
public sealed partial class MainWindow
{
    // WPF PivotFieldFilterDialog is a 380x470 outer NoResize window; its client area (and this
    // window) is 364x431.
    private const double PivotFieldFilterClientWidth = 364;
    private const double PivotFieldFilterClientHeight = 431;

    private static void ApplyPivotFilterButtonChrome(Button button, double width, bool isDefault = false)
    {
        ApplyPivotButtonChrome(button, width, isDefault);
        button.Width = width;
        button.Height = 20;
        button.MinHeight = 20;
        button.MaxHeight = 20;
        button.Padding = new Thickness(8, 0);
        button.CornerRadius = new CornerRadius(0);
    }

    private static void ApplyPivotFilterTextBoxChrome(TextBox textBox)
    {
        ApplyPivotTextBoxChrome(textBox);
        textBox.Height = 18;
        textBox.MinHeight = 18;
        textBox.MaxHeight = 18;
        textBox.CornerRadius = new CornerRadius(0);
    }

    private static void ApplyPivotFilterCheckBoxChrome(CheckBox checkBox) =>
        AvaloniaCompactDialogChrome.ApplyCompactCheckBox(checkBox, PivotDialogChromeStyle);

    /// <summary>
    /// Entry point for the field pane's header dropdown. Opens the manual item (checkbox) filter, the label
    /// filter, or the value filter dialog for <paramref name="target"/> depending on <paramref name="action"/>.
    /// Returns true when the action was a filter action this partial handled (so the caller skips the
    /// deferred path), false otherwise.
    /// </summary>
    internal bool TryOpenPivotFieldFilter(
        PivotTableModel pivot,
        IReadOnlyList<string> headers,
        PivotHeaderDropdownTargetModel target,
        PivotHeaderMenuAction action)
    {
        switch (action)
        {
            case PivotHeaderMenuAction.LabelFilter:
                RunGuarded(() => OpenPivotLabelFilterDialogAsync(pivot, target));
                return true;
            case PivotHeaderMenuAction.ValueFilter:
                RunGuarded(() => OpenPivotValueFilterDialogAsync(pivot, target));
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Opens the manual item (checkbox) filter for the field. Wired to a dedicated "Item Filter…" pane menu
    /// entry / field-pane affordance. Reads the field's distinct members, lets the user check the ones to
    /// keep, and writes them to the field's <see cref="PivotFieldModel.SelectedItems"/>.
    /// </summary>
    internal void OpenPivotItemFilter(
        PivotTableModel pivot,
        IReadOnlyList<string> headers,
        PivotHeaderDropdownTargetModel target)
    {
        RunGuarded(() => OpenPivotItemFilterDialogAsync(pivot, headers, target));
    }

    // ── Manual item (checkbox) filter ─────────────────────────────────────────
    private async Task OpenPivotItemFilterDialogAsync(
        PivotTableModel pivot,
        IReadOnlyList<string> headers,
        PivotHeaderDropdownTargetModel target,
        bool exposeActiveFilterActions = true)
    {
        if (_isOpening || _isSaving)
            return;

        var caption = PivotFieldListPaneBuilder.FieldCaption(headers, target.SourceFieldIndex);
        var members = PivotApplication.ReadSourceItems(
            new PivotApplicationTarget(_session.ActiveSheet, pivot),
            target.SourceFieldIndex);
        if (members.Count == 0)
        {
            ShowEditIssue(UiText.Get("PivotLoc_NoItemsToFilter"));
            return;
        }

        var filterState = PivotFieldFilterSummary.CreateState(
            pivot,
            target.SourceFieldIndex,
            target.Area,
            caption,
            members,
            PivotFieldFilterText);
        // No explicit selection (or "(All)") means every item is shown.
        var currentSet = PivotFieldFilterPlanner.ResolveAllowedItems(filterState.SelectedItems);
        var hasItemFilter = exposeActiveFilterActions && currentSet is { Count: > 0 } && currentSet.Count < members.Count;
        var labelFilter = filterState.LabelFilter;
        var valueFilter = filterState.ValueFilter;

        var checkBoxes = new List<CheckBox>();
        var listPanel = new StackPanel();
        foreach (var member in members)
        {
            var box = new CheckBox
            {
                Content = member,
                Tag = member,
                IsChecked = currentSet is null || currentSet.Contains(member),
                FontSize = 12,
                FontFamily = FormulaBarFontFamily,
            };
            ApplyPivotFilterCheckBoxChrome(box);
            checkBoxes.Add(box);
            listPanel.Children.Add(box);
        }

        var selectAll = new CheckBox
        {
            Content = StripDisplayMnemonic(UiText.Get("PivotFieldFilter_SelectAll")),
            IsChecked = checkBoxes.All(box => box.IsChecked == true),
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            Margin = new Thickness(2, 0, 0, 6),
            IsThreeState = true,
        };
        ApplyPivotFilterCheckBoxChrome(selectAll);
        AutomationProperties.SetAutomationId(selectAll, "PivotItemFilterSelectAll");
        var updatingSelection = false;
        void UpdateSelectAllState()
        {
            selectAll.IsChecked = PivotFieldFilterPlanner.ResolveSelectAllState(
                checkBoxes
                    .Where(box => box.IsVisible)
                    .Select(box => box.IsChecked == true)
                    .ToList());
        }
        // Click distinguishes user input from the state changes made by UpdateSelectAllState.
        // A three-state checkbox can enter the indeterminate state when clicked while checked.
        selectAll.Click += (_, _) =>
        {
            var value = selectAll.IsChecked == true;
            updatingSelection = true;
            foreach (var box in checkBoxes)
                if (box.IsVisible)
                    box.IsChecked = value;
            updatingSelection = false;
            UpdateSelectAllState();
        };
        foreach (var box in checkBoxes)
            box.IsCheckedChanged += (_, _) =>
            {
                if (!updatingSelection)
                    UpdateSelectAllState();
            };
        UpdateSelectAllState();

        // ── Search box filters the checkbox list (matches WPF Select Items tab) ──
        var searchBox = new TextBox
        {
            HorizontalAlignment = AvaloniaHorizontalAlignment.Stretch,
        };
        ApplyPivotFilterTextBoxChrome(searchBox);
        AutomationProperties.SetAutomationId(searchBox, "PivotItemFilterSearchBox");
        AutomationProperties.SetName(searchBox, UiText.Get("PivotFieldFilter_Search"));
        searchBox.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty)
                return;
            var query = searchBox.Text?.Trim() ?? string.Empty;
            foreach (var box in checkBoxes)
            {
                var label = (string)box.Tag!;
                box.IsVisible = PivotFieldFilterPlanner.IsFilterItemVisible(label, query);
            }
            UpdateSelectAllState();
        };

        var dialog = new Window
        {
            Title = UiText.Format("MainWindowMessage_PivotFieldFilterTitle", caption),
            Width = PivotFieldFilterClientWidth,
            Height = PivotFieldFilterClientHeight,
            MinWidth = PivotFieldFilterClientWidth,
            MinHeight = PivotFieldFilterClientHeight,
            MaxWidth = PivotFieldFilterClientWidth,
            MaxHeight = PivotFieldFilterClientHeight,
            Background = Brushes.Transparent,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
        };
        AutomationProperties.SetAutomationId(dialog, "PivotItemFilterDialog");

        var ok = new Button { Content = UiText.Get("Common_Ok"), IsDefault = true };
        ApplyPivotFilterButtonChrome(ok, 74, isDefault: true);
        AutomationProperties.SetAutomationId(ok, "PivotItemFilterOkButton");
        var cancel = new Button { Content = UiText.Get("Common_Cancel"), IsCancel = true };
        ApplyPivotFilterButtonChrome(cancel, 74);
        AutomationProperties.SetAutomationId(cancel, "PivotItemFilterCancelButton");
        cancel.Click += (_, _) => dialog.Close(0);
        ok.Click += (_, _) => dialog.Close(1);

        // "Clear Item Filter" lives inside the Select Items tab (matches WPF).
        var clearItemFilterBtn = new Button
        {
            Content = UiText.Get("PivotFieldFilter_ClearItemFilter"),
            MinWidth = 120,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
            IsEnabled = hasItemFilter,
        };
        ApplyPivotFilterButtonChrome(clearItemFilterBtn, 120);
        AutomationProperties.SetAutomationId(clearItemFilterBtn, "PivotItemFilterClearItemFilterButton");
        clearItemFilterBtn.Click += (_, _) => dialog.Close(4);

        // ── Select Items tab content ───────────────────────────────────────────
        var selectItemsPanel = new Grid
        {
            Margin = new Thickness(10),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,*"),
        };
        var chooseItemsText = new TextBlock
        {
            Text = UiText.Get("PivotFieldFilter_ChooseItemsToShow"),
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            Foreground = HeaderForeground,
            Margin = new Thickness(0, 0, 0, 8),
        };
        Grid.SetRow(chooseItemsText, 0);
        selectItemsPanel.Children.Add(chooseItemsText);
        var itemSummaryText = new TextBlock
        {
            Text = filterState.ItemSummary,
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            FontWeight = FontWeight.SemiBold,
            Foreground = HeaderForeground,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        };
        Grid.SetRow(itemSummaryText, 1);
        selectItemsPanel.Children.Add(itemSummaryText);
        var searchLabel = new TextBlock
        {
            Text = StripDisplayMnemonic(UiText.Get("PivotFieldFilter_Search")),
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            Foreground = HeaderForeground,
            Margin = new Thickness(0, 0, 0, 4),
        };
        Grid.SetRow(searchLabel, 2);
        selectItemsPanel.Children.Add(searchLabel);
        searchBox.Margin = new Thickness(0, 0, 0, 8);
        Grid.SetRow(searchBox, 3);
        selectItemsPanel.Children.Add(searchBox);
        Grid.SetRow(selectAll, 4);
        selectItemsPanel.Children.Add(selectAll);
        clearItemFilterBtn.Margin = new Thickness(0, 0, 0, 8);
        Grid.SetRow(clearItemFilterBtn, 5);
        selectItemsPanel.Children.Add(clearItemFilterBtn);
        var itemListBorder = new Border
        {
            BorderBrush = Brush(189, 189, 189),
            BorderThickness = new Thickness(1),
            Child = new ScrollViewer
            {
                Padding = new Thickness(4),
                Content = listPanel,
            },
        };
        Grid.SetRow(itemListBorder, 6);
        selectItemsPanel.Children.Add(itemListBorder);

        // ── Label Filters / Value Filters tabs (route to dedicated dialogs) ─────
        var labelFilterBtn = new Button
        {
            Content = labelFilter is null ? "Add Label Filter..." : "Edit Label Filter...",
            MinWidth = 140,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
        };
        ApplyPivotFilterButtonChrome(labelFilterBtn, 140);
        AutomationProperties.SetAutomationId(labelFilterBtn, "PivotItemFilterLabelFilterButton");
        labelFilterBtn.Click += (_, _) => dialog.Close(2);

        var labelFiltersPanel = new StackPanel { Margin = new Thickness(10) };
        labelFiltersPanel.Children.Add(new TextBlock
        {
            Text = filterState.LabelSummary,
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            FontWeight = FontWeight.SemiBold,
            Foreground = HeaderForeground,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        });
        labelFiltersPanel.Children.Add(new TextBlock
        {
            Text = UiText.Get("PivotFieldFilter_ManageLabelFiltersDescription"),
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            Foreground = HeaderForeground,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
        });
        var removeLabelFilterBtn = new Button
        {
            Content = StripDisplayMnemonic(UiText.Get("PivotFieldFilter_RemoveLabelFilter")),
            MinWidth = 140,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
            IsEnabled = labelFilter is not null,
        };
        ApplyPivotFilterButtonChrome(removeLabelFilterBtn, 140);
        AutomationProperties.SetAutomationId(removeLabelFilterBtn, "PivotItemFilterRemoveLabelFilterButton");
        removeLabelFilterBtn.Click += (_, _) => dialog.Close(6);
        labelFiltersPanel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { labelFilterBtn, removeLabelFilterBtn },
        });

        var valueFilterBtn = new Button
        {
            Content = valueFilter is null ? "Add Value Filter..." : "Edit Value Filter...",
            MinWidth = 140,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
            IsEnabled = pivot.DataFields.Count > 0,
        };
        ApplyPivotFilterButtonChrome(valueFilterBtn, 140);
        AutomationProperties.SetAutomationId(valueFilterBtn, "PivotItemFilterValueFilterButton");
        valueFilterBtn.Click += (_, _) => dialog.Close(3);

        var valueFiltersPanel = new StackPanel { Margin = new Thickness(10) };
        valueFiltersPanel.Children.Add(new TextBlock
        {
            Text = filterState.ValueSummary,
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            FontWeight = FontWeight.SemiBold,
            Foreground = HeaderForeground,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        });
        valueFiltersPanel.Children.Add(new TextBlock
        {
            Text = UiText.Get("PivotFieldFilter_ManageValueFiltersDescription"),
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            Foreground = HeaderForeground,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
        });
        var valueFilterUnavailable = new TextBlock
        {
            Text = UiText.Get("PivotFieldFilter_AddAtLeastOnePivotTableValueFieldToUseValueFilters"),
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            Foreground = HeaderForeground,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
            IsVisible = pivot.DataFields.Count == 0,
        };
        valueFiltersPanel.Children.Add(valueFilterUnavailable);
        var removeValueFilterBtn = new Button
        {
            Content = StripDisplayMnemonic(UiText.Get("PivotFieldFilter_RemoveValueFilter")),
            MinWidth = 140,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
            IsEnabled = pivot.DataFields.Count > 0 && valueFilter is not null,
        };
        ApplyPivotFilterButtonChrome(removeValueFilterBtn, 140);
        AutomationProperties.SetAutomationId(removeValueFilterBtn, "PivotItemFilterRemoveValueFilterButton");
        removeValueFilterBtn.Click += (_, _) => dialog.Close(7);
        valueFiltersPanel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { valueFilterBtn, removeValueFilterBtn },
        });

        var tabs = new TabControl
        {
            Padding = new Thickness(0),
            Items =
            {
                new TabItem { Header = StripDisplayMnemonic(UiText.Get("PivotFieldFilter_SelectItems")), Content = selectItemsPanel, FontSize = 12, FontFamily = FormulaBarFontFamily },
                new TabItem { Header = StripDisplayMnemonic(UiText.Get("PivotFieldFilter_LabelFilters")), Content = labelFiltersPanel, FontSize = 12, FontFamily = FormulaBarFontFamily },
                new TabItem { Header = StripDisplayMnemonic(UiText.Get("PivotFieldFilter_ValueFilters")), Content = valueFiltersPanel, FontSize = 12, FontFamily = FormulaBarFontFamily },
            },
        };
        AutomationProperties.SetAutomationId(tabs, "PivotItemFilterTabs");
        AvaloniaCompactDialogChrome.ApplyClassicTabChrome(tabs);

        // WPF layout: "Clear Filters from This Field" at bottom-left; [OK][Cancel] at bottom-right.
        var clearFiltersBtn = new Button
        {
            Content = PivotFieldFilterSummary.FormatClearFilterHeader(filterState),
            MinWidth = 160,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
            IsEnabled = hasItemFilter || labelFilter is not null || valueFilter is not null,
        };
        ApplyPivotFilterButtonChrome(clearFiltersBtn, 160);
        // WPF's 160 px is a floor here: a longer caption widens the button instead of clipping.
        clearFiltersBtn.Width = double.NaN;
        AutomationProperties.SetAutomationId(clearFiltersBtn, "PivotItemFilterClearFiltersButton");
        clearFiltersBtn.Click += (_, _) => dialog.Close(5);

        var bottomGrid = new Grid
        {
            Margin = new Thickness(0, 10, 0, 0),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        Grid.SetColumn(clearFiltersBtn, 0);
        bottomGrid.Children.Add(clearFiltersBtn);
        var okCancelRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Right,
            Spacing = 8,
            Children = { ok, cancel },
        };
        Grid.SetColumn(okCancelRow, 1);
        bottomGrid.Children.Add(okCancelRow);

        var content = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(bottomGrid, Dock.Bottom);
        content.Children.Add(bottomGrid);
        content.Children.Add(tabs);
        KeyboardNavigation.SetTabNavigation(content, KeyboardNavigationMode.Cycle);
        dialog.Content = new Border
        {
            Width = PivotFieldFilterClientWidth,
            Height = PivotFieldFilterClientHeight,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top,
            Background = Brushes.White,
            Child = content,
        };
        ConfigurePivotDialogLifecycle(dialog, searchBox, selectAllText: true);
        dialog.Opened += (_, _) =>
        {
            searchBox.Focus();
            searchBox.SelectAll();
        };

        var result = await dialog.ShowDialog<int>(this);
        switch (result)
        {
            case 2:
                await OpenPivotLabelFilterDialogAsync(pivot, target);
                return;
            case 3:
                await OpenPivotValueFilterDialogAsync(pivot, target);
                return;
            case 4:
                ApplyPivotItemFilter(pivot, target, null);
                return;
            case 5:
                ClearPivotFieldFilters(pivot, target);
                return;
            case 6:
                RemovePivotLabelFilter(pivot, target.SourceFieldIndex);
                return;
            case 7:
                RemovePivotValueFilter(pivot, target.SourceFieldIndex);
                return;
            case 1:
                break;
            default:
                return;
        }

        var checked_ = checkBoxes.Where(box => box.IsChecked == true).Select(box => (string)box.Tag!).ToList();
        // Selecting every item is "no filter": clear the selection so new members stay visible.
        var selection = PivotFieldFilterPlanner.ResolveItemSelection(checked_, members.Count);
        ApplyPivotItemFilter(pivot, target, selection);
    }

    private void ApplyPivotItemFilter(
        PivotTableModel pivot,
        PivotHeaderDropdownTargetModel target,
        IReadOnlyList<string>? selectedItems)
    {
        ApplyPivotApplicationPlan(
            PivotApplication.PlanFieldItemSelection(
                new PivotApplicationTarget(_session.ActiveSheet, pivot),
                target.Area,
                target.SourceFieldIndex,
                selectedItems));
    }

    private void ClearPivotFieldFilters(PivotTableModel pivot, PivotHeaderDropdownTargetModel target)
    {
        ApplyPivotApplicationPlan(
            PivotApplication.PlanClearFieldFilters(
                new PivotApplicationTarget(_session.ActiveSheet, pivot),
                target.Area,
                target.SourceFieldIndex));
    }

    private void RemovePivotLabelFilter(PivotTableModel pivot, int sourceFieldIndex) =>
        ApplyPivotApplicationPlan(
            PivotApplication.PlanReplaceLabelFilter(
                new PivotApplicationTarget(_session.ActiveSheet, pivot),
                sourceFieldIndex,
                filter: null));

    private void RemovePivotValueFilter(PivotTableModel pivot, int sourceFieldIndex) =>
        ApplyPivotApplicationPlan(
            PivotApplication.PlanRemoveValueFilter(
                new PivotApplicationTarget(_session.ActiveSheet, pivot),
                sourceFieldIndex));

    // ── WPF PivotLabelFilterDialog / PivotValueFilterDialog form layout ──────
    // Both WPF dialogs are a 14px-margin DockPanel: the button row docked to the bottom (12px top
    // margin, 74px buttons, 8px gap) and a two-column grid (104px label column) whose labels are WPF
    // Labels (5px padding, vertically centred, 8px right margin) beside their editors.
    private const double PivotFilterFormRowEditorHeight = 26;

    private static Grid CreatePivotFilterFormGrid() => new()
    {
        ColumnDefinitions = new ColumnDefinitions("104,*"),
        VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top,
    };

    private static TextBlock AddPivotFilterFormHeading(Grid grid, string text)
    {
        var heading = new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            Margin = new Thickness(0, 0, 0, 10),
        };
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Grid.SetRow(heading, grid.RowDefinitions.Count - 1);
        Grid.SetColumnSpan(heading, 2);
        grid.Children.Add(heading);
        return heading;
    }

    private static TextBlock AddPivotFilterFormRow(Grid grid, string label, Control editor, double top = 0, double bottom = 0)
    {
        var row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var labelBlock = new TextBlock
        {
            Text = StripDisplayMnemonic(label),
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Thickness(5, 5 + top, 13, 5 + bottom),
        };
        editor.Margin = new Thickness(0, top, 0, bottom);
        editor.HorizontalAlignment = AvaloniaHorizontalAlignment.Stretch;
        editor.VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center;
        // The WPF editors carry no vertical alignment, so they Stretch to the row, which the 26px Label
        // (16px text + 5px padding above and below) sizes: the combo boxes and text boxes are 26px tall,
        // not the 22/20px compact-dialog defaults.
        editor.Height = PivotFilterFormRowEditorHeight;
        editor.MinHeight = PivotFilterFormRowEditorHeight;
        editor.MaxHeight = PivotFilterFormRowEditorHeight;
        Grid.SetRow(labelBlock, row);
        Grid.SetRow(editor, row);
        Grid.SetColumn(editor, 1);
        grid.Children.Add(labelBlock);
        grid.Children.Add(editor);
        return labelBlock;
    }

    private static DockPanel CreatePivotFilterFormContent(Grid form, Button ok, Button cancel)
    {
        ok.Margin = new Thickness(0, 0, 8, 0);
        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { ok, cancel },
        };
        DockPanel.SetDock(buttonRow, Dock.Bottom);
        var content = new DockPanel { Margin = new Thickness(14) };
        content.Children.Add(buttonRow);
        content.Children.Add(form);
        return content;
    }

    // ── Label filter (Equals / Contains / Begins With / …) ─────────────────────
    private async Task OpenPivotLabelFilterDialogAsync(PivotTableModel pivot, PivotHeaderDropdownTargetModel target)
    {
        if (_isOpening || _isSaving)
            return;

        var existing = pivot.LabelFilters.FirstOrDefault(filter => filter.SourceFieldIndex == target.SourceFieldIndex);

        var kindBox = new ComboBox();
        // WPF PivotLabelFilterDialog lists UiText.Get(option.ResourceKey), not the planner's English fallback.
        foreach (var option in PivotFieldFilterPlanner.LabelFilterKinds)
            kindBox.Items.Add(UiText.Get(option.ResourceKey));
        // WPF PivotLabelFilterDialog.LoadFilter: a new filter starts on the planner default kind.
        kindBox.SelectedIndex = existing is null
            ? PivotFieldFilterPlanner.DefaultLabelKindIndex
            : PivotFieldFilterPlanner.FindLabelKindIndex(existing.Kind);
        ApplyPivotComboBoxChrome(kindBox);
        AutomationProperties.SetAutomationId(kindBox, "PivotLabelFilterKindBox");
        AutomationProperties.SetName(kindBox, UiText.Get("PivotFieldFilter_LabelFilterKindAutomationName"));

        var value1 = new TextBox { Text = existing?.Value ?? string.Empty };
        ApplyPivotTextBoxChrome(value1);
        AutomationProperties.SetAutomationId(value1, "PivotLabelFilterValueBox");
        AutomationProperties.SetName(value1, UiText.Get("NamedRange_Value"));
        var value2 = new TextBox { Text = existing?.Value2 ?? string.Empty };
        ApplyPivotTextBoxChrome(value2);
        AutomationProperties.SetAutomationId(value2, "PivotLabelFilterValue2Box");
        AutomationProperties.SetName(value2, UiText.Get("PivotFieldFilter_SecondValueAutomationName"));

        // Layout mirrors PivotLabelFilterDialog.xaml: heading (10px below), then Operator, Value and
        // And rows with 8px row gaps; the And row (label and box) only shows for the between kinds.
        var form = CreatePivotFilterFormGrid();
        AddPivotFilterFormHeading(form, UiText.Get("PivotLabelFilter_ShowItemsForWhichTheLabel"));
        AddPivotFilterFormRow(form, UiText.Get("PivotLabelFilter_Operator"), kindBox, bottom: 8);
        AddPivotFilterFormRow(form, UiText.Get("PivotLabelFilter_Value"), value1);
        var value2Label = AddPivotFilterFormRow(form, UiText.Get("PivotLabelFilter_And"), value2, top: 8);

        void SyncSecond()
        {
            var kind = PivotFieldFilterPlanner.LabelKindFromIndex(kindBox.SelectedIndex);
            value2.IsVisible = PivotFieldFilterPlanner.LabelKindNeedsSecondValue(kind);
            value2Label.IsVisible = value2.IsVisible;
        }

        kindBox.SelectionChanged += (_, _) => SyncSecond();
        SyncSecond();

        var dialog = new Window
        {
            // WPF: 380x260 outer, NoResize, so the app-wide dialog sizing makes 260 the minimum and
            // lets the height follow the content.
            Title = UiText.Get("PivotLabelFilter_LabelFilter"),
            Width = 380 - WpfNoResizeFrameWidth,
            MinWidth = 380 - WpfNoResizeFrameWidth,
            MaxWidth = 380 - WpfNoResizeFrameWidth,
            MinHeight = 260 - WpfNoResizeClientFrameHeight,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
        };
        AutomationProperties.SetAutomationId(dialog, "PivotLabelFilterDialog");

        var ok = new Button { Content = UiText.Get("Common_Ok"), IsDefault = true };
        ApplyPivotButtonChrome(ok, 74, isDefault: true);
        ok.Width = 74;
        AutomationProperties.SetAutomationId(ok, "PivotLabelFilterOkButton");
        var cancel = new Button { Content = UiText.Get("Common_Cancel"), IsCancel = true };
        ApplyPivotButtonChrome(cancel, 74);
        cancel.Width = 74;
        AutomationProperties.SetAutomationId(cancel, "PivotLabelFilterCancelButton");
        cancel.Click += (_, _) => dialog.Close(0);
        ok.Click += (_, _) =>
        {
            var kind = PivotFieldFilterPlanner.LabelKindFromIndex(kindBox.SelectedIndex);
            if (!PivotFieldFilterPlanner.TryCreateLabelFilter(
                    target.SourceFieldIndex, kind, value1.Text, value2.Text, out _, out var error))
            {
                ShowEditIssue(error ?? PivotFieldFilterPlanner.LabelValueRequiredMessage);
                return;
            }

            dialog.Close(1);
        };

        // Like the WPF dialog (and Excel's Label Filter dialog) there is no Clear button here: removing a
        // filter goes through the field dropdown's Clear Filter or the item-filter dialog's Remove button.
        var content = CreatePivotFilterFormContent(form, ok, cancel);
        dialog.Content = content;
        ConfigurePivotDialogLifecycle(dialog, kindBox);

        var result = await dialog.ShowDialog<int>(this);
        if (result != 1)
            return;

        var kind = PivotFieldFilterPlanner.LabelKindFromIndex(kindBox.SelectedIndex);
        if (!PivotFieldFilterPlanner.TryCreateLabelFilter(
                target.SourceFieldIndex, kind, value1.Text, value2.Text, out var filter, out var error))
        {
            ShowEditIssue(error ?? PivotFieldFilterPlanner.LabelValueRequiredMessage);
            return;
        }

        ApplyPivotApplicationPlan(
            PivotApplication.PlanReplaceLabelFilter(
                new PivotApplicationTarget(_session.ActiveSheet, pivot),
                target.SourceFieldIndex,
                filter));
    }

    // ── Value filter (Top N / Greater Than / Between / …) ──────────────────────
    private async Task OpenPivotValueFilterDialogAsync(PivotTableModel pivot, PivotHeaderDropdownTargetModel target)
    {
        if (_isOpening || _isSaving)
            return;

        if (pivot.DataFields.Count == 0)
        {
            ShowEditIssue(UiText.Get("PivotLoc_AddValueFieldBeforeFilter"));
            return;
        }

        var existing = pivot.ValueFilters
            .FirstOrDefault(filter => PivotFilterOwnership.BelongsToSourceField(filter, target.SourceFieldIndex));

        var kindBox = new ComboBox();
        // WPF PivotValueFilterDialog lists UiText.Get(option.ResourceKey), not the planner's English fallback.
        foreach (var option in PivotFieldFilterPlanner.ValueFilterKinds)
            kindBox.Items.Add(UiText.Get(option.ResourceKey));
        // WPF PivotValueFilterDialog.LoadFilter: a new filter starts on the planner default kind with "0".
        kindBox.SelectedIndex = existing is null
            ? PivotFieldFilterPlanner.DefaultValueKindIndex
            : PivotFieldFilterPlanner.FindValueKindIndex(existing.Kind);
        ApplyPivotComboBoxChrome(kindBox);
        AutomationProperties.SetAutomationId(kindBox, "PivotValueFilterKindBox");
        AutomationProperties.SetName(kindBox, UiText.Get("PivotFieldFilter_ValueFilterKindAutomationName"));

        var dataFieldBox = new ComboBox();
        for (var index = 0; index < pivot.DataFields.Count; index++)
            dataFieldBox.Items.Add(pivot.DataFields[index].Name);
        dataFieldBox.SelectedIndex = PivotFieldFilterPlanner.InitialDataFieldIndex(existing, pivot.DataFields.Count);
        ApplyPivotComboBoxChrome(dataFieldBox);
        AutomationProperties.SetAutomationId(dataFieldBox, "PivotValueFilterDataFieldBox");
        AutomationProperties.SetName(dataFieldBox, UiText.Get("PivotValueFieldSettings_SummarizeByAutomationName"));

        var unitBox = new ComboBox();
        foreach (var key in new[] { "AutoFilter_Items", "AutoFilter_Percent", "PivotValueFieldSettings_SummarySum" })
            unitBox.Items.Add(UiText.Get(key));
        unitBox.SelectedIndex = (int)(existing?.TopBottomUnit ?? PivotTopBottomFilterUnit.Items);
        ApplyPivotComboBoxChrome(unitBox);
        AutomationProperties.SetAutomationId(unitBox, "PivotValueFilterUnitBox");

        var primary = new TextBox
        {
            Text = existing is null
                ? PivotFieldFilterPlanner.DefaultValueFilterPrimaryText
                : PivotFieldFilterPlanner.PrimaryInputText(existing),
        };
        ApplyPivotTextBoxChrome(primary);
        AutomationProperties.SetAutomationId(primary, "PivotValueFilterPrimaryBox");
        AutomationProperties.SetName(primary, UiText.Get("PivotFieldFilter_CountOrValueAutomationName"));
        var secondary = new TextBox
        {
            Text = PivotFieldFilterPlanner.SecondaryInputText(existing),
        };
        ApplyPivotTextBoxChrome(secondary);
        AutomationProperties.SetAutomationId(secondary, "PivotValueFilterSecondaryBox");
        AutomationProperties.SetName(secondary, UiText.Get("PivotFieldFilter_SecondValueAutomationName"));

        // Layout mirrors PivotValueFilterDialog.xaml: heading (10px below), then Operator, Value and
        // And rows with 8px row gaps; a value row (label and box) only shows when the kind reads it.
        // The Summarize-by (measure) row above Operator is shared with the WPF dialog, as in Excel.
        var form = CreatePivotFilterFormGrid();
        AddPivotFilterFormHeading(form, UiText.Get("PivotValueFilter_ShowItemsForWhichTheValue"));
        AddPivotFilterFormRow(form, UiText.Get("PivotFilter_SummarizeBy"), dataFieldBox, bottom: 8);
        AddPivotFilterFormRow(form, UiText.Get("PivotValueFilter_Operator"), kindBox, bottom: 8);
        var unitLabel = AddPivotFilterFormRow(form, UiText.Get("FormatCells_Type"), unitBox, bottom: 8);
        var primaryLabel = AddPivotFilterFormRow(form, UiText.Get("PivotValueFilter_Value"), primary);
        var secondaryLabel = AddPivotFilterFormRow(form, UiText.Get("PivotValueFilter_And"), secondary, top: 8);

        void SyncInputs()
        {
            var kind = PivotFieldFilterPlanner.ValueKindFromIndex(kindBox.SelectedIndex);
            unitBox.IsVisible = unitLabel.IsVisible = PivotFieldFilterPlanner.ValueKindIsTopBottom(kind);
            primary.IsVisible = PivotFieldFilterPlanner.ValueKindNeedsPrimaryInput(kind);
            primaryLabel.IsVisible = primary.IsVisible;
            secondary.IsVisible = PivotFieldFilterPlanner.ValueKindNeedsSecondValue(kind);
            secondaryLabel.IsVisible = secondary.IsVisible;
        }

        kindBox.SelectionChanged += (_, _) => SyncInputs();
        SyncInputs();

        var dialog = new Window
        {
            // WPF: 380x260 outer, NoResize, so the app-wide dialog sizing makes 260 the minimum and
            // lets the height follow the content.
            Title = UiText.Get("PivotValueFilter_ValueFilter"),
            Width = 380 - WpfNoResizeFrameWidth,
            MinWidth = 380 - WpfNoResizeFrameWidth,
            MaxWidth = 380 - WpfNoResizeFrameWidth,
            MinHeight = 260 - WpfNoResizeClientFrameHeight,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
        };
        AutomationProperties.SetAutomationId(dialog, "PivotValueFilterDialog");

        bool TryBuildFilter(out PivotValueFilterModel? filter, out string? error)
        {
            var kind = PivotFieldFilterPlanner.ValueKindFromIndex(kindBox.SelectedIndex);
            return PivotFieldFilterPlanner.ValueKindIsTopBottom(kind)
                ? PivotFieldFilterPlanner.TryCreateTopBottomFilter(target.SourceFieldIndex, dataFieldBox.SelectedIndex,
                    kind, (PivotTopBottomFilterUnit)Math.Max(0, unitBox.SelectedIndex), primary.Text,
                    System.Globalization.CultureInfo.CurrentCulture, out filter, out error)
                : PivotFieldFilterPlanner.TryCreateValueFilter(target.SourceFieldIndex, dataFieldBox.SelectedIndex,
                    kind, primary.Text, secondary.Text, out filter, out error);
        }

        var ok = new Button { Content = UiText.Get("Common_Ok"), IsDefault = true };
        ApplyPivotButtonChrome(ok, 74, isDefault: true);
        ok.Width = 74;
        AutomationProperties.SetAutomationId(ok, "PivotValueFilterOkButton");
        var cancel = new Button { Content = UiText.Get("Common_Cancel"), IsCancel = true };
        ApplyPivotButtonChrome(cancel, 74);
        cancel.Width = 74;
        AutomationProperties.SetAutomationId(cancel, "PivotValueFilterCancelButton");
        cancel.Click += (_, _) => dialog.Close(0);
        ok.Click += (_, _) =>
        {
            if (!TryBuildFilter(out _, out var error))
            {
                ShowEditIssue(error ?? PivotFieldFilterPlanner.NumericValueRequiredMessage);
                return;
            }

            dialog.Close(1);
        };

        // No Clear button (WPF and Excel's Value Filter dialog have none); see the label filter dialog.
        var content = CreatePivotFilterFormContent(form, ok, cancel);
        dialog.Content = content;
        ConfigurePivotDialogLifecycle(dialog, kindBox);

        var result = await dialog.ShowDialog<int>(this);
        if (result != 1)
            return;

        if (!TryBuildFilter(out var filter, out var error))
        {
            ShowEditIssue(error ?? PivotFieldFilterPlanner.NumericValueRequiredMessage);
            return;
        }

        ApplyPivotApplicationPlan(
            PivotApplication.PlanReplaceValueFilter(
                new PivotApplicationTarget(_session.ActiveSheet, pivot),
                target.SourceFieldIndex,
                filter));
    }

    // ── Shared command execution + member reading ─────────────────────────────
}
