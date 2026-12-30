using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class PasteColumnWidthsCommand : IWorkbookCommand, IRowColumnLayoutCommand
{
    private readonly SheetId _sheetId;
    private readonly GridRange _sourceRange;
    private readonly uint _destinationStartCol;
    private readonly uint? _destinationColCount;
    private readonly IReadOnlyList<GridRange>? _sourceAreas;
    private readonly IReadOnlyList<GridRange>? _destinationAreas;
    private Dictionary<uint, double?>? _previousWidths;
    private HashSet<uint>? _previousEntryWidenedColumns;

    public string Label => "Paste Column Widths";

    public PasteColumnWidthsCommand(SheetId sheetId, GridRange sourceRange, uint destinationStartCol)
    {
        _sheetId = sheetId;
        _sourceRange = sourceRange;
        _destinationStartCol = destinationStartCol;
    }

    public PasteColumnWidthsCommand(SheetId sheetId, GridRange sourceRange, uint destinationStartCol,
        uint destinationColCount, IReadOnlyList<GridRange>? sourceAreas = null)
        : this(sheetId, sourceRange, destinationStartCol)
    {
        _destinationColCount = destinationColCount;
        _sourceAreas = sourceAreas is { Count: > 1 } ? sourceAreas : null;
    }

    public PasteColumnWidthsCommand(SheetId sheetId, GridRange sourceRange,
        IReadOnlyList<GridRange> destinationAreas, IReadOnlyList<GridRange>? sourceAreas = null)
        : this(sheetId, sourceRange, 0)
    {
        _destinationAreas = destinationAreas;
        _sourceAreas = sourceAreas is { Count: > 1 } ? sourceAreas : null;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (_sourceRange.Start.Sheet != _sourceRange.End.Sheet)
            return new CommandOutcome(false, "Source range must be on one sheet.");
        if (_destinationAreas is { } areas && areas.Any(area => area.Start.Sheet != _sheetId || area.End.Sheet != _sheetId))
            return new CommandOutcome(false, "Destination areas must be on the target sheet.");

        var sourceSheet = ctx.GetSheet(_sourceRange.Start.Sheet);
        var targetSheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(targetSheet, SheetProtectionPermission.FormatColumns) is { } protectedOutcome)
            return protectedOutcome;

        var mappings = EnumerateMappings().ToArray();
        _previousWidths = mappings.Select(mapping => mapping.Destination).Distinct()
            .ToDictionary(col => col, col => targetSheet.ColumnWidths.TryGetValue(col, out var width) ? (double?)width : null);
        _previousEntryWidenedColumns = _previousWidths.Keys.Where(targetSheet.EntryWidenedColumns.Contains).ToHashSet();
        // Snapshot source widths before writing, including when a destination overlaps the source.
        var sourceWidths = mappings.Select(mapping => mapping.Source).Distinct()
            .ToDictionary(col => col, col => sourceSheet.ColumnWidths.TryGetValue(col, out var width) ? (double?)width : null);
        foreach (var (sourceCol, destinationCol) in mappings)
        {
            targetSheet.EntryWidenedColumns.Remove(destinationCol);
            if (sourceWidths[sourceCol] is { } width)
                targetSheet.ColumnWidths[destinationCol] = width;
            else
                targetSheet.ColumnWidths.Remove(destinationCol);
        }

        return new CommandOutcome(true, IsNoOp: NothingChanged(targetSheet));
    }

    private bool NothingChanged(Sheet sheet)
    {
        return _previousWidths is null || (_previousEntryWidenedColumns?.Count ?? 0) == 0 && _previousWidths.All(pair =>
            (sheet.ColumnWidths.TryGetValue(pair.Key, out var width) ? (double?)width : null) == pair.Value);
    }

    private IEnumerable<(uint Source, uint Destination)> EnumerateMappings()
    {
        var targets = _destinationAreas is { } areas
            ? areas.Select(area => (Start: area.Start.Col, Count: area.ColCount))
            : new[] { (Start: _destinationStartCol, Count: Math.Max(_destinationColCount ?? 0, _sourceRange.ColCount)) };
        foreach (var (start, count) in targets)
        {
            var sourceCount = _sourceRange.ColCount;
            for (uint tile = 0; tile + sourceCount <= Math.Max(count, sourceCount); tile += sourceCount)
            for (uint offset = 0; offset < sourceCount; offset++)
            {
                var source = _sourceRange.Start.Col + offset;
                // Leave gaps between copied source areas untouched.
                if (_sourceAreas is { } sourceAreas && !sourceAreas.Any(area => source >= area.Start.Col && source <= area.End.Col))
                    continue;
                yield return (source, start + tile + offset);
            }
        }
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previousWidths is null)
            return;
        var sheet = ctx.GetSheet(_sheetId);
        if (_previousEntryWidenedColumns is not null)
            sheet.EntryWidenedColumns.UnionWith(_previousEntryWidenedColumns);
        foreach (var (col, width) in _previousWidths)
        {
            if (width is { } value)
                sheet.ColumnWidths[col] = value;
            else
                sheet.ColumnWidths.Remove(col);
        }
    }
}
