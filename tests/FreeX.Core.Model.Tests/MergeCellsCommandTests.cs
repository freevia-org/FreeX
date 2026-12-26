using FreeX.Core.Commands;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Model.Tests;

public class MergeCellsCommandTests
{
    private static (Workbook wb, Sheet sheet, ICommandContext ctx) Setup()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        return (wb, sheet, new TestCommandContext(wb));
    }

    [Fact]
    public void Merge_AddsRegionToSheet()
    {
        var (_, sheet, ctx) = Setup();
        var range = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 2, 3));

        new MergeCellsCommand(sheet.Id, range).Apply(ctx);

        sheet.MergedRegions.Should().ContainSingle().Which.Should().Be(range);
    }

    [Fact]
    public void Merge_ClearsNonTopLeftCells()
    {
        var (_, sheet, ctx) = Setup();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b1 = new CellAddress(sheet.Id, 1, 2);
        sheet.SetCell(a1, new NumberValue(99));
        sheet.SetCell(b1, new NumberValue(42));

        var range = new GridRange(a1, b1);
        new MergeCellsCommand(sheet.Id, range).Apply(ctx);

        sheet.GetCell(a1)!.Value.Should().Be(new NumberValue(99));
        sheet.GetCell(b1).Should().BeNull();
    }

    [Fact]
    public void Merge_RejectsOverlappingRegion()
    {
        var (_, sheet, ctx) = Setup();
        var r1 = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 3, 3));
        var r2 = new GridRange(
            new CellAddress(sheet.Id, 2, 2),
            new CellAddress(sheet.Id, 4, 4));

        new MergeCellsCommand(sheet.Id, r1).Apply(ctx);
        var outcome = new MergeCellsCommand(sheet.Id, r2).Apply(ctx);

        outcome.Success.Should().BeFalse();
        sheet.MergedRegions.Should().HaveCount(1);
    }

    [Fact]
    public void MergeRevert_RemovesRegionAndRestoresCells()
    {
        var (_, sheet, ctx) = Setup();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b1 = new CellAddress(sheet.Id, 1, 2);
        sheet.SetCell(a1, new NumberValue(99));
        sheet.SetCell(b1, new NumberValue(42));

        var range = new GridRange(a1, b1);
        var cmd = new MergeCellsCommand(sheet.Id, range);
        cmd.Apply(ctx);
        cmd.Revert(ctx);

        sheet.MergedRegions.Should().BeEmpty();
        sheet.GetCell(b1)!.Value.Should().Be(new NumberValue(42));
    }

    [Fact]
    public void Merge_IsRefusedOnProtectedSheetEvenWithFormatCellsPermission()
    {
        var (_, sheet, ctx) = Setup();
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.FormatCells);
        var range = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 2, 2));

        var outcome = new MergeCellsCommand(sheet.Id, range).Apply(ctx);

        // Measured against Excel: Merge cells is disabled on any protected sheet.
        outcome.Success.Should().BeFalse();
        sheet.MergedRegions.Should().BeEmpty();
    }

    [Fact]
    public void Unmerge_RemovesExistingRegion()
    {
        var (_, sheet, ctx) = Setup();
        var range = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 2, 2));

        sheet.AddMergedRegion(range);
        new UnmergeCellsCommand(sheet.Id, range).Apply(ctx);

        sheet.MergedRegions.Should().BeEmpty();
    }

    [Fact]
    public void UnmergeRevert_RestoresRegion()
    {
        var (_, sheet, ctx) = Setup();
        var range = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 2, 2));
        sheet.AddMergedRegion(range);

        var cmd = new UnmergeCellsCommand(sheet.Id, range);
        cmd.Apply(ctx);
        cmd.Revert(ctx);

        sheet.MergedRegions.Should().ContainSingle().Which.Should().Be(range);
    }

    [Fact]
    public void Unmerge_RejectsProtectedSheetWithoutFormatCellsPermission()
    {
        var (_, sheet, ctx) = Setup();
        sheet.IsProtected = true;
        var range = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 2, 2));
        sheet.AddMergedRegion(range);

        var outcome = new UnmergeCellsCommand(sheet.Id, range).Apply(ctx);

        outcome.Success.Should().BeFalse();
        outcome.ErrorMessage.Should().Contain("protected");
        sheet.MergedRegions.Should().ContainSingle().Which.Should().Be(range);
    }

    [Fact]
    public void Unmerge_IsRefusedOnProtectedSheetEvenWithFormatCellsPermission()
    {
        var (_, sheet, ctx) = Setup();
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.FormatCells);
        var range = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 2, 2));
        sheet.AddMergedRegion(range);

        var outcome = new UnmergeCellsCommand(sheet.Id, range).Apply(ctx);

        outcome.Success.Should().BeFalse();
        sheet.MergedRegions.Should().ContainSingle();
    }

    [Fact]
    public void UnmergeRevert_DoesNotCreateRegionWhenApplyDidNothing()
    {
        var (_, sheet, ctx) = Setup();
        var range = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 2, 2));

        var cmd = new UnmergeCellsCommand(sheet.Id, range);
        cmd.Apply(ctx);
        cmd.Revert(ctx);

        sheet.MergedRegions.Should().BeEmpty();
    }

    // R116: UnmergeCellsCommand.Apply must report IsNoOp when the target range was never actually
    // merged, so CommandBus (Success && !IsNoOp gate) skips pushing an undo entry -- matching the
    // NoOpWorkbookCommand convention CellMergePlanner already documents for this exact scenario
    // ("Unmerge Cells run over a plain, never-merged selection... matching Excel, which leaves the
    // workbook and undo history untouched rather than recording a phantom edit"). Before the fix,
    // Apply always returned CommandOutcome(true) with IsNoOp defaulting to false.
    [Fact]
    public void R116_Unmerge_ReportsIsNoOp_WhenRangeWasNeverMerged()
    {
        var (_, sheet, ctx) = Setup();
        var range = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 2, 2));

        var outcome = new UnmergeCellsCommand(sheet.Id, range).Apply(ctx);

        outcome.Success.Should().BeTrue();
        outcome.IsNoOp.Should().BeTrue();
        sheet.MergedRegions.Should().BeEmpty();
    }

    // Sibling/no-regression: when the range WAS actually merged, Apply must still report a real
    // (non-no-op) success so the removal is correctly recorded on the undo stack.
    [Fact]
    public void R116_Unmerge_DoesNotReportIsNoOp_WhenRangeWasActuallyMerged()
    {
        var (_, sheet, ctx) = Setup();
        var range = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 2, 2));
        sheet.AddMergedRegion(range);

        var outcome = new UnmergeCellsCommand(sheet.Id, range).Apply(ctx);

        outcome.Success.Should().BeTrue();
        outcome.IsNoOp.Should().BeFalse();
        sheet.MergedRegions.Should().BeEmpty();
    }

    [Fact]
    public void Merge_DiscardsCoveredNotesAndThreadsWithoutCreatingAnchorAnnotations()
    {
        var (_, sheet, ctx) = Setup();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b1 = new CellAddress(sheet.Id, 1, 2);
        var c1 = new CellAddress(sheet.Id, 1, 3);
        sheet.Comments[b1] = "covered note";
        sheet.CommentAuthors[b1] = "Author";
        sheet.ShownComments.Add(b1);
        sheet.ThreadedComments[c1] = new ThreadedComment("covered thread", "Author");

        var range = new GridRange(a1, c1);
        var cmd = new MergeCellsCommand(sheet.Id, range);
        cmd.Apply(ctx).Success.Should().BeTrue();

        sheet.Comments.Should().BeEmpty();
        sheet.CommentAuthors.Should().BeEmpty();
        sheet.ShownComments.Should().BeEmpty();
        sheet.ThreadedComments.Should().BeEmpty();
        new UnmergeCellsCommand(sheet.Id, range).Apply(ctx);
        sheet.Comments.Should().BeEmpty();
        sheet.ThreadedComments.Should().BeEmpty();

        cmd.Revert(ctx);
        sheet.Comments.Should().ContainKey(b1).WhoseValue.Should().Be("covered note");
        sheet.CommentAuthors.Should().ContainKey(b1).WhoseValue.Should().Be("Author");
        sheet.ShownComments.Should().Contain(b1);
        sheet.ThreadedComments.Should().ContainKey(c1).WhoseValue.Text.Should().Be("covered thread");
        sheet.Comments.Should().NotContainKey(a1);
        sheet.ThreadedComments.Should().NotContainKey(a1);
    }

    [Fact]
    public void Merge_PreservesOnlyAnchorAnnotations_AndUndoRestoresCoveredAnnotations()
    {
        var (_, sheet, ctx) = Setup();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b1 = new CellAddress(sheet.Id, 1, 2);
        sheet.Comments[a1] = "anchor note";
        sheet.CommentAuthors[a1] = "Anchor";
        sheet.ShownComments.Add(a1);
        sheet.Comments[b1] = "covered note";
        sheet.CommentAuthors[b1] = "Covered";
        sheet.ShownComments.Add(b1);
        sheet.ThreadedComments[a1] = new ThreadedComment("anchor thread", "Anchor");
        sheet.ThreadedComments[b1] = new ThreadedComment("covered thread", "Covered");

        var cmd = new MergeCellsCommand(sheet.Id, new GridRange(a1, b1));
        cmd.Apply(ctx).Success.Should().BeTrue();
        sheet.Comments.Should().ContainSingle().Which.Value.Should().Be("anchor note");
        sheet.CommentAuthors.Should().ContainSingle().Which.Value.Should().Be("Anchor");
        sheet.ShownComments.Should().ContainSingle().Which.Should().Be(a1);
        sheet.ThreadedComments.Should().ContainSingle().Which.Value.Text.Should().Be("anchor thread");

        cmd.Revert(ctx);
        sheet.Comments[b1].Should().Be("covered note");
        sheet.CommentAuthors[b1].Should().Be("Covered");
        sheet.ShownComments.Should().Contain(b1);
        sheet.ThreadedComments[b1].Text.Should().Be("covered thread");
        sheet.Comments[a1].Should().Be("anchor note");
        sheet.ThreadedComments[a1].Text.Should().Be("anchor thread");
    }

}
