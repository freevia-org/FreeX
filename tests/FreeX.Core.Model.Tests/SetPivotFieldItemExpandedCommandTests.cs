using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class SetPivotFieldItemExpandedCommandTests
{
    [Fact]
    public void ApplyAndUndo_ChangeOnlyRequestedItemExpansionAndPreserveHideDetails()
    {
        var (workbook, sheet, pivot, context) = CreatePivot();
        var original = pivot.RowFields[0].ItemStates!.ToList();

        var command = new SetPivotFieldItemExpandedCommand(
            sheet.Id, pivot.Name, sourceFieldIndex: 0, itemIndex: 1, expanded: false);

        var outcome = command.Apply(context);

        outcome.Success.Should().BeTrue();
        outcome.IsNoOp.Should().BeFalse();
        pivot.RowFields[0].ItemStates.Should().BeEquivalentTo(
            [
                new PivotFieldItemState(0, Expanded: true, HideDetails: true),
                new PivotFieldItemState(1, Expanded: false, HideDetails: false),
            ], options => options.WithStrictOrdering());

        command.Revert(context);

        pivot.RowFields[0].ItemStates.Should().BeEquivalentTo(original, options => options.WithStrictOrdering());
        sheet.GetCell(CellAddress.Parse("D4", sheet.Id))!.Value.Should().Be(new TextValue("East"));
        workbook.PivotCaches.Should().ContainSingle();
    }

    [Fact]
    public void Apply_AlreadyExpandedItemIsANoOpAndDoesNotMaterializeMetadata()
    {
        var (_, sheet, pivot, context) = CreatePivot();
        var command = new SetPivotFieldItemExpandedCommand(
            sheet.Id, pivot.Name, sourceFieldIndex: 0, itemIndex: 1, expanded: true);

        var outcome = command.Apply(context);

        outcome.Success.Should().BeTrue();
        outcome.IsNoOp.Should().BeTrue();
        pivot.RowFields[0].ItemStates.Should().ContainSingle(state => state.ItemIndex == 0);
    }

    [Fact]
    public void Apply_ProtectedSheetRequiresUsePivotTableReports()
    {
        var (_, sheet, pivot, context) = CreatePivot();
        sheet.IsProtected = true;

        var denied = new SetPivotFieldItemExpandedCommand(
            sheet.Id, pivot.Name, sourceFieldIndex: 0, itemIndex: 1, expanded: false);
        denied.Apply(context).Success.Should().BeFalse();
        pivot.RowFields[0].ItemStates.Should().Contain(state => state.ItemIndex == 1 && state.Expanded == true);

        sheet.ProtectionPermissions.Add(SheetProtectionPermission.UsePivotTableReports);
        var allowed = new SetPivotFieldItemExpandedCommand(
            sheet.Id, pivot.Name, sourceFieldIndex: 0, itemIndex: 1, expanded: false);

        allowed.Apply(context).Success.Should().BeTrue();
        pivot.RowFields[0].ItemStates.Should().Contain(state => state.ItemIndex == 1 && state.Expanded == false);
    }

    private static (Workbook Workbook, Sheet Sheet, PivotTableModel Pivot, TestCommandContext Context) CreatePivot()
    {
        var workbook = new Workbook("PivotItemExpansionCommand");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(CellAddress.Parse("A1", sheet.Id), new TextValue("Region"));
        sheet.SetCell(CellAddress.Parse("B1", sheet.Id), new TextValue("Amount"));
        sheet.SetCell(CellAddress.Parse("A2", sheet.Id), new TextValue("East"));
        sheet.SetCell(CellAddress.Parse("B2", sheet.Id), new NumberValue(10));
        sheet.SetCell(CellAddress.Parse("A3", sheet.Id), new TextValue("West"));
        sheet.SetCell(CellAddress.Parse("B3", sheet.Id), new NumberValue(20));

        var cache = new PivotCacheModel { CacheId = 1 };
        cache.Fields.Add(new PivotCacheFieldModel(
            "Region", ContainsString: true, SharedItems: ["East", "West"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse("B3", sheet.Id)),
            TargetRange = new GridRange(CellAddress.Parse("D3", sheet.Id), CellAddress.Parse("F8", sheet.Id)),
        };
        pivot.RowFields.Add(new PivotFieldModel(
            0,
            ItemStates:
            [
                new PivotFieldItemState(0, Expanded: true, HideDetails: true),
                new PivotFieldItemState(1, Expanded: true, HideDetails: false),
            ]));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);
        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        return (workbook, sheet, pivot, new TestCommandContext(workbook));
    }
}
