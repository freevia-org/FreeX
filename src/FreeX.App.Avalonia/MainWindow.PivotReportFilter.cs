using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;

using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>
/// Excel's report filter (page field) dropdown for the Avalonia/macOS shell: a search box, one pick from
/// "(All)" and the items, or a checked list once "Select Multiple Items" is on. Shares state and the
/// resulting page field with the WPF <c>PivotReportFilterDialog</c> through <see cref="PivotReportFilterPlanner"/>.
/// </summary>
public sealed partial class MainWindow
{
    private async Task OpenPivotReportFilterAsync(PivotTableModel pivot, IReadOnlyList<string> headers, PivotHeaderDropdownTargetModel target)
    {
        if (_isOpening || _isSaving)
            return;

        var pageField = pivot.PageFields.FirstOrDefault(field => field.SourceFieldIndex == target.SourceFieldIndex);
        if (pageField is null)
            return;

        var pivotTarget = new PivotApplicationTarget(_session.ActiveSheet, pivot);
        var items = PivotApplication.ReadSourceItems(pivotTarget, target.SourceFieldIndex);
        var selection = PivotReportFilterPlanner.Capture(pageField, items);
        var loading = false;

        var searchBox = new TextBox();
        ApplyPivotTextBoxChrome(searchBox);
        AutomationProperties.SetAutomationId(searchBox, "PivotReportFilterSearchBox");
        AutomationProperties.SetName(searchBox, UiText.Get("PivotFieldFilter_Search"));
        var singleList = new ListBox { Height = 220 };
        AutomationProperties.SetAutomationId(singleList, "PivotReportFilterSingleList");
        var multiList = new ListBox { Height = 220 };
        AutomationProperties.SetAutomationId(multiList, "PivotReportFilterMultiList");
        var multipleBox = new CheckBox
        {
            Content = UiText.Get("PivotReportFilter_SelectMultipleItems"),
            IsChecked = selection.MultipleItems,
            Margin = new Thickness(0, 8, 0, 0),
        };
        ApplyPivotCheckBoxChrome(multipleBox);
        AutomationProperties.SetAutomationId(multipleBox, "PivotReportFilterMultipleBox");

        void Reload()
        {
            loading = true;
            singleList.IsVisible = !selection.MultipleItems;
            multiList.IsVisible = selection.MultipleItems;
            if (selection.MultipleItems)
            {
                var checkedSet = new HashSet<string>(selection.CheckedItems, StringComparer.OrdinalIgnoreCase);
                multiList.Items.Clear();
                foreach (var item in PivotReportFilterPlanner.VisibleItems(items, searchBox.Text))
                {
                    var box = new CheckBox { Content = item, IsChecked = checkedSet.Contains(item) };
                    ApplyPivotCheckBoxChrome(box);
                    box.IsCheckedChanged += (_, _) =>
                    {
                        if (loading)
                            return;
                        var next = selection.CheckedItems
                            .Where(existing => !string.Equals(existing, item, StringComparison.OrdinalIgnoreCase))
                            .ToList();
                        if (box.IsChecked == true)
                            next.Add(item);
                        selection = selection with { CheckedItems = next };
                    };
                    multiList.Items.Add(box);
                }
            }
            else
            {
                singleList.Items.Clear();
                foreach (var choice in PivotReportFilterPlanner.SingleChoices(items, searchBox.Text))
                {
                    var entry = new ListBoxItem
                    {
                        Content = choice == PivotReportFilterPlanner.AllItem ? UiText.Get("PivotReportFilter_All") : choice,
                        Tag = choice,
                    };
                    singleList.Items.Add(entry);
                    if ((selection.SingleItem is null && choice == PivotReportFilterPlanner.AllItem) ||
                        string.Equals(choice, selection.SingleItem, StringComparison.OrdinalIgnoreCase))
                    {
                        singleList.SelectedItem = entry;
                    }
                }
            }

            loading = false;
        }

        searchBox.TextChanged += (_, _) => Reload();
        singleList.SelectionChanged += (_, _) =>
        {
            if (!loading && singleList.SelectedItem is ListBoxItem { Tag: string pick })
                selection = selection with { SingleItem = pick == PivotReportFilterPlanner.AllItem ? null : pick };
        };
        multipleBox.IsCheckedChanged += (_, _) =>
        {
            selection = PivotReportFilterPlanner.WithMultipleItems(selection, multipleBox.IsChecked == true, items);
            Reload();
        };
        Reload();

        var dialog = new Window
        {
            Title = PivotFieldListPaneBuilder.FieldCaption(headers, target.SourceFieldIndex),
            Width = 280,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
        };
        AutomationProperties.SetAutomationId(dialog, "PivotReportFilterDialog");

        PivotFieldModel? result = null;
        var ok = new Button { Content = UiText.Get("Common_Ok"), IsDefault = true };
        ApplyPivotButtonChrome(ok, PivotDialogButtonMinWidth, isDefault: true);
        var cancel = new Button { Content = UiText.Get("Common_Cancel"), IsCancel = true };
        ApplyPivotButtonChrome(cancel, PivotDialogButtonMinWidth);
        cancel.Click += (_, _) => dialog.Close(false);
        ok.Click += (_, _) =>
        {
            if (!PivotReportFilterPlanner.TryApply(pageField, items, selection, out var updated, out _))
            {
                ShowEditIssue(UiText.Get("PivotReportFilter_SelectAtLeastOneItem"));
                return;
            }

            result = updated;
            dialog.Close(true);
        };

        var content = new StackPanel { Margin = new Thickness(12) };
        AddPivotDialogLabeledControl(content, UiText.Get("PivotFieldFilter_Search"), searchBox);
        content.Children.Add(singleList);
        content.Children.Add(multiList);
        content.Children.Add(multipleBox);
        content.Children.Add(CreatePivotDialogButtonRow(ok, cancel, new Thickness(0, 12, 0, 0)));
        dialog.Content = content;
        ConfigurePivotDialogLifecycle(dialog, searchBox);

        if (await dialog.ShowDialog<bool>(this) && result is not null)
        {
            ApplyPivotApplicationPlan(
                PivotApplication.PlanReportFilter(pivotTarget, result),
                UiText.Get("PivotLoc_FilterItemsMenu"));
        }
    }
}
