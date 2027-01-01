using System.Text.RegularExpressions;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public enum DataTableInputOrientation
{
    Column,
    Row
}

public sealed class OneVariableDataTableCommand : IWorkbookCommand
{
    private readonly GridRange _tableRange;
    private readonly CellAddress _formulaCell;
    private readonly CellAddress _inputCell;
    private readonly DataTableInputOrientation _orientation;
    private List<(CellAddress Address, Cell? PreviousCell)>? _snapshot;
    private bool _applied;

    public string Label => "Data Table";

    public OneVariableDataTableCommand(
        GridRange tableRange,
        CellAddress formulaCell,
        CellAddress inputCell,
        DataTableInputOrientation orientation = DataTableInputOrientation.Column)
    {
        _tableRange = tableRange;
        _formulaCell = formulaCell;
        _inputCell = inputCell;
        _orientation = orientation;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var validation = DataTableCommandGuards.ValidateInputs(
            ctx,
            _tableRange,
            _formulaCell,
            [_inputCell],
            out var sheet,
            out var defaultFormula);
        if (validation is not null)
            return validation;

        if (sheet!.IsProtected)
        {
            var protectionCheck = DataTableCommandGuards.RejectIfAnyOutputCellUneditable(
                ctx.Workbook, sheet, _tableRange, _orientation);
            if (protectionCheck is not null)
                return protectionCheck;
        }

        var body = new GridRange(new CellAddress(sheet.Id, _tableRange.Start.Row + 1, _tableRange.Start.Col + 1), _tableRange.End);
        if (TableHeaderRenameTransaction.CaptureRange(ctx, sheet, body).HasCandidates)
            return new CommandOutcome(false, "A Data Table cannot write formulas into structured-table headers.");

        _snapshot = [];
        var snapshot = _snapshot;
        var affected = DataTableBodyWriter.ComputeAndApplyOneVariableBody(
            sheet, _tableRange, _formulaCell, _inputCell, _orientation, defaultFormula!,
            (address, cell) =>
            {
                snapshot.Add((address, sheet.GetCell(address)?.Clone()));
                sheet.SetCell(address, cell);
            }, ctx.Workbook);

        _applied = true;

        // R90-app-goalseek-whatif-5-3: Excel writes a Data Table's body as a single {=TABLE(,...)}
        // array and refuses to edit/delete just one interior cell of it. Register the table (body
        // range plus driver-cell metadata) so CommandGuards.RejectIfSplitsArray enforces that rule
        // even though each body cell above was written as its own ordinary formula cell, and so
        // DataTableAutoRefreshEffects can re-derive the body if the master formula is edited later
        // (R115-data-table-master-formula-refresh).
        sheet.RegisterDataTableRange(new DataTableRegistration(
            _tableRange, _formulaCell, _inputCell, SecondInputCell: null, _orientation == DataTableInputOrientation.Row));
        return new CommandOutcome(true, AffectedCells: affected);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied || _snapshot is null)
            return;

        var sheet = ctx.GetSheet(_tableRange.Start.Sheet);
        foreach (var (address, previousCell) in _snapshot)
        {
            if (previousCell is null)
                sheet.ClearCell(address);
            else
                sheet.SetCell(address, previousCell.Clone());
        }

        sheet.UnregisterDataTableRange(BodyRange(_tableRange));
        _applied = false;
    }

    /// <summary>The Data Table's result body -- the full table range minus its header row/column of
    /// trial input values, i.e. rows [Start.Row+1..End.Row] x cols [Start.Col+1..End.Col].</summary>
    private static GridRange BodyRange(GridRange tableRange) => new(
        new CellAddress(tableRange.Start.Sheet, tableRange.Start.Row + 1, tableRange.Start.Col + 1),
        tableRange.End);
}

public sealed class TwoVariableDataTableCommand : IWorkbookCommand
{
    private readonly GridRange _tableRange;
    private readonly CellAddress _formulaCell;
    private readonly CellAddress _rowInputCell;
    private readonly CellAddress _columnInputCell;
    private List<(CellAddress Address, Cell? PreviousCell)>? _snapshot;
    private bool _applied;

    public string Label => "Data Table";

    public TwoVariableDataTableCommand(
        GridRange tableRange,
        CellAddress formulaCell,
        CellAddress rowInputCell,
        CellAddress columnInputCell)
    {
        _tableRange = tableRange;
        _formulaCell = formulaCell;
        _rowInputCell = rowInputCell;
        _columnInputCell = columnInputCell;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var validation = DataTableCommandGuards.ValidateInputs(
            ctx,
            _tableRange,
            _formulaCell,
            [_rowInputCell, _columnInputCell],
            out var sheet,
            out var formula);
        if (validation is not null)
            return validation;

        if (sheet!.IsProtected)
        {
            var protectionCheck = DataTableCommandGuards.RejectIfAnyOutputCellUneditable(
                ctx.Workbook, sheet, _tableRange, DataTableInputOrientation.Column);
            if (protectionCheck is not null)
                return protectionCheck;
        }

        var body = new GridRange(new CellAddress(sheet.Id, _tableRange.Start.Row + 1, _tableRange.Start.Col + 1), _tableRange.End);
        if (TableHeaderRenameTransaction.CaptureRange(ctx, sheet, body).HasCandidates)
            return new CommandOutcome(false, "A Data Table cannot write formulas into structured-table headers.");

        _snapshot = [];
        var snapshot = _snapshot;
        var affected = DataTableBodyWriter.ComputeAndApplyTwoVariableBody(
            sheet, _tableRange, _rowInputCell, _columnInputCell, formula!,
            (address, cell) =>
            {
                snapshot.Add((address, sheet.GetCell(address)?.Clone()));
                sheet.SetCell(address, cell);
            }, ctx.Workbook);

        _applied = true;

        // See the matching comment in OneVariableDataTableCommand.Apply.
        sheet.RegisterDataTableRange(new DataTableRegistration(
            _tableRange, _formulaCell, _rowInputCell, _columnInputCell, IsRowOriented: false));
        return new CommandOutcome(true, AffectedCells: affected);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied || _snapshot is null)
            return;

        var sheet = ctx.GetSheet(_tableRange.Start.Sheet);
        foreach (var (address, previousCell) in _snapshot)
        {
            if (previousCell is null)
                sheet.ClearCell(address);
            else
                sheet.SetCell(address, previousCell.Clone());
        }

        sheet.UnregisterDataTableRange(BodyRange(_tableRange));
        _applied = false;
    }

    /// <summary>The Data Table's result body -- the full table range minus its header row/column of
    /// trial input values, i.e. rows [Start.Row+1..End.Row] x cols [Start.Col+1..End.Col].</summary>
    private static GridRange BodyRange(GridRange tableRange) => new(
        new CellAddress(tableRange.Start.Sheet, tableRange.Start.Row + 1, tableRange.Start.Col + 1),
        tableRange.End);
}

internal static class DataTableCommandGuards
{
    public static CommandOutcome? ValidateInputs(
        ICommandContext ctx,
        GridRange tableRange,
        CellAddress formulaCell,
        ReadOnlySpan<CellAddress> inputCells,
        out Sheet? sheet,
        out string? formula)
    {
        sheet = null;
        formula = null;

        if (tableRange.Start.Sheet != tableRange.End.Sheet ||
            formulaCell.Sheet != tableRange.Start.Sheet ||
            HasInputCellOnDifferentSheet(tableRange, inputCells))
        {
            return new CommandOutcome(false, "Data Table cells must be on one sheet.");
        }

        if (tableRange.RowCount < 2 || tableRange.ColCount < 2)
            return new CommandOutcome(false, "Data Table requires at least two rows and two columns.");

        sheet = ctx.GetSheet(tableRange.Start.Sheet);
        formula = sheet.GetCell(formulaCell)?.FormulaText;
        if (string.IsNullOrWhiteSpace(formula))
            return new CommandOutcome(false, "Data Table formula cell must contain a formula.");

        return null;
    }

    /// <summary>
    /// Atomically checks every output cell in the data table body before any mutation.
    /// Rejects the whole command if any target cell is locked on a protected sheet.
    /// </summary>
    public static CommandOutcome? RejectIfAnyOutputCellUneditable(
        Workbook workbook,
        Sheet sheet,
        GridRange tableRange,
        DataTableInputOrientation orientation)
    {
        // The body occupies rows [start+1..end] × cols [start+1..end] — same for both orientations.
        for (uint row = tableRange.Start.Row + 1; row <= tableRange.End.Row; row++)
        {
            for (uint col = tableRange.Start.Col + 1; col <= tableRange.End.Col; col++)
            {
                var outputAddress = new CellAddress(tableRange.Start.Sheet, row, col);
                if (!CommandGuards.CanEditCell(workbook, sheet, outputAddress))
                    return CommandGuards.RejectSheetProtected();
            }
        }
        return null;
    }

    private static bool HasInputCellOnDifferentSheet(GridRange tableRange, ReadOnlySpan<CellAddress> inputCells)
    {
        foreach (var inputCell in inputCells)
        {
            if (inputCell.Sheet != tableRange.Start.Sheet)
                return true;
        }

        return false;
    }
}

internal static class DataTableFormulaRewriter
{
    /// <summary>Maximum recursion depth when inlining intermediate formula cells so a
    /// pathological/circular reference chain cannot cause unbounded recursion or formula growth.</summary>
    private const int MaxInlineDepth = 32;

    /// <summary>
    /// Matches a bare (unqualified) same-sheet cell reference such as <c>A1</c> or <c>$B$2</c>, the same
    /// shape <see cref="InlineAndSubstitute"/> expands. The leading negative lookbehind excludes anything
    /// already sheet-qualified (preceded by <c>!</c>, <c>'</c> or <c>]</c>) so a genuinely cross-sheet
    /// reference is never mistaken for a local one; the trailing negative lookahead excludes a reference
    /// immediately followed by <c>(</c> so a function name that happens to look cell-shaped (e.g.
    /// <c>LOG10(A1)</c>) is never matched.
    /// </summary>
    private static readonly Regex CellReferenceRegex = new(
        @"(?<![A-Za-z0-9_!'\]])\$?(?<col>[A-Za-z]{1,3})\$?(?<row>[0-9]+)(?![A-Za-z0-9_(])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Like <see cref="CellReferenceRegex"/> but also matches a SHEET-QUALIFIED single-cell reference
    /// (<c>Sheet2!B1</c> / <c>'My Sheet'!$B$1</c>), capturing the qualifier in <c>sheet</c>, so a driver
    /// chain that crosses sheets can be followed too.
    /// </summary>
    private static readonly Regex ReferenceWithOptionalSheetRegex = new(
        @"(?<![A-Za-z0-9_!'\]])(?:(?<sheet>'(?:[^']|'')+'|[A-Za-z_][A-Za-z0-9_.]*)!)?\$?(?<col>[A-Za-z]{1,3})\$?(?<row>[0-9]+)(?![A-Za-z0-9_(])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex QualifiedRangeEndEndingRegex = new(
        @"!\$?[A-Za-z]{1,3}\$?[0-9]+:$", RegexOptions.Compiled);

    private static readonly Regex UnqualifiedReferenceOrRangeRegex = new(
        @"(?<![A-Za-z0-9_!'\]:])(?<ref>\$?[A-Za-z]{1,3}\$?[0-9]+(?::\$?[A-Za-z]{1,3}\$?[0-9]+)?)(?![A-Za-z0-9_(:])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static string UnquoteSheetName(string text)
    {
        if (text.Length >= 2 && text[0] == '\'' && text[^1] == '\'')
            return text[1..^1].Replace("''", "'", StringComparison.Ordinal);
        return text;
    }

    private static string QuoteSheetName(string name)
    {
        var plain = Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_.]*$") &&
                    !Regex.IsMatch(name, @"^[A-Za-z]{1,3}[0-9]+$") &&
                    !Regex.IsMatch(name, @"^[Rr][0-9]*[Cc][0-9]*$");
        return plain ? name : "'" + name.Replace("'", "''", StringComparison.Ordinal) + "'";
    }

    /// <summary>
    /// Resolves one <see cref="ReferenceWithOptionalSheetRegex"/> match to the sheet and cell it names.
    /// False for a range endpoint (a lone endpoint of <c>A1:B2</c> is not a substitutable scalar
    /// reference once a sheet qualifier is involved), an unknown sheet, or an unparsable address.
    /// </summary>
    private static bool TryResolveReference(
        Match match, string formula, Sheet hostSheet, Workbook? workbook,
        out Sheet referencedSheet, out CellAddress referenced, out bool isQualified)
    {
        referencedSheet = hostSheet;
        referenced = default;
        isQualified = match.Groups["sheet"].Success;

        if (!uint.TryParse(match.Groups["row"].Value, out var row) || row == 0)
            return false;

        uint col;
        try
        {
            col = CellAddress.ColumnNameToNumber(match.Groups["col"].Value.ToUpperInvariant());
        }
        catch
        {
            return false;
        }

        if (isQualified)
        {
            var end = match.Index + match.Length;
            if (end < formula.Length && formula[end] == ':')
                return false;

            var name = UnquoteSheetName(match.Groups["sheet"].Value);
            if (!string.Equals(name, hostSheet.Name, StringComparison.OrdinalIgnoreCase))
            {
                var other = workbook?.GetSheet(name);
                if (other is null)
                    return false;
                referencedSheet = other;
            }
        }
        else if (match.Index > 0 && formula[match.Index - 1] == ':' &&
                 QualifiedRangeEndEndingRegex.IsMatch(formula.AsSpan(0, match.Index).ToString()))
        {
            return false; // second endpoint of a sheet-qualified range, not a host-sheet cell
        }

        referenced = new CellAddress(referencedSheet.Id, row, col);
        return true;
    }

    /// <summary>
    /// Adds <c>SheetName!</c> in front of every unqualified single-cell / cell-range reference in
    /// <paramref name="formula"/> (outside string literals), so a formula authored on another sheet can
    /// be inlined into this sheet's table body without its references silently re-binding.
    /// </summary>
    private static string QualifyUnqualifiedReferences(string formula, string sheetName)
    {
        var qualifier = QuoteSheetName(sheetName) + "!";
        var literalSpans = StringLiteralRegex.Matches(formula);
        return UnqualifiedReferenceOrRangeRegex.Replace(formula, match =>
        {
            foreach (Match literal in literalSpans)
            {
                if (match.Index >= literal.Index && match.Index < literal.Index + literal.Length)
                    return match.Value;
            }
            return qualifier + match.Value;
        });
    }

    /// <summary>
    /// Rewrites <paramref name="formula"/> (the data-table result formula, hosted on <paramref name="sheet"/>)
    /// so every reference to the input cell <paramref name="from"/> — whether written as a bare local
    /// reference (A1) or as an explicit same-sheet-qualified reference (Sheet1!A1 / 'Sheet 1'!A1) —
    /// is replaced by a reference to the trial-value cell <paramref name="to"/>.
    /// </summary>
    /// <remarks>
    /// When the formula does not reference the input cell directly (e.g. it references an
    /// intermediate formula cell that in turn references the input cell), the intermediate cell's
    /// own formula text is recursively inlined — in parentheses, in place of the reference — until
    /// either a reference to the input cell is found and substituted, or no further same-sheet
    /// formula reference can be expanded. This keeps the data-table body cells "live" formulas (so
    /// they still recalculate through the shared recalc engine) while making the substitution reach
    /// through the whole dependency chain, matching Excel's Data Table semantics.
    /// </remarks>
    public static string ReplaceCellReference(string formula, CellAddress from, CellAddress to, Sheet? sheet = null, Workbook? workbook = null)
    {
        var direct = ReplaceDirectCellReference(formula, from, to, sheet);
        if (!string.Equals(direct, formula, StringComparison.Ordinal))
            return direct;

        if (sheet is null)
            return direct;

        // "visited" tracks the chain of cells already inlined on the current expansion path (an
        // ancestor set), so a genuine cycle (A references B, B references A) stops recursing. It is
        // NOT used to suppress expanding the same cell twice when it appears at the same depth (e.g.
        // "=B1+B1"): both occurrences legitimately inline to the same text at that depth.
        var visited = new HashSet<CellAddress> { from };
        return InlineAndSubstitute(formula, from, to, sheet, workbook, depth: 0, visited);
    }

    private static string ReplaceDirectCellReference(string formula, CellAddress from, CellAddress to, Sheet? sheet)
    {
        // The negative lookbehind excludes '!', '\'' and ']' so that a genuinely cross-sheet
        // reference such as Sheet2!A1 is never matched: only a bare (local) cell reference is
        // substituted here. A same-sheet-qualified reference (Sheet1!A1) is handled separately
        // below via the qualified pattern, since it refers to the very same cell as the bare form.
        var barePattern = $@"(?<![A-Za-z0-9_!'\]])\$?{Regex.Escape(CellAddress.NumberToColumnName(from.Col))}\$?{from.Row}(?![A-Za-z0-9_])";
        var result = ReplaceOutsideStringLiterals(formula, barePattern, to.ToA1());

        if (sheet is not null)
        {
            var qualifiedPattern = BuildSameSheetQualifiedPattern(sheet.Name, from);
            if (qualifiedPattern is not null)
                result = ReplaceOutsideStringLiterals(result, qualifiedPattern, to.ToA1());
        }

        return result;
    }

    /// <summary>Matches an Excel string literal: a double-quoted run where an embedded quote is
    /// escaped by doubling it (e.g. <c>"say ""hi"""</c>), so cell-like text inside a literal is
    /// never mistaken for a formula reference.</summary>
    private static readonly Regex StringLiteralRegex = new(@"""(?:[^""]|"""")*""", RegexOptions.Compiled);

    /// <summary>
    /// Runs <paramref name="pattern"/> against <paramref name="formula"/>, replacing every match with
    /// <paramref name="replacement"/> EXCEPT matches that fall inside a quoted string literal (Excel
    /// substitutes values, not formula text, so a cell-address-shaped label such as "B3 over" must
    /// stay literal text, never be rewritten to the trial-cell address).
    /// </summary>
    private static string ReplaceOutsideStringLiterals(string formula, string pattern, string replacement)
    {
        var literalSpans = StringLiteralRegex.Matches(formula);
        return Regex.Replace(formula, pattern, match =>
        {
            foreach (Match literal in literalSpans)
            {
                if (match.Index >= literal.Index && match.Index < literal.Index + literal.Length)
                    return match.Value; // inside a string literal — leave the text untouched
            }
            return replacement;
        }, RegexOptions.IgnoreCase);
    }

    /// <summary>
    /// Builds a regex matching an explicit same-sheet-qualified reference to <paramref name="from"/>,
    /// e.g. Sheet1!A1 or 'Sheet 1'!$A$1, in either the quoted or unquoted spelling of the sheet name.
    /// </summary>
    private static string? BuildSameSheetQualifiedPattern(string sheetName, CellAddress from)
    {
        if (string.IsNullOrEmpty(sheetName))
            return null;

        var cellPart = $@"\$?{Regex.Escape(CellAddress.NumberToColumnName(from.Col))}\$?{from.Row}(?![A-Za-z0-9_])";
        var unquoted = Regex.Escape(sheetName);
        var quotedEscapedName = Regex.Escape(sheetName.Replace("'", "''", StringComparison.Ordinal));
        // Match either 'SheetName'!cell or SheetName!cell (case-insensitive), anchored so a
        // longer/different sheet name that happens to share a prefix is never matched. The literal
        // '!' is the sheet-qualifier separator required between the sheet-name alternation and the
        // cell reference itself.
        return $@"(?:'{quotedEscapedName}'|(?<![A-Za-z0-9_'.]){unquoted}(?![A-Za-z0-9_]))!{cellPart}";
    }

    /// <summary>
    /// Recursively inlines same-sheet formula-cell references found in <paramref name="formula"/>
    /// (each wrapped in parentheses) and retries the direct substitution after each expansion,
    /// stopping as soon as a substitution succeeds, the depth budget is exhausted, or no further
    /// same-sheet formula reference remains to expand.
    /// </summary>
    private static string InlineAndSubstitute(
        string formula,
        CellAddress from,
        CellAddress to,
        Sheet sheet,
        Workbook? workbook,
        int depth,
        HashSet<CellAddress> visited)
    {
        if (depth >= MaxInlineDepth)
            return formula;

        // Cells newly inlined at THIS depth. Every occurrence of the same cell at this depth is
        // allowed to expand (e.g. "=B1+B1" inlines both), so membership is only checked against the
        // ancestor path (visited), never against this set — only the recursive call one level down
        // folds these into the ancestor set, so a genuine cycle (A -> B -> A) is what actually stops.
        var expandedThisPass = new HashSet<CellAddress>();
        var literalSpans = StringLiteralRegex.Matches(formula);
        var expanded = ReferenceWithOptionalSheetRegex.Replace(
            formula,
            match =>
            {
                foreach (Match literal in literalSpans)
                {
                    if (match.Index >= literal.Index && match.Index < literal.Index + literal.Length)
                        return match.Value; // inside a string literal — never treat as a reference
                }

                if (!TryResolveReference(match, formula, sheet, workbook, out var referencedSheet, out var referenced, out var isQualified))
                    return match.Value;

                // Never expand the input cell itself here — the caller's direct-substitution pass
                // already tried (and failed) to match it bare, so a bare reference to it in this
                // formula genuinely isn't present; expanding would just recreate the same text.
                if (referenced == from)
                    return match.Value;

                if (visited.Contains(referenced))
                    return match.Value; // cycle guard: this cell is already an ancestor on this path

                var referencedFormula = referencedSheet.GetCell(referenced)?.FormulaText;
                if (string.IsNullOrWhiteSpace(referencedFormula))
                    return match.Value;

                // A formula inlined from ANOTHER sheet keeps meaning what it meant there: its own
                // unqualified references gain that sheet's qualifier before landing in the host
                // sheet's table body, so a chain that crosses sheets still reaches the input cell.
                if (referencedSheet.Id != sheet.Id)
                    referencedFormula = QualifyUnqualifiedReferences(referencedFormula, referencedSheet.Name);

                expandedThisPass.Add(referenced);
                return $"({referencedFormula})";
            });

        if (expandedThisPass.Count == 0)
            return formula;

        var substituted = ReplaceDirectCellReference(expanded, from, to, sheet);
        if (!string.Equals(substituted, expanded, StringComparison.Ordinal))
            return substituted;

        var nextVisited = new HashSet<CellAddress>(visited);
        nextVisited.UnionWith(expandedThisPass);
        return InlineAndSubstitute(expanded, from, to, sheet, workbook, depth + 1, nextVisited);
    }

    /// <summary>
    /// Collects every same-sheet formula cell that <see cref="InlineAndSubstitute"/> would actually
    /// textually inline into a Data Table body while chasing a reference to <paramref name="from"/> (the
    /// table's input cell) from <paramref name="formula"/> (a driver/header formula). Used (not by the
    /// substitution path itself, but by the auto-refresh staleness check) to recognise an edit landing on
    /// an INTERMEDIATE precedent cell -- one <paramref name="from"/> is reached through only, never
    /// referenced directly by the driver formula -- as a reason to re-derive the table body, exactly as
    /// an edit to the driver cell itself already does.
    ///
    /// R118-data-table-intermediate-precedent-refresh's own first cut of this method ignored
    /// <paramref name="from"/> entirely and walked every same-sheet reference reachable from
    /// <paramref name="formula"/>, treating ANY precedent -- even one <see cref="ReplaceCellReference"/>
    /// would substitute directly, with no inlining at all -- as requiring a body refresh. That is wrong:
    /// <see cref="ReplaceCellReference"/> only ever calls <see cref="InlineAndSubstitute"/> (and thus only
    /// ever inlines anything) when <paramref name="from"/> is NOT already a direct bare/qualified
    /// reference in the current formula text -- see its own short-circuit. A directly-referenced precedent
    /// (e.g. driver formula "B1*A1" with input cell B1: A1 is substituted-around, never inlined) remains a
    /// live reference in the baked body formula and is already correctly kept fresh by ordinary
    /// dependency-graph recalculation; treating it as a "driver precedent" too just forces a needless
    /// (if usually harmless) body rewrite -- and, combined with the AutomaticExceptDataTables freeze
    /// (which must leave a just-rewritten cell's stale/blank value untouched rather than the cell's PRIOR
    /// value), turns that needless rewrite into a permanently blanked body (see
    /// WorkbookCellEditService.RecalculateIfAutomatic and DataTableAutoRefreshEffects.Apply's own
    /// CalculationMode gate). So this walk must stop the instant <paramref name="from"/> is found directly
    /// in the current formula -- mirroring <see cref="InlineAndSubstitute"/>'s own short-circuit exactly --
    /// and only descend into (and collect) same-sheet FORMULA-cell references when it is not.
    ///
    /// <paramref name="result"/> doubles as the visited/cycle-guard set: once a cell is added it is never
    /// re-expanded, so a genuine reference cycle (A references B, B references A) terminates instead of
    /// recursing forever, and <paramref name="depth"/> is capped at <see cref="MaxInlineDepth"/> as an
    /// extra backstop.
    /// </summary>
    public static void CollectSameSheetPrecedents(
        string formula, CellAddress from, Sheet sheet, HashSet<CellAddress> result, int depth = 0, Workbook? workbook = null)
    {
        if (depth >= MaxInlineDepth || string.IsNullOrWhiteSpace(formula))
            return;

        // Mirrors ReplaceCellReference's own gate: if 'from' is already reachable as a direct bare or
        // same-sheet-qualified reference in this formula text, InlineAndSubstitute never runs at all for
        // this formula -- substitution succeeds immediately and nothing this formula references is ever
        // textually inlined into the body because of THIS chase. Stop here.
        if (ContainsDirectReference(formula, from, sheet))
            return;

        var literalSpans = StringLiteralRegex.Matches(formula);
        foreach (Match match in ReferenceWithOptionalSheetRegex.Matches(formula))
        {
            var insideLiteral = false;
            foreach (Match literal in literalSpans)
            {
                if (match.Index >= literal.Index && match.Index < literal.Index + literal.Length)
                {
                    insideLiteral = true;
                    break;
                }
            }
            if (insideLiteral)
                continue; // inside a string literal — never treat as a reference

            if (!TryResolveReference(match, formula, sheet, workbook, out var referencedSheet, out var referenced, out _))
                continue;

            var referencedFormula = referencedSheet.GetCell(referenced)?.FormulaText;
            if (string.IsNullOrWhiteSpace(referencedFormula))
                continue; // not a formula cell -- stays a live bare reference, never inlined, no need to expand

            if (!result.Add(referenced))
                continue; // already visited on this walk — cycle guard / dedupe

            if (referencedSheet.Id != sheet.Id)
                referencedFormula = QualifyUnqualifiedReferences(referencedFormula, referencedSheet.Name);

            CollectSameSheetPrecedents(referencedFormula, from, sheet, result, depth + 1, workbook);
        }
    }

    /// <summary>
    /// Whether <paramref name="formula"/> already contains a direct (bare or same-sheet-qualified)
    /// reference to <paramref name="from"/>, outside any string literal -- the same condition
    /// <see cref="ReplaceDirectCellReference"/> tests via actual substitution, factored out as a
    /// side-effect-free boolean check so <see cref="CollectSameSheetPrecedents"/> can gate on it without
    /// performing (or needing to undo) a substitution.
    /// </summary>
    private static bool ContainsDirectReference(string formula, CellAddress from, Sheet? sheet)
    {
        var literalSpans = StringLiteralRegex.Matches(formula);
        bool IsOutsideLiteral(Match m)
        {
            foreach (Match literal in literalSpans)
            {
                if (m.Index >= literal.Index && m.Index < literal.Index + literal.Length)
                    return false;
            }
            return true;
        }

        var barePattern = $@"(?<![A-Za-z0-9_!'\]])\$?{Regex.Escape(CellAddress.NumberToColumnName(from.Col))}\$?{from.Row}(?![A-Za-z0-9_])";
        foreach (Match m in Regex.Matches(formula, barePattern, RegexOptions.IgnoreCase))
        {
            if (IsOutsideLiteral(m))
                return true;
        }

        if (sheet is not null && BuildSameSheetQualifiedPattern(sheet.Name, from) is { } qualifiedPattern)
        {
            foreach (Match m in Regex.Matches(formula, qualifiedPattern, RegexOptions.IgnoreCase))
            {
                if (IsOutsideLiteral(m))
                    return true;
            }
        }

        return false;
    }
}

/// <summary>
/// The per-body-cell substitution loops shared by OneVariableDataTableCommand/TwoVariableDataTableCommand's
/// initial Apply AND (since R115) <see cref="DataTableBodyRefreshCommand"/>'s later re-derivation of
/// the same body from the CURRENT master formula text -- kept as one implementation so the two
/// callers can never drift apart on what a Data Table body cell should contain.
/// </summary>
internal static class DataTableBodyWriter
{
    /// <summary>
    /// Computes and writes (via <paramref name="writeCell"/>) every body cell of a one-variable Data
    /// Table. <paramref name="masterFormula"/> is the master/result formula's CURRENT text (read by
    /// the caller from either <paramref name="formulaCell"/> or, for row/column orientations, the
    /// table's own header cells at this same call) -- see OneVariableDataTableCommand.Apply for the
    /// original per-orientation semantics this preserves verbatim.
    /// </summary>
    public static List<CellAddress> ComputeAndApplyOneVariableBody(
        Sheet sheet,
        GridRange tableRange,
        CellAddress formulaCell,
        CellAddress inputCell,
        DataTableInputOrientation orientation,
        string? masterFormula,
        Action<CellAddress, Cell> writeCell,
        Workbook? workbook = null)
    {
        var affected = new List<CellAddress>();
        if (orientation == DataTableInputOrientation.Row)
        {
            // Row-oriented: trial values run across the header row; each body ROW can have its own
            // result formula in the header column (Excel: multiple result rows under one column of
            // trial values, each read from its own row's formula cell). The row hosting the
            // caller-supplied formulaCell keeps using the already-validated formula text verbatim
            // (so an explicitly-passed formula cell that isn't itself the header-column cell for its
            // row, e.g. a corner cell, still behaves exactly as before); every other row looks up its
            // own header-column formula. When that row's header cell holds a constant (or is blank)
            // instead of a formula, its result does not depend on the trial input at all, so Excel
            // just repeats that constant (0 for a blank header) rather than reusing an unrelated
            // formula — see NonFormulaHeaderValue.
            for (uint col = tableRange.Start.Col + 1; col <= tableRange.End.Col; col++)
            {
                var trialInputAddress = new CellAddress(tableRange.Start.Sheet, tableRange.Start.Row, col);
                for (uint row = tableRange.Start.Row + 1; row <= tableRange.End.Row; row++)
                {
                    var outputAddress = new CellAddress(tableRange.Start.Sheet, row, col);

                    if (row == formulaCell.Row)
                    {
                        writeCell(outputAddress, masterFormula is null
                            ? Cell.FromValue(NonFormulaHeaderValue(sheet.GetCell(formulaCell)))
                            : Cell.FromFormula(DataTableFormulaRewriter.ReplaceCellReference(masterFormula, inputCell, trialInputAddress, sheet, workbook)));
                    }
                    else
                    {
                        var headerCell = sheet.GetCell(new CellAddress(tableRange.Start.Sheet, row, tableRange.Start.Col));
                        if (headerCell?.FormulaText is { } rowFormula && !string.IsNullOrWhiteSpace(rowFormula))
                            writeCell(outputAddress, Cell.FromFormula(DataTableFormulaRewriter.ReplaceCellReference(rowFormula, inputCell, trialInputAddress, sheet, workbook)));
                        else
                            writeCell(outputAddress, Cell.FromValue(NonFormulaHeaderValue(headerCell)));
                    }

                    affected.Add(outputAddress);
                }
            }
        }
        else
        {
            // Column-oriented: trial values run down the header column; each body COLUMN can have
            // its own result formula in the header row (Excel: multiple result columns each read
            // from their own column's formula cell, e.g. PMT in B1 and CUMIPMT in C1). The column
            // hosting the caller-supplied formulaCell keeps using the already-validated formula
            // text verbatim; every other column looks up its own header-row formula. When that
            // column's header cell holds a constant (or is blank) instead of a formula, Excel just
            // repeats that constant (0 for a blank header) down the column rather than reusing an
            // unrelated formula — see NonFormulaHeaderValue.
            for (uint row = tableRange.Start.Row + 1; row <= tableRange.End.Row; row++)
            {
                var trialInputAddress = new CellAddress(tableRange.Start.Sheet, row, tableRange.Start.Col);
                for (uint col = tableRange.Start.Col + 1; col <= tableRange.End.Col; col++)
                {
                    var outputAddress = new CellAddress(tableRange.Start.Sheet, row, col);

                    if (col == formulaCell.Col)
                    {
                        writeCell(outputAddress, masterFormula is null
                            ? Cell.FromValue(NonFormulaHeaderValue(sheet.GetCell(formulaCell)))
                            : Cell.FromFormula(DataTableFormulaRewriter.ReplaceCellReference(masterFormula, inputCell, trialInputAddress, sheet, workbook)));
                    }
                    else
                    {
                        var headerCell = sheet.GetCell(new CellAddress(tableRange.Start.Sheet, tableRange.Start.Row, col));
                        if (headerCell?.FormulaText is { } colFormula && !string.IsNullOrWhiteSpace(colFormula))
                            writeCell(outputAddress, Cell.FromFormula(DataTableFormulaRewriter.ReplaceCellReference(colFormula, inputCell, trialInputAddress, sheet, workbook)));
                        else
                            writeCell(outputAddress, Cell.FromValue(NonFormulaHeaderValue(headerCell)));
                    }

                    affected.Add(outputAddress);
                }
            }
        }

        return affected;
    }

    /// <summary>
    /// Computes and writes (via <paramref name="writeCell"/>) every body cell of a two-variable Data
    /// Table from <paramref name="masterFormula"/> (the single corner formula's CURRENT text) --
    /// see TwoVariableDataTableCommand.Apply for the semantics this preserves verbatim. A corner
    /// with no formula (cleared, cut away, or holding a constant) gives its value in every result,
    /// 0 when empty, as Excel shows.
    /// </summary>
    public static List<CellAddress> ComputeAndApplyTwoVariableBody(
        Sheet sheet,
        GridRange tableRange,
        CellAddress rowInputCell,
        CellAddress columnInputCell,
        string? masterFormula,
        Action<CellAddress, Cell> writeCell,
        Workbook? workbook = null)
    {
        var affected = new List<CellAddress>();
        for (uint row = tableRange.Start.Row + 1; row <= tableRange.End.Row; row++)
        {
            var columnTrialInputAddress = new CellAddress(tableRange.Start.Sheet, row, tableRange.Start.Col);
            for (uint col = tableRange.Start.Col + 1; col <= tableRange.End.Col; col++)
            {
                var rowTrialInputAddress = new CellAddress(tableRange.Start.Sheet, tableRange.Start.Row, col);
                var outputAddress = new CellAddress(tableRange.Start.Sheet, row, col);
                if (masterFormula is null)
                {
                    writeCell(outputAddress, Cell.FromValue(NonFormulaHeaderValue(sheet.GetCell(tableRange.Start))));
                    affected.Add(outputAddress);
                    continue;
                }

                var rewritten = DataTableFormulaRewriter.ReplaceCellReference(masterFormula, columnInputCell, columnTrialInputAddress, sheet, workbook);
                rewritten = DataTableFormulaRewriter.ReplaceCellReference(rewritten, rowInputCell, rowTrialInputAddress, sheet, workbook);
                writeCell(outputAddress, Cell.FromFormula(rewritten));
                affected.Add(outputAddress);
            }
        }

        return affected;
    }

    /// <summary>
    /// The result to write for a body column/row whose header cell holds a constant (or is blank)
    /// rather than a formula. Such a header's value never depends on the trial input, so Excel
    /// simply repeats that constant down the whole column/row — a blank header repeats 0.
    /// </summary>
    private static ScalarValue NonFormulaHeaderValue(Cell? headerCell) =>
        headerCell is null || headerCell.Value is BlankValue ? new NumberValue(0) : headerCell.Value;
}

/// <summary>
/// R115-data-table-master-formula-refresh: OneVariableDataTableCommand/TwoVariableDataTableCommand
/// only ever read the master/result formula's text ONCE, at table-creation time, then wrote a
/// literal text substitution into every body cell (see <see cref="DataTableBodyWriter"/>) -- so
/// editing the master formula cell afterward silently left the whole table computing against the
/// stale, pre-edit formula forever (unlike real Excel, whose {=TABLE(...)} body re-reads the master
/// formula on every recalc). This command re-runs that same substitution from the registration's
/// CURRENT driver formula text, snapshotting the previous body content so it can be undone in the
/// same transaction as the edit that triggered it (see <see cref="DataTableAutoRefreshEffects"/>).
/// </summary>
internal sealed class DataTableBodyRefreshCommand : IWorkbookCommand
{
    private readonly DataTableRegistration _registration;
    private List<(CellAddress Address, Cell? PreviousCell)>? _snapshot;

    public string Label => "Data Table Refresh";

    public DataTableBodyRefreshCommand(DataTableRegistration registration)
    {
        _registration = registration;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_registration.TableRange.Start.Sheet);

        // A table whose input cell was deleted has nothing to substitute into: its results stay
        // #REF!, as in Excel, whatever is recalculated.
        if (_registration.HasDeletedInput)
            return new CommandOutcome(false, "The Data Table's input cell was deleted.");

        if (sheet.IsProtected)
        {
            // DataTableInputOrientation is irrelevant to this check (RejectIfAnyOutputCellUneditable
            // scans the same body rows/cols regardless), so Column is passed unconditionally.
            var protectionCheck = DataTableCommandGuards.RejectIfAnyOutputCellUneditable(
                ctx.Workbook, sheet, _registration.TableRange, DataTableInputOrientation.Column);
            if (protectionCheck is not null)
                return protectionCheck;
        }

        // A driver cell with no formula (cleared, cut away, or overwritten with a constant) gives
        // its own value in every result, 0 when it is empty, as Excel shows; the results used to
        // keep the old formula's values.
        var masterFormula = sheet.GetCell(_registration.FormulaCell)?.FormulaText;
        if (string.IsNullOrWhiteSpace(masterFormula))
            masterFormula = null;

        var range = _registration.TableRange;
        var body = new GridRange(new CellAddress(sheet.Id, range.Start.Row + 1, range.Start.Col + 1), range.End);
        if (TableHeaderRenameTransaction.CaptureRange(ctx, sheet, body).HasCandidates)
            return new CommandOutcome(false, "A Data Table cannot write formulas into structured-table headers.");

        _snapshot = [];
        var snapshot = _snapshot;
        void Write(CellAddress address, Cell cell)
        {
            snapshot.Add((address, sheet.GetCell(address)?.Clone()));
            sheet.SetCell(address, cell);
        }

        var affected = _registration.SecondInputCell is { } columnInputCell
            ? DataTableBodyWriter.ComputeAndApplyTwoVariableBody(
                sheet, _registration.TableRange, _registration.InputCell, columnInputCell, masterFormula, Write, ctx.Workbook)
            : DataTableBodyWriter.ComputeAndApplyOneVariableBody(
                sheet, _registration.TableRange, _registration.FormulaCell, _registration.InputCell,
                _registration.IsRowOriented ? DataTableInputOrientation.Row : DataTableInputOrientation.Column,
                masterFormula, Write, ctx.Workbook);

        return new CommandOutcome(true, AffectedCells: affected, IsNoOp: NothingChanged(sheet));
    }

    /// <summary>
    /// r257: this command re-runs the whole Data Table body from the master formula whenever a cell
    /// the table depends on is edited, so it fires on edits that leave the results identical --
    /// changing a cell outside the substituted inputs, or re-entering the same value. Without this
    /// it still pushed an undo entry, and UndoRedoStack.Push clears the redo stack, destroying a
    /// real edit the user could have redone.
    ///
    /// <para>r240 wrote a guard here and REVERTED it, because there was no behavioural test and the
    /// stale-entry contract correctly refused an entry that declared IsNoOp while still being listed
    /// as broken. This one keeps the guard and adds the tests. The decision is POST-HOC over the
    /// command's whole undo record: <c>_snapshot</c> is the only thing Revert restores, and the
    /// comparison is the cell-editing commands' own, so "unchanged" means every field of every
    /// written cell matches what was there.</para>
    /// </summary>
    private bool NothingChanged(Sheet sheet)
    {
        if (_snapshot is null)
            return true;

        foreach (var (address, previousCell) in _snapshot)
        {
            if (!CellEditCompanionSnapshot.SameCellOrAbsent(sheet, address, previousCell))
                return false;
        }

        return true;
    }

    public void Revert(ICommandContext ctx)
    {
        if (_snapshot is null)
            return;

        var sheet = ctx.GetSheet(_registration.TableRange.Start.Sheet);
        foreach (var (address, previousCell) in _snapshot)
        {
            if (previousCell is null)
                sheet.ClearCell(address);
            else
                sheet.SetCell(address, previousCell.Clone());
        }
    }
}

/// <summary>
/// R115-data-table-master-formula-refresh: run from <see cref="EditCellsCommand"/> and
/// <see cref="GroupedEditCellsCommand"/> (the app's cell-edit choke points -- see
/// StructuredTableEditEffects for the identical pattern already used there for structured-table
/// auto-expand), exactly the same way, in the same undo transaction as the edit itself. Detects
/// whether any just-applied edit landed on the master/header formula cell of a registered Data
/// Table (<see cref="Sheet.DataTableRegistrations"/>) and, if so, re-derives that table's body from
/// the driver cell's now-current formula text via <see cref="DataTableBodyRefreshCommand"/>.
/// </summary>
public static class DataTableAutoRefreshEffects
{
    /// <summary>
    /// Best-effort, matching StructuredTableEditEffects: a refresh that fails (e.g. because the
    /// driver cell no longer holds a formula, or the sheet is protected against that body region) is
    /// simply skipped rather than failing the whole edit, since the base cell edit has already been
    /// committed by the time this runs. Returns every body cell address a refresh wrote, so the
    /// caller can fold them into its own <see cref="CommandOutcome.AffectedCells"/> and get them
    /// recalculated.
    ///
    /// R118-calc-except-data-tables: this is the single choke point deciding whether an edit gets to
    /// re-derive (rewrite) a Data Table body's formula TEXT at all -- gated here on
    /// <see cref="WorkbookCalculationMode.Automatic"/> so it agrees with
    /// WorkbookCellEditService.RecalculateIfAutomatic's own calc-mode decision about whether to
    /// re-evaluate a body's VALUE. Splitting those two decisions across independent code paths (one
    /// deciding whether to rewrite the formula text, the other independently deciding whether to
    /// evaluate it) is exactly what let a body cell get rewritten to a brand-new, not-yet-evaluated
    /// (blank-valued) Cell here while AutomaticExceptDataTables/Manual's recalc-time skip then left it
    /// forever unevaluated -- neither "frozen at its previous value" (the desired behaviour) nor
    /// correctly recomputed, just blank. In AutomaticExceptDataTables and Manual mode, a Data Table's
    /// body (formula text AND value) must stay completely untouched at edit time no matter what changed
    /// -- including an edit that lands squarely on the master/driver formula cell itself -- and only
    /// <see cref="RefreshAllTables"/> (driven from F9 / Shift+F9, which always forces every Data Table
    /// fresh regardless of calc mode) re-derives it.
    /// </summary>
    public static IReadOnlyList<CellAddress> Apply(
        ICommandContext ctx,
        IReadOnlyList<(CellAddress Address, Cell NewCell)> edits,
        List<IWorkbookCommand> applied)
    {
        if (edits.Count == 0)
            return [];

        if (ctx.Workbook.CalculationMode != WorkbookCalculationMode.Automatic)
            return [];

        var editedAddresses = new List<CellAddress>(edits.Count);
        foreach (var (address, _) in edits)
            editedAddresses.Add(address);

        List<CellAddress>? extraAffectedCells = null;

        // A table's driver chain can run through formulas on OTHER sheets, so an edit anywhere in the
        // workbook can stale a table on any sheet: visit every sheet that hosts one, not just the
        // sheets that were edited.
        foreach (var sheet in ctx.Workbook.Sheets)
        {
            if (!sheet.HasDataTableRanges)
                continue;

            foreach (var registration in sheet.DataTableRegistrations)
            {
                if (!IsDriverCellAmongEdits(ctx.Workbook, sheet, registration, editedAddresses))
                    continue;

                var refreshCommand = new DataTableBodyRefreshCommand(registration);
                CommandOutcome outcome;
                try
                {
                    outcome = refreshCommand.Apply(ctx);
                }
                catch
                {
                    // R175-auditB-F1: same rollback-family defect fixed this round in
                    // StructuredTableEditEffects.Apply (Commands.cs) -- refreshCommand can throw
                    // PARTWAY through re-deriving the table body instead of merely returning a
                    // failed CommandOutcome. A failed CommandOutcome is already handled by this
                    // method's documented "best-effort, silently skip" contract (refreshCommand is
                    // simply never added to `applied`) -- but an exception is different: it
                    // propagates out of this static helper, through EditCellsCommand.Apply (which
                    // does not catch it), up to CommandBus.Execute's own top-level handler, which
                    // reverts the whole edit command (its Revert calls
                    // DataTableAutoRefreshEffects/StructuredTableEditEffects.Revert, which unwinds
                    // every entry already in `applied` -- every earlier sibling refresh in this
                    // loop is already correctly rolled back that way). The one thing that mechanism
                    // cannot fix is THIS command's own partial mutation, because refreshCommand was
                    // never added to `applied`. Best-effort revert it here before rethrowing so the
                    // original exception is not lost.
                    try { refreshCommand.Revert(ctx); } catch { }
                    throw;
                }
                if (!outcome.Success)
                    continue;

                applied.Add(refreshCommand);
                if (outcome.AffectedCells is { Count: > 0 } cells)
                    (extraAffectedCells ??= []).AddRange(cells);
            }
        }

        return extraAffectedCells ?? [];
    }

    /// <summary>
    /// Unconditionally re-derives every registered Data Table's body on <paramref name="sheet"/>, from
    /// its driver formula's CURRENT text, regardless of what (if anything) changed since the last
    /// calculation and regardless of <see cref="WorkbookCalculationMode"/> -- F9 (Calculate Now) /
    /// Shift+F9 (Calculate Sheet) always force a fresh Data Table result no matter the calc mode (see
    /// <see cref="Apply"/>'s own CalculationMode gate, which is what leaves a body's formula text stale
    /// while AutomaticExceptDataTables/Manual mode is otherwise in effect). Called from
    /// WorkbookCellEditService.RecalculateAll/RecalculateSheet so a driver/precedent edit that landed
    /// while frozen is picked up the moment the user actually asks for a recalculation, not just its
    /// VALUE (which ordinary full recalculation already refreshes) but its formula TEXT too.
    /// </summary>
    public static IReadOnlyList<CellAddress> RefreshAllTables(ICommandContext ctx, Sheet sheet)
    {
        if (!sheet.HasDataTableRanges)
            return [];

        List<CellAddress>? affectedCells = null;
        foreach (var registration in sheet.DataTableRegistrations)
        {
            var outcome = new DataTableBodyRefreshCommand(registration).Apply(ctx);
            if (outcome.Success && outcome.AffectedCells is { Count: > 0 } cells)
                (affectedCells ??= []).AddRange(cells);
        }

        return affectedCells ?? [];
    }

    /// <summary>
    /// Whether any address in <paramref name="editedAddresses"/> is a driver cell for
    /// <paramref name="registration"/>'s table -- its master formula cell always; for a one-variable
    /// table, also any OTHER header row/column cell (see DataTableBodyWriter's per-orientation header
    /// lookup, which every body column/row besides the master's own re-reads live) -- OR any INTERMEDIATE
    /// cell that a driver formula reaches only indirectly (e.g. driver cell D1 = "=C1" where C1 itself
    /// holds the formula that actually references the input cell). DataTableFormulaRewriter.InlineAndSubstitute
    /// textually inlines such an intermediate cell's formula text into the table body at
    /// substitution time (see its own remarks), so the body stays "live" only against that frozen
    /// snapshot -- an edit that lands on D1 itself is already caught by ordinary recalculation AND by
    /// the direct check above, but an edit to C1 changes what a fresh substitution would produce
    /// without ever touching a cell this method previously recognised, silently freezing the body
    /// forever. <see cref="DataTableFormulaRewriter.CollectSameSheetPrecedents"/> walks the same
    /// same-sheet reference chain InlineAndSubstitute would, so any cell it could ever inline is
    /// treated as a driver here too.
    /// </summary>
    private static bool IsDriverCellAmongEdits(Workbook workbook, Sheet sheet, DataTableRegistration registration, List<CellAddress> editedAddresses)
    {
        var tableRange = registration.TableRange;
        HashSet<CellAddress>? precedents = null;

        foreach (var address in editedAddresses)
        {
            if (address.Equals(registration.FormulaCell))
                return true;

            // Precedents can live on other sheets (a driver chain that crosses sheets), so test every edit.
            precedents ??= CollectDriverPrecedents(workbook, sheet, registration);
            if (precedents.Contains(address))
                return true;

            if (registration.SecondInputCell is not null)
                continue; // two-variable tables have only the single corner driver cell (+ its precedents) above

            if (address.Sheet != tableRange.Start.Sheet)
                continue;

            if (registration.IsRowOriented)
            {
                if (address.Col == tableRange.Start.Col &&
                    address.Row > tableRange.Start.Row && address.Row <= tableRange.End.Row)
                    return true;
            }
            else
            {
                if (address.Row == tableRange.Start.Row &&
                    address.Col > tableRange.Start.Col && address.Col <= tableRange.End.Col)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The full set of same-sheet cells that would actually get textually inlined into the body while
    /// substituting every driver formula of <paramref name="registration"/>'s table for its input
    /// cell(s): its master/corner formula cell always, plus -- for a one-variable table -- every OTHER
    /// header row/column cell too, since each hosts its own independent result formula (see
    /// DataTableBodyWriter's per-orientation header lookup). A two-variable table's header row/column
    /// cells are themselves trial-value inputs, never formulas, so only the corner cell's chain applies
    /// there, checked against BOTH its input cells (<see cref="DataTableRegistration.InputCell"/>, the row
    /// input, and <see cref="DataTableRegistration.SecondInputCell"/>, the column input) since
    /// ComputeAndApplyTwoVariableBody substitutes each independently and either substitution failing to
    /// find its input cell directly triggers its own inlining pass (see
    /// <see cref="DataTableFormulaRewriter.CollectSameSheetPrecedents"/>'s remarks on why this must be
    /// gated per input cell, not a blind reachability walk).
    /// </summary>
    private static HashSet<CellAddress> CollectDriverPrecedents(Workbook workbook, Sheet sheet, DataTableRegistration registration)
    {
        var result = new HashSet<CellAddress>();

        void CollectFrom(CellAddress driverCell)
        {
            var formula = sheet.GetCell(driverCell)?.FormulaText;
            if (string.IsNullOrWhiteSpace(formula))
                return;

            DataTableFormulaRewriter.CollectSameSheetPrecedents(formula, registration.InputCell, sheet, result, 0, workbook);
            if (registration.SecondInputCell is { } secondInput)
                DataTableFormulaRewriter.CollectSameSheetPrecedents(formula, secondInput, sheet, result, 0, workbook);
        }

        CollectFrom(registration.FormulaCell);

        if (registration.SecondInputCell is null)
        {
            var tableRange = registration.TableRange;
            if (registration.IsRowOriented)
            {
                for (uint row = tableRange.Start.Row + 1; row <= tableRange.End.Row; row++)
                    CollectFrom(new CellAddress(tableRange.Start.Sheet, row, tableRange.Start.Col));
            }
            else
            {
                for (uint col = tableRange.Start.Col + 1; col <= tableRange.End.Col; col++)
                    CollectFrom(new CellAddress(tableRange.Start.Sheet, tableRange.Start.Row, col));
            }
        }

        return result;
    }
}
