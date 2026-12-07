using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Model;

using AvaloniaHorizontalAlignment = Avalonia.Layout.HorizontalAlignment;

namespace FreeX.App.Avalonia;

/// <summary>
/// Windows-parity "Group Field" / "Ungroup" PivotTable dialogs for the Avalonia/macOS shell: the Group dialog
/// picks a layout field (rows/columns/filters), one or more group-by levels (Seconds .. Years, or Number range),
/// and — for a number range — the starting/ending/by inputs; Ungroup clears grouping off the chosen field.
/// All catalogs, the current-grouping capture, the start/end/by validation, the result <see cref="PivotFieldModel"/>
/// building, and the row/column/page layout rewrite come from the portable <see cref="PivotGroupFieldPlanner"/>
/// so the behavior is single-sourced with the WPF host and reusable on macOS. The rewritten layout round-trips
/// through the shared Pivot application session (the same command policy the desktop host's grouping
/// uses), carrying the existing calculated fields/items untouched. Reached from the Analyze ▸ Group Field /
/// Ungroup ribbon commands (<c>pivotAnalyze.groupField</c> / <c>pivotAnalyze.ungroup</c>).
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>
    /// Analyze ▸ Group Field. Like Excel's Group Selection: text items selected in the pivot are grouped
    /// straight away ("Group1", ...); otherwise the Grouping dialog opens for a date or number field.
    /// </summary>
    private void OpenPivotGroupField()
    {
        if (!TryBeginPivotOption(out var pivot))
            return;

        var target = new PivotApplicationTarget(_session.ActiveSheet, pivot!);
        if (PivotApplication.ResolveGroupSelection(target, _session.SelectedRange) is { IsGroupField: false, Items.Count: > 0 } selection)
        {
            var headers = PivotApplication.ReadSourceHeaders(target);
            ApplyPivotApplicationPlan(
                PivotApplication.PlanGroupItems(target, selection, ungroup: false),
                UiText.Format("PivotGroup_Grouped", PivotFieldListPaneBuilder.FieldCaption(headers, selection.SourceFieldIndex)));
            return;
        }

        RunGuarded(() => OpenPivotGroupFieldDialogAsync(pivot!));
    }

    /// <summary>
    /// Analyze ▸ Ungroup — clears grouping off the active pivot's first grouped field (falling back to the
    /// first layout field), without a dialog, matching the desktop host's direct-action Ungroup button.
    /// </summary>
    private void UngroupPivotField()
    {
        if (!TryBeginPivotOption(out var pivot))
            return;

        // Selected manual groups ("Group1") are dissolved, as in Excel.
        var target = new PivotApplicationTarget(_session.ActiveSheet, pivot!);
        if (PivotApplication.ResolveGroupSelection(target, _session.SelectedRange) is { IsGroupField: true } groups)
        {
            ApplyPivotApplicationPlan(
                PivotApplication.PlanGroupItems(target, groups, ungroup: true),
                UiText.Format("PivotGroup_Ungrouped", string.Join(", ", groups.Items)));
            return;
        }

        var field = FirstGroupedOrLayoutField(pivot!);
        if (field is null)
        {
            ShowEditIssue(UiText.Get("PivotGroup_NoField"));
            return;
        }

        var headers = PivotApplication.ReadSourceHeaders(
            new PivotApplicationTarget(_session.ActiveSheet, pivot!));
        var caption = PivotFieldListPaneBuilder.FieldCaption(headers, field.SourceFieldIndex);
        ApplyPivotGrouping(
            pivot!,
            new PivotGroupLevelsSubmission(caption, field.SourceFieldIndex, [], null, null, null),
            UiText.Format("PivotGroup_Ungrouped", caption));
    }

    private async Task OpenPivotGroupFieldDialogAsync(PivotTableModel pivot)
    {
        if (_isOpening || _isSaving)
            return;

        var headers = PivotApplication.ReadSourceHeaders(
            new PivotApplicationTarget(_session.ActiveSheet, pivot));
        var layoutFields = LayoutFieldOptions(pivot, headers);
        if (layoutFields.Count == 0)
        {
            ShowEditIssue(UiText.Get("PivotGroup_NoField"));
            return;
        }

        var fieldBox = new ComboBox { HorizontalAlignment = AvaloniaHorizontalAlignment.Stretch };
        foreach (var option in layoutFields)
            fieldBox.Items.Add(option.Caption);
        fieldBox.SelectedIndex = 0;
        ApplyPivotComboBoxChrome(fieldBox);
        AutomationProperties.SetAutomationId(fieldBox, "PivotGroupFieldBox");
        AutomationProperties.SetName(fieldBox, UiText.Get("PivotGroup_FieldLabel"));

        // Excel's Grouping dialog: a multi-select "By" list (Seconds .. Years, plus Number range).
        var groupingBox = new ListBox
        {
            SelectionMode = SelectionMode.Multiple | SelectionMode.Toggle,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Stretch,
            MaxHeight = 170,
        };
        foreach (var level in PivotGroupFieldPlanner.GroupLevels)
            groupingBox.Items.Add(UiText.Get(level.ResourceKey));
        AutomationProperties.SetAutomationId(groupingBox, "PivotGroupByBox");
        AutomationProperties.SetName(groupingBox, UiText.Get("PivotGroup_GroupByLabel"));

        var startBox = new TextBox();
        ApplyPivotTextBoxChrome(startBox);
        AutomationProperties.SetAutomationId(startBox, "PivotGroupStartBox");
        AutomationProperties.SetName(startBox, UiText.Get("PivotGroup_StartingAtLabel"));
        var endBox = new TextBox();
        ApplyPivotTextBoxChrome(endBox);
        AutomationProperties.SetAutomationId(endBox, "PivotGroupEndBox");
        AutomationProperties.SetName(endBox, UiText.Get("PivotGroup_EndingAtLabel"));
        var intervalBox = new TextBox();
        ApplyPivotTextBoxChrome(intervalBox);
        AutomationProperties.SetAutomationId(intervalBox, "PivotGroupByValueBox");
        AutomationProperties.SetName(intervalBox, UiText.Get("PivotGroup_ByLabel"));

        // WPF keeps the Range group on screen for every group-by mode; only a number range reads it,
        // so the group is disabled (not removed) for the date modes.
        var rangePanel = new StackPanel();
        AddPivotDialogLabeledControl(rangePanel, UiText.Get("PivotFieldGrouping_StartingAtLabel"), startBox);
        AddPivotDialogLabeledControl(rangePanel, UiText.Get("PivotFieldGrouping_EndingAtLabel"), endBox);
        AddPivotDialogLabeledControl(rangePanel, UiText.Get("PivotFieldGrouping_ByLabel"), intervalBox);

        // WPF PivotFieldGroupingDialog: an unchecked box under the Range group that submits the selected
        // field as ungrouped whatever the group-by and range inputs hold. WPF leaves every other input
        // enabled while it is checked, so no enable/disable wiring hangs off it.
        var ungroupBox = new CheckBox
        {
            Content = StripDisplayMnemonic(UiText.Get("PivotFieldGrouping_UngroupSelectedField")),
            IsChecked = false,
            MinHeight = 20,
            MaxHeight = 20,
        };
        ApplyPivotCheckBoxChrome(ungroupBox);
        AutomationProperties.SetAutomationId(ungroupBox, "PivotGroupUngroupBox");
        AutomationProperties.SetName(
            ungroupBox,
            StripDisplayMnemonic(UiText.Get("PivotFieldGrouping_UngroupSelectedField")));

        void LoadFromField(PivotGroupFieldOption option)
        {
            var current = PivotGroupFieldPlanner.FindLayoutField(pivot, option.SourceFieldIndex);
            var levels = PivotApplication.ReadGroupLevels(
                new PivotApplicationTarget(_session.ActiveSheet, pivot), option.SourceFieldIndex);
            groupingBox.SelectedItems!.Clear();
            for (var index = 0; index < PivotGroupFieldPlanner.GroupLevels.Count; index++)
            {
                if (levels.Contains(PivotGroupFieldPlanner.GroupLevels[index].Value))
                    groupingBox.SelectedItems.Add(groupingBox.Items[index]);
            }
            startBox.Text = PivotGroupFieldPlanner.FormatBound(current?.GroupStart);
            endBox.Text = PivotGroupFieldPlanner.FormatBound(current?.GroupEnd);
            intervalBox.Text = PivotGroupFieldPlanner.FormatBound(current?.GroupInterval);
        }

        IReadOnlyList<PivotFieldGrouping> SelectedLevels() =>
            Enumerable.Range(0, PivotGroupFieldPlanner.GroupLevels.Count)
                .Where(index => groupingBox.SelectedItems?.Contains(groupingBox.Items[index]) == true)
                .Select(index => PivotGroupFieldPlanner.GroupLevels[index].Value)
                .ToList();

        fieldBox.SelectionChanged += (_, _) =>
        {
            if (fieldBox.SelectedIndex >= 0 && fieldBox.SelectedIndex < layoutFields.Count)
                LoadFromField(layoutFields[fieldBox.SelectedIndex]);
        };
        LoadFromField(layoutFields[0]);

        var dialog = new Window
        {
            // WPF PivotFieldGroupingDialog: 420x430 outer, NoResize, so the app-wide dialog sizing makes
            // 430 the minimum and lets the height follow the content.
            Title = UiText.Get("PivotFieldGrouping_GroupPivotField"),
            Width = 420 - WpfNoResizeFrameWidth,
            MinWidth = 420 - WpfNoResizeFrameWidth,
            MaxWidth = 420 - WpfNoResizeFrameWidth,
            MinHeight = 430 - WpfNoResizeClientFrameHeight,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
        };
        AutomationProperties.SetAutomationId(dialog, "PivotGroupFieldDialog");

        var ok = new Button { Content = UiText.Get("Common_Ok"), IsDefault = true };
        ApplyPivotButtonChrome(ok, PivotDialogButtonMinWidth, isDefault: true);
        AutomationProperties.SetAutomationId(ok, "PivotGroupFieldOkButton");
        var cancel = new Button { Content = UiText.Get("Common_Cancel"), IsCancel = true };
        ApplyPivotButtonChrome(cancel, PivotDialogButtonMinWidth);
        AutomationProperties.SetAutomationId(cancel, "PivotGroupFieldCancelButton");
        cancel.Click += (_, _) => dialog.Close(false);
        ok.Click += (_, _) =>
        {
            if (!PivotGroupFieldPlanner.TryCreateLevelsSubmission(
                    string.Empty, 0, SelectedLevels(), ungroupBox.IsChecked == true,
                    startBox.Text, endBox.Text, intervalBox.Text, out _, out var error))
            {
                Control target = error switch
                {
                    PivotGroupFieldPlanner.InvalidEndMessage => endBox,
                    PivotGroupFieldPlanner.InvalidIntervalMessage => intervalBox,
                    PivotGroupFieldPlanner.InvalidLevelsMessage => groupingBox,
                    _ => startBox,
                };
                ShowEditIssue(LocalizeGroupingError(error), target);
                return;
            }

            dialog.Close(true);
        };

        // Layout mirrors PivotFieldGroupingDialog: a 16px root margin and three group boxes (Selection,
        // Group by, Range), each 12px above the next block with content inset 10,8,10,10 and labels
        // above their controls, the ungroup check box with a 16px bottom margin, then the shared pivot
        // OK/Cancel row (a WPF check box is a 16px row where the compact Avalonia one is 20px, so that
        // margin drops 4px).
        var selectionPanel = new StackPanel();
        AddPivotDialogLabeledControl(selectionPanel, UiText.Get("PivotFieldGrouping_FieldLabel"), fieldBox);
        var groupingPanel = new StackPanel();
        AddPivotDialogLabeledControl(groupingPanel, UiText.Get("PivotFieldGrouping_GroupByLabel"), groupingBox);

        var content = new StackPanel { Margin = new Thickness(16) };
        content.Children.Add(CreatePivotDialogGroupBox(UiText.Get("PivotFieldGrouping_SelectionGroup"), selectionPanel));
        content.Children.Add(CreatePivotDialogGroupBox(UiText.Get("PivotFieldGrouping_GroupByGroup"), groupingPanel));
        content.Children.Add(CreatePivotDialogGroupBox(UiText.Get("PivotFieldGrouping_RangeGroup"), rangePanel));
        ungroupBox.Margin = new Thickness(0, 0, 0, 12);
        content.Children.Add(ungroupBox);
        content.Children.Add(CreatePivotDialogButtonRow(ok, cancel));
        dialog.Content = content;
        ConfigurePivotDialogLifecycle(dialog, fieldBox);

        var confirmed = await dialog.ShowDialog<bool>(this);
        if (!confirmed)
            return;

        var selected = fieldBox.SelectedIndex >= 0 && fieldBox.SelectedIndex < layoutFields.Count
            ? layoutFields[fieldBox.SelectedIndex]
            : layoutFields[0];
        if (!PivotGroupFieldPlanner.TryCreateLevelsSubmission(
                selected.Caption,
                selected.SourceFieldIndex,
                SelectedLevels(),
                ungroupBox.IsChecked == true,
                startBox.Text,
                endBox.Text,
                intervalBox.Text,
                out var submission,
                out var lateError))
        {
            ShowEditIssue(LocalizeGroupingError(lateError));
            return;
        }

        var status = submission!.Ungroup
            ? UiText.Format("PivotGroup_Ungrouped", selected.Caption)
            : UiText.Format("PivotGroup_Grouped", selected.Caption);
        ApplyPivotGrouping(pivot, submission!, status);
    }

    private void ApplyPivotGrouping(PivotTableModel pivot, PivotGroupLevelsSubmission submission, string status)
    {
        ApplyPivotApplicationPlan(
            PivotApplication.PlanGroupLevels(new PivotApplicationTarget(_session.ActiveSheet, pivot), submission),
            status);
    }

    private static string LocalizeGroupingError(string? error) => error switch
    {
        PivotGroupFieldPlanner.InvalidEndMessage => UiText.Get("PivotFieldGrouping_EnterValidEndingValue"),
        PivotGroupFieldPlanner.InvalidIntervalMessage => UiText.Get("PivotFieldGrouping_EnterPositiveGroupingInterval"),
        PivotGroupFieldPlanner.InvalidLevelsMessage => UiText.Get("PivotFieldGrouping_SelectNumberRangeOrDateLevels"),
        _ => UiText.Get("PivotFieldGrouping_EnterValidStartingValue"),
    };

    // The row/column/page fields placed in the layout, captioned, in the order they appear (rows, columns,
    // then page/filter fields) — the candidates the Group dialog lets the user pick from.
    private static IReadOnlyList<PivotGroupFieldOption> LayoutFieldOptions(
        PivotTableModel pivot,
        IReadOnlyList<string> headers)
    {
        var options = new List<PivotGroupFieldOption>();
        var seen = new HashSet<int>();
        foreach (var field in pivot.RowFields.Concat(pivot.ColumnFields).Concat(pivot.PageFields))
        {
            // Extra level fields ("Years") and manual group fields ("Region2") are not grouped themselves.
            if (field.SourceFieldIndex >= headers.Count)
                continue;
            if (seen.Add(field.SourceFieldIndex))
            {
                options.Add(new PivotGroupFieldOption(
                    field.SourceFieldIndex,
                    PivotFieldListPaneBuilder.FieldCaption(headers, field.SourceFieldIndex)));
            }
        }

        return options;
    }

    private static PivotFieldModel? FirstGroupedOrLayoutField(PivotTableModel pivot)
    {
        var sourceCount = checked((int)pivot.SourceRange.ColCount);
        var layout = pivot.RowFields.Concat(pivot.ColumnFields).Concat(pivot.PageFields)
            .Where(field => field.SourceFieldIndex < sourceCount)
            .ToList();
        return layout.FirstOrDefault(field => field.Grouping != PivotFieldGrouping.None)
            ?? layout.FirstOrDefault();
    }

    private sealed record PivotGroupFieldOption(int SourceFieldIndex, string Caption);
}
