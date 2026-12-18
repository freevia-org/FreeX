using FreeX.Core.Formula;
using FreeX.Core.Model;
using System.Globalization;
using System.Text.RegularExpressions;

namespace FreeX.Core.Commands;

public static partial class FormulaAuditingService
{
    private const string OmittedAdjacentCellsAggregateFunctionPattern = "SUMSQ|SUM|AVEDEV|AVERAGEA|AVERAGE|COUNTA|COUNT|DEVSQ|GEOMEAN|HARMEAN|MEDIAN|MINA|MIN|MAXA|MAX|PRODUCT|STDEV\\.S|STDEV\\.P|STDEVP|STDEV|VAR\\.S|VAR\\.P|VARP|VAR|SUBTOTAL|AGGREGATE";

    private static readonly string[] OmittedAdjacentCellsAggregateFunctions =
    [
        "SUM",
        "SUMSQ",
        "AVEDEV",
        "AVERAGEA",
        "AVERAGE",
        "COUNT",
        "COUNTA",
        "DEVSQ",
        "GEOMEAN",
        "HARMEAN",
        "MEDIAN",
        "MINA",
        "MIN",
        "MAXA",
        "MAX",
        "PRODUCT",
        "STDEV.S",
        "STDEV.P",
        "STDEVP",
        "STDEV",
        "VAR.S",
        "VAR.P",
        "VARP",
        "VAR",
        "SUBTOTAL",
        "AGGREGATE"
    ];

    /// <param name="cyclicCells">
    /// Cells the caller's <c>RecalcEngine</c> most recently classified as part of a non-iterative
    /// circular reference (see <c>RecalcEngine.CyclicCells</c>). Since r66 (circular -&gt; 0), a
    /// cyclic cell's <see cref="Cell.Value"/> is seeded to a plain 0 rather than
    /// <see cref="ErrorValue.Circular"/> (Excel shows a warning dialog, not a fabricated error
    /// value), so the cell-value scan below can no longer discover it on its own -- callers that
    /// want "Formulas with circular references" to still surface must pass the engine's set here.
    /// Optional and defaults to none so existing callers keep compiling unchanged.
    /// </param>
    public static IReadOnlyList<FormulaErrorInfo> FindFormulaErrors(
        Workbook workbook,
        SheetId? sheetId = null,
        IReadOnlyCollection<CellAddress>? cyclicCells = null)
    {
        var result = new List<FormulaErrorInfo>();
        var checkCircularReferences =
            cyclicCells is { Count: > 0 } &&
            !workbook.DisabledFormulaErrorCodes.Contains(ErrorValue.Circular.Code);

        foreach (var sheet in workbook.Sheets)
        {
            if (sheetId.HasValue && sheet.Id != sheetId.Value)
                continue;

            List<FormulaErrorInfo>? sheetErrors = null;
            foreach (var ((row, col), cell) in sheet.GetOccupiedCellMap())
            {
                if (cell.IgnoreFormulaError)
                    continue;

                if (cell.Value is not ErrorValue error)
                    continue;

                if (workbook.DisabledFormulaErrorCodes.Contains(error.Code))
                    continue;

                var address = new CellAddress(sheet.Id, row, col);
                (sheetErrors ??= []).Add(new FormulaErrorInfo(
                    sheet.Id,
                    sheet.Name,
                    address,
                    error,
                    cell.HasFormula ? cell.FormulaText : null));
            }

            if (checkCircularReferences)
            {
                foreach (var cyclicAddress in cyclicCells!)
                {
                    if (cyclicAddress.Sheet != sheet.Id)
                        continue;

                    if (sheet.GetCell(cyclicAddress) is not { } cyclicCell || cyclicCell.IgnoreFormulaError)
                        continue;

                    (sheetErrors ??= []).Add(new FormulaErrorInfo(
                        sheet.Id,
                        sheet.Name,
                        cyclicAddress,
                        ErrorValue.Circular,
                        cyclicCell.HasFormula ? cyclicCell.FormulaText : null));
                }
            }

            if (sheetErrors is null)
                continue;

            sheetErrors.Sort(CompareFormulaErrors);
            result.AddRange(sheetErrors);
        }

        return result;
    }

    private static int CompareFormulaErrors(FormulaErrorInfo left, FormulaErrorInfo right)
    {
        var rowComparison = left.Address.Row.CompareTo(right.Address.Row);
        return rowComparison != 0
            ? rowComparison
            : left.Address.Col.CompareTo(right.Address.Col);
    }

    /// <param name="cyclicCells">
    /// Cells the caller's <c>RecalcEngine</c> most recently classified as part of a non-iterative
    /// circular reference (see <c>RecalcEngine.CyclicCells</c>). See the matching parameter on
    /// <see cref="FindFormulaErrors"/> for why this must be threaded in explicitly rather than
    /// discovered from cell values. Optional and defaults to none so existing callers keep
    /// compiling unchanged.
    /// </param>
    public static IReadOnlyList<FormulaErrorIssue> FindFormulaErrorIssues(
        Workbook workbook,
        SheetId? sheetId = null,
        IReadOnlyCollection<CellAddress>? cyclicCells = null)
    {
        var result = new List<FormulaErrorIssue>();
        result.AddRange(FindLiteralFormulaErrorIssues(workbook, sheetId, cyclicCells));
        result.AddRange(FindFormulaCellIssues(workbook, sheetId));
        result.AddRange(FindInvalidDataValidationIssues(workbook, sheetId));

        if (result.Count <= 1)
            return result;

        var sheetOrder = workbook.Sheets
            .Select((sheet, index) => (sheet.Id, index))
            .ToDictionary(x => x.Id, x => x.index);

        result.Sort((left, right) => CompareFormulaIssues(left, right, sheetOrder));
        return result;
    }

    /// <summary>Formula count above which the background indicators skip the whole-sheet formula-pattern rules.</summary>
    public const int BackgroundFormulaPatternRuleLimit = 20_000;

    /// <summary>
    /// Excel's background error checking: the cells of one sheet that show the green error
    /// indicator in their top-left corner, each with the rule that flagged it. Formulas that return
    /// an error come first, as in Excel's smart tag. Typed error constants, invalid validation
    /// entries and circular references carry no indicator, and "Formulas referring to empty cells"
    /// is left out because Excel ships with that rule switched off.
    /// </summary>
    public static IReadOnlyDictionary<CellAddress, string> FindBackgroundErrorIndicators(Workbook workbook, SheetId sheetId)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        var result = new Dictionary<CellAddress, string>();
        foreach (var issue in FindLiteralFormulaErrorIssues(workbook, sheetId))
        {
            if (issue.FormulaText is null && issue.ErrorCode.StartsWith('#'))
                continue;

            result.TryAdd(issue.Address, issue.ErrorCode);
        }

        // The formula-pattern rules (inconsistent formulas, omitted adjacent cells, ...) scan every
        // formula on the sheet; Excel runs them in the background, but here they run when the sheet
        // is repainted after an edit. Above this size that scan (~4 ms per 1,000 formulas) would lag
        // typing, so very large sheets keep only the per-cell rules above.
        if (workbook.GetSheet(sheetId) is { FormulaCellCount: <= BackgroundFormulaPatternRuleLimit })
        {
            foreach (var issue in FindFormulaCellIssues(workbook, sheetId, includeBlankReferences: false))
                result.TryAdd(issue.Address, issue.ErrorCode);
        }

        return result;
    }

    private static IEnumerable<FormulaErrorIssue> FindLiteralFormulaErrorIssues(
        Workbook workbook,
        SheetId? sheetId,
        IReadOnlyCollection<CellAddress>? cyclicCells = null)
    {
        var checkNumberStoredAsText = !workbook.DisabledFormulaErrorCodes.Contains(NumberStoredAsTextErrorCode);
        var checkTwoDigitYearTextDate = !workbook.DisabledFormulaErrorCodes.Contains(TwoDigitYearTextDateErrorCode);
        var checkFormulaStoredAsText = !workbook.DisabledFormulaErrorCodes.Contains(FormulaStoredAsTextErrorCode);
        var checkCircularReferences =
            cyclicCells is { Count: > 0 } &&
            !workbook.DisabledFormulaErrorCodes.Contains(ErrorValue.Circular.Code);

        foreach (var sheet in workbook.Sheets)
        {
            if (sheetId.HasValue && sheet.Id != sheetId.Value)
                continue;

            foreach (var (address, cell) in sheet.EnumerateCells())
            {
                if (cell.IgnoreFormulaError)
                    continue;

                if (cell.Value is ErrorValue error &&
                    !workbook.DisabledFormulaErrorCodes.Contains(error.Code))
                {
                    yield return new FormulaErrorIssue(
                        sheet.Id,
                        sheet.Name,
                        address,
                        address.ToA1(),
                        error.Code,
                        cell.FormulaText is null ? null : "=" + cell.FormulaText,
                        DescribeError(error));
                }

                if (cell.HasFormula || cell.Value is not TextValue text)
                    continue;

                if (checkNumberStoredAsText && IsNumberStoredAsText(text.Value))
                {
                    yield return new FormulaErrorIssue(
                        sheet.Id,
                        sheet.Name,
                        address,
                        address.ToA1(),
                        NumberStoredAsTextErrorCode,
                        null,
                        "The number in this cell is formatted as text or preceded by an apostrophe.");
                }

                if (checkTwoDigitYearTextDate && IsTextDateWithTwoDigitYear(text.Value))
                {
                    yield return new FormulaErrorIssue(
                        sheet.Id,
                        sheet.Name,
                        address,
                        address.ToA1(),
                        TwoDigitYearTextDateErrorCode,
                        null,
                        "The text date in this cell contains a two-digit year.");
                }

                if (checkFormulaStoredAsText && IsFormulaTextLiteral(text.Value))
                {
                    yield return new FormulaErrorIssue(
                        sheet.Id,
                        sheet.Name,
                        address,
                        address.ToA1(),
                        FormulaStoredAsTextErrorCode,
                        null,
                        "The text in this cell starts with '=' or a fullwidth equals sign, optionally after an apostrophe, and is stored as text instead of a formula.");
                }
            }

            if (!checkCircularReferences)
                continue;

            foreach (var cyclicAddress in cyclicCells!)
            {
                if (cyclicAddress.Sheet != sheet.Id)
                    continue;

                if (sheet.GetCell(cyclicAddress) is not { } cyclicCell || cyclicCell.IgnoreFormulaError)
                    continue;

                yield return new FormulaErrorIssue(
                    sheet.Id,
                    sheet.Name,
                    cyclicAddress,
                    cyclicAddress.ToA1(),
                    ErrorValue.Circular.Code,
                    cyclicCell.FormulaText is null ? null : "=" + cyclicCell.FormulaText,
                    DescribeError(ErrorValue.Circular));
            }
        }
    }

    private static int CompareFormulaIssues(
        FormulaErrorIssue left,
        FormulaErrorIssue right,
        IReadOnlyDictionary<SheetId, int> sheetOrder)
    {
        var sheetComparison = sheetOrder
            .GetValueOrDefault(left.SheetId, int.MaxValue)
            .CompareTo(sheetOrder.GetValueOrDefault(right.SheetId, int.MaxValue));
        if (sheetComparison != 0)
            return sheetComparison;

        var rowComparison = left.Address.Row.CompareTo(right.Address.Row);
        return rowComparison != 0
            ? rowComparison
            : left.Address.Col.CompareTo(right.Address.Col);
    }

    internal static bool HasIgnorableFormulaIssue(Workbook workbook, SheetId sheetId, CellAddress address, Cell cell)
    {
        var disabledCodes = workbook.DisabledFormulaErrorCodes;
        return
            (cell.Value is ErrorValue error && !disabledCodes.Contains(error.Code)) ||
            (!disabledCodes.Contains(NumberStoredAsTextErrorCode) &&
                !cell.HasFormula &&
                cell.Value is TextValue text &&
                IsNumberStoredAsText(text.Value)) ||
            (!disabledCodes.Contains(TwoDigitYearTextDateErrorCode) &&
                !cell.HasFormula &&
                cell.Value is TextValue dateText &&
                IsTextDateWithTwoDigitYear(dateText.Value)) ||
            (!disabledCodes.Contains(FormulaStoredAsTextErrorCode) &&
                IsFormulaStoredAsText(cell)) ||
            (!disabledCodes.Contains(FormulaRefersToBlankCellsErrorCode) &&
                FormulaRefersToBlankCells(workbook, sheetId, cell)) ||
            (!disabledCodes.Contains(InconsistentCalculatedColumnFormulaErrorCode) &&
                IsInconsistentCalculatedColumnFormula(workbook, sheetId, address, cell)) ||
            (!disabledCodes.Contains(InconsistentFormulaErrorCode) &&
                IsInconsistentFormula(workbook, sheetId, address)) ||
            (!disabledCodes.Contains(FormulaOmitsAdjacentCellsErrorCode) &&
                FormulaOmitsAdjacentCells(workbook, sheetId, address, cell)) ||
            (!disabledCodes.Contains(UnlockedFormulaCellsErrorCode) &&
                IsUnlockedFormulaCell(workbook, address, cell)) ||
            IsInvalidDataValidationEntry(workbook, sheetId, address, cell);
    }

    private static IEnumerable<FormulaErrorIssue> FindFormulaRefersToBlankCellsIssues(Workbook workbook, SheetId? sheetId)
    {
        foreach (var sheet in workbook.Sheets)
        {
            if (sheetId.HasValue && sheet.Id != sheetId.Value)
                continue;

            foreach (var (address, cell) in EnumerateFormulaIssueCandidates(sheet))
            {
                if (cell.IgnoreFormulaError || !FormulaRefersToBlankCells(workbook, sheet.Id, cell))
                    continue;

                yield return new FormulaErrorIssue(
                    sheet.Id,
                    sheet.Name,
                    address,
                    address.ToA1(),
                    FormulaRefersToBlankCellsErrorCode,
                    cell.FormulaText is null ? null : "=" + cell.FormulaText,
                    "The formula refers to one or more blank cells.");
            }
        }
    }

    private static IEnumerable<FormulaErrorIssue> FindFormulaCellIssues(
        Workbook workbook,
        SheetId? sheetId,
        bool includeBlankReferences = true)
    {
        var checkBlankReferences = includeBlankReferences &&
            !workbook.DisabledFormulaErrorCodes.Contains(FormulaRefersToBlankCellsErrorCode);
        var checkInconsistentCalculatedColumnFormulas = !workbook.DisabledFormulaErrorCodes.Contains(InconsistentCalculatedColumnFormulaErrorCode);
        var checkInconsistentFormulas = !workbook.DisabledFormulaErrorCodes.Contains(InconsistentFormulaErrorCode);
        var checkOmittedAdjacentCells = !workbook.DisabledFormulaErrorCodes.Contains(FormulaOmitsAdjacentCellsErrorCode);
        var checkUnlockedFormulaCells = !workbook.DisabledFormulaErrorCodes.Contains(UnlockedFormulaCellsErrorCode);
        if (!checkBlankReferences &&
            !checkInconsistentCalculatedColumnFormulas &&
            !checkInconsistentFormulas &&
            !checkOmittedAdjacentCells &&
            !checkUnlockedFormulaCells)
        {
            yield break;
        }

        var flaggedInconsistentFormulas = checkInconsistentFormulas ? new HashSet<CellAddress>() : null;
        HashSet<CellAddress>? flaggedCalculatedColumnFormulas = null;
        foreach (var sheet in workbook.Sheets)
        {
            if (sheetId.HasValue && sheet.Id != sheetId.Value)
                continue;

            if (sheet.FormulaCellCount == 0)
                continue;

            var checkCalculatedColumnFormulasForSheet =
                checkInconsistentCalculatedColumnFormulas &&
                sheet.StructuredTables.Count > 0;
            List<FormulaPattern>? formulas = checkInconsistentFormulas
                ? new List<FormulaPattern>(sheet.FormulaCellCount)
                : null;

            foreach (var (address, cell) in EnumerateFormulaIssueCandidates(sheet))
            {
                if (cell.IgnoreFormulaError)
                    continue;

                if (checkCalculatedColumnFormulasForSheet &&
                    IsInconsistentCalculatedColumnFormula(sheet, address, cell))
                {
                    flaggedCalculatedColumnFormulas ??= [];
                    flaggedCalculatedColumnFormulas?.Add(address);
                    yield return new FormulaErrorIssue(
                        sheet.Id,
                        sheet.Name,
                        address,
                        address.ToA1(),
                        InconsistentCalculatedColumnFormulaErrorCode,
                        cell.FormulaText is null ? null : "=" + cell.FormulaText,
                        "The formula is inconsistent with the table calculated column formula.");
                }

                if (checkBlankReferences && FormulaRefersToBlankCells(workbook, sheet.Id, cell))
                {
                    yield return new FormulaErrorIssue(
                        sheet.Id,
                        sheet.Name,
                        address,
                        address.ToA1(),
                        FormulaRefersToBlankCellsErrorCode,
                        cell.FormulaText is null ? null : "=" + cell.FormulaText,
                        "The formula refers to one or more blank cells.");
                }

                if (formulas is not null &&
                    (!checkCalculatedColumnFormulasForSheet ||
                     flaggedCalculatedColumnFormulas?.Contains(address) != true) &&
                    !string.IsNullOrWhiteSpace(cell.FormulaText))
                {
                    formulas.Add(new FormulaPattern(address, cell.FormulaText!, NormalizeFormulaPattern(address, cell.FormulaText!)));
                }

                if (checkOmittedAdjacentCells && FormulaOmitsAdjacentCells(workbook, sheet.Id, address, cell))
                {
                    yield return new FormulaErrorIssue(
                        sheet.Id,
                        sheet.Name,
                        address,
                        address.ToA1(),
                        FormulaOmitsAdjacentCellsErrorCode,
                        cell.FormulaText is null ? null : "=" + cell.FormulaText,
                        "The formula omits adjacent cells in the region.");
                }

                if (checkUnlockedFormulaCells && IsUnlockedFormulaCell(workbook, address, cell))
                {
                    yield return new FormulaErrorIssue(
                        sheet.Id,
                        sheet.Name,
                        address,
                        address.ToA1(),
                        UnlockedFormulaCellsErrorCode,
                        cell.FormulaText is null ? null : "=" + cell.FormulaText,
                        "The formula cell is unlocked and may be changed when the worksheet is protected.");
                }
            }

            if (formulas is null || formulas.Count == 0 || flaggedInconsistentFormulas is null)
                continue;

            foreach (var issue in FindInconsistentFormulaRuns(sheet, formulas, flaggedInconsistentFormulas, groupByRow: true))
                yield return issue;

            foreach (var issue in FindInconsistentFormulaRuns(sheet, formulas, flaggedInconsistentFormulas, groupByRow: false))
                yield return issue;
        }
    }

    private static IEnumerable<FormulaErrorIssue> FindInconsistentFormulaIssues(Workbook workbook, SheetId? sheetId)
    {
        var flagged = new HashSet<CellAddress>();
        foreach (var sheet in workbook.Sheets)
        {
            if (sheetId.HasValue && sheet.Id != sheetId.Value)
                continue;

            if (sheet.FormulaCellCount == 0)
                continue;

            var formulas = new List<FormulaPattern>(sheet.FormulaCellCount);
            foreach (var (address, cell) in EnumerateFormulaIssueCandidates(sheet))
            {
                if (cell.IgnoreFormulaError || string.IsNullOrWhiteSpace(cell.FormulaText))
                    continue;

                formulas.Add(new FormulaPattern(address, cell.FormulaText!, NormalizeFormulaPattern(address, cell.FormulaText!)));
            }

            foreach (var issue in FindInconsistentFormulaRuns(sheet, formulas, flagged, groupByRow: true))
                yield return issue;

            foreach (var issue in FindInconsistentFormulaRuns(sheet, formulas, flagged, groupByRow: false))
                yield return issue;
        }
    }

    private static IEnumerable<FormulaErrorIssue> FindInconsistentFormulaRuns(
        Sheet sheet,
        List<FormulaPattern> formulas,
        HashSet<CellAddress> flagged,
        bool groupByRow)
    {
        if (formulas.Count < 3)
            yield break;

        var patternsByAddress = new Dictionary<CellAddress, string>(formulas.Count);
        foreach (var formula in formulas)
            patternsByAddress[formula.Address] = formula.Pattern;

        formulas.Sort(groupByRow ? CompareFormulaPatternByRowThenColumn : CompareFormulaPatternByColumnThenRow);

        var runStart = 0;
        for (var index = 1; index <= formulas.Count; index++)
        {
            if (index < formulas.Count &&
                FormulaPatternsShareGroup(formulas[index - 1], formulas[index], groupByRow) &&
                AreAdjacentFormulaPatterns(formulas[index - 1], formulas[index]))
            {
                continue;
            }

            var runCount = index - runStart;
            if (runCount >= 3)
            {
                foreach (var issue in FindInconsistentFormulaRunIssues(sheet, formulas, runStart, runCount, flagged, patternsByAddress))
                    yield return issue;
            }

            runStart = index;
        }
    }

    private static IEnumerable<FormulaErrorIssue> FindInconsistentFormulaRunIssues(
        Sheet sheet,
        IReadOnlyList<FormulaPattern> formulas,
        int start,
        int count,
        HashSet<CellAddress> flagged,
        IReadOnlyDictionary<CellAddress, string> patternsByAddress)
    {
        var patternCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var majorityCount = 0;
        var end = start + count;
        for (var index = start; index < end; index++)
        {
            var formula = formulas[index];
            var formulaCount = patternCounts.GetValueOrDefault(formula.Pattern) + 1;
            patternCounts[formula.Pattern] = formulaCount;
            if (formulaCount > majorityCount)
                majorityCount = formulaCount;
        }

        if (patternCounts.Count < 2 || majorityCount < 2)
            yield break;

        for (var index = start; index < end; index++)
        {
            var outlier = formulas[index];
            if (patternCounts[outlier.Pattern] != 1)
                continue;

            // A formula that differs from its column but continues the pattern of a neighbour (a
            // totals row under per-row totals, F7 = SUM(F2:F6) beside E7 = SUM(E2:E6)) is not
            // inconsistent: Excel flags neither of the two directions there.
            if (SharesPatternWithNeighbour(outlier, patternsByAddress))
                continue;

            if (!flagged.Add(outlier.Address))
                continue;

            yield return new FormulaErrorIssue(
                sheet.Id,
                sheet.Name,
                outlier.Address,
                outlier.Address.ToA1(),
                InconsistentFormulaErrorCode,
                "=" + outlier.FormulaText,
                "The formula is inconsistent with nearby formulas.");
        }
    }

    private static bool SharesPatternWithNeighbour(
        FormulaPattern formula,
        IReadOnlyDictionary<CellAddress, string> patternsByAddress)
    {
        var address = formula.Address;
        return Matches((int)address.Row - 1, (int)address.Col) ||
               Matches((int)address.Row + 1, (int)address.Col) ||
               Matches((int)address.Row, (int)address.Col - 1) ||
               Matches((int)address.Row, (int)address.Col + 1);

        bool Matches(int row, int col) =>
            row >= 1 && col >= 1 &&
            patternsByAddress.TryGetValue(new CellAddress(address.Sheet, (uint)row, (uint)col), out var pattern) &&
            string.Equals(pattern, formula.Pattern, StringComparison.Ordinal);
    }

    private static int CompareFormulaPatternByRowThenColumn(FormulaPattern left, FormulaPattern right)
    {
        var rowComparison = left.Address.Row.CompareTo(right.Address.Row);
        return rowComparison != 0
            ? rowComparison
            : left.Address.Col.CompareTo(right.Address.Col);
    }

    private static int CompareFormulaPatternByColumnThenRow(FormulaPattern left, FormulaPattern right)
    {
        var columnComparison = left.Address.Col.CompareTo(right.Address.Col);
        return columnComparison != 0
            ? columnComparison
            : left.Address.Row.CompareTo(right.Address.Row);
    }

    private static bool FormulaPatternsShareGroup(FormulaPattern left, FormulaPattern right, bool groupByRow) =>
        groupByRow
            ? left.Address.Row == right.Address.Row
            : left.Address.Col == right.Address.Col;

    private static bool AreAdjacentFormulaPatterns(FormulaPattern left, FormulaPattern right) =>
        Math.Abs((int)left.Address.Row - (int)right.Address.Row) +
        Math.Abs((int)left.Address.Col - (int)right.Address.Col) == 1;

    private static bool IsInconsistentFormula(Workbook workbook, SheetId sheetId, CellAddress address) =>
        FindInconsistentFormulaIssues(workbook, sheetId)
            .Any(issue => issue.Address == address);

    private static bool IsInconsistentCalculatedColumnFormula(Workbook workbook, SheetId sheetId, CellAddress address, Cell cell) =>
        workbook.GetSheet(sheetId) is { } sheet &&
        IsInconsistentCalculatedColumnFormula(sheet, address, cell);

    private static bool IsInconsistentCalculatedColumnFormula(Sheet sheet, CellAddress address, Cell cell)
    {
        if (!cell.HasFormula || string.IsNullOrWhiteSpace(cell.FormulaText))
            return false;

        return TryGetCalculatedColumnFormula(sheet, address, out var calculatedColumnFormula) &&
               !FormulaTextsMatch(cell.FormulaText, calculatedColumnFormula);
    }

    private static bool TryGetCalculatedColumnFormula(
        Sheet sheet,
        CellAddress address,
        out string calculatedColumnFormula)
    {
        calculatedColumnFormula = string.Empty;
        foreach (var table in sheet.StructuredTables)
        {
            if (!TryGetTableDataBodyRows(table, out var startRow, out var endRow) ||
                address.Row < startRow ||
                address.Row > endRow ||
                address.Col < table.Range.Start.Col ||
                address.Col > table.Range.End.Col)
            {
                continue;
            }

            var columnIndex = (int)(address.Col - table.Range.Start.Col);
            if (columnIndex < 0 || columnIndex >= table.Columns.Count)
                continue;

            var anchoredFormula = table.Columns[columnIndex].CalculatedColumnFormula;
            if (string.IsNullOrWhiteSpace(anchoredFormula))
                return false;

            // CalculatedColumnFormula is always stored anchored to the table's first data-body row
            // (startRow here -- matching the OOXML <calculatedColumnFormula> convention, and the
            // same anchor PropagateCalculatedColumnCommand/FillGrownCalculatedColumns use). Every
            // other data-body row's actual formula text is row-shifted from that anchor for ordinary
            // relative references, so the anchor text itself must be shifted to address.Row before
            // comparing -- otherwise a perfectly consistent calculated column that uses ordinary
            // (non-structured) relative refs would be falsely flagged on every row but the anchor row.
            calculatedColumnFormula = StructuredTableEditEffects.ShiftFormulaRows(anchoredFormula, startRow, address.Row, sheet.Name);
            return true;
        }

        return false;
    }

    private static bool TryGetTableDataBodyRows(StructuredTableModel table, out uint startRow, out uint endRow)
    {
        startRow = 0;
        endRow = 0;
        if (table.Range.End.Row < table.Range.Start.Row || table.Range.End.Col < table.Range.Start.Col)
            return false;

        var rowCount = (int)(table.Range.End.Row - table.Range.Start.Row + 1);
        var headerRows = Math.Clamp(table.HeaderRowCount ?? 1, 0, rowCount);
        var remainingRows = rowCount - headerRows;
        var totalsRows = table.TotalsRowShown
            ? Math.Clamp(table.TotalsRowCount ?? 1, 0, remainingRows)
            : 0;
        var dataRows = rowCount - headerRows - totalsRows;
        if (dataRows <= 0)
            return false;

        startRow = table.Range.Start.Row + (uint)headerRows;
        endRow = startRow + (uint)dataRows - 1;
        return true;
    }

    private static bool FormulaTextsMatch(string actualFormula, string expectedFormula) =>
        string.Equals(
            NormalizeFormulaTextForComparison(actualFormula),
            NormalizeFormulaTextForComparison(expectedFormula),
            StringComparison.OrdinalIgnoreCase);

    private static string NormalizeFormulaTextForComparison(string formulaText)
    {
        var normalized = formulaText.Trim();
        if (normalized.StartsWith("=", StringComparison.Ordinal))
            normalized = normalized[1..].TrimStart();

        return normalized.TrimEnd();
    }

    private readonly record struct FormulaPattern(CellAddress Address, string FormulaText, string Pattern);

    private static IEnumerable<FormulaErrorIssue> FindFormulaOmitsAdjacentCellsIssues(Workbook workbook, SheetId? sheetId)
    {
        foreach (var sheet in workbook.Sheets)
        {
            if (sheetId.HasValue && sheet.Id != sheetId.Value)
                continue;

            foreach (var (address, cell) in EnumerateFormulaIssueCandidates(sheet))
            {
                if (cell.IgnoreFormulaError || !FormulaOmitsAdjacentCells(workbook, sheet.Id, address, cell))
                    continue;

                yield return new FormulaErrorIssue(
                    sheet.Id,
                    sheet.Name,
                    address,
                    address.ToA1(),
                    FormulaOmitsAdjacentCellsErrorCode,
                    cell.FormulaText is null ? null : "=" + cell.FormulaText,
                    "The formula omits adjacent cells in the region.");
            }
        }
    }

    private static IEnumerable<FormulaErrorIssue> FindUnlockedFormulaCellIssues(Workbook workbook, SheetId? sheetId)
    {
        foreach (var sheet in workbook.Sheets)
        {
            if (sheetId.HasValue && sheet.Id != sheetId.Value)
                continue;

            foreach (var (address, cell) in EnumerateFormulaIssueCandidates(sheet))
            {
                if (cell.IgnoreFormulaError || !IsUnlockedFormulaCell(workbook, address, cell))
                    continue;

                yield return new FormulaErrorIssue(
                    sheet.Id,
                    sheet.Name,
                    address,
                    address.ToA1(),
                    UnlockedFormulaCellsErrorCode,
                    cell.FormulaText is null ? null : "=" + cell.FormulaText,
                    "The formula cell is unlocked and may be changed when the worksheet is protected.");
            }
        }
    }

    private static IEnumerable<(CellAddress Address, Cell Cell)> EnumerateFormulaIssueCandidates(Sheet sheet)
    {
        foreach (var address in sheet.EnumerateFormulaCells())
        {
            if (sheet.GetCell(address) is { } cell)
                yield return (address, cell);
        }
    }

    private static bool IsUnlockedFormulaCell(Workbook workbook, CellAddress address, Cell cell) =>
        cell.HasFormula && workbook.GetSheet(address.Sheet) is { } sheet &&
        !workbook.GetStyle(sheet.GetEffectiveStyleId(address.Row, address.Col)).Locked;

    private static bool FormulaOmitsAdjacentCells(Workbook workbook, SheetId sheetId, CellAddress self, Cell cell)
    {
        // Only a number next to the range counts as omitted, as in Excel: the row label left of
        // =SUM(B2:E2) or the header above =SUM(B2:B6) is not data the formula left out. The formula's
        // own cell never counts either.
        bool HasNeighbourValue(CellAddress neighbour) =>
            neighbour != self &&
            HasNumberAt(workbook, neighbour);

        if (!cell.HasFormula || string.IsNullOrWhiteSpace(cell.FormulaText))
            return false;

        if (!ContainsOmittedAdjacentCellsAggregateFunction(cell.FormulaText))
            return false;

        foreach (var ranges in ExtractAggregateRangeGroups(workbook, sheetId, cell.FormulaText))
        {
            var sameSheetRanges = ranges
                .Where(range => range.Start.Sheet == range.End.Sheet)
                .ToList();

            foreach (var range in sameSheetRanges)
            {
                if (IsVerticalRange(range) && HasIncludedValues(workbook, range))
                {
                    if (range.Start.Row > 1 &&
                        HasNeighbourValue(new CellAddress(range.Start.Sheet, range.Start.Row - 1, range.Start.Col)))
                        return true;

                    if (HasNeighbourValue(new CellAddress(range.End.Sheet, range.End.Row + 1, range.End.Col)))
                        return true;
                }

                if (IsHorizontalRange(range) && HasIncludedValues(workbook, range))
                {
                    if (range.Start.Col > 1 && HasNeighbourValue(new CellAddress(range.Start.Sheet, range.Start.Row, range.Start.Col - 1)))
                        return true;

                    if (HasNeighbourValue(new CellAddress(range.End.Sheet, range.End.Row, range.End.Col + 1)))
                        return true;
                }
            }

            if (HasOmittedValuesBetweenAggregateArguments(workbook, sameSheetRanges))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsOmittedAdjacentCellsAggregateFunction(string formulaText)
    {
        for (var index = 0; index < OmittedAdjacentCellsAggregateFunctions.Length; index++)
        {
            if (formulaText.Contains(OmittedAdjacentCellsAggregateFunctions[index], StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool HasOmittedValuesBetweenAggregateArguments(Workbook workbook, IReadOnlyList<GridRange> ranges)
    {
        foreach (var group in ranges.GroupBy(range => (range.Start.Sheet, range.Start.Col)))
        {
            var verticalRanges = group
                .Where(IsSingleColumnRange)
                .OrderBy(range => range.Start.Row)
                .ToList();
            if (HasOmittedValuesInLine(
                    workbook,
                    verticalRanges,
                    valueSelector: row => new CellAddress(group.Key.Sheet, row, group.Key.Col),
                    startSelector: range => range.Start.Row,
                    endSelector: range => range.End.Row))
            {
                return true;
            }
        }

        foreach (var group in ranges.GroupBy(range => (range.Start.Sheet, range.Start.Row)))
        {
            var horizontalRanges = group
                .Where(IsSingleRowRange)
                .OrderBy(range => range.Start.Col)
                .ToList();
            if (HasOmittedValuesInLine(
                    workbook,
                    horizontalRanges,
                    valueSelector: col => new CellAddress(group.Key.Sheet, group.Key.Row, col),
                    startSelector: range => range.Start.Col,
                    endSelector: range => range.End.Col))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasOmittedValuesInLine(
        Workbook workbook,
        IReadOnlyList<GridRange> ranges,
        Func<uint, CellAddress> valueSelector,
        Func<GridRange, uint> startSelector,
        Func<GridRange, uint> endSelector)
    {
        if (ranges.Count < 2)
            return false;

        var min = ranges.Min(startSelector);
        var max = ranges.Max(endSelector);
        for (var index = min; index <= max; index++)
        {
            if (ranges.Any(range => startSelector(range) <= index && index <= endSelector(range)))
                continue;

            if (HasNumberAt(workbook, valueSelector(index)))
                return true;
        }

        return false;
    }

    private static bool IsSingleColumnRange(GridRange range) =>
        range.Start.Col == range.End.Col;

    private static bool IsSingleRowRange(GridRange range) =>
        range.Start.Row == range.End.Row;

    private static IEnumerable<IReadOnlyList<GridRange>> ExtractAggregateRangeGroups(Workbook workbook, SheetId sheetId, string formulaText)
    {
        foreach (Match aggregateMatch in Regex.Matches(
                     formulaText,
                     $@"\b(?<function>{OmittedAdjacentCellsAggregateFunctionPattern})\s*\((?<args>[^)]*)\)",
                     RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            var arguments = aggregateMatch.Groups["args"].Value.Split(',', StringSplitOptions.TrimEntries);
            if (!TryGetAggregateRangeArgumentBounds(
                    aggregateMatch.Groups["function"].Value,
                    arguments,
                    out var firstRangeArgumentIndex,
                    out var lastRangeArgumentExclusive,
                    out var skipBlankRangeArguments))
            {
                continue;
            }

            var ranges = new List<GridRange>();
            for (var argumentIndex = firstRangeArgumentIndex; argumentIndex < lastRangeArgumentExclusive; argumentIndex++)
            {
                var token = arguments[argumentIndex];
                if (skipBlankRangeArguments && string.IsNullOrWhiteSpace(token))
                    continue;

                if (TryParseAggregateRangeArgument(workbook, sheetId, token, out var range))
                    ranges.Add(range);
            }

            if (ranges.Count > 0)
                yield return ranges;
        }
    }

    private static bool TryGetAggregateRangeArgumentBounds(
        string functionName,
        IReadOnlyList<string> arguments,
        out int firstRangeArgumentIndex,
        out int lastRangeArgumentExclusive,
        out bool skipBlankRangeArguments)
    {
        firstRangeArgumentIndex = 0;
        lastRangeArgumentExclusive = arguments.Count;
        skipBlankRangeArguments = true;

        if (functionName.Equals("SUBTOTAL", StringComparison.OrdinalIgnoreCase))
        {
            if (arguments.Count < 2 ||
                HasBlankArgument(arguments) ||
                !TryParseWholeNumberArgument(arguments[0], out var functionNumber) ||
                !IsSupportedSubtotalFunctionNumber(functionNumber))
            {
                return false;
            }

            firstRangeArgumentIndex = 1;
            skipBlankRangeArguments = false;
            return true;
        }

        if (functionName.Equals("AGGREGATE", StringComparison.OrdinalIgnoreCase))
        {
            if (arguments.Count < 3 ||
                HasBlankArgument(arguments) ||
                !TryParseWholeNumberArgument(arguments[0], out var functionNumber) ||
                functionNumber is < 1 or > 19 ||
                !TryParseWholeNumberArgument(arguments[1], out var options) ||
                options is < 0 or > 7)
            {
                return false;
            }

            firstRangeArgumentIndex = 2;
            lastRangeArgumentExclusive = functionNumber is >= 14 and <= 19
                ? arguments.Count - 1
                : arguments.Count;
            if (lastRangeArgumentExclusive <= firstRangeArgumentIndex)
                return false;

            skipBlankRangeArguments = false;
            return true;
        }

        return true;
    }

    private static bool HasBlankArgument(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            if (string.IsNullOrWhiteSpace(arguments[index]))
                return true;
        }

        return false;
    }

    private static bool TryParseWholeNumberArgument(string argument, out int value) =>
        int.TryParse(argument, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static bool IsSupportedSubtotalFunctionNumber(int functionNumber)
    {
        var baseFunctionNumber = functionNumber >= 100 ? functionNumber - 100 : functionNumber;
        return baseFunctionNumber is >= 1 and <= 11 &&
               (functionNumber < 100 || functionNumber is >= 101 and <= 111);
    }

    private static bool TryParseLocalRange(SheetId sheetId, string token, out GridRange range)
    {
        range = default;
        var match = Regex.Match(
            token,
            @"^(?<start>\$?[A-Za-z]{1,3}\$?[0-9]{1,7})(?::(?<end>\$?[A-Za-z]{1,3}\$?[0-9]{1,7}))?$",
            RegexOptions.CultureInvariant);
        if (!match.Success)
            return false;

        var start = ParseLocalAddress(sheetId, match.Groups["start"].Value);
        var end = match.Groups["end"].Success
            ? ParseLocalAddress(sheetId, match.Groups["end"].Value)
            : start;
        range = NormalizeRange(start, end);
        return true;
    }

    private static bool TryParseAggregateRangeArgument(Workbook workbook, SheetId sheetId, string token, out GridRange range)
    {
        if (TryParseLocalRange(sheetId, token, out range))
            return true;

        range = default;
        try
        {
            var node = new Parser(new Lexer(token).Tokenize()).Parse();
            return TryConvertAggregateReferenceNode(workbook, sheetId, node, out range);
        }
        catch (FormulaParseException)
        {
            return false;
        }
    }

    private static bool TryConvertAggregateReferenceNode(
        Workbook workbook,
        SheetId sheetId,
        FormulaNode node,
        out GridRange range)
    {
        range = default;
        switch (node)
        {
            case CellRefNode cellRef:
                if (!TryResolveCurrentSheetReference(workbook, sheetId, cellRef.SheetName, out var cellSheetId))
                    return false;

                var address = new CellAddress(cellSheetId, cellRef.Row, cellRef.ColumnNumber);
                range = new GridRange(address, address);
                return true;

            case RangeRefNode rangeRef:
                var sheetName = rangeRef.SheetName ?? rangeRef.Start.SheetName ?? rangeRef.End.SheetName;
                if (!TryResolveCurrentSheetReference(workbook, sheetId, sheetName, out var rangeSheetId))
                    return false;

                var start = new CellAddress(rangeSheetId, rangeRef.Start.Row, rangeRef.Start.ColumnNumber);
                var end = new CellAddress(rangeSheetId, rangeRef.End.Row, rangeRef.End.ColumnNumber);
                range = NormalizeRange(start, end);
                return true;

            case NamedRangeNode namedRange:
                // Sheet-scope-first: a sheet-scoped named FORMULA of the same name shadows a
                // workbook-global named RANGE (mirrors RecalcEngine.CollectReferences's
                // NamedRangeNode handling), so a bare scope-unaware range lookup must not run
                // when the host sheet has its own scoped formula of this name.
                if (workbook.ScopedNamedFormulas.ContainsKey((namedRange.Name, sheetId)) ||
                    !workbook.TryGetNamedRange(namedRange.Name, sheetId, out var resolvedRange) ||
                    resolvedRange.Start.Sheet != sheetId ||
                    resolvedRange.End.Sheet != sheetId)
                {
                    return false;
                }

                range = NormalizeRange(resolvedRange.Start, resolvedRange.End);
                return true;

            case StructuredReferenceNode structured:
                if (StructuredReferenceResolver.ResolveDataBodyColumn(
                        workbook,
                        workbook.GetSheet(sheetId),
                        structured.TableName,
                        structured.ColumnName) is not { } structuredRange ||
                    structuredRange.Start.Sheet != sheetId ||
                    structuredRange.End.Sheet != sheetId)
                {
                    return false;
                }

                range = ExpandStructuredDataBodyRangeToHeader(workbook, sheetId, structuredRange);
                return true;

            default:
                return false;
        }
    }

    private static GridRange ExpandStructuredDataBodyRangeToHeader(
        Workbook workbook,
        SheetId sheetId,
        GridRange range)
    {
        var normalizedRange = NormalizeRange(range.Start, range.End);
        var sheet = workbook.GetSheet(sheetId);
        if (sheet is null)
            return normalizedRange;

        foreach (var table in sheet.StructuredTables)
        {
            var dataBodyStartRow = table.Range.Start.Row + 1;
            var dataBodyEndRow = table.TotalsRowShown && table.Range.End.Row > dataBodyStartRow
                ? table.Range.End.Row - 1
                : table.Range.End.Row;
            if (normalizedRange.Start.Row != dataBodyStartRow ||
                normalizedRange.End.Row > dataBodyEndRow ||
                normalizedRange.Start.Col < table.Range.Start.Col ||
                normalizedRange.End.Col > table.Range.End.Col)
            {
                continue;
            }

            return new GridRange(
                new CellAddress(sheetId, table.Range.Start.Row, normalizedRange.Start.Col),
                normalizedRange.End);
        }

        return normalizedRange;
    }

    private static bool TryResolveCurrentSheetReference(
        Workbook workbook,
        SheetId hostSheetId,
        string? sheetName,
        out SheetId resolvedSheetId)
    {
        resolvedSheetId = default;
        var sheet = ResolveSheet(workbook, hostSheetId, sheetName);
        if (sheet is null || sheet.Id != hostSheetId)
            return false;

        resolvedSheetId = sheet.Id;
        return true;
    }

    private static GridRange NormalizeRange(CellAddress start, CellAddress end)
    {
        var normalizedStart = new CellAddress(
            start.Sheet,
            Math.Min(start.Row, end.Row),
            Math.Min(start.Col, end.Col));
        var normalizedEnd = new CellAddress(
            start.Sheet,
            Math.Max(start.Row, end.Row),
            Math.Max(start.Col, end.Col));
        return new GridRange(normalizedStart, normalizedEnd);
    }

    private static bool IsVerticalRange(GridRange range) =>
        range.Start.Col == range.End.Col && range.Start.Row < range.End.Row;

    private static bool IsHorizontalRange(GridRange range) =>
        range.Start.Row == range.End.Row && range.Start.Col < range.End.Col;

    private static bool HasIncludedValues(Workbook workbook, GridRange range)
    {
        for (var row = range.Start.Row; row <= range.End.Row; row++)
        {
            for (var col = range.Start.Col; col <= range.End.Col; col++)
            {
                if (HasValueAt(workbook, new CellAddress(range.Start.Sheet, row, col)))
                    return true;
            }
        }

        return false;
    }

    private static bool HasValueAt(Workbook workbook, CellAddress address)
    {
        var sheet = workbook.GetSheet(address.Sheet);
        var cell = sheet?.GetCell(address);
        return cell is not null && !cell.HasFormula && cell.Value is not BlankValue;
    }

    // Excel's "formula omits adjacent cells" rule only looks at neighbouring
    // numeric constants: a text header above a column total or a row label to
    // the left of a row total never counts as an omitted value.
    private static bool HasNumberAt(Workbook workbook, CellAddress address)
    {
        var sheet = workbook.GetSheet(address.Sheet);
        var cell = sheet?.GetCell(address);
        return cell is not null && !cell.HasFormula && cell.Value is NumberValue;
    }

    private static CellAddress ParseLocalAddress(SheetId sheetId, string token)
    {
        var normalized = token.Replace("$", string.Empty, StringComparison.Ordinal);
        var match = Regex.Match(normalized, @"^([A-Za-z]{1,3})([0-9]{1,7})$", RegexOptions.CultureInvariant);
        var col = CellAddress.ColumnNameToNumber(match.Groups[1].Value);
        var row = uint.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        return new CellAddress(sheetId, row, col);
    }

    internal static string NormalizeFormulaPattern(CellAddress address, string formulaText)
    {
        var normalizedLength = formulaText.Length;
        var replacementCount = 0;

        for (var index = 0; index < formulaText.Length; index++)
        {
            if (!IsFormulaReferenceBoundaryBefore(formulaText, index))
                continue;

            // A function name (e.g. LOG10, ATAN2) that happens to also parse as a valid A1-style
            // address must not be normalized as a reference; check for the trailing '(' first.
            if (IsAsciiLetterOrUnderscore(formulaText[index]) &&
                IsFunctionCallToken(formulaText, index, out var functionEnd))
            {
                index = functionEnd - 1;
                continue;
            }

            if (!TryReadFormulaReference(formulaText, index, out var end, out var row, out var col))
                continue;

            var rowDelta = (int)row - (int)address.Row;
            var colDelta = (int)col - (int)address.Col;
            normalizedLength += GetRelativeReferencePatternLength(rowDelta, colDelta) - (end - index);
            replacementCount++;
            index = end - 1;
        }

        if (replacementCount == 0)
            return formulaText;

        return string.Create(normalizedLength, (address, formulaText), static (buffer, state) =>
        {
            var (address, formulaText) = state;
            var writeIndex = 0;
            var appendStart = 0;

            for (var index = 0; index < formulaText.Length; index++)
            {
                if (!IsFormulaReferenceBoundaryBefore(formulaText, index))
                    continue;

                if (IsAsciiLetterOrUnderscore(formulaText[index]) &&
                    IsFunctionCallToken(formulaText, index, out var functionEnd))
                {
                    index = functionEnd - 1;
                    continue;
                }

                if (!TryReadFormulaReference(formulaText, index, out var end, out var row, out var col))
                    continue;

                formulaText.AsSpan(appendStart, index - appendStart).CopyTo(buffer[writeIndex..]);
                writeIndex += index - appendStart;

                WriteRelativeReferencePattern(
                    buffer,
                    ref writeIndex,
                    (int)row - (int)address.Row,
                    (int)col - (int)address.Col);

                appendStart = end;
                index = end - 1;
            }

            formulaText.AsSpan(appendStart).CopyTo(buffer[writeIndex..]);
        });
    }

    private static int GetRelativeReferencePatternLength(int rowDelta, int colDelta) =>
        6 + GetSignedIntegerLength(rowDelta) + GetSignedIntegerLength(colDelta);

    private static int GetSignedIntegerLength(int value)
    {
        var length = value < 0 ? 1 : 0;
        var magnitude = value < 0 ? -(long)value : value;
        do
        {
            length++;
            magnitude /= 10;
        }
        while (magnitude != 0);

        return length;
    }

    private static void WriteRelativeReferencePattern(
        Span<char> buffer,
        ref int writeIndex,
        int rowDelta,
        int colDelta)
    {
        buffer[writeIndex++] = 'R';
        buffer[writeIndex++] = '[';
        rowDelta.TryFormat(buffer[writeIndex..], out var charsWritten);
        writeIndex += charsWritten;
        buffer[writeIndex++] = ']';
        buffer[writeIndex++] = 'C';
        buffer[writeIndex++] = '[';
        colDelta.TryFormat(buffer[writeIndex..], out charsWritten);
        writeIndex += charsWritten;
        buffer[writeIndex++] = ']';
    }

    private static bool TryReadFormulaReference(
        string formulaText,
        int start,
        out int end,
        out uint row,
        out uint col)
    {
        end = start;
        row = 0;
        col = 0;

        var index = start;
        if (index < formulaText.Length && formulaText[index] == '$')
            index++;

        var letterCount = 0;
        while (index < formulaText.Length &&
               letterCount < 3 &&
               TryNormalizeFormulaColumnLetter(formulaText[index], out var letter))
        {
            col = col * 26 + (uint)(letter - 'A' + 1);
            letterCount++;
            index++;
        }

        if (letterCount == 0)
            return false;

        if (index < formulaText.Length && IsAsciiLetter(formulaText[index]))
            return false;

        if (index < formulaText.Length && formulaText[index] == '$')
            index++;

        var digitCount = 0;
        while (index < formulaText.Length && digitCount < 7 && formulaText[index] is >= '0' and <= '9')
        {
            row = (row * 10) + (uint)(formulaText[index] - '0');
            digitCount++;
            index++;
        }

        if (digitCount == 0 || row == 0)
            return false;

        if (index < formulaText.Length && formulaText[index] is >= '0' and <= '9')
            return false;

        if (!IsFormulaReferenceBoundaryAfter(formulaText, index))
            return false;

        end = index;
        return true;
    }

    private static bool IsFormulaReferenceBoundaryBefore(string text, int index) =>
        index == 0 || !IsAsciiLetterDigitOrUnderscore(text[index - 1]);

    private static bool IsFormulaReferenceBoundaryAfter(string text, int index) =>
        index >= text.Length || !IsAsciiLetterDigitOrUnderscore(text[index]);

    /// <summary>
    /// True when the identifier starting at <paramref name="start"/> is immediately followed
    /// (optionally through whitespace) by '(' — i.e. it is a function name (e.g. LOG10, ATAN2),
    /// not a cell reference, even though its letters+digits may also parse as a valid A1 address.
    /// Must be checked BEFORE <see cref="TryReadFormulaReference"/>, which has no way to see past
    /// the token it is reading.
    /// </summary>
    private static bool IsFunctionCallToken(string formulaText, int start, out int identifierEnd)
    {
        identifierEnd = start + 1;
        while (identifierEnd < formulaText.Length &&
               (IsAsciiLetterDigitOrUnderscore(formulaText[identifierEnd]) || formulaText[identifierEnd] == '.'))
        {
            identifierEnd++;
        }

        var next = identifierEnd;
        while (next < formulaText.Length && char.IsWhiteSpace(formulaText[next]))
            next++;

        return next < formulaText.Length && formulaText[next] == '(';
    }

    private static bool IsAsciiLetterOrUnderscore(char value) =>
        IsAsciiLetter(value) || value == '_';

    private static bool TryNormalizeFormulaColumnLetter(char value, out char letter)
    {
        letter = value is >= 'a' and <= 'z'
            ? (char)(value - ('a' - 'A'))
            : value;

        return letter is >= 'A' and <= 'Z';
    }

    private static bool IsAsciiLetter(char value) =>
        value is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

    private static bool IsAsciiLetterDigitOrUnderscore(char value) =>
        value is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_';

    private static bool FormulaRefersToBlankCells(Workbook workbook, SheetId sheetId, Cell cell)
    {
        if (!cell.HasFormula || string.IsNullOrWhiteSpace(cell.FormulaText))
            return false;

        return HasAnyBlankPrecedent(workbook, sheetId, cell.FormulaText);
    }

    private static bool IsBlankPrecedent(Workbook workbook, CellAddress address)
    {
        var sheet = workbook.GetSheet(address.Sheet);
        var cell = sheet?.GetCell(address);
        return cell is null || (!cell.HasFormula && cell.Value is BlankValue);
    }

    private static bool IsNumberStoredAsText(string text)
    {
        var value = text.Trim();
        if (value.Length == 0)
            return false;

        if (value[0] == '\'')
        {
            value = value[1..].Trim();
            if (value.Length == 0)
                return false;
        }

        if (TryParseFiniteNumberOrCurrencyText(value))
            return true;

        if (TryStripTrailingPercent(value, out var percentValue) &&
            TryParseFiniteNumberOrCurrencyText(percentValue))
        {
            return true;
        }

        if (value.Length > 2 && value[0] == '(' && value[^1] == ')')
        {
            var accountingValue = value[1..^1].Trim();
            if (accountingValue.Length > 0 && TryParseFiniteNumberOrCurrencyText(accountingValue))
                return true;

            if (accountingValue.Length > 0 &&
                TryStripTrailingPercent(accountingValue, out var accountingPercentValue) &&
                TryParseFiniteNumberOrCurrencyText(accountingPercentValue))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParseFiniteNumberOrCurrencyText(string text)
    {
        if (TryParseFiniteNumberText(text))
            return true;

        return TryStripSupportedCurrencySymbol(text, out var numberText) &&
               TryParseFiniteNumberText(numberText);
    }

    private static bool TryStripSupportedCurrencySymbol(string text, out string numberText)
    {
        if (TryStripLeadingSupportedCurrencySymbol(text, out numberText))
            return true;

        return TryStripTrailingSupportedCurrencySymbol(text, out numberText);
    }

    private static bool TryStripLeadingSupportedCurrencySymbol(string text, out string numberText)
    {
        numberText = string.Empty;
        if (text.Length <= 1)
            return false;

        var symbolIndex = 0;
        if (TryGetSupportedLeadingSign(text[0], out var asciiSign))
        {
            symbolIndex = 1;
            while (symbolIndex < text.Length && char.IsWhiteSpace(text[symbolIndex]))
                symbolIndex++;

            if (symbolIndex >= text.Length)
                return false;
        }

        if (!IsSupportedCurrencySymbol(text[symbolIndex]))
            return false;

        var numericText = text[(symbolIndex + 1)..].Trim();
        if (numericText.Length == 0)
            return false;

        numberText = symbolIndex == 0
            ? numericText
            : string.Concat(asciiSign, numericText);
        return numberText.Length > 0;
    }

    private static bool TryStripTrailingSupportedCurrencySymbol(string text, out string numberText)
    {
        numberText = string.Empty;
        if (text.Length <= 1)
            return false;

        var symbolIndex = text.Length - 1;
        while (symbolIndex >= 0 && char.IsWhiteSpace(text[symbolIndex]))
            symbolIndex--;

        if (symbolIndex <= 0 || !IsSupportedCurrencySymbol(text[symbolIndex]))
            return false;

        var numericEnd = symbolIndex;
        while (numericEnd > 0 && char.IsWhiteSpace(text[numericEnd - 1]))
            numericEnd--;

        if (numericEnd <= 0)
            return false;

        var numericText = text[..numericEnd].Trim();
        if (numericText.Length == 0)
            return false;

        if (TryGetSupportedLeadingSign(numericText[0], out var asciiSign))
        {
            var numberStart = 1;
            while (numberStart < numericText.Length && char.IsWhiteSpace(numericText[numberStart]))
                numberStart++;

            if (numberStart >= numericText.Length)
                return false;

            numberText = string.Concat(asciiSign, numericText[numberStart..].Trim());
            return numberText.Length > 1;
        }

        numberText = numericText;
        return true;
    }

    private static bool IsSupportedCurrencySymbol(char value) =>
        value is '$' or '\uFE69' or '\uFF04' or '\u20AC' or '\u00A3' or '\uFFE1' or '\u00A5' or '\uFFE5'
            or '\u20B9' or '\u20A9' or '\uFFE6' or '\u20AA' or '\u0E3F' or '\u20BD' or '\u20BA'
            or '\u20B1' or '\u20AB' or '\u20A6' or '\u20B4' or '\u20B8' or '\u20A1';

    private static bool TryGetSupportedLeadingSign(char value, out char asciiSign)
    {
        asciiSign = value switch
        {
            '+' or '\uFF0B' or '\uFE62' => '+',
            '-' or '\u2212' or '\uFF0D' or '\uFE63' => '-',
            _ => '\0'
        };

        return asciiSign != '\0';
    }

    private static bool TryStripTrailingPercent(string text, out string numberText)
    {
        numberText = string.Empty;
        if (text.Length <= 1 || !IsSupportedPercentSign(text[^1]))
            return false;

        numberText = text[..^1].Trim();
        return numberText.Length > 0;
    }

    private static bool IsSupportedPercentSign(char value) =>
        value is '%' or '\uFF05' or '\uFE6A' or '\u066A';

    private static bool TryParseFiniteNumberText(string text)
    {
        if (TryParseFiniteNumberTextVariant(text))
            return true;

        if (!TryNormalizeTrailingSignNumberText(text, out var trailingSignText))
            return false;

        return TryParseFiniteNumberTextVariant(trailingSignText);
    }

    private static bool TryParseFiniteNumberTextVariant(string text)
    {
        if (TryParseFiniteNumberTextCore(text))
            return true;

        if (TryNormalizeSupportedNumberText(text, out var normalizedText))
        {
            if (TryParseFiniteNumberTextCore(normalizedText))
                return true;

            if (TryNormalizeAsciiSpaceThousandsSeparators(normalizedText, out var normalizedSpaceText) &&
                TryParseFiniteNumberTextCore(normalizedSpaceText))
            {
                return true;
            }
        }

        return TryNormalizeAsciiSpaceThousandsSeparators(text, out var asciiSpaceText) &&
               TryParseFiniteNumberTextCore(asciiSpaceText);
    }

    private static bool TryNormalizeTrailingSignNumberText(string text, out string normalizedText)
    {
        normalizedText = string.Empty;
        if (text.Length <= 1 || !TryGetSupportedLeadingSign(text[^1], out var asciiSign))
            return false;

        var numberText = text[..^1];
        if (numberText.Length == 0 ||
            char.IsWhiteSpace(numberText[^1]) ||
            TryGetSupportedLeadingSign(numberText[0], out _) ||
            TryGetSupportedLeadingSign(numberText[^1], out _))
        {
            return false;
        }

        normalizedText = string.Concat(asciiSign, numberText);
        return true;
    }

    private static bool TryNormalizeSupportedNumberText(string text, out string normalizedText)
    {
        normalizedText = string.Empty;
        if (text.Length == 0)
            return false;

        var numberStart = 0;
        var hasLeadingSign = TryGetSupportedLeadingSign(text[0], out var asciiSign);
        if (hasLeadingSign)
        {
            numberStart = 1;
            while (numberStart < text.Length && char.IsWhiteSpace(text[numberStart]))
                numberStart++;

            if (numberStart >= text.Length || TryGetSupportedLeadingSign(text[numberStart], out _))
                return false;
        }

        var changed = hasLeadingSign;
        char[]? normalizedChars = null;
        var writeIndex = 0;
        if (hasLeadingSign)
        {
            normalizedChars = new char[text.Length];
            normalizedChars[writeIndex++] = asciiSign;
        }

        for (var index = numberStart; index < text.Length; index++)
        {
            var normalizedChar = NormalizeSupportedNumberCharacter(text[index]);
            if (normalizedChar != text[index])
            {
                changed = true;
                if (normalizedChars is null)
                {
                    normalizedChars = new char[text.Length];
                    text.AsSpan(0, index).CopyTo(normalizedChars);
                    writeIndex = index;
                }
            }

            if (normalizedChars is not null)
                normalizedChars[writeIndex++] = normalizedChar;
        }

        if (!changed || normalizedChars is null)
            return false;

        normalizedText = new string(normalizedChars, 0, writeIndex);
        return normalizedText.Length > 1;
    }

    private static bool TryNormalizeAsciiSpaceThousandsSeparators(string text, out string normalizedText)
    {
        normalizedText = string.Empty;
        if (text.IndexOf(' ') < 0)
            return false;

        var numberStart = text.Length > 0 && (text[0] == '+' || text[0] == '-')
            ? 1
            : 0;
        if (numberStart >= text.Length)
            return false;

        var integerEnd = numberStart;
        while (integerEnd < text.Length && text[integerEnd] != '.' && text[integerEnd] != 'E' && text[integerEnd] != 'e')
            integerEnd++;

        if (!TryValidateAsciiSpaceGroupedInteger(text, numberStart, integerEnd))
            return false;

        var normalizedChars = text.ToCharArray();
        for (var index = numberStart; index < integerEnd; index++)
        {
            if (normalizedChars[index] == ' ')
                normalizedChars[index] = ',';
        }

        normalizedText = new string(normalizedChars);
        return true;
    }

    private static bool TryValidateAsciiSpaceGroupedInteger(string text, int start, int end)
    {
        var hasAsciiSpaceSeparator = false;
        var groupStart = start;
        var groupIndex = 0;

        for (var index = start; index <= end; index++)
        {
            if (index < end && text[index] != ' ' && text[index] != ',')
                continue;

            var groupLength = index - groupStart;
            if (groupLength == 0)
                return false;

            if (groupIndex == 0)
            {
                if (groupLength > 3)
                    return false;
            }
            else if (groupLength != 3)
            {
                return false;
            }

            for (var digitIndex = groupStart; digitIndex < index; digitIndex++)
            {
                if (text[digitIndex] is < '0' or > '9')
                    return false;
            }

            if (index < end)
            {
                hasAsciiSpaceSeparator |= text[index] == ' ';
                groupStart = index + 1;
                groupIndex++;
            }
        }

        return hasAsciiSpaceSeparator && groupIndex > 0;
    }

    private static char NormalizeSupportedNumberCharacter(char value)
    {
        if (value is >= '\uFF10' and <= '\uFF19')
            return (char)('0' + value - '\uFF10');

        if (value is >= '\u0660' and <= '\u0669')
            return (char)('0' + value - '\u0660');

        if (value is >= '\u06F0' and <= '\u06F9')
            return (char)('0' + value - '\u06F0');

        return value switch
        {
            '\uFF0C' => ',',
            '\uFE50' => ',',
            '\u066C' => ',',
            '\u00A0' => ',',
            '\u202F' => ',',
            '\u2009' => ',',
            '\uFF0E' => '.',
            '\uFE52' => '.',
            '\u066B' => '.',
            '\uFF25' => 'E',
            '\uFF45' => 'e',
            '\uFF0B' => '+',
            '\uFE62' => '+',
            '\u2212' => '-',
            '\uFF0D' => '-',
            '\uFE63' => '-',
            _ => value
        };
    }

    private static bool TryParseFiniteNumberTextCore(string text) =>
        double.TryParse(
            text,
            NumberStyles.Float | NumberStyles.AllowThousands,
            CultureInfo.InvariantCulture,
            out var value)
        && !double.IsNaN(value)
        && !double.IsInfinity(value);

    private static bool IsFormulaStoredAsText(Cell cell) =>
        !cell.HasFormula &&
        cell.Value is TextValue text &&
        IsFormulaTextLiteral(text.Value);

    private static bool IsFormulaTextLiteral(string text)
    {
        var trimmed = text.TrimStart();
        if (trimmed.Length > 0 && trimmed[0] == '\'')
            trimmed = trimmed[1..].TrimStart();

        return trimmed.Length > 1 && IsFormulaTextEqualsSign(trimmed[0]);
    }

    private static bool IsFormulaTextEqualsSign(char value) =>
        value is '=' or '\uFF1D';

    private static bool IsTextDateWithTwoDigitYear(string text)
    {
        var value = text.Trim();
        if (value.Length > 0 && value[0] == '\'')
            value = value[1..].TrimStart();

        if (value.Length < 6)
            return false;

        value = NormalizeSupportedTextDateCharacters(value);

        const string dayWithOptionalOrdinalSuffixPattern = @"\d{1,2}(?:[sS][tT]|[nN][dD]|[rR][dD]|[tT][hH])?";

        var dateValue = TryStripWeekdayPrefix(value, out var valueWithoutWeekdayPrefix)
            ? valueWithoutWeekdayPrefix
            : value;

        var hasNumericTrailingYear = Regex.IsMatch(dateValue, @"^\d{1,2}([/\-.])\d{1,2}\1\d{2}$", RegexOptions.CultureInvariant);
        var hasNumericLeadingYear = Regex.IsMatch(dateValue, @"^\d{2}([/\-.])\d{1,2}\1\d{1,2}$", RegexOptions.CultureInvariant);
        var hasMonthNameLeading = Regex.IsMatch(dateValue, $@"^[A-Za-z]{{3,9}}([ \-.]){dayWithOptionalOrdinalSuffixPattern},?\1?\s*\d{{2}}$", RegexOptions.CultureInvariant);
        var hasDayMonthNameLeading = Regex.IsMatch(dateValue, $@"^{dayWithOptionalOrdinalSuffixPattern}([ \-.])[A-Za-z]{{3,9}},?\1?\s*\d{{2}}$", RegexOptions.CultureInvariant);
        var hasYearMonthNameLeading = Regex.IsMatch(dateValue, $@"^\d{{2}}([ \-.])[A-Za-z]{{3,9}}\1{dayWithOptionalOrdinalSuffixPattern}$", RegexOptions.CultureInvariant);
        var hasSlashMonthNameLeading = Regex.IsMatch(dateValue, $@"^[A-Za-z]{{3,9}}/{dayWithOptionalOrdinalSuffixPattern}/\d{{2}}$", RegexOptions.CultureInvariant);
        var hasSlashDayMonthNameLeading = Regex.IsMatch(dateValue, $@"^{dayWithOptionalOrdinalSuffixPattern}/[A-Za-z]{{3,9}}/\d{{2}}$", RegexOptions.CultureInvariant);
        var hasSlashYearMonthNameLeading = Regex.IsMatch(dateValue, $@"^\d{{2}}/[A-Za-z]{{3,9}}/{dayWithOptionalOrdinalSuffixPattern}$", RegexOptions.CultureInvariant);

        string[] formats;
        if (hasNumericTrailingYear || hasNumericLeadingYear)
        {
            formats =
            [
                "M/d/yy",
                "M-d-yy",
                "M.d.yy",
                "yy/M/d",
                "yy-M-d",
                "yy.M.d"
            ];
        }
        else if (hasSlashMonthNameLeading)
        {
            formats =
            [
                "MMM/d/yy",
                "MMMM/d/yy"
            ];
        }
        else if (hasSlashYearMonthNameLeading)
        {
            formats =
            [
                "yy/MMM/d",
                "yy/MMMM/d"
            ];
        }
        else if (hasSlashDayMonthNameLeading)
        {
            formats =
            [
                "d/MMM/yy",
                "d/MMMM/yy"
            ];
        }
        else if (hasMonthNameLeading || hasDayMonthNameLeading || hasYearMonthNameLeading)
        {
            formats =
            [
                "MMM d yy",
                "MMM d, yy",
                "MMM-d-yy",
                "MMM.d.yy",
                "MMMM d yy",
                "MMMM d, yy",
                "MMMM-d-yy",
                "MMMM.d.yy",
                "d MMM yy",
                "d MMM, yy",
                "d-MMM-yy",
                "d.MMM.yy",
                "d MMMM yy",
                "d MMMM, yy",
                "d-MMMM-yy",
                "d.MMMM.yy",
                "yy MMM d",
                "yy-MMM-d",
                "yy.MMM.d",
                "yy MMMM d",
                "yy-MMMM-d",
                "yy.MMMM.d"
            ];
        }
        else
        {
            return false;
        }

        var hasMonthNameDate =
            hasMonthNameLeading ||
            hasDayMonthNameLeading ||
            hasYearMonthNameLeading ||
            hasSlashMonthNameLeading ||
            hasSlashDayMonthNameLeading ||
            hasSlashYearMonthNameLeading;

        var valueToParse = dateValue;
        if (hasMonthNameDate &&
            !TryNormalizeOrdinalDaySuffixes(dateValue, out valueToParse))
        {
            return false;
        }

        return DateTime.TryParseExact(
            valueToParse,
            formats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out _);
    }

    private static string NormalizeSupportedTextDateCharacters(string value)
    {
        char[]? normalized = null;
        for (var i = 0; i < value.Length; i++)
        {
            var normalizedCharacter = NormalizeSupportedTextDateCharacter(value[i]);
            if (normalizedCharacter == value[i])
                continue;

            normalized ??= value.ToCharArray();
            normalized[i] = normalizedCharacter;
        }

        return normalized is null ? value : new string(normalized);
    }

    private static char NormalizeSupportedTextDateCharacter(char value)
    {
        if (value is >= '\uFF21' and <= '\uFF3A')
            return (char)('A' + value - '\uFF21');

        if (value is >= '\uFF41' and <= '\uFF5A')
            return (char)('a' + value - '\uFF41');

        if (value is >= '\uFF10' and <= '\uFF19')
            return (char)('0' + value - '\uFF10');

        return value switch
        {
            '\uFF0C' => ',',
            '\uFF0D' => '-',
            '\uFF0E' => '.',
            '\uFF0F' => '/',
            _ => value
        };
    }

    private static bool TryStripWeekdayPrefix(string value, out string dateText)
    {
        var match = Regex.Match(
            value,
            @"^(?:Mon(?:day)?|Tue(?:sday)?|Wed(?:nesday)?|Thu(?:rsday)?|Fri(?:day)?|Sat(?:urday)?|Sun(?:day)?)(?:,\s*|\s+)(.+)$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            dateText = value;
            return false;
        }

        dateText = match.Groups[1].Value.TrimStart();
        return dateText.Length > 0;
    }

    private static bool TryNormalizeOrdinalDaySuffixes(string value, out string normalized)
    {
        var invalidOrdinalSuffix = false;
        normalized = Regex.Replace(
            value,
            @"(?<!\d)(\d{1,2})([sS][tT]|[nN][dD]|[rR][dD]|[tT][hH])(?=[,\s/\-.]|$)",
            match =>
            {
                var day = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                if (!OrdinalSuffixMatchesDay(day, match.Groups[2].Value))
                {
                    invalidOrdinalSuffix = true;
                    return match.Value;
                }

                return match.Groups[1].Value;
            },
            RegexOptions.CultureInvariant);

        return !invalidOrdinalSuffix;
    }

    private static bool OrdinalSuffixMatchesDay(int day, string suffix)
    {
        if (day is < 1 or > 31)
            return false;

        var expectedSuffix = day % 100 is >= 11 and <= 13
            ? "th"
            : (day % 10) switch
            {
                1 => "st",
                2 => "nd",
                3 => "rd",
                _ => "th"
            };

        return string.Equals(suffix, expectedSuffix, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<FormulaErrorIssue> FindInvalidDataValidationIssues(Workbook workbook, SheetId? sheetId)
    {
        if (workbook.DisabledFormulaErrorCodes.Contains(DataValidationErrorCode))
            yield break;

        foreach (var sheet in workbook.Sheets)
        {
            if (sheetId.HasValue && sheet.Id != sheetId.Value)
                continue;

            if (sheet.DataValidations.Count == 0)
                continue;

            foreach (var (address, cell) in sheet.EnumerateCells())
            {
                if (cell.IgnoreFormulaError ||
                    cell.HasFormula ||
                    !TryGetInvalidDataValidationDescription(workbook, sheet, address, cell, out var description))
                {
                    continue;
                }

                yield return new FormulaErrorIssue(
                    sheet.Id,
                    sheet.Name,
                    address,
                    address.ToA1(),
                    DataValidationErrorCode,
                    null,
                    description);
            }
        }
    }

    private static bool IsInvalidDataValidationEntry(Workbook workbook, SheetId sheetId, CellAddress address, Cell cell) =>
        workbook.GetSheet(sheetId) is { } sheet &&
        !cell.HasFormula &&
        !workbook.DisabledFormulaErrorCodes.Contains(DataValidationErrorCode) &&
        TryGetInvalidDataValidationDescription(workbook, sheet, address, cell, out _);

    private static bool TryGetInvalidDataValidationDescription(
        Workbook workbook,
        Sheet sheet,
        CellAddress address,
        Cell cell,
        out string description)
    {
        description = string.Empty;
        foreach (var validation in DataValidationService.GetApplicable(sheet, address))
        {
            var error = DataValidationService.Validate(validation, cell.Value, sheet, address, workbook);
            if (error is null)
                continue;

            description = string.IsNullOrWhiteSpace(error)
                ? "The cell value does not satisfy the applied data validation rule."
                : $"The cell value does not satisfy the applied data validation rule. {error}";
            return true;
        }

        return false;
    }

    private static string DescribeError(ErrorValue error) => error.Code switch
    {
        "#DIV/0!" => "The formula or value results in division by zero.",
        "#VALUE!" => "The formula uses an incompatible value or argument type.",
        "#REF!" => "The formula contains an invalid cell reference.",
        "#NAME?" => "The formula contains an unrecognized name or function.",
        "#N/A" => "A value is not available to the formula.",
        "#NUM!" => "The formula contains an invalid number or numeric result.",
        "#NULL!" => "The formula specifies an invalid intersection.",
        "#SPILL!" => "The formula result cannot spill into the requested cells.",
        "#CALC!" => "The formula contains a calculation error.",
        "#CIRCULAR!" => "The formula contains a circular reference.",
        _ => "The formula or cell contains an error value."
    };
}
