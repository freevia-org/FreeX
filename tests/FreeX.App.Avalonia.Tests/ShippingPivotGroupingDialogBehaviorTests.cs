using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.PivotUI;
using FreeX.Core.IO;
using FreeX.Core.Model;
using static FreeX.App.Avalonia.Tests.ShippingPivotCalculatedDialogBehaviorTests;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ShippingPivotGroupingDialogBehaviorTests
{
    [Theory]
    [InlineData("PivotGroupStartBox", "PivotFieldGrouping_EnterValidStartingValue")]
    [InlineData("PivotGroupEndBox", "PivotFieldGrouping_EnterValidEndingValue")]
    [InlineData("PivotGroupByValueBox", "PivotFieldGrouping_EnterPositiveGroupingInterval")]
    [InlineData("PivotGroupByBox", "PivotFieldGrouping_SelectNumberRangeOrDateLevels")]
    public Task InvalidRange_KeepsTheOwnedEditorAndModel_FocusesTheMappedInput_AndCanBeCorrected(
        string invalidId, string messageKey) => Run(async fixture =>
    {
        PrepareNumericRow(fixture);
        var before = fixture.Capture();
        var dialog = await OpenAsync(fixture);
        SetNumericRange(dialog);
        Control invalid;
        if (invalidId == "PivotGroupByBox")
        {
            // Number range must stand alone; an empty selection intentionally ungroups.
            SetGroupingLevels(dialog, PivotFieldGrouping.Month, PivotFieldGrouping.NumberRange);
            invalid = Find<ListBox>(dialog, invalidId);
        }
        else
        {
            var invalidText = Find<TextBox>(dialog, invalidId);
            invalidText.Text = "not-a-number";
            invalid = invalidText;
        }
        // Move focus away from every invalid target before the owned warning takes it.
        Find<ComboBox>(dialog, "PivotGroupFieldBox").Focus().Should().BeTrue();
        Click(dialog, "PivotGroupFieldOkButton");
        await DrainAsync();

        dialog.IsVisible.Should().BeTrue();
        fixture.PendingOpener!.IsCompleted.Should().BeFalse();
        fixture.AssertUnchanged(before);
        var warning = dialog.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
        warning.Owner.Should().BeSameAs(dialog);
        warning.MessageIcon.Should().Be(UserMessageIcon.Warning);
        var texts = warning.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).ToArray();
        warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await DrainAsync();

        if (invalid is TextBox invalidTextBox)
        {
            dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(invalidTextBox);
            invalidTextBox.SelectionStart.Should().Be(0);
            invalidTextBox.Text.Should().Be("not-a-number");
            invalidTextBox.SelectionEnd.Should().Be(invalidTextBox.Text!.Length);
        }
        else
        {
            invalid.IsKeyboardFocusWithin.Should().BeTrue(
                "the invalid multi-select By list must regain keyboard focus after its owned warning");
        }
        texts.Should().Contain(UiText.Get(messageKey));
        fixture.AssertUnchanged(before);

        SetNumericRange(dialog);
        Click(dialog, "PivotGroupFieldOkButton");
        await fixture.AwaitClosedAsync();
        AssertGrouped(fixture.Pivot);
        fixture.Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        fixture.Session.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        fixture.AssertModel(before);
    });

    [Fact]
    public Task CancelAfterEditingTheGrouping_PreservesLayoutDataCalculationsAndHistory() => Run(async fixture =>
    {
        PrepareNumericRow(fixture);
        var before = fixture.Capture();
        var data = fixture.Pivot.DataFields.ToArray();
        var dialog = await OpenAsync(fixture);
        SetNumericRange(dialog);
        Find<CheckBox>(dialog, "PivotGroupUngroupBox").IsChecked = true;
        Click(dialog, "PivotGroupFieldCancelButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged(before);
        fixture.Pivot.DataFields.Should().Equal(data);
    });

    [Fact]
    public Task NumericGroupingAndUngroup_ConsumeTheShippingResults_WithHistoryAndXlsxReload() => Run(async fixture =>
    {
        PrepareNumericRow(fixture);
        var before = fixture.Capture();
        var data = fixture.Pivot.DataFields.ToArray();
        var dialog = await OpenAsync(fixture);
        SetNumericRange(dialog);
        Click(dialog, "PivotGroupFieldOkButton");
        await fixture.AwaitClosedAsync();
        AssertGrouped(fixture.Pivot);
        fixture.Pivot.DataFields.Should().Equal(data);
        fixture.Pivot.ColumnFields.Should().Equal(before.Columns);
        fixture.Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        fixture.Session.PeekUndoCommand()!.Label.Should().Be("Group PivotTable Field");
        AssertXlsxGrouping(fixture, grouped: true);

        fixture.Session.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        fixture.AssertModel(before);
        fixture.Session.RedoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        AssertGrouped(fixture.Pivot);

        var ungroup = await OpenAsync(fixture);
        ReadSelectedGroupingLevels(ungroup).Should().Equal(PivotFieldGrouping.NumberRange);
        Find<TextBox>(ungroup, "PivotGroupStartBox").Text.Should().Be("0");
        Find<TextBox>(ungroup, "PivotGroupEndBox").Text.Should().Be("40");
        Find<TextBox>(ungroup, "PivotGroupByValueBox").Text.Should().Be("10");
        Find<CheckBox>(ungroup, "PivotGroupUngroupBox").IsChecked = true;
        // WPF's Ungroup checkbox ignores numeric inputs without disabling their editors.
        foreach (var id in new[] { "PivotGroupStartBox", "PivotGroupEndBox", "PivotGroupByValueBox" })
        {
            var input = Find<TextBox>(ungroup, id);
            input.IsEffectivelyEnabled.Should().BeTrue();
            input.Text = "ignored while ungrouping";
        }
        Click(ungroup, "PivotGroupFieldOkButton");
        await fixture.AwaitClosedAsync();
        fixture.Pivot.RowFields.Single().Grouping.Should().Be(PivotFieldGrouping.None);
        fixture.Pivot.RowFields.Single().GroupStart.Should().BeNull();
        fixture.Pivot.RowFields.Single().GroupEnd.Should().BeNull();
        fixture.Pivot.RowFields.Single().GroupInterval.Should().BeNull();
        fixture.Pivot.DataFields.Should().Equal(data);
        fixture.Session.UndoStackDepth.Should().Be(before.UndoDepth + 2);
        AssertXlsxGrouping(fixture, grouped: false);
        fixture.Session.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        AssertGrouped(fixture.Pivot);
    });

    private static Task<Window> OpenAsync(Fixture fixture) =>
        fixture.OpenNamedAsync("OpenPivotGroupFieldDialogAsync", "PivotGroupFieldDialog");

    private static void PrepareNumericRow(Fixture fixture)
    {
        // The normal fixture's Amount source has real numeric values 10 and 30. Select
        // that source as a row field; keep Product columns and the existing sum measure.
        fixture.Pivot.RowFields.Clear();
        fixture.Pivot.RowFields.Add(new PivotFieldModel(2));
    }

    private static void SetNumericRange(Window dialog)
    {
        SetGroupingLevels(dialog, PivotFieldGrouping.NumberRange);
        Find<TextBox>(dialog, "PivotGroupStartBox").Text = "0";
        Find<TextBox>(dialog, "PivotGroupEndBox").Text = "40";
        Find<TextBox>(dialog, "PivotGroupByValueBox").Text = "10";
    }

    private static void SetGroupingLevels(Window dialog, params PivotFieldGrouping[] levels)
    {
        var groupingList = Find<ListBox>(dialog, "PivotGroupByBox");
        groupingList.SelectedItems!.Clear();
        foreach (var level in levels)
        {
            var index = Enumerable.Range(0, PivotGroupFieldPlanner.GroupLevels.Count)
                .Single(index => PivotGroupFieldPlanner.GroupLevels[index].Value == level);
            groupingList.SelectedItems.Add(groupingList.Items[index]);
        }
        ReadSelectedGroupingLevels(dialog).Should().Equal(
            PivotGroupFieldPlanner.GroupLevels.Select(option => option.Value).Where(levels.Contains));
    }

    private static PivotFieldGrouping[] ReadSelectedGroupingLevels(Window dialog)
    {
        var groupingList = Find<ListBox>(dialog, "PivotGroupByBox");
        return Enumerable.Range(0, PivotGroupFieldPlanner.GroupLevels.Count)
            .Where(index => groupingList.SelectedItems?.Contains(groupingList.Items[index]) == true)
            .Select(index => PivotGroupFieldPlanner.GroupLevels[index].Value)
            .ToArray();
    }

    private static void AssertGrouped(PivotTableModel pivot)
    {
        var field = pivot.RowFields.Should().ContainSingle().Which;
        field.SourceFieldIndex.Should().Be(2);
        field.Grouping.Should().Be(PivotFieldGrouping.NumberRange);
        field.GroupStart.Should().Be(0);
        field.GroupEnd.Should().Be(40);
        field.GroupInterval.Should().Be(10);
    }

    private static void AssertXlsxGrouping(Fixture fixture, bool grouped)
    {
        using var output = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(fixture.Session.Workbook, output);
        output.Position = 0;
        var restored = adapter.Load(output).Sheets.Single(sheet => sheet.Name == fixture.Sheet.Name)
            .PivotTables.Single(pivot => pivot.Name == fixture.Pivot.Name);
        if (grouped)
            AssertGrouped(restored);
        else
            restored.RowFields.Single().Grouping.Should().Be(PivotFieldGrouping.None);
    }
}
