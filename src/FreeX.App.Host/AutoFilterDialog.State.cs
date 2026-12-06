using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FreeX.App.Presentation.Filtering;
using FreeX.Core.Commands;

namespace FreeX.App.Host;

public sealed partial class AutoFilterDialog
{
    private static IEnumerable<AutoFilterDialogItem> CreateDialogItems(AutoFilterMenuPlan menuPlan) =>
        AutoFilterMenuPlanner.CreateDialogItems(menuPlan);

    private void RefreshChecklistRows()
    {
        _items.Clear();
        foreach (var row in AutoFilterChecklistHierarchyPlanner.CreateRows(
                     _allItems,
                     _searchBox.Text,
                     _expandedChecklistGroups,
                     _collapsedChecklistGroups))
            _items.Add(row);

        UpdateSelectAllBoxState();
    }

    private void ReplaceAllItems(IEnumerable<AutoFilterDialogItem> items)
    {
        _allItems.Clear();
        _allItems.AddRange(items);
        RefreshChecklistRows();
    }

    private void UpdateCriteriaTextFromTypedControls()
    {
        if (_criteriaOperatorBox.SelectedItem is not AutoFilterCriteriaOption option)
            return;

        if (SelectedDatePresetCriteria() is { Length: > 0 } datePresetCriteria)
        {
            _criteriaBox.Text = datePresetCriteria;
            RefreshSpecialCriteriaPanels(option);
            return;
        }

        var firstCriteria = BuildPrimaryCriteriaText(option);
        var secondCriteria = _criteriaOperatorBox2.SelectedItem is AutoFilterCriteriaOption option2 &&
            (!option2.RequiresValue || !string.IsNullOrWhiteSpace(_criteriaValueBox2.Text))
                ? AutoFilterDialogCriteriaPlanner.BuildCriteriaText(option2, _criteriaValueBox2.Text)
                : string.Empty;
        _criteriaBox.Text = AutoFilterDialogCriteriaPlanner.BuildCompositeCriteriaText(
            firstCriteria,
            _criteriaConnectorBox.SelectedValue as string,
            secondCriteria);
        RefreshSpecialCriteriaPanels(option);
        if (_criteriaOperatorBox2.SelectedItem is AutoFilterCriteriaOption secondOption)
            _criteriaValueBox2.IsEnabled = secondOption.RequiresValue;
    }

    private string BuildPrimaryCriteriaText(AutoFilterCriteriaOption option)
    {
        if (AutoFilterDialogCriteriaPlanner.IsBetweenOption(option))
            return AutoFilterDialogCriteriaPlanner.BuildBetweenCriteriaText(option, _betweenMinBox.Text, _betweenMaxBox.Text);

        if (AutoFilterDialogCriteriaPlanner.IsTopBottomOption(option))
            return AutoFilterDialogCriteriaPlanner.BuildTopBottomCriteriaText(option, _topBottomCountBox.Text);

        return AutoFilterDialogCriteriaPlanner.BuildCriteriaText(option, _criteriaValueBox.Text);
    }

    private bool ValidateTypedCriteriaInputs()
    {
        if (_customFilterGroup.Visibility != Visibility.Visible)
            return true;

        if (_criteriaOperatorBox.SelectedItem is not AutoFilterCriteriaOption option)
            return true;

        if (SelectedDatePresetCriteria() is { Length: > 0 })
            return true;

        if (AutoFilterDialogCriteriaPlanner.IsBetweenOption(option))
        {
            if (string.IsNullOrWhiteSpace(_betweenMinBox.Text))
                return ShowInvalidCriteriaWarning(UiText.Get("AutoFilter_EnterFirstBetweenValue"), _betweenMinBox);

            if (string.IsNullOrWhiteSpace(_betweenMaxBox.Text))
                return ShowInvalidCriteriaWarning(UiText.Get("AutoFilter_EnterSecondBetweenValue"), _betweenMaxBox);

            return true;
        }

        if (AutoFilterDialogCriteriaPlanner.IsTopBottomOption(option))
        {
            if (!FilterInputParser.TryParseTopBottom(
                    AutoFilterDialogCriteriaPlanner.BuildTopBottomCriteriaText(option, _topBottomCountBox.Text),
                    out _,
                    out _,
                    out _,
                    out _))
                return ShowInvalidCriteriaWarning(UiText.Get("AutoFilter_EnterValidTopOrBottomCount"), _topBottomCountBox);

            return true;
        }

        if (option.RequiresValue && string.IsNullOrWhiteSpace(_criteriaValueBox.Text))
            return ShowInvalidCriteriaWarning(UiText.Get("AutoFilter_EnterFilterValue"), _criteriaValueBox);

        return true;
    }

    private string GetCommittedCriteriaText() =>
        _customFilterGroup.Visibility == Visibility.Visible
            ? _criteriaBox.Text
            : string.Empty;

    private bool ShowInvalidCriteriaWarning(string message, TextBox target)
    {
        DialogFocus.ShowWarningAndFocus(this, message, Title, target);
        return false;
    }

    private string SelectedDatePresetCriteria()
    {
        var preset = _datePresetBox.Visibility == Visibility.Visible
            ? _datePresetBox.SelectedValue as string
            : null;
        return string.IsNullOrWhiteSpace(preset) || preset == "Custom"
            ? string.Empty
            : AutoFilterDialogCriteriaPlanner.BuildDatePresetCriteriaText(preset, DateTime.Today);
    }

    private void RefreshSpecialCriteriaPanels(AutoFilterCriteriaOption option)
    {
        var isBetween = AutoFilterDialogCriteriaPlanner.IsBetweenOption(option);
        var isTopBottom = AutoFilterDialogCriteriaPlanner.IsTopBottomOption(option);
        _criteriaValueBox.IsEnabled = option.RequiresValue && !isBetween && !isTopBottom;
        _criteriaValueBox.Visibility = option.RequiresValue && !isBetween && !isTopBottom
            ? Visibility.Visible
            : Visibility.Collapsed;
        _betweenCriteriaPanel.Visibility = isBetween ? Visibility.Visible : Visibility.Collapsed;
        _topBottomCriteriaPanel.Visibility = isTopBottom ? Visibility.Visible : Visibility.Collapsed;
        _topBottomUnitText.Text = option.CriteriaPrefix.Contains("percent", StringComparison.OrdinalIgnoreCase)
            ? UiText.Get("AutoFilter_Percent")
            : UiText.Get("AutoFilter_Items");
    }
}
