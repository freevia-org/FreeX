using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Data > Outline > Group > Auto Outline. Detects summary rows/columns (formulas that reference at
/// least two cells of the SAME column above/below, or the SAME row left/right of them, as one-cell
/// wide ranges or single-cell references), replaces the sheet's (or the selection's) outline with the
/// detected groups and, like Excel, flips the sheet's summary-below/summary-right setting to the
/// direction of the first summary it finds on each axis.
/// </summary>
/// <remarks>
/// Measured against Excel: the detail group of a summary at row r spans from the first referenced
/// row to r-1 (gaps included); a summary that references another summary extends its group to cover
/// that summary's detail (nesting); formulas whose ranges are wider than one column, that reference
/// other sheets, or that go the opposite direction of the first summary found are ignored; nothing
/// found fails with "Cannot create an outline.".
/// </remarks>
public sealed class AutoOutlineCommand : IWorkbookCommand
{
    public const string NothingFoundMessage = "Cannot create an outline.";
    private const int MaxDepth = 7;

    private readonly SheetId _sheetId;
    private readonly GridRange? _scope;

    private Dictionary<uint, int>? _previousRowLevels;
    private Dictionary<uint, int>? _previousColumnLevels;
    private HashSet<uint>? _previousGroupHiddenRows;
    private HashSet<uint>? _previousGroupHiddenColumns;
    private HashSet<uint>? _previousCollapsedAnchorRows;
    private HashSet<uint>? _previousCollapsedAnchorColumns;
    private bool? _previousSummaryBelow;
    private bool? _previousSummaryRight;

    public string Label => "Auto Outline";

    /// <param name="scope">The selection to outline; null (or a single cell) outlines the whole sheet.</param>
    public AutoOutlineCommand(SheetId sheetId, GridRange? scope = null)
    {
        _sheetId = sheetId;
        _scope = scope is { } r && r.Start == r.End ? null : scope;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.FormatRows) is { } rowsBlocked)
            return rowsBlocked;
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.FormatColumns) is { } columnsBlocked)
            return columnsBlocked;

        var rowCandidates = new List<Candidate>();
        var columnCandidates = new List<Candidate>();
        var formulaCells = sheet.EnumerateFormulaCells()
            .Where(a => _scope is not { } s || (a.Row >= s.Start.Row && a.Row <= s.End.Row && a.Col >= s.Start.Col && a.Col <= s.End.Col))
            .OrderBy(a => a.Row).ThenBy(a => a.Col)
            .ToList();
        foreach (var address in formulaCells)
        {
            var regions = FormulaAuditingService.GetDirectPrecedentRegions(ctx.Workbook, address);
            if (regions.Count == 0)
                continue;
            if (TryBuildCandidate(sheet.Id, address.Row, address.Col, regions, rows: true) is { } rowCandidate)
                rowCandidates.Add(rowCandidate);
            if (TryBuildCandidate(sheet.Id, address.Col, address.Row, regions, rows: false) is { } columnCandidate)
                columnCandidates.Add(columnCandidate);
        }

        var rowGroups = BuildGroups(rowCandidates, out var summaryBelow);
        var columnGroups = BuildGroups(columnCandidates, out var summaryRight);
        if (rowGroups.Count == 0 && columnGroups.Count == 0)
            return new CommandOutcome(false, NothingFoundMessage);

        _previousRowLevels = new Dictionary<uint, int>(sheet.RowOutlineLevels);
        _previousColumnLevels = new Dictionary<uint, int>(sheet.ColOutlineLevels);
        _previousGroupHiddenRows = [.. sheet.GroupHiddenRows];
        _previousGroupHiddenColumns = [.. sheet.GroupHiddenCols];
        _previousCollapsedAnchorRows = [.. sheet.CollapsedAnchorRows];
        _previousCollapsedAnchorColumns = [.. sheet.CollapsedAnchorCols];
        _previousSummaryBelow = sheet.OutlineSummaryBelow;
        _previousSummaryRight = sheet.OutlineSummaryRight;

        // Excel rebuilds the outline from scratch (an existing manual group inside the target is
        // dropped); a selection only replaces the part of the outline it covers.
        ClearAxis(sheet.RowOutlineLevels, sheet.GroupHiddenRows, sheet.CollapsedAnchorRows,
            _scope is { } rs ? rs.Start.Row : 1, _scope is { } re ? re.End.Row : uint.MaxValue);
        ClearAxis(sheet.ColOutlineLevels, sheet.GroupHiddenCols, sheet.CollapsedAnchorCols,
            _scope is { } cs ? cs.Start.Col : 1, _scope is { } ce ? ce.End.Col : uint.MaxValue);

        if (rowGroups.Count > 0)
        {
            sheet.OutlineSummaryBelow = summaryBelow;
            ApplyLevels(sheet.RowOutlineLevels, rowGroups);
        }

        if (columnGroups.Count > 0)
        {
            sheet.OutlineSummaryRight = summaryRight;
            ApplyLevels(sheet.ColOutlineLevels, columnGroups);
        }

        PruneHidden(sheet.RowOutlineLevels, sheet.GroupHiddenRows, sheet.CollapsedAnchorRows,
            _scope is { } prs ? prs.Start.Row : 1, _scope is { } pre ? pre.End.Row : uint.MaxValue);
        PruneHidden(sheet.ColOutlineLevels, sheet.GroupHiddenCols, sheet.CollapsedAnchorCols,
            _scope is { } pcs ? pcs.Start.Col : 1, _scope is { } pce ? pce.End.Col : uint.MaxValue);

        // Re-running Auto Outline over an outline it already produced changes nothing; say so, so the
        // command bus does not push an undo entry (which would discard a redo the user still has).
        var unchanged =
            sheet.RowOutlineLevels.Count == _previousRowLevels.Count && !sheet.RowOutlineLevels.Except(_previousRowLevels).Any() &&
            sheet.ColOutlineLevels.Count == _previousColumnLevels.Count && !sheet.ColOutlineLevels.Except(_previousColumnLevels).Any() &&
            sheet.GroupHiddenRows.SetEquals(_previousGroupHiddenRows) && sheet.GroupHiddenCols.SetEquals(_previousGroupHiddenColumns) &&
            sheet.CollapsedAnchorRows.SetEquals(_previousCollapsedAnchorRows) && sheet.CollapsedAnchorCols.SetEquals(_previousCollapsedAnchorColumns) &&
            sheet.OutlineSummaryBelow == _previousSummaryBelow && sheet.OutlineSummaryRight == _previousSummaryRight;
        return new CommandOutcome(true, IsNoOp: unchanged);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previousRowLevels is null || _previousColumnLevels is null ||
            _previousGroupHiddenRows is null || _previousGroupHiddenColumns is null ||
            _previousCollapsedAnchorRows is null || _previousCollapsedAnchorColumns is null)
        {
            return;
        }

        var sheet = ctx.GetSheet(_sheetId);
        Restore(sheet.RowOutlineLevels, _previousRowLevels);
        Restore(sheet.ColOutlineLevels, _previousColumnLevels);
        Restore(sheet.GroupHiddenRows, _previousGroupHiddenRows);
        Restore(sheet.GroupHiddenCols, _previousGroupHiddenColumns);
        Restore(sheet.CollapsedAnchorRows, _previousCollapsedAnchorRows);
        Restore(sheet.CollapsedAnchorCols, _previousCollapsedAnchorColumns);
        sheet.OutlineSummaryBelow = _previousSummaryBelow;
        sheet.OutlineSummaryRight = _previousSummaryRight;
    }

    private static void Restore(Dictionary<uint, int> target, Dictionary<uint, int> source)
    {
        target.Clear();
        foreach (var (key, value) in source)
            target[key] = value;
    }

    private static void Restore(HashSet<uint> target, HashSet<uint> source)
    {
        target.Clear();
        foreach (var value in source)
            target.Add(value);
    }

    private static void ClearAxis(
        Dictionary<uint, int> levels,
        HashSet<uint> groupHidden,
        HashSet<uint> anchors,
        uint from,
        uint to)
    {
        foreach (var key in levels.Keys.Where(k => k >= from && k <= to).ToList())
            levels.Remove(key);
        // Excel keeps rows hidden when Auto Outline replaces a collapsed outline; hidden state is
        // pruned after the new levels are applied (see PruneHidden), not cleared here.
    }

    private static void PruneHidden(Dictionary<uint, int> levels, HashSet<uint> groupHidden, HashSet<uint> anchors, uint from, uint to)
    {
        groupHidden.RemoveWhere(k => k >= from && k <= to && !levels.ContainsKey(k));
        anchors.RemoveWhere(k => k >= from && k <= to && !groupHidden.Contains(k - 1) && !groupHidden.Contains(k + 1));
    }

    private static void ApplyLevels(Dictionary<uint, int> levels, IReadOnlyList<(uint Start, uint End)> groups)
    {
        var depth = new SortedDictionary<uint, int>();
        foreach (var (start, end) in groups)
        {
            for (var i = start; i <= end; i++)
                depth[i] = depth.TryGetValue(i, out var d) ? d + 1 : 1;
        }

        foreach (var (index, d) in depth)
            levels[index] = Math.Min(d, MaxDepth);
    }

    /// <summary>One formula that looks like a summary of a run of cells along an axis.</summary>
    private sealed record Candidate(uint Summary, List<(uint Lo, uint Hi)> Spans);

    /// <summary>
    /// A formula is a summary on the row axis when every precedent on its own sheet that lies in its
    /// column is a one-column range (or cell) strictly above or below it, and together they cover at
    /// least two cells. Column axis is the same with rows and columns exchanged.
    /// </summary>
    private static Candidate? TryBuildCandidate(
        SheetId sheetId,
        uint summaryIndex,
        uint lineIndex,
        IReadOnlyList<GridRange> regions,
        bool rows)
    {
        var spans = new List<(uint Lo, uint Hi)>();
        long cells = 0;
        foreach (var region in regions)
        {
            if (region.Start.Sheet != sheetId)
                return null;
            var fixedLo = rows ? region.Start.Col : region.Start.Row;
            var fixedHi = rows ? region.End.Col : region.End.Row;
            if (fixedLo != fixedHi)
                return null;
            if (fixedLo != lineIndex)
                continue;
            var lo = rows ? region.Start.Row : region.Start.Col;
            var hi = rows ? region.End.Row : region.End.Col;
            spans.Add((lo, hi));
            cells += hi - lo + 1;
        }

        if (cells < 2)
            return null;
        var allBefore = spans.All(s => s.Hi < summaryIndex);
        var allAfter = spans.All(s => s.Lo > summaryIndex);
        return allBefore || allAfter ? new Candidate(summaryIndex, spans) : null;
    }

    private static List<(uint Start, uint End)> BuildGroups(List<Candidate> candidates, out bool summaryFirstDirectionBelow)
    {
        summaryFirstDirectionBelow = true;
        if (candidates.Count == 0)
            return [];

        // The first summary found (top-to-bottom / left-to-right) fixes the direction for the axis.
        var first = candidates.OrderBy(c => c.Summary).First();
        var below = first.Spans.All(s => s.Hi < first.Summary);
        summaryFirstDirectionBelow = below;
        var matching = candidates
            .Where(c => below ? c.Spans.All(s => s.Hi < c.Summary) : c.Spans.All(s => s.Lo > c.Summary))
            .GroupBy(c => c.Summary)
            .OrderBy(g => below ? g.Key : uint.MaxValue - g.Key)
            .ToList();

        // Detail extent per summary, extended over the detail of any summary it references.
        var extents = new Dictionary<uint, (uint Start, uint End)>();
        foreach (var group in matching)
        {
            var summary = group.Key;
            uint start = below ? uint.MaxValue : summary + 1;
            uint end = below ? summary - 1 : 0;
            foreach (var span in group.SelectMany(c => c.Spans))
            {
                if (below)
                    start = Math.Min(start, span.Lo);
                else
                    end = Math.Max(end, span.Hi);

                foreach (var (referenced, extent) in extents)
                {
                    if (referenced < span.Lo || referenced > span.Hi)
                        continue;
                    if (below)
                        start = Math.Min(start, extent.Start);
                    else
                        end = Math.Max(end, extent.End);
                }
            }

            extents[summary] = (start, end);
        }

        return extents.Values.Distinct().ToList();
    }
}
