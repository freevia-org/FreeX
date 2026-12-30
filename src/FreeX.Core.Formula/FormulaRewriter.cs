using FreeX.Core.Model;

namespace FreeX.Core.Formula;

// ── Operation types ───────────────────────────────────────────────────────────

public abstract record RewriteOperation;
public sealed record InsertRowsOp(string SheetName, uint BeforeRow, uint Count) : RewriteOperation;
// DeletedTableNames: structured tables hosted on SheetName whose entire Range fell inside the
// deleted band [StartRow, StartRow+Count-1] -- a row delete that fully consumes a table's range is
// exactly as destructive to the table's identity as deleting its host sheet (see
// RowColumnShiftHelpers.ShiftStructuredTables), so any remaining Table[...] structured reference to
// it must collapse to #REF!, mirroring DeleteSheetOp.DeletedTableNames below. Optional/defaulted so
// existing callers that only rewrite cell/range refs keep compiling unchanged.
public sealed record DeleteRowsOp(string SheetName, uint StartRow,  uint Count, IReadOnlyList<string>? DeletedTableNames = null) : RewriteOperation;
public sealed record InsertColsOp(string SheetName, uint BeforeCol, uint Count) : RewriteOperation;
// DeletedTableNames: same as DeleteRowsOp.DeletedTableNames above, for a column delete that fully
// consumes a table's range.
// DeletedColumnNamesByTable (R115-formula-structuredref-coldelete-survivingtable-ref): a column
// delete that a table SURVIVES (only some of its columns fall inside the deleted band) still
// removes those columns' names from the table -- see
// RowColumnShiftHelpers.ReconcileStructuredTableColumns, which rebuilds the table's own Columns
// list to the post-delete width. A Table[ColumnName]/Table[@ColumnName] structured reference
// elsewhere in the workbook naming one of those now-gone columns is exactly as dead as one naming
// a fully-deleted table (see DeletedTableNames above and MatchesDeletedTable below), and Excel
// rewrites it to Table[#REF!] (-> #REF!) the instant the column disappears rather than leaving the
// stale name to resolve to #NAME? at evaluation time. Keyed by table name (OrdinalIgnoreCase, to
// match StructuredTableNameMatches) -> the list of column names this op removed from that table.
// Optional/defaulted so existing callers that only rewrite cell/range refs keep compiling
// unchanged.
public sealed record DeleteColsOp(
    string SheetName,
    uint StartCol,
    uint Count,
    IReadOnlyList<string>? DeletedTableNames = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? DeletedColumnNamesByTable = null) : RewriteOperation;
// ClampRangeStart: a sort moves a row's formula like a paste, except that a range whose start
// would fall above row 1 (or left of column A) while its end stays on the sheet is clipped to the
// sheet edge instead of becoming #REF! (Excel: =SUM(B2:B4) sorted from row 5 to row 2 is =SUM(B1:B1)).
// KeepSheetQualifiedReferences: Sort moves cells like a paste, but Excel (COM-verified) leaves any
// reference that names a sheet, even the formula's own sheet, where it is.
public sealed record PasteOffsetOp(int RowDelta, int ColDelta, bool ClampRangeStart = false, bool KeepSheetQualifiedReferences = false) : RewriteOperation;
// Transpose paste: a relative reference's (row,col) offset from the COPIED block's own anchor
// (SourceAnchorRow/Col) is axis-swapped and re-anchored at the DESTINATION block's anchor
// (DestAnchorRow/Col) -- e.g. a reference 2 columns left of the source anchor becomes 2 rows
// above the destination anchor. This is distinct from PasteOffsetOp, which applies one uniform
// (RowDelta,ColDelta) translation to every reference -- correct for a plain paste (every cell in
// the block moves by the same amount) but wrong once Transpose swaps the block's shape, where
// each reference's own position within the block determines a different translation.
public sealed record PasteTransposeOp(
    uint SourceAnchorRow,
    uint SourceAnchorCol,
    uint DestAnchorRow,
    uint DestAnchorCol)                                                        : RewriteOperation
{
    /// <summary>
    /// Bottom-right corner of the copied block (0 = unknown). When known, a reference that points
    /// INSIDE the copied block is re-targeted to the transposed cell with its $ flags swapped
    /// (Excel: $A$1 -> $D$6, $A1 -> D$6), and mixed-absolute references outside the block are left
    /// untouched, matching real Excel. Init-only so the positional constructor is unchanged.
    /// </summary>
    public uint SourceEndRow { get; init; }

    public uint SourceEndCol { get; init; }

    public bool HasSourceExtent => SourceEndRow != 0 && SourceEndCol != 0;
}
public sealed record MoveRangeOp(
    string SheetName,
    uint SourceStartRow,
    uint SourceStartCol,
    uint SourceEndRow,
    uint SourceEndCol,
    int RowDelta,
    int ColDelta)                                                               : RewriteOperation
{
    /// <summary>
    /// Cut and paste: the destination cells that are not part of the moved block are written over,
    /// so references to them follow <see cref="OverwriteRangeOp"/>'s rules in the same pass.
    /// </summary>
    public bool OverwritesDestination { get; init; }

    internal OverwriteRangeOp ToOverwriteRangeOp() =>
        new(SheetName,
            (uint)(SourceStartRow + RowDelta), (uint)(SourceStartCol + ColDelta),
            (uint)(SourceEndRow + RowDelta), (uint)(SourceEndCol + ColDelta))
        {
            KeepStartRow = SourceStartRow,
            KeepStartCol = SourceStartCol,
            KeepEndRow = SourceEndRow,
            KeepEndCol = SourceEndCol,
        };
}
public sealed record RenameSheetOp(string OldSheetName, string NewSheetName)    : RewriteOperation;
/// <summary>
/// Cut and paste writes over the destination block (StartRow..EndCol on SheetName). Excel
/// (COM-verified) turns a reference to an overwritten cell into #REF!, shrinks a range that loses
/// a whole edge strip to it, and leaves a range that holds the whole block alone. A reference with
/// a corner inside the Keep block (the moved cells, on a same-sheet move) is the move's business,
/// not this operation's, so it is left alone here.
/// </summary>
public sealed record OverwriteRangeOp(
    string SheetName,
    uint StartRow,
    uint StartCol,
    uint EndRow,
    uint EndCol) : RewriteOperation
{
    public uint KeepStartRow { get; init; }
    public uint KeepStartCol { get; init; }
    public uint KeepEndRow { get; init; }
    public uint KeepEndCol { get; init; }

    internal bool IsKept(uint row, uint col) =>
        KeepEndRow != 0 && row >= KeepStartRow && row <= KeepEndRow && col >= KeepStartCol && col <= KeepEndCol;

    internal bool IsOverwritten(uint row, uint col) =>
        row >= StartRow && row <= EndRow && col >= StartCol && col <= EndCol;
}
/// <summary>Renames a defined name while honoring workbook and sheet-level resolution.</summary>
public sealed record RenameDefinedNameOp(
    string OldName,
    string NewName,
    string? ScopeSheetName = null,
    IReadOnlyList<string>? ShadowedSheetNames = null) : RewriteOperation;
// DeletedTableNames: structured tables that were hosted on the deleted sheet (and so no longer
// exist anywhere in the workbook). Optional/defaulted so existing callers that only rewrite
// cell/range refs keep compiling unchanged; callers that also own the deleted sheet's
// StructuredTables can populate it to get the matching Table[...] #REF! behavior below.
public sealed record DeleteSheetOp(string SheetName, IReadOnlyList<string>? DeletedTableNames = null, IReadOnlyList<string>? SheetOrder = null) : RewriteOperation
{
    // Keep the original CLR signatures available to already-compiled callers.
    public DeleteSheetOp(string SheetName, IReadOnlyList<string>? DeletedTableNames)
        : this(SheetName, DeletedTableNames, null)
    {
    }

    public void Deconstruct(out string sheetName, out IReadOnlyList<string>? deletedTableNames)
    {
        sheetName = SheetName;
        deletedTableNames = DeletedTableNames;
    }
}
public sealed record RenameTableOp(string OldTableName, string NewTableName)    : RewriteOperation;

// ── Partial-range (Insert/Delete Cells) operations ────────────────────────────
// These shift only cells whose address falls inside the constrained band
// (StartRow..EndRow × StartCol..MaxCol for ShiftRight, StartRow..MaxRow × StartCol..EndCol for ShiftDown).
// References completely outside the band are left untouched.
// References to cells that are removed by a delete-cells op become #REF!.

/// <summary>
/// Insert Cells / Shift Down: cells in rows [<see cref="BandStartRow"/>..<see cref="BandEndRow"/>]
/// inside column [<see cref="RangeStartCol"/>..<see cref="RangeEndCol"/>] were pushed down by <see cref="Count"/> rows.
/// </summary>
public sealed record InsertCellsShiftDownOp(
    string SheetName,
    uint BandStartRow,  // _range.Start.Row
    uint BandEndRow,    // CellAddress.MaxRow (the full shift region goes to the bottom)
    uint RangeStartCol, // _range.Start.Col
    uint RangeEndCol,   // _range.End.Col
    uint InsertBeforeRow, // _range.Start.Row (first blank row after insert)
    uint Count)         // _range.RowCount
    : RewriteOperation;

/// <summary>
/// Insert Cells / Shift Right: cells in rows [<see cref="BandStartRow"/>..<see cref="BandEndRow"/>]
/// in column [<see cref="RangeStartCol"/>..<see cref="BandEndCol"/>] were pushed right by <see cref="Count"/> columns.
/// </summary>
public sealed record InsertCellsShiftRightOp(
    string SheetName,
    uint BandStartRow,    // _range.Start.Row
    uint BandEndRow,      // _range.End.Row
    uint RangeStartCol,   // _range.Start.Col
    uint BandEndCol,      // CellAddress.MaxCol (the full shift region goes to the right)
    uint InsertBeforeCol, // _range.Start.Col
    uint Count)           // _range.ColCount
    : RewriteOperation;

/// <summary>
/// Delete Cells / Shift Up: cells in rows [<see cref="DeletedStartRow"/>..<see cref="DeletedEndRow"/>]
/// inside column [<see cref="RangeStartCol"/>..<see cref="RangeEndCol"/>] were removed, and cells below shifted up.
/// </summary>
public sealed record DeleteCellsShiftUpOp(
    string SheetName,
    uint DeletedStartRow, // _range.Start.Row
    uint DeletedEndRow,   // _range.End.Row
    uint BandEndRow,      // CellAddress.MaxRow
    uint RangeStartCol,   // _range.Start.Col
    uint RangeEndCol,     // _range.End.Col
    uint Count)           // _range.RowCount
    : RewriteOperation;

/// <summary>
/// Delete Cells / Shift Left: cells in rows [<see cref="BandStartRow"/>..<see cref="BandEndRow"/>]
/// in columns [<see cref="DeletedStartCol"/>..<see cref="DeletedEndCol"/>] were removed, and cells to the right shifted left.
/// </summary>
public sealed record DeleteCellsShiftLeftOp(
    string SheetName,
    uint BandStartRow,    // _range.Start.Row
    uint BandEndRow,      // _range.End.Row
    uint DeletedStartCol, // _range.Start.Col
    uint DeletedEndCol,   // _range.End.Col
    uint BandEndCol,      // CellAddress.MaxCol
    uint Count)           // _range.ColCount
    : RewriteOperation;

// ── Rewriter ─────────────────────────────────────────────────────────────────

/// <summary>
/// Rewrites cell references in a formula string according to a structural operation
/// (insert/delete rows or columns, or paste offset). Returns null when no references
/// were changed so callers can skip the write-back.
/// </summary>
public static class FormulaRewriter
{
    /// <summary>
    /// Rewrites all CellRefNodes in <paramref name="formulaText"/> according to
    /// <paramref name="op"/>. <paramref name="hostSheetName"/> is the sheet the cell
    /// lives on — used to decide whether sheet-unqualified refs should be adjusted.
    /// Returns null when no refs were modified.
    /// </summary>
    public static string? Rewrite(string formulaText, RewriteOperation op, string hostSheetName)
    {
        try
        {
            var tokens = new Lexer(formulaText).Tokenize();
            var ast    = new Parser(tokens).Parse();
            bool changed = false;
            var rewritten = op is RenameDefinedNameOp rename
                ? RewriteDefinedNameReferences(ast, rename, hostSheetName, new HashSet<string>(StringComparer.OrdinalIgnoreCase), ref changed)
                : RewriteNode(ast, op, hostSheetName, ref changed);
            return changed
                ? RestoreNameSpelling(tokens, formulaText, FormulaSerializer.Serialize(rewritten), (op as RenameDefinedNameOp)?.NewName)
                : null;
        }
        catch
        {
            return null;   // malformed formula — leave untouched
        }
    }

    /// <summary>
    /// The lexer upper-cases every identifier, so a reserialized formula wrote <c>LET(x,A1,x*2)</c> as
    /// <c>LET(X,A1,X*2)</c> and a defined name <c>Sales</c> as <c>SALES</c>. Excel keeps how names and
    /// LET/LAMBDA parameters are spelled when it adjusts a formula's references (it only upper-cases
    /// its own functions), so each such identifier gets the spelling it had in the original formula.
    /// A renamed name keeps the spelling the rename gave it.
    /// </summary>
    private static string RestoreNameSpelling(List<Token> originalTokens, string original, string rewritten, string? renamedTo)
    {
        Dictionary<string, string>? spellings = null;
        foreach (var token in originalTokens)
        {
            if (!IsUserIdentifier(token) ||
                token.Position + token.Value.Length > original.Length ||
                (renamedTo is not null && string.Equals(token.Value, renamedTo, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var spelled = original.Substring(token.Position, token.Value.Length);
            if (!string.Equals(spelled, token.Value, StringComparison.Ordinal) &&
                string.Equals(spelled, token.Value, StringComparison.OrdinalIgnoreCase))
            {
                (spellings ??= new(StringComparer.Ordinal)).TryAdd(token.Value, spelled);
            }
        }

        if (spellings is null)
            return rewritten;

        var chars = rewritten.ToCharArray();
        foreach (var token in new Lexer(rewritten).Tokenize())
        {
            if (IsUserIdentifier(token) &&
                spellings.TryGetValue(token.Value, out var spelled) &&
                token.Position + spelled.Length <= chars.Length &&
                string.Equals(rewritten.Substring(token.Position, spelled.Length), spelled, StringComparison.OrdinalIgnoreCase))
            {
                spelled.CopyTo(0, chars, token.Position, spelled.Length);
            }
        }

        return new string(chars);
    }

    private static bool IsUserIdentifier(Token token) =>
        token.Type == TokenType.NamedRange ||
        (token.Type == TokenType.FunctionName && !BuiltInFunctions.TryGet(token.Value, out _));

    private static FormulaNode RewriteDefinedNameReferences(
        FormulaNode node,
        RenameDefinedNameOp op,
        string hostSheetName,
        HashSet<string> boundNames,
        ref bool changed)
    {
        switch (node)
        {
            case NamedRangeNode named:
                if (named.SheetQualifier is null && boundNames.Contains(named.Name))
                    return named;
                if (!string.Equals(named.Name, op.OldName, StringComparison.OrdinalIgnoreCase))
                    return named;

                if (!ResolvesToRenamedScope(named.SheetQualifier ?? hostSheetName, op))
                    return named;

                changed = true;
                return named with { Name = op.NewName };

            case FunctionCallNode function when string.Equals(function.FunctionName, "LET", StringComparison.OrdinalIgnoreCase):
                return RewriteLetNameReferences(function, op, hostSheetName, boundNames, ref changed);
            case FunctionCallNode function when string.Equals(function.FunctionName, "LAMBDA", StringComparison.OrdinalIgnoreCase):
                return RewriteLambdaNameReferences(function, op, hostSheetName, boundNames, ref changed);
            case BinaryOpNode binary:
                return binary with
                {
                    Left = RewriteDefinedNameReferences(binary.Left, op, hostSheetName, boundNames, ref changed),
                    Right = RewriteDefinedNameReferences(binary.Right, op, hostSheetName, boundNames, ref changed)
                };
            case UnaryOpNode unary:
                return unary with { Operand = RewriteDefinedNameReferences(unary.Operand, op, hostSheetName, boundNames, ref changed) };
            case FunctionCallNode function when IsRenamedLambdaCall(function.FunctionName, op, hostSheetName, boundNames):
                changed = true;
                return new FunctionCallNode(
                    op.NewName,
                    RewriteDefinedNameArguments(function.Arguments, op, hostSheetName, boundNames, ref changed));
            case FunctionCallNode function:
                return function with { Arguments = RewriteDefinedNameArguments(function.Arguments, op, hostSheetName, boundNames, ref changed) };
            case IntersectionNode intersection:
                return intersection with
                {
                    Left = RewriteDefinedNameReferences(intersection.Left, op, hostSheetName, boundNames, ref changed),
                    Right = RewriteDefinedNameReferences(intersection.Right, op, hostSheetName, boundNames, ref changed)
                };
            case NamedRangeEndpointNode endpoint:
                return endpoint with
                {
                    Start = RewriteDefinedNameReferences(endpoint.Start, op, hostSheetName, boundNames, ref changed),
                    End = RewriteDefinedNameReferences(endpoint.End, op, hostSheetName, boundNames, ref changed)
                };
            case UnionNode union:
                return union with { Areas = RewriteDefinedNameArguments(union.Areas, op, hostSheetName, boundNames, ref changed) };
            case ArrayConstantNode array:
                var rows = new List<IReadOnlyList<FormulaNode>>(array.Rows.Count);
                foreach (var row in array.Rows)
                    rows.Add(RewriteDefinedNameArguments(row, op, hostSheetName, boundNames, ref changed));
                return array with { Rows = rows };
            default:
                return node;
        }
    }

    private static bool ResolvesToRenamedScope(string referenceSheet, RenameDefinedNameOp op) =>
        op.ScopeSheetName is { } localScope
            ? string.Equals(referenceSheet, localScope, StringComparison.OrdinalIgnoreCase)
            : op.ShadowedSheetNames?.Any(sheet => string.Equals(sheet, referenceSheet, StringComparison.OrdinalIgnoreCase)) != true;

    // A name holding a LAMBDA is called like a function. The evaluator tries LET/LAMBDA bindings and
    // then built-ins before defined names, so a call that resolves to either of those stays as it is.
    private static bool IsRenamedLambdaCall(
        string functionName, RenameDefinedNameOp op, string hostSheetName, HashSet<string> boundNames) =>
        string.Equals(functionName, op.OldName, StringComparison.OrdinalIgnoreCase)
        && !boundNames.Contains(functionName)
        && functionName.ToUpperInvariant() is not ("SINGLE" or "ANCHORARRAY")
        && !BuiltInFunctions.TryGet(functionName.ToUpperInvariant(), out _)
        && ResolvesToRenamedScope(hostSheetName, op);

    private static IReadOnlyList<FormulaNode> RewriteDefinedNameArguments(
        IReadOnlyList<FormulaNode> arguments,
        RenameDefinedNameOp op,
        string hostSheetName,
        HashSet<string> boundNames,
        ref bool changed)
    {
        var rewritten = new FormulaNode[arguments.Count];
        for (var i = 0; i < arguments.Count; i++)
            rewritten[i] = RewriteDefinedNameReferences(arguments[i], op, hostSheetName, boundNames, ref changed);
        return rewritten;
    }

    private static FormulaNode RewriteLetNameReferences(
        FunctionCallNode function,
        RenameDefinedNameOp op,
        string hostSheetName,
        HashSet<string> outerNames,
        ref bool changed)
    {
        var pairCount = function.Arguments.Count >= 3 && function.Arguments.Count % 2 == 1
            ? (function.Arguments.Count - 1) / 2
            : 0;
        if (pairCount == 0)
            return function with { Arguments = RewriteDefinedNameArguments(function.Arguments, op, hostSheetName, outerNames, ref changed) };

        var arguments = new FormulaNode[function.Arguments.Count];
        var visibleNames = new HashSet<string>(outerNames, StringComparer.OrdinalIgnoreCase);
        for (var pair = 0; pair < pairCount; pair++)
        {
            var nameIndex = pair * 2;
            arguments[nameIndex] = function.Arguments[nameIndex];
            arguments[nameIndex + 1] = RewriteDefinedNameReferences(
                function.Arguments[nameIndex + 1], op, hostSheetName, visibleNames, ref changed);
            if (function.Arguments[nameIndex] is NamedRangeNode binding)
                visibleNames.Add(binding.Name);
        }
        arguments[^1] = RewriteDefinedNameReferences(function.Arguments[^1], op, hostSheetName, visibleNames, ref changed);
        return function with { Arguments = arguments };
    }

    private static FormulaNode RewriteLambdaNameReferences(
        FunctionCallNode function,
        RenameDefinedNameOp op,
        string hostSheetName,
        HashSet<string> outerNames,
        ref bool changed)
    {
        if (function.Arguments.Count == 0)
            return function;

        var arguments = new FormulaNode[function.Arguments.Count];
        var visibleNames = new HashSet<string>(outerNames, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < function.Arguments.Count - 1; i++)
        {
            arguments[i] = function.Arguments[i];
            if (function.Arguments[i] is NamedRangeNode parameter)
                visibleNames.Add(parameter.Name);
            else if (function.Arguments[i] is StructuredReferenceNode { TableName: "" } optionalParameter)
                visibleNames.Add(optionalParameter.ColumnName);
        }
        arguments[^1] = RewriteDefinedNameReferences(function.Arguments[^1], op, hostSheetName, visibleNames, ref changed);
        return function with { Arguments = arguments };
    }

    private static FormulaNode RewriteNode(
        FormulaNode node, RewriteOperation op, string hostSheetName, ref bool changed)
    {
        return node switch
        {
            CellRefNode cr  => KeepSheetOnRefError(RewriteCellRef(cr, op, hostSheetName, ref changed), cr.SheetName, op),
            RangeRefNode rr => KeepSheetOnRefError(RewriteRange(rr, op, hostSheetName, ref changed), rr.EndSheetName is null ? rr.SheetName : null, op),
            FullColumnRangeRefNode fcr => KeepSheetOnRefError(RewriteFullColumnRange(fcr, op, hostSheetName, ref changed), fcr.SheetName, op),
            FullRowRangeRefNode frr => KeepSheetOnRefError(RewriteFullRowRange(frr, op, hostSheetName, ref changed), frr.SheetName, op),
            BinaryOpNode b  => b with
            {
                Left  = RewriteNode(b.Left,  op, hostSheetName, ref changed),
                Right = RewriteNode(b.Right, op, hostSheetName, ref changed)
            },
            UnaryOpNode u => u with
            {
                Operand = RewriteNode(u.Operand, op, hostSheetName, ref changed)
            },
            FunctionCallNode f => RewriteFunctionArgs(f, op, hostSheetName, ref changed),
            StructuredReferenceNode sr => RewriteStructuredReference(sr, op, ref changed),
            StructuredCurrentRowReferenceNode scr => RewriteStructuredCurrentRowReference(scr, op, ref changed),
            IntersectionNode ix => ix with
            {
                Left  = RewriteNode(ix.Left,  op, hostSheetName, ref changed),
                Right = RewriteNode(ix.Right, op, hostSheetName, ref changed)
            },
            NamedRangeEndpointNode nre => nre with
            {
                // A NamedRangeNode endpoint's Name stays a name (unrewritable) -- only a
                // CellRefNode endpoint carries row/col coordinates to shift. A sheet-qualified
                // NamedRangeNode endpoint's SheetQualifier IS still rewritable on sheet
                // rename/delete, same as any bare NamedRangeNode -- see RewriteNamedRange below.
                Start = RewriteNode(nre.Start, op, hostSheetName, ref changed),
                End   = RewriteNode(nre.End,   op, hostSheetName, ref changed)
            },
            UnionNode union => RewriteUnion(union, op, hostSheetName, ref changed),
            NamedRangeNode nr => RewriteNamedRange(nr, op, ref changed),
            ErrorNode { SheetName: not null } sheetError => RewriteSheetError(sheetError, op, ref changed),
            _ => node   // NumberNode, StringNode, BooleanNode, ErrorNode
        };
    }

    /// <summary>
    /// When a structural edit (row/column/cell insert-delete or a cut-move) collapses a reference
    /// that was explicitly sheet-qualified (e.g. <c>Sheet1!A3</c> after row 3 was deleted), Excel
    /// keeps the sheet qualifier on the error (<c>Sheet1!#REF!</c>) rather than a bare <c>#REF!</c>.
    /// Sheet delete/rename ops are excluded: the sheet no longer exists (or was renamed), so the
    /// plain <c>#REF!</c> stays.
    /// </summary>
    private static FormulaNode KeepSheetOnRefError(FormulaNode rewritten, string? sheetName, RewriteOperation op)
    {
        if (string.IsNullOrEmpty(sheetName) ||
            rewritten is not ErrorNode { SheetName: null } error ||
            error.Error != ErrorValue.Ref ||
            op is DeleteSheetOp or RenameSheetOp)
        {
            return rewritten;
        }

        return error with { SheetName = sheetName };
    }

    // ── Sheet-qualified defined-name reference (freex-defined-names-scope F1) ──────────────────
    // A NamedRangeNode produced from an explicit "Sheet!Name" reference (Parser.
    // ParseSheetQualifiedReference) carries the sheet text on SheetQualifier, not on any
    // CellRefNode/RangeRefNode -- so without this case, RenameSheetOp/DeleteSheetOp silently left
    // a stale/dangling sheet name in the formula text (e.g. "=Sheet2!TaxRate" survived a rename of
    // Sheet2 verbatim instead of following it, and survived a delete of Sheet2 instead of
    // collapsing to #REF! like an ordinary "=Sheet2!A1" reference does). An unqualified name
    // (SheetQualifier null) never carries a sheet name to rewrite, and a bracketed external-link
    // qualifier (e.g. "[1]Sheet1") can never textually equal a local sheet name, so it is left
    // untouched here (matches RewriteCellRefRenameSheet/Matches' equivalent null/no-match guards
    // for CellRefNode.SheetName above). Insert/Delete row/col, paste, and move ops carry no sheet
    // rewrite for a name (a NamedRangeNode has no row/col coordinates of its own to shift), so they
    // fall through unchanged, same as before this fix.
    private static FormulaNode RewriteNamedRange(NamedRangeNode nr, RewriteOperation op, ref bool changed)
    {
        if (string.IsNullOrEmpty(nr.SheetQualifier))
            return nr;

        if (op is RenameSheetOp rename &&
            string.Equals(nr.SheetQualifier, rename.OldSheetName, StringComparison.OrdinalIgnoreCase))
        {
            changed = true;
            return nr with { SheetQualifier = rename.NewSheetName };
        }

        if (op is DeleteSheetOp deleteSheet &&
            string.Equals(nr.SheetQualifier, deleteSheet.SheetName, StringComparison.OrdinalIgnoreCase))
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        return nr;
    }

    // A sheet-qualified error ('My Main'!#REF!, left by deleting every cell a reference or name
    // covered) follows its sheet as Excel's does: renamed with it, and a bare #REF! once the sheet
    // is deleted, so no file is saved naming a sheet the workbook no longer has.
    private static FormulaNode RewriteSheetError(ErrorNode error, RewriteOperation op, ref bool changed)
    {
        if (op is RenameSheetOp rename &&
            string.Equals(error.SheetName, rename.OldSheetName, StringComparison.OrdinalIgnoreCase))
        {
            changed = true;
            return error with { SheetName = rename.NewSheetName };
        }

        if (op is DeleteSheetOp deleteSheet &&
            string.Equals(error.SheetName, deleteSheet.SheetName, StringComparison.OrdinalIgnoreCase))
        {
            changed = true;
            return error with { SheetName = null };
        }

        return error;
    }

    // A ref parameter can't be captured by a lambda (e.g. a List.Select projection), so each area
    // is rewritten in an explicit loop rather than LINQ.
    private static FormulaNode RewriteUnion(
        UnionNode union, RewriteOperation op, string hostSheetName, ref bool changed)
    {
        var areas = new List<FormulaNode>(union.Areas.Count);
        foreach (var area in union.Areas)
            areas.Add(RewriteNode(area, op, hostSheetName, ref changed));
        return union with { Areas = areas };
    }

    // ── Table rename ──────────────────────────────────────────────────────────
    // Structured references carry the table name as a bare literal (no table-ID indirection),
    // so renaming a table must rewrite every TableName[...] / TableName[@Column] occurrence
    // across every formula, mirroring how RenameSheetOp rewrites sheet-qualified refs above.
    // An unqualified reference (TableName empty, e.g. bare [@Column] inside the table's own
    // formulas) resolves against whichever table the host cell belongs to, so it never carries
    // the old name and needs no rewrite.

    private static FormulaNode RewriteStructuredReference(
        StructuredReferenceNode sr, RewriteOperation op, ref bool changed)
    {
        // The table's own host sheet was deleted, or a row/column delete fully consumed the
        // table's range -- either way the table no longer exists anywhere in the workbook, so
        // every remaining Table[...] reference to it is exactly as dead as a deleted defined
        // name, and Excel shows #REF! (never #NAME?) for that case.
        if (!string.IsNullOrEmpty(sr.TableName) && MatchesDeletedTable(sr.TableName, op))
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        if (!string.IsNullOrEmpty(sr.TableName) && ReferencesDeletedColumn(sr.TableName, sr.ColumnName, op))
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        if (op is DeleteSheetOp or DeleteRowsOp or DeleteColsOp)
            return sr;

        if (op is not RenameTableOp rename ||
            string.IsNullOrEmpty(sr.TableName) ||
            !string.Equals(sr.TableName, rename.OldTableName, StringComparison.OrdinalIgnoreCase))
        {
            return sr;
        }

        changed = true;
        return sr with { TableName = rename.NewTableName };
    }

    private static FormulaNode RewriteStructuredCurrentRowReference(
        StructuredCurrentRowReferenceNode scr, RewriteOperation op, ref bool changed)
    {
        if (!string.IsNullOrEmpty(scr.TableName) && MatchesDeletedTable(scr.TableName, op))
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        if (!string.IsNullOrEmpty(scr.TableName) && ReferencesDeletedColumn(scr.TableName, scr.ColumnName, op))
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        if (op is DeleteSheetOp or DeleteRowsOp or DeleteColsOp)
            return scr;

        if (op is not RenameTableOp rename ||
            string.IsNullOrEmpty(scr.TableName) ||
            !string.Equals(scr.TableName, rename.OldTableName, StringComparison.OrdinalIgnoreCase))
        {
            return scr;
        }

        changed = true;
        return scr with { TableName = rename.NewTableName };
    }

    // Shared by both the DeleteSheetOp case (table's whole host sheet removed) and the
    // DeleteRowsOp/DeleteColsOp case (a row/column delete fully consumed the table's range,
    // freeing its name workbook-wide the same way -- see RowColumnShiftHelpers.ShiftStructuredTables).
    // Every other op carries no DeletedTableNames and so never matches.
    private static bool MatchesDeletedTable(string tableName, RewriteOperation op)
    {
        var deletedTableNames = op switch
        {
            DeleteSheetOp delSheet => delSheet.DeletedTableNames,
            DeleteRowsOp delRows   => delRows.DeletedTableNames,
            DeleteColsOp delCols   => delCols.DeletedTableNames,
            _ => null
        };

        if (deletedTableNames is null)
            return false;

        foreach (var deletedTable in deletedTableNames)
        {
            if (string.Equals(deletedTable, tableName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    // R115-formula-structuredref-coldelete-survivingtable-ref: a DeleteColsOp that a table SURVIVES
    // (only some of its columns fell inside the deleted band) still removes those columns' names --
    // see DeleteColsOp.DeletedColumnNamesByTable above. A structured reference naming one of those
    // now-gone columns is exactly as dead as one naming a fully-deleted table (MatchesDeletedTable
    // above), so it collapses to #REF! the same way, instead of silently keeping the stale column
    // name to fail as #NAME? at evaluation time (StructuredReferenceResolver can no longer find it).
    //
    // Only a plain, single-column selector is recognized here -- one optionally wrapped in a single
    // matching pair of brackets, e.g. "Amount" (Table1[Amount]), "Amount" from a "@Amount" current-row
    // shorthand, or "[Sales Amount]" (Table1[@[Sales Amount]] / Table1[[Sales Amount]]) -- mirroring
    // StructuredReferenceResolver.UnwrapCurrentRowSingleColumnBracket. A selector containing '#'
    // (section keywords like #Data/#Headers/#Totals/#This Row), ':' (a column range), or ',' (a
    // combined selector such as "[#Headers],[Amount]") is left untouched: those richer shapes need
    // resolver-level parsing to know which column(s) they actually name, and misclassifying one as a
    // dead plain column name would wrongly convert a still-valid selector to #REF!.
    private static bool ReferencesDeletedColumn(string tableName, string columnSelector, RewriteOperation op)
    {
        if (op is not DeleteColsOp { DeletedColumnNamesByTable: { } deletedColumnNamesByTable })
            return false;

        if (!deletedColumnNamesByTable.TryGetValue(tableName, out var deletedNames))
            return false;

        if (columnSelector.AsSpan().IndexOfAny("#:,") >= 0)
            return false;

        var normalized = UnwrapSingleColumnBracket(columnSelector);
        foreach (var deletedName in deletedNames)
        {
            if (string.Equals(deletedName, normalized, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string UnwrapSingleColumnBracket(string columnName)
    {
        var trimmed = columnName.Trim();
        return trimmed.Length >= 2 && trimmed[0] == '[' && trimmed.IndexOf(']') == trimmed.Length - 1
            ? trimmed[1..^1]
            : trimmed;
    }

    private static FunctionCallNode RewriteFunctionArgs(
        FunctionCallNode f, RewriteOperation op, string hostSheetName, ref bool changed)
    {
        var newArgs = new List<FormulaNode>(f.Arguments.Count);
        foreach (var arg in f.Arguments)
            newArgs.Add(RewriteNode(arg, op, hostSheetName, ref changed));
        return f with { Arguments = newArgs };
    }

    private static FormulaNode RewriteCellRef(
        CellRefNode cr, RewriteOperation op, string hostSheetName, ref bool changed)
    {
        if (!Matches(cr, op, hostSheetName))
            return cr;

        return op switch
        {
            InsertRowsOp ins => RewriteCellRefInsertRows(cr, ins, ref changed),
            DeleteRowsOp del => RewriteCellRefDeleteRows(cr, del, ref changed),
            InsertColsOp ins => RewriteCellRefInsertCols(cr, ins, ref changed),
            DeleteColsOp del => RewriteCellRefDeleteCols(cr, del, ref changed),
            PasteOffsetOp paste => RewriteCellRefPaste(cr, paste, ref changed),
            PasteTransposeOp transpose => RewriteCellRefTranspose(cr, transpose, ref changed),
            MoveRangeOp move => RewriteCellRefMove(cr, move, ref changed),
            OverwriteRangeOp overwrite => RewriteCellRefOverwrite(cr, overwrite, ref changed),
            RenameSheetOp rename => RewriteCellRefRenameSheet(cr, rename, ref changed),
            DeleteSheetOp => RewriteSheetQualifiedRefDeleteSheet(ref changed),
            InsertCellsShiftDownOp ins => RewriteCellRefInsertCellsShiftDown(cr, ins, ref changed),
            InsertCellsShiftRightOp ins => RewriteCellRefInsertCellsShiftRight(cr, ins, ref changed),
            DeleteCellsShiftUpOp del => RewriteCellRefDeleteCellsShiftUp(cr, del, ref changed),
            DeleteCellsShiftLeftOp del => RewriteCellRefDeleteCellsShiftLeft(cr, del, ref changed),
            _ => cr
        };
    }

    private static FormulaNode ClampPastedStart(CellRefNode startRef, PasteOffsetOp op)
    {
        var row = startRef.IsRowAbsolute ? (long)startRef.Row : startRef.Row + (long)op.RowDelta;
        var col = (long)CellAddress.ColumnNameToNumber(startRef.ColumnName);
        if (!startRef.IsColAbsolute)
            col += op.ColDelta;

        if (row > CellAddress.MaxRow || col > CellAddress.MaxCol)
            return new ErrorNode(ErrorValue.Ref);

        return startRef with
        {
            Row = (uint)Math.Max(1, row),
            ColumnName = CellAddress.NumberToColumnName((uint)Math.Max(1, col))
        };
    }

    private static FormulaNode RewriteRange(
        RangeRefNode rr, RewriteOperation op, string hostSheetName, ref bool changed)
    {
        if (op is PasteOffsetOp { KeepSheetQualifiedReferences: true } && rr.SheetName is not null)
            return rr;

        // Excel keeps a 3-D reference's shared address unchanged when rows or columns
        // are inserted or deleted on an individual sheet in the span.
        if (rr.EndSheetName is not null)
        {
            // Paste offset / transpose is unambiguous standard Excel behaviour for a 3-D span: the
            // cell address shifts exactly like an ordinary relative reference, while the sheet span
            // (SheetName/EndSheetName) never changes — sheet names aren't part of the row/col
            // adjustment. A paste offset applies uniformly across the span.
            if (op is PasteOffsetOp or PasteTransposeOp)
            {
                if (rr.SpanKind != SpanReferenceKind.CellRange)
                {
                    FormulaNode rewritten;
                    if (rr.SpanKind == SpanReferenceKind.FullColumn)
                    {
                        var full = new FullColumnRangeRefNode(rr.Start.ColumnName, rr.End.ColumnName,
                            rr.Start.IsColAbsolute, rr.End.IsColAbsolute);
                        rewritten = op is PasteOffsetOp offset
                            ? RewriteFullColumnRangePaste(full, offset, ref changed)
                            : RewriteFullColumnRangeTranspose(full, (PasteTransposeOp)op, ref changed);
                    }
                    else
                    {
                        var full = new FullRowRangeRefNode(rr.Start.Row, rr.End.Row,
                            rr.Start.IsRowAbsolute, rr.End.IsRowAbsolute);
                        rewritten = op is PasteOffsetOp offset
                            ? RewriteFullRowRangePaste(full, offset, ref changed)
                            : RewriteFullRowRangeTranspose(full, (PasteTransposeOp)op, ref changed);
                    }
                    return rewritten switch
                    {
                        FullColumnRangeRefNode columns => rr with
                        {
                            Start = new CellRefNode(columns.StartColumnName, 1, columns.IsStartAbsolute, SheetName: rr.SheetName),
                            End = new CellRefNode(columns.EndColumnName, CellAddress.MaxRow, columns.IsEndAbsolute),
                            SpanKind = SpanReferenceKind.FullColumn
                        },
                        FullRowRangeRefNode rows => rr with
                        {
                            Start = new CellRefNode("A", rows.StartRow, IsRowAbsolute: rows.IsStartAbsolute, SheetName: rr.SheetName),
                            End = new CellRefNode(CellAddress.NumberToColumnName(CellAddress.MaxCol), rows.EndRow, IsRowAbsolute: rows.IsEndAbsolute),
                            SpanKind = SpanReferenceKind.FullRow
                        },
                        _ => rewritten
                    };
                }
                var pasteStart = RewriteCellRef(rr.Start, op, hostSheetName, ref changed);
                var pasteEnd = RewriteCellRef(rr.End, op, hostSheetName, ref changed);

                if (pasteStart is ErrorNode || pasteEnd is ErrorNode)
                {
                    changed = true;
                    return new ErrorNode(ErrorValue.Ref);
                }

                return rr with { Start = (CellRefNode)pasteStart, End = (CellRefNode)pasteEnd };
            }

            // A span whose first qualifier carries an external workbook (including a
            // path before the bracket) must not follow local sheet renames.
            if (op is RenameSheetOp renameSpan && !(rr.SheetName?.Contains('[') ?? false))
            {
                var newStartSheet = rr.SheetName;
                var newEndSheet = rr.EndSheetName;
                bool spanChanged = false;

                if (newStartSheet is not null &&
                    string.Equals(newStartSheet, renameSpan.OldSheetName, StringComparison.OrdinalIgnoreCase))
                {
                    newStartSheet = renameSpan.NewSheetName;
                    spanChanged = true;
                }

                if (string.Equals(newEndSheet, renameSpan.OldSheetName, StringComparison.OrdinalIgnoreCase))
                {
                    newEndSheet = renameSpan.NewSheetName;
                    spanChanged = true;
                }

                if (spanChanged)
                {
                    changed = true;
                    return rr with { SheetName = newStartSheet, EndSheetName = newEndSheet };
                }
            }

            if (op is DeleteSheetOp deleteSpanSheet &&
                !(rr.SheetName?.Contains('[') ?? false) &&
                (string.Equals(rr.SheetName, deleteSpanSheet.SheetName, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(rr.EndSheetName, deleteSpanSheet.SheetName, StringComparison.OrdinalIgnoreCase)))
            {
                changed = true;
                var order = deleteSpanSheet.SheetOrder;
                if (order is not null && rr.SheetName is not null)
                {
                    int startIndex = -1, endIndex = -1;
                    for (int i = 0; i < order.Count; i++)
                    {
                        if (string.Equals(order[i], rr.SheetName, StringComparison.OrdinalIgnoreCase)) startIndex = i;
                        if (string.Equals(order[i], rr.EndSheetName, StringComparison.OrdinalIgnoreCase)) endIndex = i;
                    }
                    if (startIndex >= 0 && endIndex >= 0 && startIndex != endIndex)
                    {
                        int low = Math.Min(startIndex, endIndex), high = Math.Max(startIndex, endIndex);
                        if (string.Equals(order[low], deleteSpanSheet.SheetName, StringComparison.OrdinalIgnoreCase)) low++;
                        else high--;
                        if (low == high)
                        {
                            if (rr.SpanKind == SpanReferenceKind.FullColumn)
                                return new FullColumnRangeRefNode(rr.Start.ColumnName, rr.End.ColumnName,
                                    rr.Start.IsColAbsolute, rr.End.IsColAbsolute, order[low]);
                            if (rr.SpanKind == SpanReferenceKind.FullRow)
                                return new FullRowRangeRefNode(rr.Start.Row, rr.End.Row,
                                    rr.Start.IsRowAbsolute, rr.End.IsRowAbsolute, order[low]);
                            if (rr.IsSingleCellSpan)
                                return rr.Start with { SheetName = order[low] };
                            return rr with { SheetName = order[low], EndSheetName = null,
                                Start = rr.Start with { SheetName = order[low] } };
                        }
                        return rr with { SheetName = order[low], EndSheetName = order[high] };
                    }
                }
                // Without the original sheet order, retain the conservative deleted-reference fallback.
                return new ErrorNode(ErrorValue.Ref);
            }

            return rr;
        }

        // For sheet-qualified ranges, the sheet is on rr.SheetName and Start has SheetName set.
        // End may have SheetName = null; use the range's SheetName as its effective sheet.
        var endRef = rr.End.SheetName is null && rr.SheetName is not null
            ? rr.End with { SheetName = rr.SheetName }
            : rr.End;

        if (op is MoveRangeOp move)
            return RewriteRangeMove(rr, endRef, move, hostSheetName, ref changed);
        if (op is OverwriteRangeOp overwrite)
            return Matches(rr.SheetName, op, hostSheetName)
                ? RewriteRangeOverwrite(rr, endRef, overwrite, ref changed)
                : rr;

        // Row/column deletes that cover only part of a range must SHRINK the range to the surviving
        // rows/columns, not collapse the whole reference to #REF!. Excel emits #REF! only when the
        // entire range is deleted. Rewriting the endpoints independently (below) cannot express this,
        // so delete ops get dedicated handling.
        if (op is DeleteRowsOp delRows)
            return RewriteRangeDeleteRows(rr, endRef, delRows, hostSheetName, ref changed);
        if (op is DeleteColsOp delCols)
            return RewriteRangeDeleteCols(rr, endRef, delCols, hostSheetName, ref changed);
        if (op is DeleteCellsShiftUpOp delCellsUp)
            return RewriteRangeDeleteCellsShiftUp(rr, endRef, delCellsUp, hostSheetName, ref changed);
        if (op is DeleteCellsShiftLeftOp delCellsLeft)
            return RewriteRangeDeleteCellsShiftLeft(rr, endRef, delCellsLeft, hostSheetName, ref changed);
        if (op is InsertCellsShiftRightOp insCellsRight)
            return RewriteRangeInsertCellsShiftRight(rr, endRef, insCellsRight, hostSheetName, ref changed);
        if (op is InsertCellsShiftDownOp insCellsDown)
            return RewriteRangeInsertCellsShiftDown(rr, endRef, insCellsDown, hostSheetName, ref changed);

        var start = RewriteCellRef(rr.Start, op, hostSheetName, ref changed);
        var end   = RewriteCellRef(endRef,   op, hostSheetName, ref changed);

        if (start is ErrorNode && end is CellRefNode && op is PasteOffsetOp { ClampRangeStart: true } clampOp)
        {
            start = ClampPastedStart(rr.Start, clampOp);
            changed = true;
        }

        if (start is ErrorNode || end is ErrorNode)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        var sheetName = rr.SheetName;
        if (op is RenameSheetOp rename &&
            sheetName is not null &&
            string.Equals(sheetName, rename.OldSheetName, StringComparison.OrdinalIgnoreCase))
        {
            sheetName = rename.NewSheetName;
        }

        return rr with { Start = (CellRefNode)start, End = (CellRefNode)end, SheetName = sheetName };
    }

    private static FormulaNode RewriteRangeDeleteRows(
        RangeRefNode rr, CellRefNode endRef, DeleteRowsOp op, string hostSheetName, ref bool changed)
    {
        if (!Matches(rr.SheetName, op, hostSheetName))
            return rr;

        // Excel treats A5:A1 identically to A1:A5 — normalize endpoint order before any band math
        // so a reversed range shrinks/collapses exactly like its normalized equivalent.
        uint s = Math.Min(rr.Start.Row, endRef.Row), e = Math.Max(rr.Start.Row, endRef.Row);
        uint bandStart = op.StartRow, bandEnd = op.StartRow + op.Count - 1;

        // Whole range inside the deleted band → the reference is gone.
        if (bandStart <= s && e <= bandEnd)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        var newStart = ShiftOrClampForDelete(s, bandStart, bandEnd, op.Count, isRangeStart: true);
        var newEnd = ShiftOrClampForDelete(e, bandStart, bandEnd, op.Count, isRangeStart: false);
        if (newStart == s && newEnd == e)
            return rr; // band entirely below the range: no change

        changed = true;
        var (newStartRef, newEndRef) = rr.Start.Row <= endRef.Row
            ? (rr.Start with { Row = newStart }, endRef with { Row = newEnd })
            : (rr.Start with { Row = newEnd }, endRef with { Row = newStart });
        return rr with { Start = newStartRef, End = newEndRef };
    }

    private static FormulaNode RewriteRangeDeleteCols(
        RangeRefNode rr, CellRefNode endRef, DeleteColsOp op, string hostSheetName, ref bool changed)
    {
        if (!Matches(rr.SheetName, op, hostSheetName))
            return rr;

        // Excel treats B3:A1 (columns reversed) identically to A1:B3 — normalize endpoint order
        // before any band math so a reversed range shrinks/collapses exactly like its normalized
        // equivalent.
        uint s = Math.Min(rr.Start.ColumnNumber, endRef.ColumnNumber);
        uint e = Math.Max(rr.Start.ColumnNumber, endRef.ColumnNumber);
        uint bandStart = op.StartCol, bandEnd = op.StartCol + op.Count - 1;

        if (bandStart <= s && e <= bandEnd)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        var newStart = ShiftOrClampForDelete(s, bandStart, bandEnd, op.Count, isRangeStart: true);
        var newEnd = ShiftOrClampForDelete(e, bandStart, bandEnd, op.Count, isRangeStart: false);
        if (newStart == s && newEnd == e)
            return rr;

        changed = true;
        var (startCol, endCol) = rr.Start.ColumnNumber <= endRef.ColumnNumber
            ? (newStart, newEnd)
            : (newEnd, newStart);
        return rr with
        {
            Start = rr.Start with { ColumnName = CellAddress.NumberToColumnName(startCol) },
            End = endRef with { ColumnName = CellAddress.NumberToColumnName(endCol) },
        };
    }

    /// <summary>
    /// The part of [<paramref name="start"/>..<paramref name="end"/>] left after removing
    /// [<paramref name="removedStart"/>..<paramref name="removedEnd"/>], when the removed run covers
    /// its start or its end but not all of it; null when there is nothing to trim or the run sits in
    /// the middle (Excel then leaves the reference as it is).
    /// </summary>
    private static (uint Start, uint End)? TrimPartialOverlap(uint start, uint end, uint removedStart, uint removedEnd)
    {
        if (removedStart <= start && removedEnd >= start && removedEnd < end)
            return (removedEnd + 1, end);
        if (removedStart > start && removedStart <= end && removedEnd >= end)
            return (start, removedStart - 1);
        return null;
    }

    private static RangeRefNode WithColumns(RangeRefNode rr, CellRefNode endRef, uint lowCol, uint highCol)
    {
        var (startCol, endCol) = rr.Start.ColumnNumber <= endRef.ColumnNumber ? (lowCol, highCol) : (highCol, lowCol);
        return rr with
        {
            Start = rr.Start with { ColumnName = CellAddress.NumberToColumnName(startCol) },
            End = endRef with { ColumnName = CellAddress.NumberToColumnName(endCol) },
        };
    }

    /// <summary>
    /// Delete Cells / Shift Up: a range ref that lies within the column band
    /// [<see cref="DeleteCellsShiftUpOp.RangeStartCol"/>..<see cref="DeleteCellsShiftUpOp.RangeEndCol"/>]
    /// and straddles the deleted row band must SHRINK to the surviving rows, not collapse to #REF!
    /// just because one endpoint fell inside the deleted band (mirrors <see cref="RewriteRangeDeleteRows"/>).
    /// Ranges outside the column band, or spanning columns only partially inside it, fall back to the
    /// generic per-endpoint rewrite (same as any other cell-ref op).
    /// </summary>
    private static FormulaNode RewriteRangeDeleteCellsShiftUp(
        RangeRefNode rr, CellRefNode endRef, DeleteCellsShiftUpOp op, string hostSheetName, ref bool changed)
    {
        if (!Matches(rr.SheetName, op, hostSheetName))
            return rr;

        // Excel treats B3:A1 (columns reversed) the same as A1:B3 — normalize the perpendicular
        // (column) axis before checking whether it's fully inside the band's column scope.
        uint colStart = Math.Min(rr.Start.ColumnNumber, endRef.ColumnNumber);
        uint colEnd = Math.Max(rr.Start.ColumnNumber, endRef.ColumnNumber);
        if (colStart < op.RangeStartCol || colStart > op.RangeEndCol ||
            colEnd < op.RangeStartCol || colEnd > op.RangeEndCol)
        {
            // Excel leaves a range that only partly overlaps the band's columns alone (A2:B4 stays
            // A2:B4 when B2:C2 is deleted), except that a range lying inside the deleted rows loses
            // the deleted columns at its start or end: B2:D2 becomes D2:D2.
            uint rowLo = Math.Min(rr.Start.Row, endRef.Row), rowHi = Math.Max(rr.Start.Row, endRef.Row);
            if (rowLo < op.DeletedStartRow || rowHi > op.DeletedEndRow ||
                TrimPartialOverlap(colStart, colEnd, op.RangeStartCol, op.RangeEndCol) is not { } keptCols)
                return rr;

            changed = true;
            return WithColumns(rr, endRef, keptCols.Start, keptCols.End);
        }

        // Likewise normalize the row endpoints (e.g. A5:A1) before the band/shrink math.
        uint s = Math.Min(rr.Start.Row, endRef.Row), e = Math.Max(rr.Start.Row, endRef.Row);
        uint bandStart = op.DeletedStartRow, bandEnd = op.DeletedEndRow;

        // Whole range inside the deleted band → the reference is gone.
        if (bandStart <= s && e <= bandEnd)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        var newStart = ShiftOrClampForDelete(s, bandStart, bandEnd, op.Count, isRangeStart: true);
        var newEnd = ShiftOrClampForDelete(e, bandStart, bandEnd, op.Count, isRangeStart: false);
        if (newStart == s && newEnd == e)
            return rr; // band entirely below the range: no change

        changed = true;
        var (newStartRef, newEndRef) = rr.Start.Row <= endRef.Row
            ? (rr.Start with { Row = newStart }, endRef with { Row = newEnd })
            : (rr.Start with { Row = newEnd }, endRef with { Row = newStart });
        return rr with { Start = newStartRef, End = newEndRef };
    }

    /// <summary>
    /// Delete Cells / Shift Left: a range ref that lies within the row band
    /// [<see cref="DeleteCellsShiftLeftOp.BandStartRow"/>..<see cref="DeleteCellsShiftLeftOp.BandEndRow"/>]
    /// and straddles the deleted column band must SHRINK to the surviving columns, not collapse to
    /// #REF! just because one endpoint fell inside the deleted band (mirrors <see cref="RewriteRangeDeleteCols"/>).
    /// Ranges outside the row band, or spanning rows only partially inside it, fall back to the
    /// generic per-endpoint rewrite (same as any other cell-ref op).
    /// </summary>
    private static FormulaNode RewriteRangeDeleteCellsShiftLeft(
        RangeRefNode rr, CellRefNode endRef, DeleteCellsShiftLeftOp op, string hostSheetName, ref bool changed)
    {
        if (!Matches(rr.SheetName, op, hostSheetName))
            return rr;

        // Excel treats A3:A1 (rows reversed) the same as A1:A3 — normalize the perpendicular
        // (row) axis before checking whether it's fully inside the band's row scope.
        uint rowStart = Math.Min(rr.Start.Row, endRef.Row), rowEnd = Math.Max(rr.Start.Row, endRef.Row);
        if (rowStart < op.BandStartRow || rowStart > op.BandEndRow ||
            rowEnd < op.BandStartRow || rowEnd > op.BandEndRow)
        {
            // Excel leaves a range that only partly overlaps the band's rows alone (D2:D4 stays
            // D2:D4 when B2:B3 is deleted), except that a range lying inside the deleted columns
            // loses the deleted rows at its start or end: B2:B4 becomes B4:B4.
            uint colLo = Math.Min(rr.Start.ColumnNumber, endRef.ColumnNumber), colHi = Math.Max(rr.Start.ColumnNumber, endRef.ColumnNumber);
            if (colLo < op.DeletedStartCol || colHi > op.DeletedEndCol ||
                TrimPartialOverlap(rowStart, rowEnd, op.BandStartRow, op.BandEndRow) is not { } keptRows)
                return rr;

            changed = true;
            var (startRow, endRow) = rr.Start.Row <= endRef.Row ? (keptRows.Start, keptRows.End) : (keptRows.End, keptRows.Start);
            return rr with { Start = rr.Start with { Row = startRow }, End = endRef with { Row = endRow } };
        }

        // Likewise normalize the column endpoints (e.g. B3:A1) before the band/shrink math.
        uint s = Math.Min(rr.Start.ColumnNumber, endRef.ColumnNumber);
        uint e = Math.Max(rr.Start.ColumnNumber, endRef.ColumnNumber);
        uint bandStart = op.DeletedStartCol, bandEnd = op.DeletedEndCol;

        if (bandStart <= s && e <= bandEnd)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        var newStart = ShiftOrClampForDelete(s, bandStart, bandEnd, op.Count, isRangeStart: true);
        var newEnd = ShiftOrClampForDelete(e, bandStart, bandEnd, op.Count, isRangeStart: false);
        if (newStart == s && newEnd == e)
            return rr;

        changed = true;
        var (startCol, endCol) = rr.Start.ColumnNumber <= endRef.ColumnNumber
            ? (newStart, newEnd)
            : (newEnd, newStart);
        return rr with
        {
            Start = rr.Start with { ColumnName = CellAddress.NumberToColumnName(startCol) },
            End = endRef with { ColumnName = CellAddress.NumberToColumnName(endCol) },
        };
    }

    /// <summary>
    /// Insert Cells / Shift Right: a range ref only shifts when its ENTIRE row span sits inside the
    /// op's row band [<see cref="InsertCellsShiftRightOp.BandStartRow"/>..<see cref="InsertCellsShiftRightOp.BandEndRow"/>].
    /// A range that straddles the band (one row inside, one outside) can't be represented after a
    /// partial shift by a single rectangle -- shifting only the in-band corner's column while leaving
    /// the other corner's column untouched produces a bounding box that silently pulls in unrelated
    /// cells (e.g. <c>SUM(D1:D5)</c> with the band on row 1 only becomes <c>E1:D5</c>, which normalizes
    /// to the D1:E5 bounding box). Leave the range entirely untouched in that case (and likewise when
    /// its rows fall wholly outside the band), instead of falling back to the generic per-endpoint
    /// rewrite the delete-cells ops use.
    /// </summary>
    private static FormulaNode RewriteRangeInsertCellsShiftRight(
        RangeRefNode rr, CellRefNode endRef, InsertCellsShiftRightOp op, string hostSheetName, ref bool changed)
    {
        if (!Matches(rr.SheetName, op, hostSheetName))
            return rr;

        // Excel treats A5:A1 (rows reversed) the same as A1:A5 — normalize before the band check.
        uint rowStart = Math.Min(rr.Start.Row, endRef.Row);
        uint rowEnd = Math.Max(rr.Start.Row, endRef.Row);
        if (rowStart < op.BandStartRow || rowEnd > op.BandEndRow)
            return rr;

        return RewriteRangeGenericEndpoints(rr, endRef, op, hostSheetName, ref changed);
    }

    /// <summary>
    /// Insert Cells / Shift Down: mirrors <see cref="RewriteRangeInsertCellsShiftRight"/>, banded on
    /// columns instead of rows -- a range ref only shifts when its ENTIRE column span sits inside
    /// [<see cref="InsertCellsShiftDownOp.RangeStartCol"/>..<see cref="InsertCellsShiftDownOp.RangeEndCol"/>].
    /// </summary>
    private static FormulaNode RewriteRangeInsertCellsShiftDown(
        RangeRefNode rr, CellRefNode endRef, InsertCellsShiftDownOp op, string hostSheetName, ref bool changed)
    {
        if (!Matches(rr.SheetName, op, hostSheetName))
            return rr;

        // Excel treats B3:A1 (columns reversed) the same as A1:B3 — normalize before the band check.
        uint colStart = Math.Min(rr.Start.ColumnNumber, endRef.ColumnNumber);
        uint colEnd = Math.Max(rr.Start.ColumnNumber, endRef.ColumnNumber);
        if (colStart < op.RangeStartCol || colEnd > op.RangeEndCol)
            return rr;

        return RewriteRangeGenericEndpoints(rr, endRef, op, hostSheetName, ref changed);
    }

    /// <summary>
    /// Generic fallback used when a delete-cells range op doesn't apply its shrink logic (the range's
    /// perpendicular axis isn't fully inside the op's band scope): rewrite Start/End independently,
    /// same as the default path in <see cref="RewriteRange"/>.
    /// </summary>
    private static FormulaNode RewriteRangeGenericEndpoints(
        RangeRefNode rr, CellRefNode endRef, RewriteOperation op, string hostSheetName, ref bool changed)
    {
        var start = RewriteCellRef(rr.Start, op, hostSheetName, ref changed);
        var end = RewriteCellRef(endRef, op, hostSheetName, ref changed);

        if (start is ErrorNode || end is ErrorNode)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        return rr with { Start = (CellRefNode)start, End = (CellRefNode)end };
    }

    /// <summary>
    /// Map a single range endpoint (row or column number) through a delete: unchanged when before the
    /// deleted band, shifted up/left by <paramref name="count"/> when after it, and clamped to the
    /// surviving edge when inside it (start → first row/col after the band, end → last before it).
    /// </summary>
    private static uint ShiftOrClampForDelete(uint value, uint bandStart, uint bandEnd, uint count, bool isRangeStart)
    {
        if (value < bandStart)
            return value;
        if (value > bandEnd)
            return value - count;
        return isRangeStart ? bandStart : bandStart - 1;
    }

    private static FormulaNode RewriteFullColumnRange(
        FullColumnRangeRefNode range, RewriteOperation op, string hostSheetName, ref bool changed)
    {
        if (!Matches(range.SheetName, op, hostSheetName))
            return range;

        return op switch
        {
            InsertColsOp ins => RewriteFullColumnRangeInsertCols(range, ins, ref changed),
            DeleteColsOp del => RewriteFullColumnRangeDeleteCols(range, del, ref changed),
            PasteOffsetOp paste => RewriteFullColumnRangePaste(range, paste, ref changed),
            PasteTransposeOp transpose => RewriteFullColumnRangeTranspose(range, transpose, ref changed),
            RenameSheetOp rename => RewriteFullColumnRangeRenameSheet(range, rename, ref changed),
            DeleteSheetOp => RewriteSheetQualifiedRefDeleteSheet(ref changed),
            _ => range
        };
    }

    private static FormulaNode RewriteFullRowRange(
        FullRowRangeRefNode range, RewriteOperation op, string hostSheetName, ref bool changed)
    {
        if (!Matches(range.SheetName, op, hostSheetName))
            return range;

        return op switch
        {
            InsertRowsOp ins => RewriteFullRowRangeInsertRows(range, ins, ref changed),
            DeleteRowsOp del => RewriteFullRowRangeDeleteRows(range, del, ref changed),
            PasteOffsetOp paste => RewriteFullRowRangePaste(range, paste, ref changed),
            PasteTransposeOp transpose => RewriteFullRowRangeTranspose(range, transpose, ref changed),
            RenameSheetOp rename => RewriteFullRowRangeRenameSheet(range, rename, ref changed),
            DeleteSheetOp => RewriteSheetQualifiedRefDeleteSheet(ref changed),
            _ => range
        };
    }

    // ── Row insert ────────────────────────────────────────────────────────────

    private static FormulaNode RewriteCellRefInsertRows(
        CellRefNode cr, InsertRowsOp op, ref bool changed)
    {
        // $ does NOT protect against structural row shifts — Excel adjusts $A$5 → $A$7
        // after inserting 2 rows above row 5. Only paste offsets respect IsRowAbsolute.
        if (cr.Row < op.BeforeRow)
            return cr;

        long newRow = (long)cr.Row + op.Count;
        if (newRow > CellAddress.MaxRow)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        changed = true;
        return cr with { Row = (uint)newRow };
    }

    // ── Row delete ────────────────────────────────────────────────────────────

    private static FormulaNode RewriteCellRefDeleteRows(
        CellRefNode cr, DeleteRowsOp op, ref bool changed)
    {
        uint endRow = op.StartRow + op.Count - 1;

        if (cr.Row >= op.StartRow && cr.Row <= endRow)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        if (cr.Row > endRow)
        {
            changed = true;
            return cr with { Row = cr.Row - op.Count };
        }

        return cr;
    }

    // ── Column insert ─────────────────────────────────────────────────────────

    private static FormulaNode RewriteCellRefInsertCols(
        CellRefNode cr, InsertColsOp op, ref bool changed)
    {
        // $ does NOT protect against structural column shifts (same rule as rows above).
        if (cr.ColumnNumber < op.BeforeCol)
            return cr;

        long newColNum = (long)cr.ColumnNumber + op.Count;
        if (newColNum > CellAddress.MaxCol)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        changed = true;
        var newCol = CellAddress.NumberToColumnName((uint)newColNum);
        return cr with { ColumnName = newCol };
    }

    // ── Column delete ─────────────────────────────────────────────────────────

    private static FormulaNode RewriteCellRefDeleteCols(
        CellRefNode cr, DeleteColsOp op, ref bool changed)
    {
        uint endCol = op.StartCol + op.Count - 1;

        if (cr.ColumnNumber >= op.StartCol && cr.ColumnNumber <= endCol)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        if (cr.ColumnNumber > endCol)
        {
            changed = true;
            var newCol = CellAddress.NumberToColumnName(cr.ColumnNumber - op.Count);
            return cr with { ColumnName = newCol };
        }

        return cr;
    }

    // ── Insert Cells Shift Down ───────────────────────────────────────────────

    private static FormulaNode RewriteCellRefInsertCellsShiftDown(
        CellRefNode cr, InsertCellsShiftDownOp op, ref bool changed)
    {
        // Only cells in the band column range that are at or below the insert row are shifted.
        if (cr.ColumnNumber < op.RangeStartCol || cr.ColumnNumber > op.RangeEndCol)
            return cr;  // outside column band: untouched
        if (cr.Row < op.InsertBeforeRow)
            return cr;  // above insert point: untouched

        long newRow = (long)cr.Row + op.Count;
        if (newRow > CellAddress.MaxRow)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        changed = true;
        return cr with { Row = (uint)newRow };
    }

    // ── Insert Cells Shift Right ──────────────────────────────────────────────

    private static FormulaNode RewriteCellRefInsertCellsShiftRight(
        CellRefNode cr, InsertCellsShiftRightOp op, ref bool changed)
    {
        // Only cells in the band row range that are at or to the right of the insert column are shifted.
        if (cr.Row < op.BandStartRow || cr.Row > op.BandEndRow)
            return cr;  // outside row band: untouched
        if (cr.ColumnNumber < op.InsertBeforeCol)
            return cr;  // left of insert point: untouched

        long newColNum = (long)cr.ColumnNumber + op.Count;
        if (newColNum > CellAddress.MaxCol)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        changed = true;
        return cr with { ColumnName = CellAddress.NumberToColumnName((uint)newColNum) };
    }

    // ── Delete Cells Shift Up ─────────────────────────────────────────────────

    private static FormulaNode RewriteCellRefDeleteCellsShiftUp(
        CellRefNode cr, DeleteCellsShiftUpOp op, ref bool changed)
    {
        // Only cells in the band column range are affected.
        if (cr.ColumnNumber < op.RangeStartCol || cr.ColumnNumber > op.RangeEndCol)
            return cr;  // outside column band: untouched

        if (cr.Row >= op.DeletedStartRow && cr.Row <= op.DeletedEndRow)
        {
            // Cell was deleted → #REF!
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        if (cr.Row > op.DeletedEndRow)
        {
            // Below the deleted band: shift up
            changed = true;
            return cr with { Row = cr.Row - op.Count };
        }

        return cr;  // above deleted band: untouched
    }

    // ── Delete Cells Shift Left ───────────────────────────────────────────────

    private static FormulaNode RewriteCellRefDeleteCellsShiftLeft(
        CellRefNode cr, DeleteCellsShiftLeftOp op, ref bool changed)
    {
        // Only cells in the band row range are affected.
        if (cr.Row < op.BandStartRow || cr.Row > op.BandEndRow)
            return cr;  // outside row band: untouched

        if (cr.ColumnNumber >= op.DeletedStartCol && cr.ColumnNumber <= op.DeletedEndCol)
        {
            // Cell was deleted → #REF!
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        if (cr.ColumnNumber > op.DeletedEndCol)
        {
            // Right of the deleted band: shift left
            changed = true;
            return cr with { ColumnName = CellAddress.NumberToColumnName(cr.ColumnNumber - op.Count) };
        }

        return cr;  // left of deleted band: untouched
    }

    // ── Paste offset ──────────────────────────────────────────────────────────

    private static FormulaNode RewriteCellRefPaste(
        CellRefNode cr, PasteOffsetOp op, ref bool changed)
    {
        var newRow = cr.Row;
        var newColNum = cr.ColumnNumber;
        bool rowChanged = false, colChanged = false;

        if (!cr.IsRowAbsolute && op.RowDelta != 0)
        {
            long r = (long)cr.Row + op.RowDelta;
            if (r < 1 || r > CellAddress.MaxRow)
            {
                changed = true;
                return new ErrorNode(ErrorValue.Ref);
            }
            newRow = (uint)r;
            rowChanged = true;
        }

        if (!cr.IsColAbsolute && op.ColDelta != 0)
        {
            long c = (long)cr.ColumnNumber + op.ColDelta;
            if (c < 1 || c > CellAddress.MaxCol)
            {
                changed = true;
                return new ErrorNode(ErrorValue.Ref);
            }
            newColNum = (uint)c;
            colChanged = true;
        }

        if (!rowChanged && !colChanged)
            return cr;

        changed = true;
        var newColName = colChanged
            ? CellAddress.NumberToColumnName(newColNum)
            : cr.ColumnName;
        return cr with { Row = newRow, ColumnName = newColName };
    }

    // ── Paste transpose ───────────────────────────────────────────────────────

    private static FormulaNode RewriteCellRefTranspose(
        CellRefNode cr, PasteTransposeOp op, ref bool changed)
    {
        if (op.HasSourceExtent)
        {
            var inside = cr.Row >= op.SourceAnchorRow && cr.Row <= op.SourceEndRow
                && cr.ColumnNumber >= op.SourceAnchorCol && cr.ColumnNumber <= op.SourceEndCol;
            if (inside)
            {
                var mappedRow = (long)op.DestAnchorRow + ((long)cr.ColumnNumber - op.SourceAnchorCol);
                var mappedCol = (long)op.DestAnchorCol + ((long)cr.Row - op.SourceAnchorRow);
                if (mappedRow < 1 || mappedRow > CellAddress.MaxRow || mappedCol < 1 || mappedCol > CellAddress.MaxCol)
                {
                    changed = true;
                    return new ErrorNode(ErrorValue.Ref);
                }

                changed = true;
                return cr with
                {
                    Row = (uint)mappedRow,
                    ColumnName = CellAddress.NumberToColumnName((uint)mappedCol),
                    IsRowAbsolute = cr.IsColAbsolute,
                    IsColAbsolute = cr.IsRowAbsolute
                };
            }

            // Outside the copied block: a fully absolute reference never moves and a mixed one
            // ($H20 / H$20) keeps its text; only fully relative references are re-anchored below.
            if (cr.IsColAbsolute || cr.IsRowAbsolute)
                return cr;
        }

        var newRow = cr.Row;
        var newColNum = cr.ColumnNumber;
        bool rowChanged = false, colChanged = false;

        // A relative COLUMN token takes on the position implied by this reference's ROW offset
        // from the source anchor -- transposing swaps which axis drives which. An absolute column
        // ($ on the column) keeps its literal value untouched, exactly like a plain paste offset.
        if (!cr.IsColAbsolute)
        {
            long rowOffsetFromSourceAnchor = (long)cr.Row - op.SourceAnchorRow;
            long c = (long)op.DestAnchorCol + rowOffsetFromSourceAnchor;
            if (c < 1 || c > CellAddress.MaxCol)
            {
                changed = true;
                return new ErrorNode(ErrorValue.Ref);
            }
            newColNum = (uint)c;
            colChanged = newColNum != cr.ColumnNumber;
        }

        // Likewise, a relative ROW token takes on the position implied by this reference's COLUMN
        // offset from the source anchor.
        if (!cr.IsRowAbsolute)
        {
            long colOffsetFromSourceAnchor = (long)cr.ColumnNumber - op.SourceAnchorCol;
            long r = (long)op.DestAnchorRow + colOffsetFromSourceAnchor;
            if (r < 1 || r > CellAddress.MaxRow)
            {
                changed = true;
                return new ErrorNode(ErrorValue.Ref);
            }
            newRow = (uint)r;
            rowChanged = newRow != cr.Row;
        }

        if (!rowChanged && !colChanged)
            return cr;

        changed = true;
        var newColName = colChanged
            ? CellAddress.NumberToColumnName(newColNum)
            : cr.ColumnName;
        return cr with { Row = newRow, ColumnName = newColName };
    }

    private static FormulaNode RewriteCellRefMove(
        CellRefNode cr, MoveRangeOp op, ref bool changed)
    {
        if (!IsInMoveSource(cr, op))
            return op.OverwritesDestination ? RewriteCellRefOverwrite(cr, op.ToOverwriteRangeOp(), ref changed) : cr;

        long row = (long)cr.Row + op.RowDelta;
        long col = (long)cr.ColumnNumber + op.ColDelta;
        if (row < 1 || row > CellAddress.MaxRow || col < 1 || col > CellAddress.MaxCol)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        changed = true;
        return cr with
        {
            Row = (uint)row,
            ColumnName = CellAddress.NumberToColumnName((uint)col)
        };
    }

    private static FormulaNode RewriteCellRefOverwrite(
        CellRefNode cr, OverwriteRangeOp op, ref bool changed)
    {
        if (op.IsKept(cr.Row, cr.ColumnNumber) || !op.IsOverwritten(cr.Row, cr.ColumnNumber))
            return cr;

        changed = true;
        return new ErrorNode(ErrorValue.Ref);
    }

    private static FormulaNode RewriteRangeOverwrite(
        RangeRefNode rr, CellRefNode endRef, OverwriteRangeOp op, ref bool changed)
    {
        if (op.IsKept(rr.Start.Row, rr.Start.ColumnNumber) || op.IsKept(endRef.Row, endRef.ColumnNumber))
            return rr;

        uint top = Math.Min(rr.Start.Row, endRef.Row), bottom = Math.Max(rr.Start.Row, endRef.Row);
        uint left = Math.Min(rr.Start.ColumnNumber, endRef.ColumnNumber), right = Math.Max(rr.Start.ColumnNumber, endRef.ColumnNumber);
        if (op.EndRow < top || op.StartRow > bottom || op.EndCol < left || op.StartCol > right)
            return rr;
        if (op.StartRow <= top && op.EndRow >= bottom && op.StartCol <= left && op.EndCol >= right)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }
        if (top <= op.StartRow && bottom >= op.EndRow && left <= op.StartCol && right >= op.EndCol)
            return rr;

        var startIsTop = rr.Start.Row <= endRef.Row;
        var startIsLeft = rr.Start.ColumnNumber <= endRef.ColumnNumber;
        var start = rr.Start;
        var end = rr.End;
        if (op.StartCol <= left && op.EndCol >= right)
        {
            if (op.StartRow <= top)
            {
                if (startIsTop) start = start with { Row = op.EndRow + 1 };
                else end = end with { Row = op.EndRow + 1 };
            }
            else if (op.EndRow >= bottom)
            {
                if (startIsTop) end = end with { Row = op.StartRow - 1 };
                else start = start with { Row = op.StartRow - 1 };
            }
            else
            {
                return rr;
            }
        }
        else if (op.StartRow <= top && op.EndRow >= bottom)
        {
            if (op.StartCol <= left)
            {
                var column = CellAddress.NumberToColumnName(op.EndCol + 1);
                if (startIsLeft) start = start with { ColumnName = column };
                else end = end with { ColumnName = column };
            }
            else if (op.EndCol >= right)
            {
                var column = CellAddress.NumberToColumnName(op.StartCol - 1);
                if (startIsLeft) end = end with { ColumnName = column };
                else start = start with { ColumnName = column };
            }
            else
            {
                return rr;
            }
        }
        else
        {
            return rr;
        }

        changed = true;
        return rr with { Start = start, End = end };
    }

    private static FormulaNode RewriteRangeMove(
        RangeRefNode rr,
        CellRefNode endRef,
        MoveRangeOp op,
        string hostSheetName,
        ref bool changed)
    {
        if (!Matches(rr.SheetName, op, hostSheetName))
            return rr;

        var startInSource = IsInMoveSource(rr.Start, op);
        var endInSource = IsInMoveSource(endRef, op);
        if (startInSource != endInSource && TryRewriteRangeAlongMoveAxis(rr, endRef, op) is { } alongAxis)
        {
            if (!ReferenceEquals(alongAxis, rr))
                changed = true;
            return alongAxis;
        }

        if (!startInSource && !endInSource && op.OverwritesDestination)
            return RewriteRangeOverwrite(rr, endRef, op.ToOverwriteRangeOp(), ref changed);

        if (!startInSource || !endInSource)
        {
            if (!IsSingleCellMove(op) || startInSource == endInSource)
                return rr;

            var moving = startInSource ? rr.Start : endRef;
            var other = startInSource ? endRef : rr.Start;
            if (!CanExpandSingleCellMoveRange(moving, other, op))
                return rr;

            var rewritten = RewriteCellRefMove(moving, op, ref changed);
            if (rewritten is ErrorNode)
            {
                changed = true;
                return new ErrorNode(ErrorValue.Ref);
            }

            return startInSource
                ? rr with { Start = (CellRefNode)rewritten }
                : rr with { End = (CellRefNode)rewritten };
        }

        var start = RewriteCellRefMove(rr.Start, op, ref changed);
        var end = RewriteCellRefMove(endRef, op, ref changed);
        if (start is ErrorNode || end is ErrorNode)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        return rr with { Start = (CellRefNode)start, End = (CellRefNode)end };
    }

    /// <summary>
    /// A range with one corner in a block that moves straight along one axis (cut and paste up, down,
    /// left or right), where the range is no wider than the block across that axis. Excel
    /// (COM-verified on every such range for 28 moves, overlapping ones included) does not simply move
    /// the corner: see <see cref="MoveSpanDown"/>. Returns null when the range is not of this kind.
    /// </summary>
    private static RangeRefNode? TryRewriteRangeAlongMoveAxis(RangeRefNode rr, CellRefNode endRef, MoveRangeOp op)
    {
        uint minRow = Math.Min(rr.Start.Row, endRef.Row), maxRow = Math.Max(rr.Start.Row, endRef.Row);
        uint minCol = Math.Min(rr.Start.ColumnNumber, endRef.ColumnNumber), maxCol = Math.Max(rr.Start.ColumnNumber, endRef.ColumnNumber);
        if (op.ColDelta == 0 && op.RowDelta != 0 &&
            minCol >= op.SourceStartCol && maxCol <= op.SourceEndCol)
        {
            var (first, last) = MoveSpan(op.SourceStartRow, op.SourceEndRow, op.RowDelta, minRow, maxRow);
            if (first == minRow && last == maxRow)
                return rr;
            var startIsFirst = rr.Start.Row <= endRef.Row;
            return rr with
            {
                Start = rr.Start with { Row = startIsFirst ? first : last },
                End = rr.End with { Row = startIsFirst ? last : first }
            };
        }

        if (op.RowDelta == 0 && op.ColDelta != 0 &&
            minRow >= op.SourceStartRow && maxRow <= op.SourceEndRow)
        {
            var (first, last) = MoveSpan(op.SourceStartCol, op.SourceEndCol, op.ColDelta, minCol, maxCol);
            if (first == minCol && last == maxCol)
                return rr;
            var startIsFirst = rr.Start.ColumnNumber <= endRef.ColumnNumber;
            return rr with
            {
                Start = rr.Start with { ColumnName = CellAddress.NumberToColumnName(startIsFirst ? first : last) },
                End = rr.End with { ColumnName = CellAddress.NumberToColumnName(startIsFirst ? last : first) }
            };
        }

        return null;
    }

    private static (uint First, uint Last) MoveSpan(uint blockStart, uint blockEnd, int delta, uint first, uint last)
    {
        if (delta > 0)
        {
            var (f, l) = MoveSpanDown(blockStart, blockEnd, delta, first, last);
            return ((uint)f, (uint)l);
        }

        // An upward (or leftward) move is the mirror image of a downward one.
        const long mirror = (long)uint.MaxValue + 1;
        var (mf, ml) = MoveSpanDown(mirror - blockEnd, mirror - blockStart, -delta, mirror - last, mirror - first);
        return ((uint)(mirror - ml), (uint)(mirror - mf));
    }

    /// <summary>
    /// The span first..last after the block a..b moves down by d onto a+d..b+d, for a span with
    /// exactly one end inside the block. Excel's rule (COM-verified): a span that ends inside the
    /// block stretches to follow it. A span that starts inside the block is left alone if it ends
    /// before the destination, ends at the destination's far edge if it ends inside the
    /// destination, and otherwise keeps its end while its start follows the block. The exception is
    /// that a span holding the whole block starts just after the block's old place when that comes
    /// first.
    /// </summary>
    private static (long First, long Last) MoveSpanDown(long a, long b, long d, long first, long last)
    {
        if (last >= a && last <= b)
            return (first, last + d);

        long destinationStart = a + d, destinationEnd = b + d;
        if (last < destinationStart)
            return (first, last);
        if (last <= destinationEnd)
            return (Math.Min(first + d, b + 1), destinationEnd);
        return first == a ? (Math.Min(a + d, b + 1), last) : (first + d, last);
    }

    private static FormulaNode RewriteCellRefRenameSheet(
        CellRefNode cr, RenameSheetOp op, ref bool changed)
    {
        if (cr.SheetName is null ||
            !string.Equals(cr.SheetName, op.OldSheetName, StringComparison.OrdinalIgnoreCase))
            return cr;

        changed = true;
        return cr with { SheetName = op.NewSheetName };
    }

    private static FormulaNode RewriteSheetQualifiedRefDeleteSheet(ref bool changed)
    {
        changed = true;
        return new ErrorNode(ErrorValue.Ref);
    }

    private static FormulaNode RewriteFullColumnRangeInsertCols(
        FullColumnRangeRefNode range, InsertColsOp op, ref bool changed)
    {
        var start = RewriteColumnInsert(range.StartColumnNumber, op, ref changed);
        var end = RewriteColumnInsert(range.EndColumnNumber, op, ref changed);
        if (start is null || end is null)
            return new ErrorNode(ErrorValue.Ref);

        return range with
        {
            StartColumnName = CellAddress.NumberToColumnName(start.Value),
            EndColumnName = CellAddress.NumberToColumnName(end.Value)
        };
    }

    private static FormulaNode RewriteFullColumnRangeDeleteCols(
        FullColumnRangeRefNode range, DeleteColsOp op, ref bool changed)
    {
        // A delete that only partially overlaps the range must SHRINK to the surviving columns
        // (mirrors RewriteRangeDeleteCols' ShiftOrClampForDelete) — only #REF! when the ENTIRE
        // span is inside the deleted band. Rewriting each endpoint independently (as before)
        // wrongly collapsed the whole reference to #REF! whenever either endpoint alone fell
        // inside the deleted band, even when the other endpoint survived outside it.
        uint s = Math.Min(range.StartColumnNumber, range.EndColumnNumber);
        uint e = Math.Max(range.StartColumnNumber, range.EndColumnNumber);
        uint bandStart = op.StartCol, bandEnd = op.StartCol + op.Count - 1;

        if (bandStart <= s && e <= bandEnd)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        var newStart = ShiftOrClampForDelete(s, bandStart, bandEnd, op.Count, isRangeStart: true);
        var newEnd = ShiftOrClampForDelete(e, bandStart, bandEnd, op.Count, isRangeStart: false);
        if (newStart == s && newEnd == e)
            return range; // band entirely to the right of the range: no change

        changed = true;
        var (startCol, endCol) = range.StartColumnNumber <= range.EndColumnNumber
            ? (newStart, newEnd)
            : (newEnd, newStart);
        return range with
        {
            StartColumnName = CellAddress.NumberToColumnName(startCol),
            EndColumnName = CellAddress.NumberToColumnName(endCol)
        };
    }

    private static FormulaNode RewriteFullColumnRangePaste(
        FullColumnRangeRefNode range, PasteOffsetOp op, ref bool changed)
    {
        if (op.ColDelta == 0 || (range.IsStartAbsolute && range.IsEndAbsolute))
            return range;

        var start = RewriteColumnPaste(range.StartColumnNumber, range.IsStartAbsolute, op, ref changed);
        var end = RewriteColumnPaste(range.EndColumnNumber, range.IsEndAbsolute, op, ref changed);
        if (start is null || end is null)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        return range with
        {
            StartColumnName = CellAddress.NumberToColumnName(start.Value),
            EndColumnName = CellAddress.NumberToColumnName(end.Value)
        };
    }

    /// <summary>
    /// Paste Special &gt; Transpose on a full-column reference (e.g. B:B): a whole-column ref
    /// carries no row of its own, so transposing swaps axes the same way
    /// <see cref="RewriteCellRefTranspose"/>'s ROW branch does -- the column's own position
    /// becomes a ROW position, derived from its offset from <see cref="PasteTransposeOp.SourceAnchorCol"/>
    /// re-anchored at <see cref="PasteTransposeOp.DestAnchorRow"/>. An absolute column endpoint
    /// ($ on that side) keeps its literal numeric value unchanged, mirroring how
    /// RewriteCellRefTranspose leaves an absolute axis' literal value untouched instead of
    /// recomputing it from the offset.
    /// </summary>
    private static FormulaNode RewriteFullColumnRangeTranspose(
        FullColumnRangeRefNode range, PasteTransposeOp op, ref bool changed)
    {
        var startRow = TransposeColumnNumberToRow(range.StartColumnNumber, range.IsStartAbsolute, op);
        var endRow = TransposeColumnNumberToRow(range.EndColumnNumber, range.IsEndAbsolute, op);
        if (startRow is null || endRow is null)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        changed = true;
        return new FullRowRangeRefNode(
            startRow.Value,
            endRow.Value,
            IsStartAbsolute: range.IsStartAbsolute,
            IsEndAbsolute: range.IsEndAbsolute,
            SheetName: range.SheetName);
    }

    private static uint? TransposeColumnNumberToRow(uint columnNumber, bool isAbsolute, PasteTransposeOp op)
    {
        if (isAbsolute)
            return columnNumber <= CellAddress.MaxRow ? columnNumber : null;

        long colOffsetFromSourceAnchor = (long)columnNumber - op.SourceAnchorCol;
        long r = (long)op.DestAnchorRow + colOffsetFromSourceAnchor;
        return r >= 1 && r <= CellAddress.MaxRow ? (uint?)r : null;
    }

    private static FormulaNode RewriteFullColumnRangeRenameSheet(
        FullColumnRangeRefNode range, RenameSheetOp op, ref bool changed)
    {
        if (range.SheetName is null ||
            !string.Equals(range.SheetName, op.OldSheetName, StringComparison.OrdinalIgnoreCase))
            return range;

        changed = true;
        return range with { SheetName = op.NewSheetName };
    }

    private static FormulaNode RewriteFullRowRangeInsertRows(
        FullRowRangeRefNode range, InsertRowsOp op, ref bool changed)
    {
        var start = RewriteRowInsert(range.StartRow, op, ref changed);
        var end = RewriteRowInsert(range.EndRow, op, ref changed);
        if (start is null || end is null)
            return new ErrorNode(ErrorValue.Ref);

        return range with { StartRow = start.Value, EndRow = end.Value };
    }

    private static FormulaNode RewriteFullRowRangeDeleteRows(
        FullRowRangeRefNode range, DeleteRowsOp op, ref bool changed)
    {
        // A delete that only partially overlaps the range must SHRINK to the surviving rows
        // (mirrors RewriteRangeDeleteRows' ShiftOrClampForDelete) — only #REF! when the ENTIRE
        // span is inside the deleted band. Rewriting each endpoint independently (as before)
        // wrongly collapsed the whole reference to #REF! whenever either endpoint alone fell
        // inside the deleted band, even when the other endpoint survived outside it.
        uint s = Math.Min(range.StartRow, range.EndRow);
        uint e = Math.Max(range.StartRow, range.EndRow);
        uint bandStart = op.StartRow, bandEnd = op.StartRow + op.Count - 1;

        if (bandStart <= s && e <= bandEnd)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        var newStart = ShiftOrClampForDelete(s, bandStart, bandEnd, op.Count, isRangeStart: true);
        var newEnd = ShiftOrClampForDelete(e, bandStart, bandEnd, op.Count, isRangeStart: false);
        if (newStart == s && newEnd == e)
            return range; // band entirely below the range: no change

        changed = true;
        var (startRow, endRow) = range.StartRow <= range.EndRow
            ? (newStart, newEnd)
            : (newEnd, newStart);
        return range with { StartRow = startRow, EndRow = endRow };
    }

    private static FormulaNode RewriteFullRowRangePaste(
        FullRowRangeRefNode range, PasteOffsetOp op, ref bool changed)
    {
        if (op.RowDelta == 0 || (range.IsStartAbsolute && range.IsEndAbsolute))
            return range;

        var start = RewriteRowPaste(range.StartRow, range.IsStartAbsolute, op, ref changed);
        var end = RewriteRowPaste(range.EndRow, range.IsEndAbsolute, op, ref changed);
        if (start is null || end is null)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        return range with { StartRow = start.Value, EndRow = end.Value };
    }

    /// <summary>
    /// Paste Special &gt; Transpose on a full-row reference (e.g. 1:1): the mirror image of
    /// <see cref="RewriteFullColumnRangeTranspose"/> -- the row's own position becomes a COLUMN
    /// position, derived from its offset from <see cref="PasteTransposeOp.SourceAnchorRow"/>
    /// re-anchored at <see cref="PasteTransposeOp.DestAnchorCol"/>. Unlike the column→row
    /// direction, row numbers routinely exceed <see cref="CellAddress.MaxCol"/>, so the overflow
    /// check below is the common case, not just a defensive guard.
    /// </summary>
    private static FormulaNode RewriteFullRowRangeTranspose(
        FullRowRangeRefNode range, PasteTransposeOp op, ref bool changed)
    {
        var startCol = TransposeRowNumberToColumn(range.StartRow, range.IsStartAbsolute, op);
        var endCol = TransposeRowNumberToColumn(range.EndRow, range.IsEndAbsolute, op);
        if (startCol is null || endCol is null)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        changed = true;
        return new FullColumnRangeRefNode(
            CellAddress.NumberToColumnName(startCol.Value),
            CellAddress.NumberToColumnName(endCol.Value),
            IsStartAbsolute: range.IsStartAbsolute,
            IsEndAbsolute: range.IsEndAbsolute,
            SheetName: range.SheetName);
    }

    private static uint? TransposeRowNumberToColumn(uint rowNumber, bool isAbsolute, PasteTransposeOp op)
    {
        if (isAbsolute)
            return rowNumber <= CellAddress.MaxCol ? rowNumber : null;

        long rowOffsetFromSourceAnchor = (long)rowNumber - op.SourceAnchorRow;
        long c = (long)op.DestAnchorCol + rowOffsetFromSourceAnchor;
        return c >= 1 && c <= CellAddress.MaxCol ? (uint?)c : null;
    }

    private static FormulaNode RewriteFullRowRangeRenameSheet(
        FullRowRangeRefNode range, RenameSheetOp op, ref bool changed)
    {
        if (range.SheetName is null ||
            !string.Equals(range.SheetName, op.OldSheetName, StringComparison.OrdinalIgnoreCase))
            return range;

        changed = true;
        return range with { SheetName = op.NewSheetName };
    }

    private static uint? RewriteColumnInsert(uint column, InsertColsOp op, ref bool changed)
    {
        if (column < op.BeforeCol)
            return column;

        long newColumn = (long)column + op.Count;
        if (newColumn > CellAddress.MaxCol)
        {
            changed = true;
            return null;
        }

        changed = true;
        return (uint)newColumn;
    }

    private static uint? RewriteColumnPaste(uint column, bool isAbsolute, PasteOffsetOp op, ref bool changed)
    {
        if (isAbsolute || op.ColDelta == 0)
            return column;

        long newColumn = (long)column + op.ColDelta;
        if (newColumn < 1 || newColumn > CellAddress.MaxCol)
            return null;

        changed = true;
        return (uint)newColumn;
    }

    private static uint? RewriteRowInsert(uint row, InsertRowsOp op, ref bool changed)
    {
        if (row < op.BeforeRow)
            return row;

        long newRow = (long)row + op.Count;
        if (newRow > CellAddress.MaxRow)
        {
            changed = true;
            return null;
        }

        changed = true;
        return (uint)newRow;
    }

    private static uint? RewriteRowPaste(uint row, bool isAbsolute, PasteOffsetOp op, ref bool changed)
    {
        if (isAbsolute || op.RowDelta == 0)
            return row;

        long newRow = (long)row + op.RowDelta;
        if (newRow < 1 || newRow > CellAddress.MaxRow)
            return null;

        changed = true;
        return (uint)newRow;
    }

    // ── Sheet matching ────────────────────────────────────────────────────────

    private static bool Matches(CellRefNode cr, RewriteOperation op, string hostSheetName)
    {
        return Matches(cr.SheetName, op, hostSheetName);
    }

    private static bool Matches(string? refSheetName, RewriteOperation op, string hostSheetName)
    {
        if (op is PasteOffsetOp { KeepSheetQualifiedReferences: true } && refSheetName is not null) return false;
        if (op is PasteOffsetOp or PasteTransposeOp) return true;   // paste always adjusts
        if (op is RenameSheetOp rename)
            return refSheetName is not null &&
                   string.Equals(refSheetName, rename.OldSheetName, StringComparison.OrdinalIgnoreCase);
        if (op is DeleteSheetOp deleteSheet)
            return refSheetName is not null &&
                   string.Equals(refSheetName, deleteSheet.SheetName, StringComparison.OrdinalIgnoreCase);

        var opSheet = op switch
        {
            InsertRowsOp ins => ins.SheetName,
            DeleteRowsOp del => del.SheetName,
            InsertColsOp ins => ins.SheetName,
            DeleteColsOp del => del.SheetName,
            MoveRangeOp move => move.SheetName,
            OverwriteRangeOp overwrite => overwrite.SheetName,
            InsertCellsShiftDownOp ins => ins.SheetName,
            InsertCellsShiftRightOp ins => ins.SheetName,
            DeleteCellsShiftUpOp del => del.SheetName,
            DeleteCellsShiftLeftOp del => del.SheetName,
            _ => null
        };

        if (opSheet is null) return false;

        var refSheet = refSheetName ?? hostSheetName;
        return string.Equals(refSheet, opSheet, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsInMoveSource(CellRefNode cr, MoveRangeOp op) =>
        cr.Row >= op.SourceStartRow &&
        cr.Row <= op.SourceEndRow &&
        cr.ColumnNumber >= op.SourceStartCol &&
        cr.ColumnNumber <= op.SourceEndCol;

    private static bool IsSingleCellMove(MoveRangeOp op) =>
        op.SourceStartRow == op.SourceEndRow &&
        op.SourceStartCol == op.SourceEndCol;

    private static bool CanExpandSingleCellMoveRange(
        CellRefNode movingEndpoint,
        CellRefNode otherEndpoint,
        MoveRangeOp op)
    {
        if (movingEndpoint.Row == otherEndpoint.Row &&
            op.RowDelta == 0 &&
            IsFartherOutward(movingEndpoint.ColumnNumber, otherEndpoint.ColumnNumber, op.ColDelta))
        {
            return true;
        }

        return movingEndpoint.ColumnNumber == otherEndpoint.ColumnNumber &&
               op.ColDelta == 0 &&
               IsFartherOutward(movingEndpoint.Row, otherEndpoint.Row, op.RowDelta);
    }

    private static bool IsFartherOutward(uint movingCoordinate, uint otherCoordinate, int delta)
    {
        if (delta == 0 || movingCoordinate == otherCoordinate)
            return false;

        var originalDistance = Math.Abs((long)movingCoordinate - otherCoordinate);
        var movedCoordinate = (long)movingCoordinate + delta;
        var movedDistance = Math.Abs(movedCoordinate - otherCoordinate);
        return Math.Sign((long)movingCoordinate - otherCoordinate) == Math.Sign(movedCoordinate - otherCoordinate) &&
               movedDistance > originalDistance;
    }
}
