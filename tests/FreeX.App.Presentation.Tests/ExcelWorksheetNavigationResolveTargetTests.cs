using Free.Shared.Shell;
using FluentAssertions;
using FreeX.App.Presentation.FormulaBar;
using FreeX.App.Presentation.GridInteraction;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests;

/// <summary>
/// Decision table for the single portable "key -> target" decision
/// (<see cref="ExcelWorksheetNavigationPlanner.ResolveTarget"/>) that both the WPF and the Avalonia
/// shells now call. Every row here used to be written twice (and had drifted: ready-mode Enter on
/// Avalonia ignored "After pressing Enter, move selection", and a plain arrow off a merged cell was
/// absorbed on Avalonia).
/// </summary>
public sealed class ExcelWorksheetNavigationResolveTargetTests
{
    private const FreeKeyModifiers None = FreeKeyModifiers.None;
    private const FreeKeyModifiers Shift = FreeKeyModifiers.Shift;
    private const FreeKeyModifiers Ctrl = FreeKeyModifiers.Control;
    private const FreeKeyModifiers Alt = FreeKeyModifiers.Alt;

    private static (Workbook Workbook, Sheet Sheet) NewSheet()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        return (workbook, sheet);
    }

    private static CellAddress At(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    private static ExcelWorksheetNavigationResolution? Resolve(
        Sheet? sheet,
        SheetId sheetId,
        CellAddress current,
        ExcelWorksheetNavigationKey key,
        FreeKeyModifiers modifiers = None,
        bool endMode = false,
        int pageRows = 10,
        int pageColumns = 4,
        bool moveAfterEnter = true,
        FormulaEditorEnterDirection direction = FormulaEditorEnterDirection.Down,
        ExcelWorksheetNavigationKey systemKey = ExcelWorksheetNavigationKey.None) =>
        ExcelWorksheetNavigationPlanner.ResolveTarget(
            sheet,
            sheetId,
            current,
            key,
            new ExcelWorksheetNavigationRequest(
                modifiers,
                endMode,
                pageRows,
                pageColumns,
                moveAfterEnter,
                direction,
                systemKey));

    private static CellAddress? Target(
        Sheet sheet,
        CellAddress current,
        ExcelWorksheetNavigationKey key,
        FreeKeyModifiers modifiers = None,
        bool endMode = false,
        int pageRows = 10,
        int pageColumns = 4,
        bool moveAfterEnter = true,
        FormulaEditorEnterDirection direction = FormulaEditorEnterDirection.Down,
        ExcelWorksheetNavigationKey systemKey = ExcelWorksheetNavigationKey.None) =>
        Resolve(sheet, sheet.Id, current, key, modifiers, endMode, pageRows, pageColumns, moveAfterEnter, direction, systemKey)?.Target;

    [Theory]
    [InlineData(ExcelWorksheetNavigationKey.Left, 6u)]
    [InlineData(ExcelWorksheetNavigationKey.Right, 4u)]
    public void RightToLeftArrows_FollowDisplayedColumns(ExcelWorksheetNavigationKey key, uint column)
    {
        var (_, sheet) = NewSheet();
        sheet.IsRightToLeft = true;
        Target(sheet, At(sheet, 5, 5), key).Should().Be(At(sheet, 5, column));
        Target(sheet, At(sheet, 5, 5), key, Shift).Should().Be(At(sheet, 5, column));
        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.Tab).Should().Be(At(sheet, 5, 6));
    }

    [Fact]
    public void RightToLeftCtrlArrowAndProtectedSkipping_FollowDisplayedColumns()
    {
        var (workbook, sheet) = NewSheet();
        sheet.IsRightToLeft = true;
        foreach (var column in new uint[] { 1, 2, 3, 7 })
            sheet.SetCell(At(sheet, 1, column), new NumberValue(column));
        Target(sheet, At(sheet, 1, 1), ExcelWorksheetNavigationKey.Left, Ctrl).Should().Be(At(sheet, 1, 3));
        Target(sheet, At(sheet, 1, 7), ExcelWorksheetNavigationKey.Right, Ctrl).Should().Be(At(sheet, 1, 3));

        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectLockedCells);
        var unlocked = workbook.RegisterStyle(new CellStyle { Locked = false });
        sheet.SetStyleOnly(1, 7, unlocked);
        ExcelWorksheetNavigationPlanner.ResolveProtectedSheetTarget(
            workbook, sheet, At(sheet, 1, 5), ExcelWorksheetNavigationKey.Left, false)
            .Should().Be(At(sheet, 1, 7));
    }

    // ── plain arrow steps ───────────────────────────────────────────────────

    [Theory]
    [InlineData(ExcelWorksheetNavigationKey.Up, 4u, 5u)]
    [InlineData(ExcelWorksheetNavigationKey.Down, 6u, 5u)]
    [InlineData(ExcelWorksheetNavigationKey.Left, 5u, 4u)]
    [InlineData(ExcelWorksheetNavigationKey.Right, 5u, 6u)]
    public void PlainArrow_StepsOneCell(ExcelWorksheetNavigationKey key, uint row, uint col)
    {
        var (_, sheet) = NewSheet();

        Target(sheet, At(sheet, 5, 5), key).Should().Be(At(sheet, row, col));
        Target(sheet, At(sheet, 5, 5), key, Shift).Should().Be(At(sheet, row, col));
    }

    [Theory]
    [InlineData(ExcelWorksheetNavigationKey.Down, 8u, 5u)]
    [InlineData(ExcelWorksheetNavigationKey.Up, 2u, 5u)]
    [InlineData(ExcelWorksheetNavigationKey.Right, 5u, 8u)]
    [InlineData(ExcelWorksheetNavigationKey.Left, 5u, 2u)]
    [InlineData(ExcelWorksheetNavigationKey.Enter, 8u, 5u)]
    [InlineData(ExcelWorksheetNavigationKey.Tab, 5u, 8u)]
    public void PlainSteps_SkipHiddenDimensions(ExcelWorksheetNavigationKey key, uint row, uint col)
    {
        var (_, sheet) = NewSheet();
        sheet.HiddenRows.UnionWith([3u, 4u, 6u]);
        sheet.FilterHiddenRows.Add(7);
        sheet.GroupHiddenRows.Add(6);
        sheet.HiddenCols.UnionWith([3u, 6u]);
        sheet.GroupHiddenCols.UnionWith([4u, 7u]);

        Target(sheet, At(sheet, 5, 5), key).Should().Be(At(sheet, row, col));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DataBoundaryJumps_IgnoreHiddenDataAndGaps(bool vertical)
    {
        var (_, sheet) = NewSheet();
        for (uint index = 1; index <= 6; index++)
        {
            if (index == 4) continue;
            sheet.SetCell(vertical ? At(sheet, index, 1) : At(sheet, 1, index), new NumberValue(index));
        }
        if (vertical)
        {
            sheet.HiddenRows.UnionWith([2u, 4u]);
            ExcelWorksheetNavigationPlanner.FindVerticalDataBoundary(sheet, At(sheet, 1, 1), 1)
                .Should().Be(At(sheet, 6, 1));
            ExcelWorksheetNavigationPlanner.FindVerticalDataBoundary(sheet, At(sheet, 1, 2), 1)
                .Should().Be(At(sheet, CellAddress.MaxRow, 2));
            ExcelWorksheetNavigationPlanner.FindVerticalDataBoundary(sheet, At(sheet, 6, 1), -1)
                .Should().Be(At(sheet, 1, 1));
        }
        else
        {
            sheet.HiddenCols.UnionWith([2u, 4u]);
            ExcelWorksheetNavigationPlanner.FindHorizontalDataBoundary(sheet, At(sheet, 1, 1), 1)
                .Should().Be(At(sheet, 1, 6));
            ExcelWorksheetNavigationPlanner.FindHorizontalDataBoundary(sheet, At(sheet, 2, 1), 1)
                .Should().Be(At(sheet, 2, CellAddress.MaxCol));
            ExcelWorksheetNavigationPlanner.FindHorizontalDataBoundary(sheet, At(sheet, 1, 6), -1)
                .Should().Be(At(sheet, 1, 1));
        }
    }

    [Fact]
    public void DataBoundaryJumps_SkipHiddenValuesWhenStartingInABlankCell()
    {
        var (_, sheet) = NewSheet();
        sheet.SetCell(At(sheet, 2, 1), new NumberValue(2));
        sheet.SetCell(At(sheet, 4, 1), new NumberValue(4));
        sheet.SetCell(At(sheet, 1, 2), new NumberValue(2));
        sheet.SetCell(At(sheet, 1, 4), new NumberValue(4));
        sheet.HiddenRows.Add(2);
        sheet.HiddenCols.Add(2);
        ExcelWorksheetNavigationPlanner.FindVerticalDataBoundary(sheet, At(sheet, 1, 1), 1).Should().Be(At(sheet, 4, 1));
        ExcelWorksheetNavigationPlanner.FindHorizontalDataBoundary(sheet, At(sheet, 1, 1), 1).Should().Be(At(sheet, 1, 4));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DataBoundaryJumps_TreatUncalculatedFormulasAsOccupied(bool vertical)
    {
        var (_, sheet) = NewSheet();
        CellAddress Position(uint index) => vertical ? At(sheet, index, 1) : At(sheet, 1, index);
        CellAddress Jump(uint index) => vertical
            ? ExcelWorksheetNavigationPlanner.FindVerticalDataBoundary(sheet, Position(index), 1)
            : ExcelWorksheetNavigationPlanner.FindHorizontalDataBoundary(sheet, Position(index), 1);

        sheet.SetCell(Position(2), new NumberValue(2));
        sheet.SetFormula(Position(3), "IF(TRUE,\"\",1)");
        sheet.SetFormula(Position(5), "1+1");
        sheet.GetValue(Position(3)).Should().BeOfType<BlankValue>();

        Jump(1).Should().Be(Position(2));
        Jump(2).Should().Be(Position(3));
        Jump(3).Should().Be(Position(5));
        Jump(4).Should().Be(Position(5));
    }

    [Fact]
    public void PlainSteps_StopAtCurrentCellWhenRemainingDimensionsAreHidden()
    {
        var (_, sheet) = NewSheet();
        sheet.HiddenRows.UnionWith([1u, 2u]);
        sheet.HiddenCols.Add(CellAddress.MaxCol);
        Target(sheet, At(sheet, 3, 5), ExcelWorksheetNavigationKey.Up).Should().Be(At(sheet, 3, 5));
        Target(sheet, At(sheet, 5, CellAddress.MaxCol - 1), ExcelWorksheetNavigationKey.Right)
            .Should().Be(At(sheet, 5, CellAddress.MaxCol - 1));
    }

    [Fact]
    public void HomeAndEnd_JumpToVisibleBoundaryCells()
    {
        var (_, sheet) = NewSheet();
        sheet.SetCell(At(sheet, 8, 8), new NumberValue(1));
        sheet.HiddenRows.UnionWith([1u, 2u, 8u]);
        sheet.HiddenCols.UnionWith([1u, 2u, 8u]);
        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.Home).Should().Be(At(sheet, 5, 3));
        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.Home, Ctrl).Should().Be(At(sheet, 3, 3));
        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.End, Ctrl).Should().Be(At(sheet, 7, 7));
    }

    [Theory]
    [InlineData(GridSelectionCycleKey.Tab, true, 1u, 4u)]
    [InlineData(GridSelectionCycleKey.Tab, false, 4u, 4u)]
    [InlineData(GridSelectionCycleKey.Enter, true, 4u, 1u)]
    [InlineData(GridSelectionCycleKey.Enter, false, 4u, 4u)]
    public void SelectionCycle_SkipsHiddenRowsAndColumns(
        GridSelectionCycleKey key, bool forward, uint row, uint col)
    {
        var (workbook, sheet) = NewSheet();
        sheet.HiddenRows.Add(2);
        sheet.FilterHiddenRows.Add(3);
        sheet.HiddenCols.Add(2);
        sheet.GroupHiddenCols.Add(3);
        var range = new GridRange(At(sheet, 1, 1), At(sheet, 4, 4));
        var current = At(sheet, 1, 1);

        var plan = GridSelectionNavigationPlanner.PlanSelectableCycle(
            workbook, sheet, range, [range], current, key, forward);

        plan!.Value.Target.Should().Be(At(sheet, row, col));
    }

    [Fact]
    public void SelectionCycle_SkipsEntirelyHiddenAreas()
    {
        var (workbook, sheet) = NewSheet();
        sheet.HiddenRows.Add(3);
        var first = new GridRange(At(sheet, 1, 1), At(sheet, 1, 2));
        var hidden = new GridRange(At(sheet, 3, 1), At(sheet, 3, 2));
        var last = new GridRange(At(sheet, 5, 1), At(sheet, 5, 2));
        var plan = GridSelectionNavigationPlanner.PlanSelectableCycle(
            workbook, sheet, last, [first, hidden, last], At(sheet, 1, 2), GridSelectionCycleKey.Tab, true);
        plan!.Value.Target.Should().Be(At(sheet, 5, 1));
    }

    [Fact]
    public void PlainArrow_ClampsAtSheetEdges()
    {
        var (_, sheet) = NewSheet();

        Target(sheet, At(sheet, 1, 5), ExcelWorksheetNavigationKey.Up).Should().Be(At(sheet, 1, 5));
        Target(sheet, At(sheet, 5, 1), ExcelWorksheetNavigationKey.Left).Should().Be(At(sheet, 5, 1));
        Target(sheet, At(sheet, CellAddress.MaxRow, 5), ExcelWorksheetNavigationKey.Down)
            .Should().Be(At(sheet, CellAddress.MaxRow, 5));
        Target(sheet, At(sheet, 5, CellAddress.MaxCol), ExcelWorksheetNavigationKey.Right)
            .Should().Be(At(sheet, 5, CellAddress.MaxCol));
    }

    [Fact]
    public void PlainArrow_WithNullSheet_StillSteps()
    {
        var sheetId = SheetId.New();
        var current = new CellAddress(sheetId, 5, 5);

        Resolve(null, sheetId, current, ExcelWorksheetNavigationKey.Down)!.Value.Target
            .Should().Be(new CellAddress(sheetId, 6, 5));
    }

    // ── merged cell: every plain step clears the whole merge (drift b) ──────

    [Theory]
    [InlineData(ExcelWorksheetNavigationKey.Up, 1u, 2u)]
    [InlineData(ExcelWorksheetNavigationKey.Down, 5u, 2u)]
    [InlineData(ExcelWorksheetNavigationKey.Left, 2u, 1u)]
    [InlineData(ExcelWorksheetNavigationKey.Right, 2u, 5u)]
    public void PlainArrow_FromMergedAnchor_StepsBeyondTheMerge(ExcelWorksheetNavigationKey key, uint row, uint col)
    {
        var (_, sheet) = NewSheet();
        sheet.AddMergedRegion(new GridRange(At(sheet, 2, 2), At(sheet, 4, 4)));

        Target(sheet, At(sheet, 2, 2), key).Should().Be(At(sheet, row, col));
        Target(sheet, At(sheet, 2, 2), key, Shift).Should().Be(At(sheet, row, col));
    }

    [Theory]
    [InlineData(ExcelWorksheetNavigationKey.Up, 1u, 3u)]
    [InlineData(ExcelWorksheetNavigationKey.Down, 5u, 3u)]
    [InlineData(ExcelWorksheetNavigationKey.Left, 3u, 1u)]
    [InlineData(ExcelWorksheetNavigationKey.Right, 3u, 5u)]
    public void PlainArrow_FromMergeInterior_StepsBeyondTheMerge(ExcelWorksheetNavigationKey key, uint row, uint col)
    {
        var (_, sheet) = NewSheet();
        sheet.AddMergedRegion(new GridRange(At(sheet, 2, 2), At(sheet, 4, 4)));

        Target(sheet, At(sheet, 3, 3), key).Should().Be(At(sheet, row, col));
    }

    [Fact]
    public void CtrlArrow_FromMergedCell_UsesDataBoundaryNotMergeStep()
    {
        var (_, sheet) = NewSheet();
        sheet.AddMergedRegion(new GridRange(At(sheet, 2, 2), At(sheet, 4, 4)));

        // Blank merge, no data below: the boundary is the sheet edge, not "just past the merge".
        Target(sheet, At(sheet, 2, 2), ExcelWorksheetNavigationKey.Down, Ctrl)
            .Should().Be(At(sheet, CellAddress.MaxRow, 2));
    }

    // ── Ctrl+arrow / End-mode data boundaries ───────────────────────────────

    [Fact]
    public void CtrlArrow_JumpsToDataBoundaries()
    {
        var (_, sheet) = NewSheet();
        foreach (var row in new uint[] { 1, 2, 3, 8 })
            sheet.SetCell(At(sheet, row, 1), new NumberValue(row));

        Target(sheet, At(sheet, 1, 1), ExcelWorksheetNavigationKey.Down, Ctrl).Should().Be(At(sheet, 3, 1));
        Target(sheet, At(sheet, 3, 1), ExcelWorksheetNavigationKey.Down, Ctrl).Should().Be(At(sheet, 8, 1));
        Target(sheet, At(sheet, 8, 1), ExcelWorksheetNavigationKey.Down, Ctrl).Should().Be(At(sheet, CellAddress.MaxRow, 1));
        Target(sheet, At(sheet, 8, 1), ExcelWorksheetNavigationKey.Up, Ctrl).Should().Be(At(sheet, 3, 1));
        Target(sheet, At(sheet, 8, 1), ExcelWorksheetNavigationKey.Up, Ctrl | Shift).Should().Be(At(sheet, 3, 1));
    }

    [Fact]
    public void CtrlArrow_Horizontal_JumpsToDataBoundaries()
    {
        var (_, sheet) = NewSheet();
        foreach (var col in new uint[] { 1, 2, 3, 7 })
            sheet.SetCell(At(sheet, 1, col), new NumberValue(col));

        Target(sheet, At(sheet, 1, 1), ExcelWorksheetNavigationKey.Right, Ctrl).Should().Be(At(sheet, 1, 3));
        Target(sheet, At(sheet, 1, 3), ExcelWorksheetNavigationKey.Right, Ctrl).Should().Be(At(sheet, 1, 7));
        Target(sheet, At(sheet, 1, 7), ExcelWorksheetNavigationKey.Left, Ctrl).Should().Be(At(sheet, 1, 3));
        Target(sheet, At(sheet, 1, 7), ExcelWorksheetNavigationKey.Right, Ctrl).Should().Be(At(sheet, 1, CellAddress.MaxCol));
    }

    [Fact]
    public void EndMode_PlainAndShiftArrowsJumpLikeCtrlArrow_ButCtrlArrowIsIgnored()
    {
        var (_, sheet) = NewSheet();
        foreach (var row in new uint[] { 1, 2, 3 })
            sheet.SetCell(At(sheet, row, 1), new NumberValue(row));

        Target(sheet, At(sheet, 1, 1), ExcelWorksheetNavigationKey.Down, endMode: true).Should().Be(At(sheet, 3, 1));
        Target(sheet, At(sheet, 1, 1), ExcelWorksheetNavigationKey.Down, Shift, endMode: true).Should().Be(At(sheet, 3, 1));
        Target(sheet, At(sheet, 1, 1), ExcelWorksheetNavigationKey.Down, Ctrl, endMode: true).Should().BeNull();
        // Without End mode a plain Down is just one step.
        Target(sheet, At(sheet, 1, 1), ExcelWorksheetNavigationKey.Down).Should().Be(At(sheet, 2, 1));
    }

    // ── Enter (drift a) ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(FormulaEditorEnterDirection.Down, 6u, 5u, 4u, 5u)]
    [InlineData(FormulaEditorEnterDirection.Up, 4u, 5u, 6u, 5u)]
    [InlineData(FormulaEditorEnterDirection.Right, 5u, 6u, 5u, 4u)]
    [InlineData(FormulaEditorEnterDirection.Left, 5u, 4u, 5u, 6u)]
    public void Enter_HonorsConfiguredDirection_AndShiftReversesIt(
        FormulaEditorEnterDirection direction,
        uint row,
        uint col,
        uint reverseRow,
        uint reverseCol)
    {
        var (_, sheet) = NewSheet();

        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.Enter, direction: direction)
            .Should().Be(At(sheet, row, col));
        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.Enter, Shift, direction: direction)
            .Should().Be(At(sheet, reverseRow, reverseCol));
    }

    [Theory]
    [InlineData(FormulaEditorEnterDirection.Down)]
    [InlineData(FormulaEditorEnterDirection.Right)]
    [InlineData(FormulaEditorEnterDirection.Up)]
    [InlineData(FormulaEditorEnterDirection.Left)]
    public void Enter_WithMoveAfterEnterOff_DoesNotMove_NorDoesShiftEnter(FormulaEditorEnterDirection direction)
    {
        var (_, sheet) = NewSheet();

        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.Enter, moveAfterEnter: false, direction: direction)
            .Should().Be(At(sheet, 5, 5));
        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.Enter, Shift, moveAfterEnter: false, direction: direction)
            .Should().Be(At(sheet, 5, 5));
    }

    [Fact]
    public void Enter_FromMergedCell_StepsBeyondTheMerge_InTheConfiguredDirection()
    {
        var (_, sheet) = NewSheet();
        sheet.AddMergedRegion(new GridRange(At(sheet, 2, 2), At(sheet, 4, 4)));

        Target(sheet, At(sheet, 2, 2), ExcelWorksheetNavigationKey.Enter).Should().Be(At(sheet, 5, 2));
        Target(sheet, At(sheet, 2, 2), ExcelWorksheetNavigationKey.Enter, Shift).Should().Be(At(sheet, 1, 2));
        Target(sheet, At(sheet, 2, 2), ExcelWorksheetNavigationKey.Enter, direction: FormulaEditorEnterDirection.Right)
            .Should().Be(At(sheet, 2, 5));
    }

    [Fact]
    public void Enter_AtSheetEdge_ClampsInsteadOfWrapping()
    {
        var (_, sheet) = NewSheet();

        Target(sheet, At(sheet, CellAddress.MaxRow, 3), ExcelWorksheetNavigationKey.Enter)
            .Should().Be(At(sheet, CellAddress.MaxRow, 3));
        Target(sheet, At(sheet, 1, 3), ExcelWorksheetNavigationKey.Enter, Shift)
            .Should().Be(At(sheet, 1, 3));
    }

    [Fact]
    public void EnterAfterTab_ReturnsToTheColumnWhereTheTabRunStarted()
    {
        var (_, sheet) = NewSheet();

        ExcelWorksheetNavigationPlanner.GetEnterAfterTabTarget(At(sheet, 1, 3), tabRunStartColumn: 1)
            .Should().Be(At(sheet, 2, 1));
        // Excel: F1 Tab G1 Tab H1 Enter lands on F2 (verified side by side with desktop Excel).
        ExcelWorksheetNavigationPlanner.GetEnterAfterTabTarget(At(sheet, 1, 8), tabRunStartColumn: 6)
            .Should().Be(At(sheet, 2, 6));
        ExcelWorksheetNavigationPlanner.GetEnterAfterTabTarget(At(sheet, CellAddress.MaxRow, 3), tabRunStartColumn: 2)
            .Should().Be(At(sheet, CellAddress.MaxRow, 2));
    }

    [Fact]
    public void TabRunStartColumn_StartsOnFirstTabKeepsItAndEndsOnOtherKeys()
    {
        var (_, sheet) = NewSheet();

        var run = ExcelWorksheetNavigationPlanner.NextTabRunStartColumn(isTab: true, null, At(sheet, 1, 6));
        run.Should().Be(6u);
        run = ExcelWorksheetNavigationPlanner.NextTabRunStartColumn(isTab: true, run, At(sheet, 1, 7));
        run.Should().Be(6u);
        ExcelWorksheetNavigationPlanner.NextTabRunStartColumn(isTab: false, run, At(sheet, 1, 8)).Should().BeNull();
    }

    // ── Tab ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Tab_MovesRight_AndShiftTabMovesLeft_IgnoringTheEnterOption()
    {
        var (_, sheet) = NewSheet();

        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.Tab).Should().Be(At(sheet, 5, 6));
        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.Tab, Shift).Should().Be(At(sheet, 5, 4));
        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.Tab, moveAfterEnter: false, direction: FormulaEditorEnterDirection.Up)
            .Should().Be(At(sheet, 5, 6));
        Target(sheet, At(sheet, 5, 1), ExcelWorksheetNavigationKey.Tab, Shift).Should().Be(At(sheet, 5, 1));
    }

    [Fact]
    public void Tab_FromMergedCell_StepsBeyondTheMerge()
    {
        var (_, sheet) = NewSheet();
        sheet.AddMergedRegion(new GridRange(At(sheet, 2, 2), At(sheet, 4, 4)));

        Target(sheet, At(sheet, 2, 2), ExcelWorksheetNavigationKey.Tab).Should().Be(At(sheet, 2, 5));
        Target(sheet, At(sheet, 2, 2), ExcelWorksheetNavigationKey.Tab, Shift).Should().Be(At(sheet, 2, 1));
    }

    [Theory]
    [InlineData(ExcelWorksheetNavigationKey.Enter, GridSelectionCycleKey.Enter)]
    [InlineData(ExcelWorksheetNavigationKey.Tab, GridSelectionCycleKey.Tab)]
    public void EnterAndTab_ReportTheirCycleKey(ExcelWorksheetNavigationKey key, GridSelectionCycleKey expected)
    {
        var (_, sheet) = NewSheet();

        Resolve(sheet, sheet.Id, At(sheet, 5, 5), key)!.Value.CycleKey.Should().Be(expected);
        Resolve(sheet, sheet.Id, At(sheet, 5, 5), key, Shift)!.Value.CycleKey.Should().Be(expected);
        Resolve(sheet, sheet.Id, At(sheet, 5, 5), ExcelWorksheetNavigationKey.Down)!.Value.CycleKey.Should().BeNull();
    }

    // ── paging (drift c: one clamping implementation) ───────────────────────

    [Fact]
    public void PageMoves_CountVisibleRowsAndColumnsAcrossHiddenDimensions()
    {
        var (_, sheet) = NewSheet();
        sheet.HiddenRows.Add(2);
        sheet.FilterHiddenRows.Add(3);
        sheet.HiddenCols.Add(2);
        sheet.GroupHiddenCols.Add(3);

        Target(sheet, At(sheet, 1, 1), ExcelWorksheetNavigationKey.PageDown, pageRows: 3)
            .Should().Be(At(sheet, 6, 1));
        Target(sheet, At(sheet, 6, 1), ExcelWorksheetNavigationKey.PageUp, pageRows: 3)
            .Should().Be(At(sheet, 1, 1));
        Target(sheet, At(sheet, 1, 1), ExcelWorksheetNavigationKey.PageDown, Alt, pageColumns: 3)
            .Should().Be(At(sheet, 1, 6));
        Target(sheet, At(sheet, 1, 6), ExcelWorksheetNavigationKey.PageUp, Alt | Shift, pageColumns: 3)
            .Should().Be(At(sheet, 1, 1));
    }

    [Fact]
    public void PageDownAndUp_MoveByPageRows_AndClampAtSheetEdges()
    {
        var (_, sheet) = NewSheet();

        Target(sheet, At(sheet, 5, 3), ExcelWorksheetNavigationKey.PageDown).Should().Be(At(sheet, 15, 3));
        Target(sheet, At(sheet, 15, 3), ExcelWorksheetNavigationKey.PageUp).Should().Be(At(sheet, 5, 3));
        Target(sheet, At(sheet, 5, 3), ExcelWorksheetNavigationKey.PageUp).Should().Be(At(sheet, 1, 3));
        Target(sheet, At(sheet, 1, 3), ExcelWorksheetNavigationKey.PageUp).Should().Be(At(sheet, 1, 3));
        Target(sheet, At(sheet, CellAddress.MaxRow - 3, 3), ExcelWorksheetNavigationKey.PageDown)
            .Should().Be(At(sheet, CellAddress.MaxRow, 3));
        Target(sheet, At(sheet, CellAddress.MaxRow, 3), ExcelWorksheetNavigationKey.PageDown)
            .Should().Be(At(sheet, CellAddress.MaxRow, 3));
        Target(sheet, At(sheet, 5, 3), ExcelWorksheetNavigationKey.PageDown, Shift).Should().Be(At(sheet, 15, 3));
    }

    [Fact]
    public void Paging_TreatsNonPositivePageSizeAsOne()
    {
        var (_, sheet) = NewSheet();

        Target(sheet, At(sheet, 5, 3), ExcelWorksheetNavigationKey.PageDown, pageRows: 0).Should().Be(At(sheet, 6, 3));
        Target(sheet, At(sheet, 5, 3), ExcelWorksheetNavigationKey.PageUp, pageRows: -7).Should().Be(At(sheet, 4, 3));
    }

    [Fact]
    public void AltPageDownAndUp_MoveHorizontallyByPageColumns_ViaKeyOrSystemKey()
    {
        var (_, sheet) = NewSheet();

        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.PageDown, Alt).Should().Be(At(sheet, 5, 9));
        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.PageUp, Alt).Should().Be(At(sheet, 5, 1));
        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.PageUp, Alt | Shift).Should().Be(At(sheet, 5, 1));
        Target(sheet, At(sheet, 5, CellAddress.MaxCol - 1), ExcelWorksheetNavigationKey.PageDown, Alt)
            .Should().Be(At(sheet, 5, CellAddress.MaxCol));
        // WPF reports Alt+PageDown as Key.System with the real key in SystemKey.
        Target(sheet, At(sheet, 5, 5), ExcelWorksheetNavigationKey.System, Alt, systemKey: ExcelWorksheetNavigationKey.PageDown)
            .Should().Be(At(sheet, 5, 9));
    }

    // ── Home / End ──────────────────────────────────────────────────────────

    [Fact]
    public void Home_GoesToColumnA_AndCtrlHomeToFirstUnfrozenCell()
    {
        var (_, sheet) = NewSheet();
        var current = At(sheet, 50, 26);

        Target(sheet, current, ExcelWorksheetNavigationKey.Home).Should().Be(At(sheet, 50, 1));
        Target(sheet, current, ExcelWorksheetNavigationKey.Home, Shift).Should().Be(At(sheet, 50, 1));
        Target(sheet, current, ExcelWorksheetNavigationKey.Home, Ctrl).Should().Be(At(sheet, 1, 1));

        sheet.FrozenRows = 2;
        sheet.FrozenCols = 3;
        Target(sheet, current, ExcelWorksheetNavigationKey.Home).Should().Be(At(sheet, 50, 1));
        Target(sheet, current, ExcelWorksheetNavigationKey.Home, Ctrl).Should().Be(At(sheet, 3, 4));
        Target(sheet, current, ExcelWorksheetNavigationKey.Home, Ctrl | Shift).Should().Be(At(sheet, 3, 4));
    }

    [Fact]
    public void EndModeThenHome_ReproducesCtrlEnd()
    {
        var (_, sheet) = NewSheet();
        sheet.SetCell(At(sheet, 7, 4), new NumberValue(1));

        Target(sheet, At(sheet, 2, 2), ExcelWorksheetNavigationKey.Home, endMode: true).Should().Be(At(sheet, 7, 4));
    }

    [Fact]
    public void CtrlEnd_GoesToUsedRangeEnd_AndPlainEndIsNotANavigationKey()
    {
        var (_, sheet) = NewSheet();

        Target(sheet, At(sheet, 2, 2), ExcelWorksheetNavigationKey.End, Ctrl).Should().Be(At(sheet, 1, 1));

        sheet.SetCell(At(sheet, 7, 4), new NumberValue(1));
        Target(sheet, At(sheet, 2, 2), ExcelWorksheetNavigationKey.End, Ctrl).Should().Be(At(sheet, 7, 4));
        Target(sheet, At(sheet, 2, 2), ExcelWorksheetNavigationKey.End, Ctrl | Shift).Should().Be(At(sheet, 7, 4));
        // Plain End only arms End mode (TryToggleEndMode); it never resolves a target.
        Target(sheet, At(sheet, 2, 2), ExcelWorksheetNavigationKey.End).Should().BeNull();
    }

    // ── keys / modifiers that are not worksheet navigation ──────────────────

    [Theory]
    [InlineData(ExcelWorksheetNavigationKey.Enter, FreeKeyModifiers.Control)]
    [InlineData(ExcelWorksheetNavigationKey.Tab, FreeKeyModifiers.Control)]
    [InlineData(ExcelWorksheetNavigationKey.Enter, FreeKeyModifiers.Alt)]
    [InlineData(ExcelWorksheetNavigationKey.Up, FreeKeyModifiers.Alt)]
    [InlineData(ExcelWorksheetNavigationKey.PageDown, FreeKeyModifiers.Control)]
    [InlineData(ExcelWorksheetNavigationKey.Home, FreeKeyModifiers.Alt)]
    [InlineData(ExcelWorksheetNavigationKey.Other, FreeKeyModifiers.None)]
    [InlineData(ExcelWorksheetNavigationKey.None, FreeKeyModifiers.None)]
    public void NonNavigationKeyCombinations_ResolveNoTarget(ExcelWorksheetNavigationKey key, FreeKeyModifiers modifiers)
    {
        var (_, sheet) = NewSheet();

        Resolve(sheet, sheet.Id, At(sheet, 5, 5), key, modifiers).Should().BeNull();
    }

    // ── protected sheet: unselectable locked cells (host applies it after the cycle) ─

    [Fact]
    public void ProtectedSheet_ResolvedTargetOntoLockedCell_IsSkippedInTheDirectionOfTravel()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var unlocked = workbook.RegisterStyle(new CellStyle { Locked = false });
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectLockedCells);
        sheet.SetStyleOnly(1, 1, unlocked);
        sheet.SetStyleOnly(1, 3, unlocked);
        sheet.SetStyleOnly(3, 1, unlocked);

        // Right from A1 would land on locked B1; the host then skips to the next selectable cell C1.
        var right = Resolve(sheet, sheet.Id, At(sheet, 1, 1), ExcelWorksheetNavigationKey.Right)!.Value.Target;
        right.Should().Be(At(sheet, 1, 2));
        ExcelWorksheetNavigationPlanner.ResolveProtectedSheetTarget(workbook, sheet, right, ExcelWorksheetNavigationKey.Right, shiftHeld: false)
            .Should().Be(At(sheet, 1, 3));

        // Enter (Down) from A1 lands on locked A2 and is skipped to A3; Shift+Enter reverses direction.
        var down = Resolve(sheet, sheet.Id, At(sheet, 1, 1), ExcelWorksheetNavigationKey.Enter)!.Value.Target;
        ExcelWorksheetNavigationPlanner.ResolveProtectedSheetTarget(workbook, sheet, down, ExcelWorksheetNavigationKey.Enter, shiftHeld: false)
            .Should().Be(At(sheet, 3, 1));
        var up = Resolve(sheet, sheet.Id, At(sheet, 3, 1), ExcelWorksheetNavigationKey.Enter, Shift)!.Value.Target;
        ExcelWorksheetNavigationPlanner.ResolveProtectedSheetTarget(workbook, sheet, up, ExcelWorksheetNavigationKey.Enter, shiftHeld: true)
            .Should().Be(At(sheet, 1, 1));

        // Nothing selectable further left of A1's neighbours: Left from A1 stays at the edge, which is
        // itself selectable, so the host simply does not move.
        var left = Resolve(sheet, sheet.Id, At(sheet, 1, 1), ExcelWorksheetNavigationKey.Left)!.Value.Target;
        ExcelWorksheetNavigationPlanner.ResolveProtectedSheetTarget(workbook, sheet, left, ExcelWorksheetNavigationKey.Left, shiftHeld: false)
            .Should().Be(At(sheet, 1, 1));
    }
}

/// <summary>
/// Edit-commit "cycle within selection, else fall back" decision shared by both hosts.
/// </summary>
public sealed class GridSelectionEditCommitMoveTests
{
    private static GridRange Range(Sheet sheet, uint r1, uint c1, uint r2, uint c2) =>
        new(new CellAddress(sheet.Id, r1, c1), new CellAddress(sheet.Id, r2, c2));

    private static CellAddress At(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    private static Sheet NewSheet() => new Workbook("Book").AddSheet("Sheet1");

    [Fact]
    public void EnterAndTab_InsideMultiCellSelection_CycleWithinIt()
    {
        var sheet = NewSheet();
        var selection = Range(sheet, 1, 1, 3, 2);

        var enter = GridSelectionNavigationPlanner.PlanEditCommitMove(
            sheet, selection, [selection], At(sheet, 1, 1), GridSelectionCycleKey.Enter, forward: true, At(sheet, 2, 1));
        enter.Should().Be(new GridSelectionEditCommitMove(At(sheet, 2, 1), CycledWithinSelection: true));

        // The cycle ignores the fallback entirely: Tab goes right inside the selection, not to the fallback.
        var tab = GridSelectionNavigationPlanner.PlanEditCommitMove(
            sheet, selection, [selection], At(sheet, 1, 1), GridSelectionCycleKey.Tab, forward: true, At(sheet, 99, 99));
        tab.Should().Be(new GridSelectionEditCommitMove(At(sheet, 1, 2), CycledWithinSelection: true));

        var shiftTabWrap = GridSelectionNavigationPlanner.PlanEditCommitMove(
            sheet, selection, [selection], At(sheet, 1, 1), GridSelectionCycleKey.Tab, forward: false, At(sheet, 99, 99));
        shiftTabWrap.Should().Be(new GridSelectionEditCommitMove(At(sheet, 3, 2), CycledWithinSelection: true));
    }

    [Fact]
    public void SingleCellOrSingleMergeSelection_FallsBackToTheSuppliedTarget()
    {
        var sheet = NewSheet();
        var single = Range(sheet, 2, 2, 2, 2);

        GridSelectionNavigationPlanner.PlanEditCommitMove(
                sheet, single, [single], At(sheet, 2, 2), GridSelectionCycleKey.Enter, forward: true, At(sheet, 3, 2))
            .Should().Be(new GridSelectionEditCommitMove(At(sheet, 3, 2), CycledWithinSelection: false));

        var merge = Range(sheet, 2, 2, 3, 3);
        sheet.AddMergedRegion(merge);
        GridSelectionNavigationPlanner.PlanEditCommitMove(
                sheet, merge, [merge], At(sheet, 2, 2), GridSelectionCycleKey.Tab, forward: true, At(sheet, 2, 4))
            .Should().Be(new GridSelectionEditCommitMove(At(sheet, 2, 4), CycledWithinSelection: false));
    }

    [Fact]
    public void NonEnterTabKeys_NeverCycle_EvenInAMultiCellSelection()
    {
        var sheet = NewSheet();
        var selection = Range(sheet, 1, 1, 3, 2);

        GridSelectionNavigationPlanner.PlanEditCommitMove(
                sheet, selection, [selection], At(sheet, 1, 1), cycleKey: null, forward: true, At(sheet, 2, 1))
            .Should().Be(new GridSelectionEditCommitMove(At(sheet, 2, 1), CycledWithinSelection: false));
    }
}
