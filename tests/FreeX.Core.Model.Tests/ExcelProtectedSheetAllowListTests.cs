using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>Protected-sheet command semantics measured against real Excel (Worksheet.Protect via COM).</summary>
public class ExcelProtectedSheetAllowListTests
{
    private static (Workbook Wb, Sheet Sheet, ICommandContext Ctx) Setup(bool unlockAll, params SheetProtectionPermission[] allow)
    {
        var wb = new Workbook("t");
        var s = wb.AddSheet("Sheet1");
        wb.AddSheet("Other");
        var ctx = new TestCommandContext(wb);
        for (uint r = 1; r <= 6; r++)
            for (uint c = 1; c <= 3; c++)
                s.SetCell(new CellAddress(s.Id, r, c), new NumberValue(r * 10 + c));
        var area = unlockAll
            ? new GridRange(new CellAddress(s.Id, 1, 1), new CellAddress(s.Id, 12, 5))
            : new GridRange(new CellAddress(s.Id, 3, 2), new CellAddress(s.Id, 3, 2));
        new ApplyStyleCommand(s.Id, area, new StyleDiff(Locked: false)).Apply(ctx).Success.Should().BeTrue();
        new ProtectSheetCommand(s.Id, null, [SheetProtectionPermission.SelectLockedCells, SheetProtectionPermission.SelectUnlockedCells, .. allow]).Apply(ctx).Success.Should().BeTrue();
        return (wb, s, ctx);
    }

    private static GridRange R(Sheet s, uint r1, uint c1, uint r2, uint c2) =>
        new(new CellAddress(s.Id, r1, c1), new CellAddress(s.Id, r2, c2));

    [Fact]
    public void DeleteRows_WithPermission_StillRefusedWhenRowHoldsLockedCells()
    {
        var (_, s, ctx) = Setup(false, SheetProtectionPermission.DeleteRows);
        new DeleteRowsCommand(s.Id, 3).Apply(ctx).Success.Should().BeFalse();
    }

    [Fact]
    public void DeleteRows_WithPermission_AllowedWhenRowFullyUnlocked()
    {
        var (_, s, ctx) = Setup(true, SheetProtectionPermission.DeleteRows);
        s.RowStyles[3] = s.GetEffectiveStyleId(3, 1);
        new DeleteRowsCommand(s.Id, 3).Apply(ctx).Success.Should().BeTrue();
    }

    [Fact]
    public void DeleteColumns_WithPermission_StillRefusedWhenColumnHoldsLockedCells()
    {
        var (_, s, ctx) = Setup(false, SheetProtectionPermission.DeleteColumns);
        new DeleteColumnsCommand(s.Id, 2).Apply(ctx).Success.Should().BeFalse();
    }

    [Fact]
    public void DeleteColumns_WithPermission_AllowedWhenColumnFullyUnlocked()
    {
        var (_, s, ctx) = Setup(true, SheetProtectionPermission.DeleteColumns);
        s.ColumnStyles[2] = s.GetEffectiveStyleId(1, 2);
        new DeleteColumnsCommand(s.Id, 2).Apply(ctx).Success.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeleteAxis_WithPermission_RejectsUnlockingOnlyTheUsedArea(bool rows)
    {
        var (_, s, ctx) = Setup(true, SheetProtectionPermission.DeleteRows, SheetProtectionPermission.DeleteColumns);
        IWorkbookCommand command = rows
            ? new DeleteRowsCommand(s.Id, 3)
            : new DeleteColumnsCommand(s.Id, 2);
        command.Apply(ctx).Success.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeleteAxis_WithUnlockedDefault_RejectsAnExplicitLockedCellOutsideUsedArea(bool rows)
    {
        var (_, s, ctx) = Setup(true, SheetProtectionPermission.DeleteRows, SheetProtectionPermission.DeleteColumns);
        if (rows)
        {
            s.RowStyles[3] = s.GetEffectiveStyleId(3, 1);
            s.SetStyleOnly(3, CellAddress.MaxCol, StyleId.Default);
        }
        else
        {
            s.ColumnStyles[2] = s.GetEffectiveStyleId(1, 2);
            s.SetStyleOnly(CellAddress.MaxRow, 2, StyleId.Default);
        }
        IWorkbookCommand command = rows
            ? new DeleteRowsCommand(s.Id, 3)
            : new DeleteColumnsCommand(s.Id, 2);
        command.Apply(ctx).Success.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WholeAxisUnlock_CoversEmptyCellsAndCanBeUndone(bool rows)
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("x"));
        var range = rows
            ? R(sheet, 3, 1, 3, CellAddress.MaxCol)
            : R(sheet, 1, 2, CellAddress.MaxRow, 2);
        var command = new ApplyStyleCommand(sheet.Id, range, new StyleDiff(Locked: false));
        command.Apply(ctx).Success.Should().BeTrue();
        var farCell = rows
            ? new CellAddress(sheet.Id, 3, CellAddress.MaxCol)
            : new CellAddress(sheet.Id, CellAddress.MaxRow, 2);
        workbook.GetStyle(sheet.GetEffectiveStyleId(farCell.Row, farCell.Col)).Locked.Should().BeFalse();
        command.Revert(ctx);
        workbook.GetStyle(sheet.GetEffectiveStyleId(farCell.Row, farCell.Col)).Locked.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeleteAxis_AfterWholeAxisUnlock_IsAllowed(bool rows)
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("x"));
        var range = rows
            ? R(sheet, 3, 1, 3, CellAddress.MaxCol)
            : R(sheet, 1, 2, CellAddress.MaxRow, 2);
        new ApplyStyleCommand(sheet.Id, range, new StyleDiff(Locked: false)).Apply(ctx).Success.Should().BeTrue();
        new ProtectSheetCommand(sheet.Id, null, [SheetProtectionPermission.DeleteRows, SheetProtectionPermission.DeleteColumns])
            .Apply(ctx).Success.Should().BeTrue();
        IWorkbookCommand command = rows
            ? new DeleteRowsCommand(sheet.Id, 3)
            : new DeleteColumnsCommand(sheet.Id, 2);
        command.Apply(ctx).Success.Should().BeTrue();
    }

    [Fact]
    public void InsertHyperlink_WithPermission_OnlyIntoUnlockedCells()
    {
        var (_, s, ctx) = Setup(false, SheetProtectionPermission.InsertHyperlinks);
        new SetHyperlinkCommand(s.Id, new CellAddress(s.Id, 2, 1), "http://example.com", "x").Apply(ctx).Success.Should().BeFalse();
        new SetHyperlinkCommand(s.Id, new CellAddress(s.Id, 3, 2), "http://example.com", "x").Apply(ctx).Success.Should().BeTrue();
    }

    [Fact]
    public void MergeAndUnmerge_AreRefusedOnProtectedSheetEvenWithFormatCells()
    {
        var (_, s, ctx) = Setup(true, SheetProtectionPermission.FormatCells);
        new MergeCellsCommand(s.Id, R(s, 8, 1, 8, 2)).Apply(ctx).Success.Should().BeFalse();
        new UnprotectSheetCommand(s.Id).Apply(ctx).Success.Should().BeTrue();
        new MergeCellsCommand(s.Id, R(s, 9, 1, 9, 2)).Apply(ctx).Success.Should().BeTrue();
        new ProtectSheetCommand(s.Id, null, [SheetProtectionPermission.FormatCells]).Apply(ctx).Success.Should().BeTrue();
        new UnmergeCellsCommand(s.Id, R(s, 9, 1, 9, 2)).Apply(ctx).Success.Should().BeFalse();
    }

    [Fact]
    public void GroupAndClearOutline_AreRefusedOnProtectedSheetEvenWithFormatRowsAndColumns()
    {
        var (_, s, ctx) = Setup(true, SheetProtectionPermission.FormatRows, SheetProtectionPermission.FormatColumns);
        new GroupRowsCommand(s.Id, 2, 3, 1).Apply(ctx).Success.Should().BeFalse();
        new GroupColumnsCommand(s.Id, 2, 3, 1).Apply(ctx).Success.Should().BeFalse();
        s.RowOutlineLevels[2] = 1;
        new ClearWorksheetOutlineCommand(s.Id).Apply(ctx).Success.Should().BeFalse();
    }

    [Fact]
    public void ToggleAutoFilter_IsRefusedOnProtectedSheetEvenWithUseAutoFilter()
    {
        var (_, s, ctx) = Setup(true, SheetProtectionPermission.UseAutoFilter);
        new ToggleWorksheetAutoFilterCommand(s.Id, R(s, 1, 1, 6, 3)).Apply(ctx).Success.Should().BeFalse();
    }

    [Fact]
    public void RenameHideMoveDeleteCopySheet_AreAllowedOnSheetProtectedSheet()
    {
        var (wb, s, ctx) = Setup(false);
        new RenameSheetCommand(s.Id, "Renamed").Apply(ctx).Success.Should().BeTrue();
        new SetSheetHiddenCommand(s.Id, true).Apply(ctx).Success.Should().BeTrue();
        new SetSheetHiddenCommand(s.Id, false).Apply(ctx).Success.Should().BeTrue();
        new MoveSheetCommand(0, 1).Apply(ctx).Success.Should().BeTrue();
        new DuplicateSheetCommand(s.Id, "Copy").Apply(ctx).Success.Should().BeTrue();
        new RemoveSheetCommand(s.Id).Apply(ctx).Success.Should().BeTrue();
    }
}
