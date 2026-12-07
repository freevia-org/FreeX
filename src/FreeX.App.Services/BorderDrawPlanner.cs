using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public enum BorderDrawMode
{
    None,
    Draw,
    DrawGrid,
    Erase
}

public static class BorderDrawPlanner
{
    public static IWorkbookCommand CreateCommand(
        SheetId sheetId,
        GridRange range,
        BorderDrawMode mode,
        BorderStyle style,
        CellColor color,
        Sheet? sheet = null)
    {
        if (mode == BorderDrawMode.None)
            throw new ArgumentException("Border draw mode must be active.", nameof(mode));

        var sheetRange = StyleSelectionRangePlanner.RemapRangeToSheet(range, sheetId);
        if (mode == BorderDrawMode.Draw)
            return CreateDrawBorderCommand(sheetId, sheetRange, style, color, sheet);

        var rangeCommand = new ApplyStyleCommand(sheetId, sheetRange, CreateDiff(mode, style, color));
        if (mode != BorderDrawMode.Erase)
            return new BorderDrawWorkbookCommand(CommandTitle(mode), rangeCommand, sheetRange.CellCount);

        var commands = new List<IWorkbookCommand> { rangeCommand };
        commands.AddRange(PlanEraseNeighbourEdges(sheetRange)
            .Select(plan => (IWorkbookCommand)new ApplyStyleCommand(sheetId, plan.Range, plan.Diff)));
        return new BorderDrawWorkbookCommand(
            CommandTitle(mode),
            new CompositeWorkbookCommand(CommandTitle(mode), commands),
            sheetRange.CellCount);
    }

    /// <summary>
    /// Excel's freehand Draw Border: a click on one gridline, or a drag along it, draws (or, in Erase
    /// mode, removes) just that line. The line is shared by two rows/columns of cells, so both sides
    /// are written: the cells' edge and the neighbours' facing edge (skipped at the sheet boundary).
    /// </summary>
    public static IReadOnlyList<(GridRange Range, StyleDiff Diff)> PlanEdgeCells(
        CellAddress address,
        BorderEdge edge,
        BorderDrawMode mode,
        BorderStyle style,
        CellColor color) =>
        PlanEdgeLine(new GridRange(address, address), edge, mode, style, color);

    public static IReadOnlyList<(GridRange Range, StyleDiff Diff)> PlanEdgeLine(
        GridRange cells,
        BorderEdge edge,
        BorderDrawMode mode,
        BorderStyle style,
        CellColor color)
    {
        if (mode == BorderDrawMode.None)
            throw new ArgumentException("Border draw mode must be active.", nameof(mode));

        var drawStyle = mode == BorderDrawMode.Erase ? BorderStyle.None : style;
        color = mode == BorderDrawMode.Erase ? default : color;
        var plans = new List<(GridRange, StyleDiff)>
        {
            (cells, BorderShortcutService.GetSingleBorderDiff(edge, drawStyle, color)),
        };
        if (TryGetNeighbour(cells.Start, edge, out var neighbourStart) &&
            TryGetNeighbour(cells.End, edge, out var neighbourEnd))
        {
            plans.Add((
                new GridRange(neighbourStart, neighbourEnd),
                BorderShortcutService.GetSingleBorderDiff(Opposite(edge), drawStyle, color)));
        }

        return plans;
    }

    /// <summary>
    /// Whether a stroke that started on <paramref name="pressEdge"/> of <paramref name="pressCell"/>
    /// and ended with <paramref name="range"/> selected follows that gridline (a click, or a drag
    /// along a row for a horizontal line / along a column for a vertical one) rather than boxing a
    /// range.
    /// </summary>
    public static bool IsStrokeAlongEdge(GridRange range, CellAddress pressCell, BorderEdge pressEdge)
    {
        var start = range.Start;
        var end = range.End;
        if (pressCell.Row < start.Row || pressCell.Row > end.Row ||
            pressCell.Col < start.Col || pressCell.Col > end.Col)
            return false;

        return pressEdge is BorderEdge.Top or BorderEdge.Bottom
            ? start.Row == end.Row
            : start.Col == end.Col;
    }

    public static IWorkbookCommand CreateEdgeCommand(
        SheetId sheetId,
        CellAddress address,
        BorderEdge edge,
        BorderDrawMode mode,
        BorderStyle style,
        CellColor color)
    {
        var sheetAddress = new CellAddress(sheetId, address.Row, address.Col);
        return CreateEdgeLineCommand(sheetId, new GridRange(sheetAddress, sheetAddress), edge, mode, style, color);
    }

    public static IWorkbookCommand CreateEdgeLineCommand(
        SheetId sheetId,
        GridRange cells,
        BorderEdge edge,
        BorderDrawMode mode,
        BorderStyle style,
        CellColor color)
    {
        var sheetCells = StyleSelectionRangePlanner.RemapRangeToSheet(cells, sheetId);
        var commands = PlanEdgeLine(sheetCells, edge, mode, style, color)
            .Select(plan => (IWorkbookCommand)new ApplyStyleCommand(sheetId, plan.Range, plan.Diff))
            .ToList();
        return new BorderDrawWorkbookCommand(
            CommandTitle(mode),
            new CompositeWorkbookCommand(CommandTitle(mode), commands),
            commands.Count);
    }

    /// <summary>
    /// Erasing a range also removes the outline as seen from outside: the facing edges of the cells
    /// just above, below, left and right of it (a border between two cells may be stored on either).
    /// </summary>
    public static IReadOnlyList<(GridRange Range, StyleDiff Diff)> PlanEraseNeighbourEdges(GridRange range)
    {
        var none = new CellBorder(BorderStyle.None);
        var sheet = range.Start.Sheet;
        var plans = new List<(GridRange, StyleDiff)>();
        if (range.Start.Row > 1)
        {
            plans.Add((Strip(sheet, range.Start.Row - 1, range.Start.Row - 1, range.Start.Col, range.End.Col),
                new StyleDiff(BorderBottom: none)));
        }

        if (range.End.Row < CellAddress.MaxRow)
        {
            plans.Add((Strip(sheet, range.End.Row + 1, range.End.Row + 1, range.Start.Col, range.End.Col),
                new StyleDiff(BorderTop: none)));
        }

        if (range.Start.Col > 1)
        {
            plans.Add((Strip(sheet, range.Start.Row, range.End.Row, range.Start.Col - 1, range.Start.Col - 1),
                new StyleDiff(BorderRight: none)));
        }

        if (range.End.Col < CellAddress.MaxCol)
        {
            plans.Add((Strip(sheet, range.Start.Row, range.End.Row, range.End.Col + 1, range.End.Col + 1),
                new StyleDiff(BorderLeft: none)));
        }

        return plans;
    }

    private static GridRange Strip(SheetId sheet, uint startRow, uint endRow, uint startCol, uint endCol) =>
        new(new CellAddress(sheet, startRow, startCol), new CellAddress(sheet, endRow, endCol));

    private static bool TryGetNeighbour(CellAddress address, BorderEdge edge, out CellAddress neighbour)
    {
        (long row, long col) = edge switch
        {
            BorderEdge.Top => (address.Row - 1L, (long)address.Col),
            BorderEdge.Bottom => (address.Row + 1L, (long)address.Col),
            BorderEdge.Left => ((long)address.Row, address.Col - 1L),
            BorderEdge.Right => ((long)address.Row, address.Col + 1L),
            _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null),
        };
        if (row < 1 || col < 1 || row > CellAddress.MaxRow || col > CellAddress.MaxCol)
        {
            neighbour = default;
            return false;
        }

        neighbour = new CellAddress(address.Sheet, (uint)row, (uint)col);
        return true;
    }

    private static BorderEdge Opposite(BorderEdge edge) => edge switch
    {
        BorderEdge.Top => BorderEdge.Bottom,
        BorderEdge.Bottom => BorderEdge.Top,
        BorderEdge.Left => BorderEdge.Right,
        BorderEdge.Right => BorderEdge.Left,
        _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null),
    };

    /// <summary>
    /// Which gridline of a cell a pointer is on, for freehand Draw Border. (x, y) is the pointer
    /// position inside the cell's (width x height) box; the nearest edge within
    /// <paramref name="tolerance"/> pixels wins, so clicks in the middle of a cell hit nothing and
    /// fall back to drawing the cell's outline.
    /// </summary>
    public static bool TryHitEdge(
        double x,
        double y,
        double width,
        double height,
        out BorderEdge edge,
        double tolerance = 4)
    {
        edge = default;
        if (width <= 0 || height <= 0 || double.IsNaN(x) || double.IsNaN(y))
            return false;

        // Keep a centre zone in small cells so a click can still mean "the whole cell".
        var tolX = Math.Min(tolerance, width / 4);
        var tolY = Math.Min(tolerance, height / 4);
        var candidates = new (BorderEdge Edge, double Distance, double Tolerance)[]
        {
            (BorderEdge.Top, Math.Abs(y), tolY),
            (BorderEdge.Bottom, Math.Abs(height - y), tolY),
            (BorderEdge.Left, Math.Abs(x), tolX),
            (BorderEdge.Right, Math.Abs(width - x), tolX),
        };
        var best = candidates
            .Where(c => c.Distance <= c.Tolerance)
            .OrderBy(c => c.Distance)
            .FirstOrDefault();
        if (best.Tolerance <= 0)
            return false;

        edge = best.Edge;
        return true;
    }

    public static StyleDiff CreateDiff(BorderDrawMode mode, BorderStyle style, CellColor color) => mode switch
    {
        BorderDrawMode.DrawGrid => BorderShortcutService.GetAllBorderDiff(style, color),
        BorderDrawMode.Erase => BorderShortcutService.GetClearBorderDiff(),
        BorderDrawMode.None => new StyleDiff(),
        BorderDrawMode.Draw => BorderShortcutService.GetAllBorderDiff(style, color),
        _ => ThrowInvalidMode<StyleDiff>(mode)
    };

    public static StyleDiff CreateCellDiff(
        BorderDrawMode mode,
        GridRange range,
        CellAddress address,
        BorderStyle style,
        CellColor color) => mode switch
    {
        BorderDrawMode.Draw => BorderShortcutService.GetOutlineBorderDiff(range, address, style, color),
        BorderDrawMode.DrawGrid => CreateDiff(mode, style, color),
        BorderDrawMode.Erase => CreateDiff(mode, style, color),
        BorderDrawMode.None => new StyleDiff(),
        _ => ThrowInvalidMode<StyleDiff>(mode)
    };

    public static string CommandTitle(BorderDrawMode mode) => mode switch
    {
        BorderDrawMode.Draw => "Draw Border",
        BorderDrawMode.DrawGrid => "Draw Border Grid",
        BorderDrawMode.Erase => "Erase Border",
        BorderDrawMode.None => "Border Draw",
        _ => ThrowInvalidMode<string>(mode)
    };

    private static BorderDrawWorkbookCommand CreateDrawBorderCommand(
        SheetId sheetId,
        GridRange range,
        BorderStyle style,
        CellColor color,
        Sheet? sheet)
    {
        // r164 remediation, dense whole-sheet enumeration: this builds one single-cell
        // ApplyStyleCommand per address, so an unbounded selection asked for up to 17,179,869,184
        // command objects on the synchronous UI thread. The two siblings that build per-cell border
        // commands the same way -- SelectionStyleCommandPlanner.CreateBorderCommands and
        // MainWindow.CellsCommands' CreateBorderCommands -- already clamp through
        // ApplyStyleCommand.StyleOnlyCreateZone ("this prevents creating millions of single-cell
        // commands"); this one never got it. The full range still feeds CreateCellDiff, so
        // outline-vs-inside edge decisions are unchanged.
        var iterRange = sheet is not null
            ? ApplyStyleCommand.StyleOnlyCreateZone(sheet, range) ?? range
            : range;

        var commands = iterRange
            .AllCells()
            .Select(address => (Address: address, Diff: CreateCellDiff(BorderDrawMode.Draw, range, address, style, color)))
            .Where(plan => BorderShortcutService.HasBorderChanges(plan.Diff))
            .Select(plan => (IWorkbookCommand)new ApplyStyleCommand(
                sheetId,
                new GridRange(plan.Address, plan.Address),
                plan.Diff))
            .ToList();

        return new BorderDrawWorkbookCommand(
            CommandTitle(BorderDrawMode.Draw),
            commands.Count == 1
                ? commands[0]
                : new CompositeWorkbookCommand(CommandTitle(BorderDrawMode.Draw), commands),
            commands.Count);
    }

    private static T ThrowInvalidMode<T>(BorderDrawMode mode) =>
        throw new ArgumentOutOfRangeException(nameof(mode), mode, null);

    private sealed class BorderDrawWorkbookCommand : IWorkbookCommand, IEstimatesMemory
    {
        private readonly IWorkbookCommand _inner;
        private readonly int _estimatedBytes;

        public BorderDrawWorkbookCommand(string label, IWorkbookCommand inner, long cellCount)
        {
            Label = label;
            _inner = inner;
            _estimatedBytes = (int)Math.Min(cellCount * 200, int.MaxValue);
        }

        public string Label { get; }

        public int EstimatedBytes => _estimatedBytes;

        public CommandOutcome Apply(ICommandContext ctx) => _inner.Apply(ctx);

        public void Revert(ICommandContext ctx) => _inner.Revert(ctx);
    }
}
