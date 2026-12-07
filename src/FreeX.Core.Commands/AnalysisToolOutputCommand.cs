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

    /// <summary>The sheet the output went to (the new sheet for New Worksheet Ply), once applied.</summary>
    public SheetId? OutputSheetId { get; private set; }

    /// <summary>The range the output table covers, once applied.</summary>
    public GridRange? OutputRange { get; private set; }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        _previous.Clear();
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
            if (CommandGuards.RejectIfProtected(target) is { } protectedOutcome)
                return protectedOutcome;
            if (anchor.Row + (uint)_output.RowCount - 1 > CellAddress.MaxRow || anchor.Col + (uint)_output.ColumnCount - 1 > CellAddress.MaxCol)
                return new CommandOutcome(false, "Output range extends beyond the worksheet.");
            sheet = target;
            top = anchor.Row;
            left = anchor.Col;

            // Re-running a tool on unchanged data into the same range writes exactly what is there.
            if (OutputAlreadyPresent(ctx.Workbook, sheet, top, left))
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

        OutputSheetId = sheet.Id;
        OutputRange = RangeAt(sheet.Id, top, left);
        return new CommandOutcome(true, AffectedCells: affected);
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
        for (var index = 1; index <= 10_000; index++)
        {
            var name = $"Sheet{index}";
            if (workbook.ValidateSheetName(name) is null)
                return name;
        }

        return $"Sheet{Guid.NewGuid():N}"[..31];
    }
}
