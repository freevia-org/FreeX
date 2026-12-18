using FreeX.Core.Calc.AnalysisToolPak;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Writes a Data Analysis tool's output table, either at a top-left cell of an existing sheet
/// (Excel's "Output Range") or at A1 of a new worksheet inserted before a given sheet
/// (Excel's "New Worksheet Ply"). One undo step reverts the whole output.
/// </summary>
public sealed class AnalysisToolOutputCommand : IWorkbookCommand, IEstimatesMemory
{
    private readonly AnalysisOutputGrid _output;
    private readonly CellAddress? _outputTopLeft;
    private readonly SheetId? _newSheetBefore;
    private readonly string? _newSheetName;
    private readonly List<(CellAddress Address, Cell? OldCell)> _previous = [];
    private SheetId? _addedSheetId;
    private IReadOnlyList<AnalysisChartRequest> _chartRequests = [];
    private AnalysisChartInput? _chartInput;
    private AnalysisChartInput? _chartSecondInput;
    private readonly List<Guid> _chartIds = [];
    private readonly List<ChartModel> _addedCharts = [];

    public string Label { get; }

    public int EstimatedBytes => (int)Math.Min(int.MaxValue, 256L + (long)_output.RowCount * _output.ColumnCount * 96);

    /// <summary>Writes into an existing sheet, with the table's top-left cell at <paramref name="outputTopLeft"/>.</summary>
    public AnalysisToolOutputCommand(string label, AnalysisOutputGrid output, CellAddress outputTopLeft)
    {
        Label = string.IsNullOrWhiteSpace(label) ? "Data Analysis" : label;
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _outputTopLeft = outputTopLeft;
    }

    /// <summary>
    /// Inserts a new worksheet before <paramref name="insertBefore"/> and writes the table at A1.
    /// A blank <paramref name="newSheetName"/> takes the first free default name (Sheet1, Sheet2...).
    /// </summary>
    public AnalysisToolOutputCommand(string label, AnalysisOutputGrid output, SheetId insertBefore, string? newSheetName)
    {
        Label = string.IsNullOrWhiteSpace(label) ? "Data Analysis" : label;
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _newSheetBefore = insertBefore;
        _newSheetName = string.IsNullOrWhiteSpace(newSheetName) ? null : newSheetName.Trim();
    }

    /// <summary>
    /// Also embeds the tool's charts (Chart Output, Regression plots) beside the table. The inputs
    /// say where series drawn from the input ranges live. Call before the command is first applied.
    /// </summary>
    public AnalysisToolOutputCommand WithCharts(
        IReadOnlyList<AnalysisChartRequest> charts,
        AnalysisChartInput? input,
        AnalysisChartInput? secondInput)
    {
        _chartRequests = charts ?? [];
        _chartInput = input;
        _chartSecondInput = secondInput;
        return this;
    }

    /// <summary>The charts the last Apply embedded.</summary>
    public IReadOnlyList<ChartModel> AddedCharts => _addedCharts;

    public bool CreatesCharts => _chartRequests.Count > 0;

    /// <summary>The sheet the output went to (the new sheet for New Worksheet Ply), once applied.</summary>
    public SheetId? OutputSheetId { get; private set; }

    /// <summary>The range the output table covers, once applied.</summary>
    public GridRange? OutputRange { get; private set; }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        _previous.Clear();
        _addedCharts.Clear();
        if (_output.RowCount == 0 || _output.ColumnCount == 0)
            return new CommandOutcome(false, "The analysis produced no output.");

        Sheet sheet;
        uint top;
        uint left;
        if (_outputTopLeft is { } anchor)
        {
            var target = ctx.Workbook.GetSheet(anchor.Sheet);
            if (target is null)
                return CommandGuards.RejectTargetSheetNotFound();
            if (anchor.Row + (uint)_output.RowCount - 1 > CellAddress.MaxRow || anchor.Col + (uint)_output.ColumnCount - 1 > CellAddress.MaxCol)
                return new CommandOutcome(false, "Output range extends beyond the worksheet.");
            if (_chartRequests.Count > 0 &&
                CommandGuards.RejectIfProtectedWithoutPermission(target, SheetProtectionPermission.EditObjects) is { } chartBlocked)
                return chartBlocked;
            if (target.IsProtected && RangeAt(target.Id, anchor.Row, anchor.Col).AllCells()
                    .Any(address => !CommandGuards.CanEditCell(ctx.Workbook, target, address)))
                return CommandGuards.RejectSheetProtected();
            sheet = target;
            top = anchor.Row;
            left = anchor.Col;

            // Re-running a tool on unchanged data into the same range writes exactly what is there
            // (a run with chart output still adds its charts, as Excel's does).
            if (_chartRequests.Count == 0 && OutputAlreadyPresent(ctx.Workbook, sheet, top, left))
            {
                OutputSheetId = sheet.Id;
                OutputRange = RangeAt(sheet.Id, top, left);
                return new CommandOutcome(true, IsNoOp: true);
            }
        }
        else
        {
            if (CommandGuards.RejectIfWorkbookStructureProtected(ctx.Workbook) is { } structureOutcome)
                return structureOutcome;
            var name = _newSheetName ?? DefaultSheetName(ctx.Workbook);
            if (ctx.Workbook.ValidateSheetName(name) is { } invalid)
                return new CommandOutcome(false, invalid);
            var index = _newSheetBefore is { } before && ctx.Workbook.IndexOfSheet(before) is var i && i >= 0
                ? i
                : ctx.Workbook.Sheets.Count;
            if (_addedSheetId is { } existingId)
            {
                // Redo: re-create the sheet under the id the first Apply minted.
                sheet = new Sheet(existingId, name);
                ctx.Workbook.InsertSheet(index, sheet);
            }
            else
            {
                sheet = ctx.Workbook.InsertSheet(index, name);
                _addedSheetId = sheet.Id;
            }

            sheet.ResetViewStateToA1();
            top = 1;
            left = 1;
        }

        var affected = new List<CellAddress>(_output.RowCount * _output.ColumnCount);
        for (var r = 0; r < _output.RowCount; r++)
        {
            for (var c = 0; c < _output.ColumnCount; c++)
            {
                var address = new CellAddress(sheet.Id, top + (uint)r, left + (uint)c);
                var old = sheet.GetCell(address);
                if (_addedSheetId is null)
                    _previous.Add((address, old?.Clone()));
                WriteCell(ctx.Workbook, sheet, address, old, _output[r, c]);
                affected.Add(address);
            }
        }

        AddCharts(sheet, top, left);
        OutputSheetId = sheet.Id;
        OutputRange = RangeAt(sheet.Id, top, left);
        return new CommandOutcome(true, AffectedCells: affected);
    }

    private void AddCharts(Sheet sheet, uint top, uint left)
    {
        if (_chartRequests.Count == 0)
            return;
        var charts = AnalysisChartPlanner.Plan(_chartRequests, _output, sheet, top, left, _chartInput, _chartSecondInput, _chartIds);
        for (var i = 0; i < charts.Count; i++)
        {
            // Redo re-creates each chart under the id the first Apply minted.
            if (i >= _chartIds.Count)
                _chartIds.Add(charts[i].Id);
            charts[i].Name ??= UniqueChartName(sheet);
            sheet.Charts.Add(charts[i]);
            _addedCharts.Add(charts[i]);
        }
    }

    private static string UniqueChartName(Sheet sheet)
    {
        for (var index = sheet.Charts.Count + 1; ; index++)
        {
            var name = $"Chart {index}";
            if (!sheet.Charts.Any(chart => string.Equals(chart.Name, name, StringComparison.OrdinalIgnoreCase)))
                return name;
        }
    }

    private GridRange RangeAt(SheetId sheetId, uint top, uint left) => new(
        new CellAddress(sheetId, top, left),
        new CellAddress(sheetId, top + (uint)_output.RowCount - 1, left + (uint)_output.ColumnCount - 1));

    private bool OutputAlreadyPresent(Workbook workbook, Sheet sheet, uint top, uint left)
    {
        for (var r = 0; r < _output.RowCount; r++)
        {
            for (var c = 0; c < _output.ColumnCount; c++)
            {
                var cell = sheet.GetCell(new CellAddress(sheet.Id, top + (uint)r, left + (uint)c));
                var expected = _output[r, c];
                if (expected.Kind == AnalysisOutputCellKind.Blank)
                {
                    if (cell is not null && (cell.HasFormula || cell.Value is not BlankValue))
                        return false;
                    continue;
                }

                if (cell is null)
                    return false;
                if (expected.Kind == AnalysisOutputCellKind.Formula)
                {
                    if (!string.Equals(cell.FormulaText, expected.Text, StringComparison.Ordinal))
                        return false;
                }
                else if (cell.HasFormula || cell.Value != expected.ToScalarValue())
                {
                    return false;
                }

                if (expected.NumberFormat is { } format
                    && !string.Equals(workbook.GetStyle(cell.StyleId).NumberFormat, format, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        return true;
    }

    public void Revert(ICommandContext ctx)
    {
        if (_outputTopLeft is null)
        {
            if (_addedSheetId is { } added)
                ctx.Workbook.RemoveSheet(added);
            return;
        }

        var sheet = ctx.Workbook.GetSheet(_outputTopLeft.Value.Sheet);
        if (sheet is null)
            return;
        foreach (var chart in _addedCharts)
            sheet.Charts.Remove(chart);
        _addedCharts.Clear();
        for (var i = _previous.Count - 1; i >= 0; i--)
        {
            var (address, oldCell) = _previous[i];
            if (oldCell is null)
                sheet.ClearCell(address);
            else
                sheet.SetCell(address, oldCell.Clone());
        }
    }

    private static void WriteCell(Workbook workbook, Sheet sheet, CellAddress address, Cell? old, AnalysisOutputCell value)
    {
        var styleId = old?.StyleId ?? StyleId.Default;
        if (value.Kind == AnalysisOutputCellKind.Blank)
        {
            if (old is null)
                return;
            sheet.SetCell(address, new Cell { StyleId = styleId });
            return;
        }

        var cell = value.Kind == AnalysisOutputCellKind.Formula
            ? Cell.FromFormula(value.Text ?? string.Empty)
            : Cell.FromValue(value.ToScalarValue());
        var numberFormat = value.NumberFormat;
        if (numberFormat is not null && !string.Equals(workbook.GetStyle(styleId).NumberFormat, numberFormat, StringComparison.Ordinal))
        {
            var style = workbook.GetStyle(styleId).Clone();
            style.NumberFormat = numberFormat;
            styleId = workbook.RegisterStyle(style);
        }

        cell.StyleId = styleId;
        sheet.SetCell(address, cell);
    }

    private static string DefaultSheetName(Workbook workbook)
    {
        return DefaultDocumentNames.FirstAvailableSheetName(name => workbook.ValidateSheetName(name) is null);
    }
}
