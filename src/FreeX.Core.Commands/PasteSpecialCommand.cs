using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public enum PasteSpecialOperation
{
    None,
    Add,
    Subtract,
    Multiply,
    Divide
}

public enum PasteSpecialContentKind
{
    Default,
    AllUsingSourceTheme,
    AllExceptBorders,
    AllMergingConditionalFormats,
    ValuesAndNumberFormats,
    ValuesAndSourceFormatting,
    FormulasAndNumberFormats
}

public readonly record struct PasteSpecialOptions(
    bool Transpose = false,
    PasteSpecialOperation Operation = PasteSpecialOperation.None,
    bool SkipBlanks = false,
    PasteSpecialContentKind ContentKind = PasteSpecialContentKind.Default)
{
    /// <summary>
    /// Internal: set by <see cref="PasteCommandFactory"/> for an arithmetic Operation paste that
    /// carries source formulas (every mode except Values). The source cell's FormulaText is then the
    /// already-shifted source formula, and the command combines it with the destination the way Excel
    /// does (<c>=dest+(source)</c>) instead of flattening to a number.
    /// </summary>
    public bool CombineFormulas { get; init; }

    /// <summary>
    /// Internal companion of <see cref="CombineFormulas"/>: true when the source cells' FormulaText
    /// is the shifted source formula to fold into the result (every mode except Values); false
    /// when only a destination formula may be wrapped around the pasted value.
    /// </summary>
    public bool CombineSourceFormulas { get; init; }
}

public sealed class PasteSpecialCellsCommand : IWorkbookCommand, IEstimatesMemory
{
    // R120-commands-undo-byte-budget-2: mirrors PasteCellsCommand's rationale -- the undo snapshot
    // holds a full Cell clone plus style, rich-text runs, hyperlink/metadata and phonetic guide PER
    // DESTINATION CELL (see BuildDestinationCells/Apply below). A tiled paste-special (the source
    // block repeated to fill a larger selection) can produce far more destination cells than
    // _sourceCells alone, so _tiledDestinations.Count -- known at construction time -- is used when
    // present.
    private const int BytesPerCell = 300;

    private readonly SheetId _sheetId;
    private readonly GridRange _sourceRange;
    private readonly IReadOnlyList<(CellAddress Address, Cell Cell)> _sourceCells;
    private readonly CellAddress _destination;
    private readonly IReadOnlyList<(CellAddress Source, CellAddress Destination)>? _tiledDestinations;
    private readonly PasteSpecialOptions _options;
    private readonly IReadOnlyDictionary<CellAddress, IReadOnlyList<CellTextRun>>? _sourceRichTextRuns;
    private readonly IReadOnlyDictionary<CellAddress, string>? _sourceHyperlinks;
    private readonly IReadOnlyDictionary<CellAddress, HyperlinkMetadata>? _sourceHyperlinkMetadata;
    private readonly IReadOnlyDictionary<CellAddress, CellPhoneticGuide>? _sourcePhoneticGuides;
    private List<CellEditCompanionSnapshot>? _snapshot;
    private TableHeaderRenameTransaction? _headerRename;

    public string Label => "Paste Special";

    // A repeated source cell has a different formula offset in each destination tile.
    internal GridRange TiledFormulaSourceRange { get; init; }
    internal string? TiledFormulaSheetName { get; init; }

    /// <summary>Full-format paste requires permission even when the styles happen to match.</summary>
    internal bool RequiresFormatCellsPermission { get; init; }

    /// <summary>
    /// Source hyperlinks to carry with an arithmetic Operation paste of "All" (Excel replaces the
    /// destination hyperlink with the source's, or removes it when the source has none, for every
    /// pasted cell even when the arithmetic itself leaves the value untouched). Init-only so the
    /// public constructors keep their binary signature; null keeps the destination hyperlinks.
    /// </summary>
    public IReadOnlyDictionary<CellAddress, string>? OperationHyperlinks { get; init; }

    /// <summary>Companion of <see cref="OperationHyperlinks"/> for the hyperlink metadata.</summary>
    public IReadOnlyDictionary<CellAddress, HyperlinkMetadata>? OperationHyperlinkMetadata { get; init; }

    /// <inheritdoc/>
    public int EstimatedBytes =>
        (int)Math.Min((long)(_tiledDestinations?.Count ?? _sourceCells.Count) * BytesPerCell + (_headerRename?.EstimatedBytes ?? 0), int.MaxValue);

    public PasteSpecialCellsCommand(
        SheetId sheetId,
        GridRange sourceRange,
        IReadOnlyList<(CellAddress Address, Cell Cell)> sourceCells,
        CellAddress destination,
        PasteSpecialOptions options,
        IReadOnlyDictionary<CellAddress, IReadOnlyList<CellTextRun>>? sourceRichTextRuns = null,
        IReadOnlyDictionary<CellAddress, string>? sourceHyperlinks = null,
        IReadOnlyDictionary<CellAddress, HyperlinkMetadata>? sourceHyperlinkMetadata = null,
        IReadOnlyDictionary<CellAddress, CellPhoneticGuide>? sourcePhoneticGuides = null)
    {
        _sheetId = sheetId;
        _sourceRange = sourceRange;
        _sourceCells = sourceCells;
        _destination = destination;
        _options = options;
        _sourceRichTextRuns = sourceRichTextRuns;
        _sourceHyperlinks = sourceHyperlinks;
        _sourceHyperlinkMetadata = sourceHyperlinkMetadata;
        _sourcePhoneticGuides = sourcePhoneticGuides;
    }

    /// <summary>
    /// Constructs a paste-special command that tiles an arithmetic operation across an explicit
    /// set of source-to-destination pairs, mirroring how plain paste tiles a smaller copied block
    /// across a larger selected destination (see PasteCommandFactory.CreateTiledInternalPasteCommand).
    /// </summary>
    public PasteSpecialCellsCommand(
        SheetId sheetId,
        IReadOnlyList<(CellAddress Address, Cell Cell)> sourceCells,
        IReadOnlyList<(CellAddress Source, CellAddress Destination)> tiledDestinations,
        PasteSpecialOptions options)
    {
        _sheetId = sheetId;
        _sourceRange = default;
        _sourceCells = sourceCells;
        _destination = default;
        _tiledDestinations = tiledDestinations;
        _options = options;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (!Enum.IsDefined(_options.Operation))
            return new CommandOutcome(false, "Paste Special operation is not supported.");
        if (_tiledDestinations is null)
        {
            if (_destination.Sheet != _sheetId)
                return new CommandOutcome(false, "Paste destination must be on the target sheet.");
            if (PasteCommandValidator.ValidateInternalPaste(
                    _sheetId,
                    _sourceRange,
                    _sourceCells.Select(c => c.Address),
                    _destination,
                    _options.Transpose) is { } validationError)
            {
                return new CommandOutcome(false, validationError);
            }
        }

        var sheet = ctx.GetSheet(_sheetId);
        var cells = BuildDestinationCells(ctx.Workbook, sheet).ToList();
        if (sheet.IsProtected)
        {
            if (cells.Count > 0 && RequiresFormatCellsPermission &&
                CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.FormatCells) is { } fullFormatRejection)
            {
                return fullFormatRejection;
            }

            foreach (var (address, cell, _) in cells)
            {
                if (!CommandGuards.CanEditCell(ctx.Workbook, sheet, address))
                    return CommandGuards.RejectSheetProtected();

                // Value/formula-only pastes retain the destination style. Special pastes can
                // also carry a source style or number format, including during an operation.
                // Check the actual planned style before changing any cells on the sheet.
                if (cell is not null &&
                    cell.StyleId != sheet.GetEffectiveStyleId(address.Row, address.Col) &&
                    CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.FormatCells) is { } formatRejection)
                {
                    return formatRejection;
                }
            }
        }

        if (CommandGuards.RejectIfSplitsArray(sheet, cells.Select(c => c.Address), allowDynamicSpillMemberWrite: true) is { } splitsArrayRejection)
            return splitsArrayRejection;
        if (CommandGuards.RejectIfWritesIntoPivot(sheet, cells.Select(c => c.Address)) is { } pivotRejection)
            return pivotRejection;

        _headerRename = TableHeaderRenameTransaction.Capture(ctx, cells.Select(c => c.Address));
        _snapshot = [];
        var affected = new List<CellAddress>(cells.Count);
        foreach (var (address, cell, sourceAddress) in cells)
        {
            _snapshot.Add(CellEditCompanionSnapshot.Capture(sheet, address));

            // A destination cell that is a non-anchor (hidden/covered) member of an existing merged
            // region must stay empty, matching Excel: only the merge's top-left anchor cell ever
            // carries a value. Writing into a covered cell would silently plant a live value that the
            // grid never displays (the merge only renders the anchor), yet formulas like =SUM or
            // unmerging later would suddenly surface it. So skip the mutation entirely for those cells,
            // same guard as PasteCellsCommand.Apply for plain Ctrl+V paste.
            var mergeRegion = sheet.GetMergeRegion(address);
            if (mergeRegion is { } region && !region.Start.Equals(address))
                continue;

            if (cell is not null)
                sheet.SetCell(address, cell);

            // An arithmetic Operation paste only changes the destination cell's numeric value (see
            // TryBuildCell) — it must leave whatever hyperlink/rich-text runs already sat at the
            // destination untouched, not clear them (R16-paste-special-matrix-3). A non-Operation
            // paste continues to replace them with the source's (or clear them, when the source has
            // none), same as before.
            if (_options.Operation == PasteSpecialOperation.None)
            {
                if (_sourceRichTextRuns is not null && _sourceRichTextRuns.TryGetValue(sourceAddress, out var newRuns))
                    sheet.RichTextRuns[address] = newRuns;
                else
                    sheet.RichTextRuns.Remove(address);

                if (_sourceHyperlinks is not null && _sourceHyperlinks.TryGetValue(sourceAddress, out var newHyperlink))
                    sheet.Hyperlinks[address] = newHyperlink;
                else
                    sheet.Hyperlinks.Remove(address);

                if (_sourceHyperlinkMetadata is not null && _sourceHyperlinkMetadata.TryGetValue(sourceAddress, out var newHyperlinkMetadata))
                    sheet.HyperlinkMetadata[address] = newHyperlinkMetadata;
                else
                    sheet.HyperlinkMetadata.Remove(address);

                if (_sourcePhoneticGuides is not null && _sourcePhoneticGuides.TryGetValue(sourceAddress, out var newPhoneticGuide))
                    sheet.CellPhoneticGuides[address] = newPhoneticGuide;
                else
                    sheet.CellPhoneticGuides.Remove(address);
            }
            else if (OperationHyperlinks is not null)
            {
                if (OperationHyperlinks.TryGetValue(sourceAddress, out var operationHyperlink))
                    sheet.Hyperlinks[address] = operationHyperlink;
                else
                    sheet.Hyperlinks.Remove(address);

                if (OperationHyperlinkMetadata is not null && OperationHyperlinkMetadata.TryGetValue(sourceAddress, out var operationMetadata))
                    sheet.HyperlinkMetadata[address] = operationMetadata;
                else
                    sheet.HyperlinkMetadata.Remove(address);
            }

            affected.Add(address);
        }

        // r221 decided this AFTER the loop, on the record of what it did, and stated the limit it
        // could not cover: it caught "there was nothing to paste", not "the pasted values equalled
        // what was already there". r234 built the missing half -- MatchesCurrent re-checks each
        // undo snapshot against the live sheet -- so the limit is now closed and pasting a range
        // over an identical one is reported for what it is.
        try { _headerRename.Apply(ctx); }
        catch (InvalidOperationException ex) { Revert(ctx); return new CommandOutcome(false, ex.Message); }
        affected.AddRange(_headerRename.Affected);
        if (_headerRename.Affected.Count == 0 && (affected.Count == 0 || _snapshot.TrueForAll(entry => entry.MatchesCurrent(sheet))))
            return new CommandOutcome(true, IsNoOp: true);

        return new CommandOutcome(true, AffectedCells: affected);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_snapshot is null)
            return;

        _headerRename?.Revert();
        var sheet = ctx.GetSheet(_sheetId);
        foreach (var snapshot in _snapshot)
            snapshot.Restore(sheet);
    }

    private IEnumerable<(CellAddress Address, Cell? Cell, CellAddress SourceAddress)> BuildDestinationCells(Workbook workbook, Sheet sheet)
    {
        if (_tiledDestinations is not null)
        {
            var sourceLookup = _sourceCells.ToDictionary(c => c.Address, c => c.Cell);
            foreach (var (sourceAddress, destination) in _tiledDestinations)
            {
                if (!sourceLookup.TryGetValue(sourceAddress, out var sourceCell) ||
                    _options.SkipBlanks && IsBlank(sourceCell))
                {
                    continue;
                }

                if (TryBuildCell(workbook, sheet, destination, sourceAddress, sourceCell, out var cell))
                    yield return (destination, cell, sourceAddress);
                else if (OperationHyperlinks is not null)
                    yield return (destination, null, sourceAddress);
            }

            yield break;
        }

        foreach (var (sourceAddress, sourceCell) in _sourceCells)
        {
            if (_options.SkipBlanks && IsBlank(sourceCell))
                continue;

            var destination = _options.Transpose
                ? PasteCommandCellFactory.TransposeDestination(_sourceRange, sourceAddress, _sheetId, _destination)
                : PasteCommandCellFactory.Shift(
                    sourceAddress,
                    _sheetId,
                    (int)_destination.Row - (int)_sourceRange.Start.Row,
                    (int)_destination.Col - (int)_sourceRange.Start.Col);

            if (TryBuildCell(workbook, sheet, destination, sourceAddress, sourceCell, out var cell))
                yield return (destination, cell, sourceAddress);
            else if (OperationHyperlinks is not null)
                yield return (destination, null, sourceAddress);
        }
    }

    /// <summary>
    /// Builds the destination cell for an arithmetic Paste Special operation. Returns false (leaving
    /// <paramref name="cell"/> unset) when the operation is a no-op — e.g. the destination is
    /// non-numeric text (Excel leaves it untouched rather than writing #VALUE!) or both source
    /// and destination are blank (Excel leaves it blank rather than writing a literal 0) — so the
    /// caller skips this cell entirely: no value/style/rich-text/hyperlink change. When either operand
    /// is an error value, the destination is instead updated to that error (errors propagate through
    /// arithmetic, unlike text).
    /// </summary>
    private bool TryBuildCell(Workbook workbook, Sheet sheet, CellAddress destination, CellAddress sourceAddress, Cell sourceCell, out Cell cell)
    {
        if (_options.Operation == PasteSpecialOperation.None)
        {
            cell = sourceCell.Clone();
            return true;
        }

        var existingCell = sheet.GetCell(destination);
        var existing = existingCell?.Clone() ?? Cell.FromValue(BlankValue.Instance);
        // Only fall back to the row/column default style-only lookup when the destination has no
        // real cell of its own -- a real cell's own StyleId always wins, matching the precedence
        // PasteCommandCellFactory.GetDestinationStyle uses (GetCell()?.StyleId ?? GetStyleOnly() ??
        // default). GetStyleOnly falls through to whole-row/whole-column default styles regardless
        // of whether a styled cell exists at this address, so applying it unconditionally here was
        // clobbering an existing cell's own explicit formatting with an unrelated row/column default.
        if (existingCell is null)
            existing.StyleId = sheet.GetStyleOnly(destination.Row, destination.Col) ?? existing.StyleId;
        var formulaSource = sourceCell;
        if (_tiledDestinations is not null && _options.CombineSourceFormulas &&
            sourceCell.FormulaText is { } sourceFormula)
        {
            // Each tile has its own origin, including when the copied block is transposed.
            RewriteOperation offset;
            if (_options.Transpose)
            {
                var range = TiledFormulaSourceRange;
                var tileRow = destination.Row - (sourceAddress.Col - range.Start.Col);
                var tileCol = destination.Col - (sourceAddress.Row - range.Start.Row);
                offset = new PasteTransposeOp(range.Start.Row, range.Start.Col, tileRow, tileCol)
                {
                    SourceEndRow = range.End.Row,
                    SourceEndCol = range.End.Col
                };
            }
            else
            {
                offset = new PasteOffsetOp(
                    (int)destination.Row - (int)sourceAddress.Row,
                    (int)destination.Col - (int)sourceAddress.Col);
            }

            formulaSource = sourceCell.Clone();
            formulaSource.FormulaText = FormulaRewriter.Rewrite(sourceFormula, offset, TiledFormulaSheetName ?? sheet.Name)
                ?? sourceFormula;
        }

        if (!PasteArithmetic.TryCombine(
                _options.CombineFormulas ? existingCell?.FormulaText : null,
                existing.Value,
                _options.CombineFormulas && _options.CombineSourceFormulas ? formulaSource.FormulaText : null,
                sourceCell.Value,
                sourceValueIsFormulaResult: sourceCell.FormulaText is not null,
                _options.Operation,
                workbook.Uses1904DateSystem,
                out var result,
                out var combinedFormula))
        {
            cell = existing;
            return false;
        }

        existing.Value = result;
        existing.FormulaText = combinedFormula;
        if (_options.ContentKind == PasteSpecialContentKind.ValuesAndNumberFormats)
            existing.StyleId = MergeNumberFormat(workbook, existing.StyleId, sourceCell.StyleId);

        cell = existing;
        return true;
    }

    /// <summary>
    /// Excel keeps an arithmetic Paste Special live when a formula is involved: a destination
    /// formula is wrapped (<c>=(dest)+5</c>), a source formula is wrapped (<c>=5+(A1*2)</c>) and a
    /// blank destination counts as 0 (<c>=0+(1/0)</c>). Returns null (plain value result) when
    /// neither operand is a formula.
    /// </summary>
    internal static string? BuildCombinedFormula(
        string? destinationFormula, ScalarValue? destinationConstant, Cell sourceCell, PasteSpecialOperation operation,
        bool useSourceFormula)
    {
        var sourceFormula = useSourceFormula ? sourceCell.FormulaText : null;
        if (destinationFormula is null && sourceFormula is null)
            return null;

        string? left = destinationFormula is not null
            ? "(" + destinationFormula + ")"
            : LiteralOperand(destinationConstant, valueIsFormulaResult: false);
        string? right = sourceFormula is not null
            ? "(" + sourceFormula + ")"
            : LiteralOperand(sourceCell.Value, valueIsFormulaResult: sourceCell.FormulaText is not null);
        if (left is null || right is null)
            return null;

        var op = operation switch
        {
            PasteSpecialOperation.Add => '+',
            PasteSpecialOperation.Subtract => '-',
            PasteSpecialOperation.Multiply => '*',
            PasteSpecialOperation.Divide => '/',
            _ => '\0'
        };
        return op == '\0' ? null : left + op + right;
    }

    private static string? LiteralOperand(ScalarValue? value, bool valueIsFormulaResult) =>
        PasteArithmetic.Classify(value ?? BlankValue.Instance, valueIsFormulaResult, uses1904DateSystem: false, out var number) switch
        {
            PasteArithmetic.OperandKind.Blank => "0",
            PasteArithmetic.OperandKind.Number when double.IsFinite(number) => number.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            _ => null
        };

    private static StyleId MergeNumberFormat(Workbook workbook, StyleId destinationStyleId, StyleId sourceStyleId)
    {
        var style = workbook.GetStyle(destinationStyleId).Clone();
        style.NumberFormat = workbook.GetStyle(sourceStyleId).NumberFormat;
        return workbook.RegisterStyle(style);
    }

    private static bool IsBlank(Cell cell) =>
        cell.FormulaText is null && cell.Value is BlankValue;

}

/// <summary>
/// Shared arithmetic for Paste Special's Add/Subtract/Multiply/Divide "Operation", used both by
/// <see cref="PasteSpecialCellsCommand"/> (internal-clipboard paste) and by the external-text paste
/// path (<see cref="ExternalTextPasteSpecialCommand"/>) so pasting a plain-text/TSV clipboard with an
/// Operation selected combines with the destination the same way an internal-cells paste does.
/// </summary>
internal static class PasteArithmetic
{
    internal enum OperandKind { Blank, Number, Other }

    /// <summary>
    /// How Excel (COM-verified) treats one side of a Paste Special operation that is not a live
    /// formula: blank counts as 0, a number, date or numeric text is a number, and anything else
    /// (non-numeric text, TRUE/FALSE, an error) makes the whole cell a no-op. The one exception is a
    /// Values paste of a formula that returned TRUE/FALSE, which Excel counts as 1/0.
    /// </summary>
    internal static OperandKind Classify(ScalarValue value, bool valueIsFormulaResult, bool uses1904DateSystem, out double number)
    {
        number = 0;
        switch (value)
        {
            case BlankValue:
                return OperandKind.Blank;
            case NumberValue n:
                number = n.Value;
                return OperandKind.Number;
            case DateTimeValue d:
                number = d.Value;
                return OperandKind.Number;
            case BoolValue b when valueIsFormulaResult:
                number = b.Value ? 1 : 0;
                return OperandKind.Number;
            case TextValue t when ExcelTextNumberParser.TryParse(t.Value, out var parsed, uses1904DateSystem):
                number = parsed;
                return OperandKind.Number;
            default:
                return OperandKind.Other;
        }
    }

    /// <summary>
    /// Excel's Paste Special operation for one destination cell (COM-verified across every pairing of
    /// number, numeric text, text, blank, TRUE, error and formula on either side). A live formula on
    /// either side is always combined as text (<c>=(dest)+(source)</c>), whatever it evaluates to;
    /// otherwise a non-numeric constant on either side, or blank on both, leaves the cell untouched.
    /// Returns false for "leave the destination unchanged".
    /// </summary>
    internal static bool TryCombine(
        string? destinationFormula,
        ScalarValue destinationValue,
        string? sourceFormula,
        ScalarValue sourceValue,
        bool sourceValueIsFormulaResult,
        PasteSpecialOperation operation,
        bool uses1904DateSystem,
        out ScalarValue result,
        out string? formula)
    {
        result = destinationValue;
        formula = null;
        var destinationKind = destinationFormula is null
            ? Classify(destinationValue, valueIsFormulaResult: false, uses1904DateSystem, out _)
            : OperandKind.Number;
        var sourceKind = sourceFormula is null
            ? Classify(sourceValue, sourceValueIsFormulaResult, uses1904DateSystem, out _)
            : OperandKind.Number;
        if (destinationKind == OperandKind.Other || sourceKind == OperandKind.Other)
            return false;
        if (destinationFormula is null && sourceFormula is null &&
            destinationKind == OperandKind.Blank && sourceKind == OperandKind.Blank)
            return false;

        var computed = ApplyOperation(destinationValue, sourceValue, operation, uses1904DateSystem);
        if (destinationFormula is null && sourceFormula is null)
        {
            if (computed is null)
                return false;
            result = computed;
            return true;
        }

        var sourceCell = Cell.FromValue(sourceValue);
        sourceCell.FormulaText = sourceFormula ?? (sourceValueIsFormulaResult ? string.Empty : null);
        formula = PasteSpecialCellsCommand.BuildCombinedFormula(
            destinationFormula, destinationValue, sourceCell, operation, useSourceFormula: sourceFormula is not null);
        if (formula is null)
            return false;
        // The workbook recalculates the combined formula; this is only the best immediate guess.
        result = computed ?? ErrorValue.Value;
        return true;
    }

    /// <summary>
    /// The numeric result of a Paste Special operation on two values. <see cref="TryCombine"/> decides
    /// first whether Excel changes the cell at all; this only computes the value, with an error
    /// operand (a formula's result) carried through. Returns null when there is no numeric result.
    /// </summary>
    public static ScalarValue? ApplyOperation(ScalarValue destination, ScalarValue source, PasteSpecialOperation operation, bool uses1904DateSystem)
    {
        // Excel leaves the destination untouched when either operand is nonnumeric text,
        // even when the other operand is an error.
        if ((destination is TextValue && !TryNumber(destination, uses1904DateSystem, out _)) ||
            (source is TextValue && !TryNumber(source, uses1904DateSystem, out _)))
            return null;

        if (destination is ErrorValue destinationError)
            return destinationError;
        if (source is ErrorValue sourceError)
            return sourceError;

        if (!TryNumber(destination, uses1904DateSystem, out var left) || !TryNumber(source, uses1904DateSystem, out var right))
            return null;

        if (destination is BlankValue && source is BlankValue)
            return null;

        var result = operation switch
        {
            PasteSpecialOperation.Add => left + right,
            PasteSpecialOperation.Subtract => left - right,
            PasteSpecialOperation.Multiply => left * right,
            // Only an actual zero divisor is #DIV/0! — a tiny but non-zero divisor (e.g. 1e-15) is a
            // legitimate division that yields a (possibly huge) real quotient, matching Excel
            // (R16-paste-special-matrix-2).
            PasteSpecialOperation.Divide when right == 0 => double.NaN,
            PasteSpecialOperation.Divide => left / right,
            _ => double.NaN
        };

        if (double.IsNaN(result))
            return operation == PasteSpecialOperation.Divide && right == 0
                ? ErrorValue.DivByZero
                : source;

        // An overflowing operation (e.g. 1E200 * 1E200) produces +/-Infinity, which Excel reports as
        // #NUM! rather than a literal "Infinity" value (which would otherwise XLSX-save as text).
        if (double.IsInfinity(result))
            return ErrorValue.Num;

        return ShouldPreserveDateValue(destination, source, operation)
            ? new DateTimeValue(result)
            : new NumberValue(result);
    }

    private static bool TryNumber(ScalarValue value, bool uses1904DateSystem, out double number)
    {
        if (value is NumberValue n)
        {
            number = n.Value;
            return true;
        }

        if (value is DateTimeValue dateTime)
        {
            number = dateTime.Value;
            return true;
        }

        if (value is BoolValue boolean)
        {
            number = boolean.Value ? 1 : 0;
            return true;
        }

        if (value is BlankValue)
        {
            number = 0;
            return true;
        }

        // A numeric-looking TextValue (e.g. a Text-formatted "123", or a plain literal "5") is
        // coerced to its number the same way the rest of the app parses text-as-number (Excel's
        // documented "multiply by 1" text-to-number trick, and the reverse: a numeric text operand
        // combined onto a real number), matching ExcelTextNumberParser's Excel-parity parse used by
        // FindReplaceService's own text-to-number coercion. A non-numeric text still fails here,
        // leaving ApplyOperation's caller to treat the whole operation as a no-op.
        if (value is TextValue text && ExcelTextNumberParser.TryParse(text.Value, out var parsed, uses1904DateSystem))
        {
            number = parsed;
            return true;
        }

        number = 0;
        return false;
    }

    private static bool ShouldPreserveDateValue(
        ScalarValue destination,
        ScalarValue source,
        PasteSpecialOperation operation)
    {
        if (destination is not DateTimeValue)
            return false;

        return operation is PasteSpecialOperation.Add or PasteSpecialOperation.Subtract &&
            source is not DateTimeValue;
    }
}
