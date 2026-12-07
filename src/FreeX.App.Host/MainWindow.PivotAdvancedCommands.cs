using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public partial class MainWindow
{
    private void PivotGroupFieldBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetActivePivotTable(out var sheet, out var pivotTable))
            return;

        // Excel's Group Selection: selected text items are grouped straight away ("Group1", ...); a date or
        // number field opens the Grouping dialog instead.
        var target = new PivotApplicationTarget(sheet, pivotTable);
        if (PivotApplication.ResolveGroupSelection(target, SheetGrid.SelectedRange) is { IsGroupField: false, Items.Count: > 0 } selection)
        {
            ApplyPivotApplicationPlan(PivotApplication.PlanGroupItems(target, selection, ungroup: false), "Group Selection");
            return;
        }

        var headers = PivotApplication.ReadSourceHeaders(target);
        var sourceIndex = ResolveSelectedPivotSourceField(headers, pivotTable);
        if (sourceIndex is null)
            return;

        var currentField = PivotUiPlanner.FindExistingPivotField(pivotTable, sourceIndex.Value);
        var levels = PivotApplication.ReadGroupLevels(target, sourceIndex.Value);
        var dialog = new PivotFieldGroupingDialog(headers, currentField, levels) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        ApplyPivotGroupingResult(pivotTable, dialog.Result);
    }

    private void PivotUngroupFieldBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetActivePivotTable(out var sheet, out var pivotTable))
            return;

        // Selected manual groups ("Group1") are dissolved, as in Excel; otherwise the field is ungrouped.
        var target = new PivotApplicationTarget(sheet, pivotTable);
        if (PivotApplication.ResolveGroupSelection(target, SheetGrid.SelectedRange) is { IsGroupField: true } groups)
        {
            ApplyPivotApplicationPlan(PivotApplication.PlanGroupItems(target, groups, ungroup: true), "Ungroup");
            return;
        }

        var headers = PivotApplication.ReadSourceHeaders(target);
        var sourceIndex = ResolveSelectedPivotSourceField(headers, pivotTable);
        if (sourceIndex is null)
            return;

        ApplyPivotGroupingResult(
            pivotTable,
            new PivotGroupLevelsSubmission(
                PivotUiPlanner.FieldCaption(headers, sourceIndex.Value),
                sourceIndex.Value,
                [],
                null,
                null,
                null));
    }

    private void PivotCalculatedFieldBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetActivePivotTable(out var sheet, out var pivotTable))
            return;

        var headers = PivotApplication.ReadSourceHeaders(new PivotApplicationTarget(sheet, pivotTable));
        var dialog = new PivotCalculatedFieldDialog(fieldNames: headers, pivotTable: pivotTable) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.CreateCommitPlan() is not { } commit)
            return;

        if (!commit.Success)
        {
            ShowPivotAdvancedIssue(commit.Issue!.Message);
            return;
        }

        ApplyPivotAdvancedConfiguration(
            pivotTable,
            pivotTable.RowFields.ToList(),
            pivotTable.ColumnFields.ToList(),
            pivotTable.PageFields.ToList(),
            commit.CalculatedFields,
            pivotTable.CalculatedItems.ToList());
    }

    private void ShowPivotAdvancedIssue(string message) =>
        DialogMessageHelper.ShowWarning(this, message, "PivotTable Calculations");

    private void PivotCalculatedItemBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetActivePivotTable(out var sheet, out var pivotTable))
            return;

        var headers = PivotApplication.ReadSourceHeaders(new PivotApplicationTarget(sheet, pivotTable));
        var sourceIndex = ResolveSelectedPivotSourceField(headers, pivotTable) ?? 0;
        // The source items of every row/column field a calculated item can attach to, so the dialog can
        // offer them as formula references (the available-items list).
        var pivotTarget = new PivotApplicationTarget(sheet, pivotTable);
        var itemNamesBySourceFieldIndex = new Dictionary<int, IEnumerable<string>>();
        foreach (var layoutField in pivotTable.RowFields.Concat(pivotTable.ColumnFields))
        {
            if (!itemNamesBySourceFieldIndex.ContainsKey(layoutField.SourceFieldIndex))
            {
                itemNamesBySourceFieldIndex[layoutField.SourceFieldIndex] =
                    PivotApplication.ReadSourceItems(pivotTarget, layoutField.SourceFieldIndex);
            }
        }

        var dialog = new PivotCalculatedItemDialog(
            headers,
            sourceIndex,
            itemNamesBySourceFieldIndex: itemNamesBySourceFieldIndex,
            pivotTable: pivotTable) { Owner = this };
        if (dialog.OpenIssue is { } openIssue)
        {
            ShowPivotAdvancedIssue(openIssue.Message);
            return;
        }

        if (dialog.ShowDialog() != true || dialog.CreateCommitPlan() is not { } commit)
            return;

        if (!commit.Success)
        {
            ShowPivotAdvancedIssue(commit.Issue!.Message);
            return;
        }

        ApplyPivotAdvancedConfiguration(
            pivotTable,
            pivotTable.RowFields.ToList(),
            pivotTable.ColumnFields.ToList(),
            pivotTable.PageFields.ToList(),
            pivotTable.CalculatedFields.ToList(),
            commit.CalculatedItems);
    }

    private void ApplyPivotGroupingResult(PivotTableModel pivotTable, PivotGroupLevelsSubmission submission)
    {
        var sheet = _workbook.GetSheet(_currentSheetId);
        if (sheet is null)
            return;

        ApplyPivotApplicationPlan(
            PivotApplication.PlanGroupLevels(new PivotApplicationTarget(sheet, pivotTable), submission),
            submission.Ungroup ? "Ungroup" : "Group Field");
    }

    private void ApplyPivotAdvancedConfiguration(
        PivotTableModel pivotTable,
        IReadOnlyList<PivotFieldModel> rowFields,
        IReadOnlyList<PivotFieldModel> columnFields,
        IReadOnlyList<PivotFieldModel> pageFields,
        IReadOnlyList<PivotCalculatedFieldModel> calculatedFields,
        IReadOnlyList<PivotCalculatedItemModel> calculatedItems)
    {
        var sheet = _workbook.GetSheet(_currentSheetId);
        if (sheet is null ||
            !ApplyPivotApplicationPlan(
                PivotApplication.PlanCalculatedConfiguration(
                    new PivotApplicationTarget(sheet, pivotTable),
                    rowFields,
                    columnFields,
                    pageFields,
                    calculatedFields,
                    calculatedItems),
                "PivotTable Calculations"))
            return;

        _pendingPivotLayout = null;
    }

    private int? ResolveSelectedPivotSourceField(IReadOnlyList<string> headers, PivotTableModel pivotTable)
    {
        var selected = GetSelectedPivotFieldListItem();
        var sourceIndex = PivotUiPlanner.FindFieldSourceIndex(headers, pivotTable, selected ?? "");
        if (sourceIndex is not null)
            return sourceIndex;

        // Extra level fields ("Years") and manual group fields ("Region2") sit past the source columns.
        foreach (var field in pivotTable.RowFields.Concat(pivotTable.ColumnFields).Concat(pivotTable.PageFields))
        {
            if (field.SourceFieldIndex < headers.Count)
                return field.SourceFieldIndex;
        }

        return null;
    }
}
