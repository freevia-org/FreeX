using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class AddSparklineCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly SparklineModel _sparkline;
    private bool _added;
    private readonly List<(int Index, SparklineModel Sparkline)> _replaced = [];

    public string Label => "Insert Sparkline";

    public AddSparklineCommand(
        SheetId sheetId,
        GridRange dataRange,
        CellAddress location,
        SparklineKind kind)
        : this(sheetId, dataRange, location, kind, groupId: 0)
    {
    }

    /// <summary>
    /// Creates a sparkline that is a member of a multi-sparkline group (Excel's "Insert Sparklines"
    /// dialog with a multi-row/column Location Range). Every member of the group must share the same
    /// nonzero <paramref name="groupId"/> so <c>XlsxSparklineMapper.Save</c> (which groups sparklines by
    /// <c>GroupId</c>) round-trips them as a single &lt;x14:sparklineGroup&gt; instead of one singleton
    /// group per sparkline.
    /// </summary>
    public AddSparklineCommand(
        SheetId sheetId,
        GridRange dataRange,
        CellAddress location,
        SparklineKind kind,
        int groupId)
    {
        _sheetId = sheetId;
        _sparkline = new SparklineModel
        {
            DataRange = dataRange,
            Location = location,
            Kind = kind,
            GroupId = groupId
        };
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (_sparkline.DataRange.Start.Sheet != _sparkline.DataRange.End.Sheet ||
            ctx.Workbook.GetSheet(_sparkline.DataRange.Start.Sheet) is null ||
            _sparkline.Location.Sheet != _sheetId)
        {
            return new CommandOutcome(false, "The sparkline source sheet must exist and its location must be on the target sheet.");
        }
        if (!SparklineRangeLimits.IsSupportedDataRange(_sparkline.DataRange))
        {
            return new CommandOutcome(
                false,
                $"Sparkline data range must contain {SparklineRangeLimits.MaxDataCellCount:N0} cells or fewer.");
        }
        if (!Enum.IsDefined(_sparkline.Kind))
            return new CommandOutcome(false, "Sparkline type is not supported.");

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.EditObjects) is { } protectedOutcome)
            return protectedOutcome;

        // A cell can display only one sparkline. Preserve any previous entries so
        // replacing a location remains reversible, including imported duplicates.
        _replaced.Clear();
        for (var index = 0; index < sheet.Sparklines.Count; index++)
            if (sheet.Sparklines[index].Location == _sparkline.Location)
                _replaced.Add((index, sheet.Sparklines[index]));
        for (var index = _replaced.Count - 1; index >= 0; index--)
            sheet.Sparklines.RemoveAt(_replaced[index].Index);
        sheet.Sparklines.Add(_sparkline);
        _added = true;
        return new CommandOutcome(true, AffectedCells: [_sparkline.Location]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_added)
            return;

        var sparklines = ctx.GetSheet(_sheetId).Sparklines;
        sparklines.Remove(_sparkline);
        foreach (var (index, sparkline) in _replaced)
            sparklines.Insert(Math.Min(index, sparklines.Count), sparkline);
        _replaced.Clear();
        _added = false;
    }
}

/// <summary>Changes source ranges for one or more existing sparklines as a single undoable edit.</summary>
public sealed class SetSparklineDataRangesCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly IReadOnlyDictionary<Guid, GridRange> _ranges;
    private Dictionary<Guid, GridRange>? _previous;

    public string Label => "Edit Sparkline Data";

    public SetSparklineDataRangesCommand(SheetId sheetId, IReadOnlyDictionary<Guid, GridRange> ranges)
    {
        _sheetId = sheetId;
        _ranges = new Dictionary<Guid, GridRange>(ranges);
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.EditObjects) is { } protectedOutcome)
            return protectedOutcome;
        var changes = new List<(SparklineModel Sparkline, GridRange Range)>();
        foreach (var (id, range) in _ranges)
        {
            var sparkline = sheet.Sparklines.FirstOrDefault(item => item.Id == id);
            if (sparkline is null || range.Start.Sheet != range.End.Sheet ||
                ctx.Workbook.GetSheet(range.Start.Sheet) is null || !SparklineRangeLimits.IsSupportedDataRange(range))
                return new CommandOutcome(false, "The sparkline or its source range is invalid.");
            if (sparkline.DataRange != range)
                changes.Add((sparkline, range));
        }
        if (changes.Count == 0)
            return new CommandOutcome(true, IsNoOp: true);

        _previous = changes.ToDictionary(item => item.Sparkline.Id, item => item.Sparkline.DataRange);
        foreach (var (sparkline, range) in changes)
            sparkline.DataRange = range;
        return new CommandOutcome(true, AffectedCells: changes.Select(item => item.Sparkline.Location).ToArray());
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previous is null)
            return;
        foreach (var sparkline in ctx.GetSheet(_sheetId).Sparklines)
            if (_previous.TryGetValue(sparkline.Id, out var range))
                sparkline.DataRange = range;
        _previous = null;
    }
}

/// <summary>
/// The editable display options of a sparkline: its kind, the marker/point emphasis flags, and an
/// optional series color. Captured as a snapshot so <see cref="ConfigureSparklineCommand"/> can apply
/// a new set and restore the previous one on undo.
/// </summary>
public readonly record struct SparklineSettings(
    SparklineKind Kind,
    bool ShowMarkers,
    bool ShowHighPoint,
    bool ShowLowPoint,
    bool ShowFirstPoint,
    bool ShowLastPoint,
    bool ShowNegativePoints,
    CellColor? SeriesColor)
{
    public static SparklineSettings Capture(SparklineModel sparkline)
    {
        ArgumentNullException.ThrowIfNull(sparkline);
        return new SparklineSettings(
            sparkline.Kind,
            sparkline.ShowMarkers,
            sparkline.ShowHighPoint,
            sparkline.ShowLowPoint,
            sparkline.ShowFirstPoint,
            sparkline.ShowLastPoint,
            sparkline.ShowNegativePoints,
            sparkline.SeriesColor);
    }

    public void ApplyTo(SparklineModel sparkline)
    {
        ArgumentNullException.ThrowIfNull(sparkline);
        sparkline.Kind = Kind;
        sparkline.ShowMarkers = ShowMarkers;
        sparkline.ShowHighPoint = ShowHighPoint;
        sparkline.ShowLowPoint = ShowLowPoint;
        sparkline.ShowFirstPoint = ShowFirstPoint;
        sparkline.ShowLastPoint = ShowLastPoint;
        sparkline.ShowNegativePoints = ShowNegativePoints;
        sparkline.SeriesColor = SeriesColor;
    }
}

/// <summary>Rendering options shared by the members of a sparkline group.</summary>
public readonly record struct SparklineDisplayOptions(bool ShowAxis, bool DisplayHidden, bool RightToLeft,
    SparklineEmptyCellDisplay EmptyCells)
{
    public static SparklineDisplayOptions Capture(SparklineModel sparkline) =>
        new(sparkline.ShowAxis, sparkline.DisplayHidden, sparkline.RightToLeft, sparkline.DisplayEmptyCellsAs);

    public void ApplyTo(SparklineModel sparkline)
    {
        sparkline.ShowAxis = ShowAxis;
        sparkline.DisplayHidden = DisplayHidden;
        sparkline.RightToLeft = RightToLeft;
        sparkline.DisplayEmptyCellsAs = EmptyCells;
    }
}

public readonly record struct SparklineAxisOptions(SparklineAxisScaling MinimumType, double? Minimum,
    SparklineAxisScaling MaximumType, double? Maximum, GridRange? DateRange)
{
    public static SparklineAxisOptions Capture(SparklineModel item) =>
        new(item.MinAxisType, item.ManualMin, item.MaxAxisType, item.ManualMax, item.DateAxisRange);

    public void ApplyTo(SparklineModel item)
    {
        item.MinAxisType = MinimumType;
        item.ManualMin = Minimum;
        item.MaxAxisType = MaximumType;
        item.ManualMax = Maximum;
        item.DateAxisRange = DateRange;
    }

    public bool HasValidBounds =>
        Enum.IsDefined(MinimumType) && Enum.IsDefined(MaximumType) &&
        (MinimumType != SparklineAxisScaling.Custom || Minimum is { } min && double.IsFinite(min)) &&
        (MaximumType != SparklineAxisScaling.Custom || Maximum is { } max && double.IsFinite(max)) &&
        (MinimumType != SparklineAxisScaling.Custom || MaximumType != SparklineAxisScaling.Custom || Minimum < Maximum);

    /// <summary>The date axis must be a single row or column matching every group member's source length.</summary>
    public bool HasValidDateRange(Workbook workbook, IEnumerable<GridRange> dataRanges)
    {
        if (DateRange is not { } dates)
            return true;

        return dates.Start.Sheet == dates.End.Sheet &&
            workbook.GetSheet(dates.Start.Sheet) is not null &&
            SparklineRangeLimits.IsSupportedDataRange(dates) &&
            (dates.Start.Row == dates.End.Row || dates.Start.Col == dates.End.Col) &&
            dataRanges.All(range => range.CellCount == dates.CellCount);
    }
}

/// <summary>Changes axis settings for the selected sparkline group with per-member undo.</summary>
public sealed class SetSparklineAxisOptionsCommand(SheetId sheetId, Guid sparklineId, SparklineAxisOptions options)
    : IWorkbookCommand
{
    private Dictionary<Guid, SparklineAxisOptions>? _previous;
    public string Label => "Edit Sparkline Axis";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (!options.HasValidBounds)
            return new CommandOutcome(false, "Sparkline axis bounds are invalid.");
        var sheet = ctx.GetSheet(sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.EditObjects) is { } protectedOutcome)
            return protectedOutcome;
        var selected = sheet.Sparklines.FirstOrDefault(item => item.Id == sparklineId);
        if (selected is null)
            return new CommandOutcome(false, "The sparkline to edit was not found.");
        var group = sheet.Sparklines.Where(item => item.Id == sparklineId ||
            selected.GroupId != 0 && item.GroupId == selected.GroupId).ToArray();
        if (!options.HasValidDateRange(ctx.Workbook, group.Select(item => item.DataRange)))
            return new CommandOutcome(false, "The date axis must be a single row or column matching each sparkline's data length.");
        var changed = group.Where(item => SparklineAxisOptions.Capture(item) != options).ToArray();
        if (changed.Length == 0)
            return new CommandOutcome(true, IsNoOp: true);
        _previous = changed.ToDictionary(item => item.Id, SparklineAxisOptions.Capture);
        foreach (var item in changed)
            options.ApplyTo(item);
        return new CommandOutcome(true, AffectedCells: changed.Select(item => item.Location).ToArray());
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previous is null)
            return;
        foreach (var item in ctx.GetSheet(sheetId).Sparklines)
            if (_previous.TryGetValue(item.Id, out var previous))
                previous.ApplyTo(item);
        _previous = null;
    }
}

/// <summary>Updates rendering options for the selected sparkline and its group.</summary>
public sealed class SetSparklineDisplayOptionsCommand(SheetId sheetId, Guid sparklineId, SparklineDisplayOptions options)
    : IWorkbookCommand
{
    private Dictionary<Guid, SparklineDisplayOptions>? _previous;
    public string Label => "Edit Sparkline Display";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (!Enum.IsDefined(options.EmptyCells))
            return new CommandOutcome(false, "The empty cell display option is invalid.");
        var sheet = ctx.GetSheet(sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.EditObjects) is { } protectedOutcome)
            return protectedOutcome;
        var selected = sheet.Sparklines.FirstOrDefault(item => item.Id == sparklineId);
        if (selected is null)
            return new CommandOutcome(false, "The sparkline to edit was not found.");
        var changed = sheet.Sparklines.Where(item => (item.Id == sparklineId ||
            (selected.GroupId != 0 && item.GroupId == selected.GroupId)) &&
            SparklineDisplayOptions.Capture(item) != options).ToArray();
        if (changed.Length == 0)
            return new CommandOutcome(true, IsNoOp: true);
        _previous = changed.ToDictionary(item => item.Id, SparklineDisplayOptions.Capture);
        foreach (var item in changed)
            options.ApplyTo(item);
        return new CommandOutcome(true, AffectedCells: changed.Select(item => item.Location).ToArray());
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previous is null)
            return;
        foreach (var item in ctx.GetSheet(sheetId).Sparklines)
            if (_previous.TryGetValue(item.Id, out var previous))
                previous.ApplyTo(item);
        _previous = null;
    }
}

/// <summary>
/// Changes the type / marker / point-emphasis / color options of an existing sparkline (identified by
/// its id) in place, snapshotting the previous settings so the edit undoes cleanly. The data range and
/// location are left untouched — those are set at insert time.
/// </summary>
public sealed class ConfigureSparklineCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly Guid _sparklineId;
    private readonly SparklineSettings _settings;
    private SparklineSettings _previous;
    private bool _applied;

    public string Label => "Edit Sparkline";

    public ConfigureSparklineCommand(SheetId sheetId, Guid sparklineId, SparklineSettings settings)
    {
        _sheetId = sheetId;
        _sparklineId = sparklineId;
        _settings = settings;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (!Enum.IsDefined(_settings.Kind))
            return new CommandOutcome(false, "Sparkline type is not supported.");

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.EditObjects) is { } protectedOutcome)
            return protectedOutcome;

        var sparkline = sheet.Sparklines.FirstOrDefault(s => s.Id == _sparklineId);
        if (sparkline is null)
            return new CommandOutcome(false, "The sparkline to edit was not found.");

        // r219: the strongest form this guard can take. SparklineSettings is a readonly record
        // struct and Capture/ApplyTo are visibly inverse over the same eight members, so comparing a
        // fresh Capture against the request is a COMPLETE mirror by construction -- it cannot drift
        // out of step with what ApplyTo writes the way a hand-listed field comparison can. The Format
        // Sparkline dialog pre-fills every one of those controls, so OK-without-editing lands here.
        var current = SparklineSettings.Capture(sparkline);
        if (current == _settings)
            return new CommandOutcome(true, IsNoOp: true);

        _previous = current;
        _settings.ApplyTo(sparkline);
        _applied = true;
        return new CommandOutcome(true, AffectedCells: [sparkline.Location]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied)
            return;

        var sparkline = ctx.GetSheet(_sheetId).Sparklines.FirstOrDefault(s => s.Id == _sparklineId);
        if (sparkline is not null)
            _previous.ApplyTo(sparkline);
        _applied = false;
    }
}

/// <summary>
/// Removes a sparkline (identified by its id) from a sheet, remembering its position so an undo
/// re-inserts it at the same index with the same model instance.
/// </summary>
public sealed class ClearSparklineCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly Guid _sparklineId;
    private SparklineModel? _removed;
    private int _removedIndex = -1;

    public string Label => "Clear Sparkline";

    public ClearSparklineCommand(SheetId sheetId, Guid sparklineId)
    {
        _sheetId = sheetId;
        _sparklineId = sparklineId;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.EditObjects) is { } protectedOutcome)
            return protectedOutcome;

        var index = -1;
        for (var i = 0; i < sheet.Sparklines.Count; i++)
        {
            if (sheet.Sparklines[i].Id == _sparklineId)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
            return new CommandOutcome(false, "The sparkline to clear was not found.");

        _removed = sheet.Sparklines[index];
        _removedIndex = index;
        sheet.Sparklines.RemoveAt(index);
        return new CommandOutcome(true, AffectedCells: [_removed.Location]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_removed is null)
            return;

        var sparklines = ctx.GetSheet(_sheetId).Sparklines;
        var index = Math.Clamp(_removedIndex, 0, sparklines.Count);
        sparklines.Insert(index, _removed);
        _removed = null;
        _removedIndex = -1;
    }
}
