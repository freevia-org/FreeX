using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class CrossWorkbookMergedRegionPasteTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PasteUsesSourceMergesAndUndoRemovesOnlyAddedMerges(bool tiled, bool transpose)
    {
        var sourceWorkbook = new Workbook("source");
        var source = sourceWorkbook.AddSheet("Source");
        var destinationWorkbook = new Workbook("destination");
        var collision = new Sheet(source.Id, "Collision");
        destinationWorkbook.InsertSheet(0, collision);
        var target = destinationWorkbook.AddSheet("Target");
        var a = new CellAddress(source.Id, 1, 1);
        var b = new CellAddress(source.Id, 1, 2);
        var sourceRange = new GridRange(a, b);
        source.SetCell(a, Cell.FromValue(new TextValue("a")));
        source.SetCell(b, Cell.FromValue(new TextValue("b")));
        source.AddMergedRegion(sourceRange);
        var start = new CellAddress(target.Id, 4, 4);
        var end = new CellAddress(target.Id, tiled || transpose ? 5u : 4u, tiled || !transpose ? 5u : 4u);
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            destinationWorkbook, target.Id, sourceRange,
            [(a, source.GetCell(a)!), (b, source.GetCell(b)!)], new GridRange(start, end),
            PasteCellsMode.All, new PasteSpecialOptions(Transpose: transpose),
            sourceSheetOverride: source, sourceWorkbookOverride: sourceWorkbook);
        source.RemoveMergedRegion(sourceRange);
        var ctx = new TestCommandContext(destinationWorkbook);

        command.Apply(ctx).Success.Should().BeTrue();
        target.MergedRegions.Should().Contain(new GridRange(start,
            new CellAddress(target.Id, transpose ? 5u : 4u, transpose ? 4u : 5u)));
        if (tiled)
        {
            var secondStart = new CellAddress(target.Id, transpose ? 4u : 5u, transpose ? 5u : 4u);
            var secondEnd = new CellAddress(target.Id, 5, 5);
            target.MergedRegions.Should().Contain(new GridRange(secondStart, secondEnd));
        }

        command.Revert(ctx);
        target.MergedRegions.Should().BeEmpty();
        collision.MergedRegions.Should().BeEmpty();
    }

    [Fact]
    public void SameWorkbookOverrideCapturesMergeGeometryBeforeSourceChanges()
    {
        var workbook = new Workbook("same");
        var sheet = workbook.AddSheet("Sheet");
        var a = new CellAddress(sheet.Id, 1, 1);
        var b = new CellAddress(sheet.Id, 1, 2);
        var range = new GridRange(a, b);
        sheet.SetCell(a, Cell.FromValue(new TextValue("a")));
        sheet.AddMergedRegion(range);
        var destination = new CellAddress(sheet.Id, 3, 1);
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, range, [(a, sheet.GetCell(a)!)],
            new GridRange(destination, destination), PasteCellsMode.All, default,
            sourceSheetOverride: sheet, sourceWorkbookOverride: workbook);
        sheet.RemoveMergedRegion(range);
        command.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.MergedRegions.Should().Contain(new GridRange(destination, new CellAddress(sheet.Id, 3, 2)));
    }
}
