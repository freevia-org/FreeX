using FluentAssertions;
using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PivotUI;

public sealed class PivotValueFieldTargetTests
{
    [Fact]
    public void Settings_resolve_the_selected_summary_and_do_not_pick_an_unrelated_value_field()
    {
        var pivot = new PivotTableModel();
        pivot.DataFields.Add(new PivotDataFieldModel(0, "Sum of Amount", "sum"));
        pivot.DataFields.Add(new PivotDataFieldModel(0, "Average of Amount", "average"));
        var value = new PivotHeaderDropdownTargetModel("Pivot", "Amount", 0, PivotHeaderArea.Value, false, 1);
        PivotValueFieldPlanner.ResolveSettingsFieldIndex(pivot, value).Should().Be(1);
        PivotValueFieldPlanner.ResolveSettingsFieldIndex(pivot, value with { DataFieldIndex = 5 }).Should().BeNull();
        PivotValueFieldPlanner.ResolveSettingsFieldIndex(pivot, value with { SourceFieldIndex = 2 }).Should().BeNull();

        var row = value with { Area = PivotHeaderArea.Row, DataFieldIndex = null };
        PivotValueFieldPlanner.ResolveSettingsFieldIndex(pivot, row).Should().BeNull();
        PivotValueFieldPlanner.ResolveSettingsFieldIndex(pivot, row with { FieldCaption = "Average of Amount" }).Should().Be(1);
        pivot.DataFields.RemoveAt(1);
        PivotValueFieldPlanner.ResolveSettingsFieldIndex(pivot, row).Should().Be(0);
    }
}
