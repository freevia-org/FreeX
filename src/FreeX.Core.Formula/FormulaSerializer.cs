using System.Globalization;
using System.Linq;
using System.Text;
using FreeX.Core.Model;

namespace FreeX.Core.Formula;

/// <summary>
/// Converts a formula AST back to a formula string (without leading '=').
/// This is the inverse of Parser and is used by FormulaRewriter.
/// </summary>
public static class FormulaSerializer
{
    private static readonly Dictionary<BinaryOperator, string> OpSymbols = new()
    {
        [BinaryOperator.Add]            = "+",
        [BinaryOperator.Subtract]       = "-",
        [BinaryOperator.Multiply]       = "*",
        [BinaryOperator.Divide]         = "/",
        [BinaryOperator.Power]          = "^",
        [BinaryOperator.Concatenate]    = "&",
        [BinaryOperator.Equal]          = "=",
        [BinaryOperator.NotEqual]       = "<>",
        [BinaryOperator.LessThan]       = "<",
        [BinaryOperator.GreaterThan]    = ">",
        [BinaryOperator.LessOrEqual]    = "<=",
        [BinaryOperator.GreaterOrEqual] = ">=",
    };

    public static string Serialize(FormulaNode node)
    {
        var sb = new StringBuilder();
        WriteNode(node, sb);
        return sb.ToString();
    }

    private static void WriteNode(FormulaNode node, StringBuilder sb)
    {
        switch (node)
        {
            case NumberNode n:
                sb.Append(n.Value.ToString(CultureInfo.InvariantCulture));
                break;

            case StringNode s:
                sb.Append('"');
                sb.Append(s.Value.Replace("\"", "\"\""));
                sb.Append('"');
                break;

            case BooleanNode b:
                sb.Append(b.Value ? "TRUE" : "FALSE");
                break;

            case ErrorNode e:
                if (!string.IsNullOrEmpty(e.SheetName))
                {
                    WriteSheetName(e.SheetName, sb);
                    sb.Append('!');
                }
                sb.Append(e.Error.Code);
                break;

            case ArrayConstantNode arr:
                sb.Append('{');
                for (int r = 0; r < arr.Rows.Count; r++)
                {
                    if (r > 0) sb.Append(';');
                    var row = arr.Rows[r];
                    for (int c = 0; c < row.Count; c++)
                    {
                        if (c > 0) sb.Append(',');
                        WriteNode(row[c], sb);
                    }
                }
                sb.Append('}');
                break;

            case CellRefNode cr:
                WriteCellRef(cr, sb);
                break;

            case RangeRefNode rr:
                WriteRangeRef(rr, sb);
                break;

            case FullColumnRangeRefNode fcr:
                WriteFullColumnRangeRef(fcr, sb);
                break;

            case FullRowRangeRefNode frr:
                WriteFullRowRangeRef(frr, sb);
                break;

            case NamedRangeNode nr:
                WriteNamedRangeName(nr, sb);
                break;

            case StructuredReferenceNode sr:
                sb.Append(sr.TableName);
                sb.Append('[');
                AppendStructuredReferenceSelector(sr.ColumnName, sb);
                sb.Append(']');
                break;

            case StructuredCurrentRowReferenceNode current:
                if (!string.IsNullOrWhiteSpace(current.TableName))
                    sb.Append(current.TableName);
                sb.Append("[@");
                // ColumnName for a column-RANGE shorthand (Table1[@[Q1]:[Q2]]) is the literal
                // bracketed range text "[Q1]:[Q2]" itself, not a bare column name — it must be
                // written through unescaped (mirrors AppendStructuredReferenceSelector's own
                // selector.StartsWith('[') guard below). Blindly doubling every ']' here would turn
                // it into "[Q1]]:[Q2]]" (plus the closing ']' appended after this switch arm),
                // which re-lexes as an unterminated structured reference. A plain single-column
                // name (no leading '[') still needs a literal ']' doubled so it round-trips.
                sb.Append(current.ColumnName.StartsWith('[')
                    ? current.ColumnName
                    : current.ColumnName.Replace("]", "]]"));
                sb.Append(']');
                break;

            // ANCHORARRAY(ref) is the internal representation of the A1# spill-anchor operator
            // (see Parser.WrapSpillAnchor, which wraps a CellRefNode or a NamedRangeNode) —
            // serialize it back to that literal syntax rather than the function-call form so a
            // formula containing '#' round-trips unchanged through structural rewrites
            // (insert/delete rows or columns). Guard on the argument actually being one of those
            // two shapes so this only rewrites what the parser produces; anything else falls
            // through to the ordinary function-call rendering.
            case FunctionCallNode f when f.FunctionName == "ANCHORARRAY" &&
                                         f.Arguments is [CellRefNode anchorRef]:
                WriteCellRef(anchorRef, sb);
                sb.Append('#');
                break;

            case FunctionCallNode f when f.FunctionName == "ANCHORARRAY" &&
                                         f.Arguments is [NamedRangeNode anchorName]:
                WriteNamedRangeName(anchorName, sb);
                sb.Append('#');
                break;

            // ANCHORARRAY(ref, end) is the internal representation of the A1#:B5 shape — a spill
            // range used as the start endpoint of a larger range (see Parser.ParsePostfix). Print
            // it back as "<ref>#:<end>" so it round-trips through rewrites the same way the plain
            // spill-anchor shape above does.
            case FunctionCallNode f when f.FunctionName == "ANCHORARRAY" &&
                                         f.Arguments is [CellRefNode rangeAnchorRef, CellRefNode rangeEnd]:
                WriteCellRef(rangeAnchorRef, sb);
                sb.Append("#:");
                WriteCellRef(rangeEnd, sb);
                break;

            case FunctionCallNode f when f.FunctionName == "ANCHORARRAY" &&
                                         f.Arguments is [NamedRangeNode rangeAnchorName, CellRefNode namedRangeEnd]:
                WriteNamedRangeName(rangeAnchorName, sb);
                sb.Append("#:");
                WriteCellRef(namedRangeEnd, sb);
                break;

            // ANCHORARRAY(rangeAnchor, end) where a structural rewrite invalidated only the END
            // argument (e.g. deleting B5's own row) while the anchor cell itself was untouched.
            // Unlike deleting the anchor (below), the spill anchor reference A1# is still a
            // complete, perfectly valid reference on its own — B5 was merely extending it into a
            // union range — so Excel keeps the surviving anchor and only replaces the invalidated
            // endpoint, exactly like its ordinary two-endpoint range behavior (A1:C5 becomes
            // "A1:#REF!" when only C5's row is deleted, not a bare "#REF!"). Must be checked
            // before the broad "any error argument" case below, which would otherwise discard
            // this still-valid anchor.
            case FunctionCallNode f when f.FunctionName == "ANCHORARRAY" &&
                                         f.Arguments is [CellRefNode survivingAnchorRef, ErrorNode endError]:
                WriteCellRef(survivingAnchorRef, sb);
                sb.Append("#:");
                sb.Append(endError.Error.Code);
                break;

            case FunctionCallNode f when f.FunctionName == "ANCHORARRAY" &&
                                         f.Arguments is [NamedRangeNode survivingAnchorName, ErrorNode namedEndError]:
                WriteNamedRangeName(survivingAnchorName, sb);
                sb.Append("#:");
                sb.Append(namedEndError.Error.Code);
                break;

            // A structural rewrite (delete row/col/cells-shift, delete sheet) that removes the
            // anchor cell replaces the wrapped CellRefNode/NamedRangeNode with ErrorNode(#REF!)
            // (see FormulaRewriter's RewriteCellRefDelete* helpers) — the spill reference itself
            // is gone, not merely erroring. Unlike an errored END argument (handled above), there
            // is no meaningful surviving piece here: A1# denotes the spill anchored at A1, so
            // losing A1 invalidates the whole reference (and the same is true when both the
            // anchor and end are errored). Excel collapses the whole A1# (or A1#:B5) reference
            // down to the bare #REF! error in this case (never "#REF!#" or
            // "ANCHORARRAY(A1,#REF!)"), so print just the error, dropping the ANCHORARRAY wrapper
            // and any errored end entirely; otherwise this would fall through to the generic
            // function-call case below and print a meaningless string like 'ANCHORARRAY(#REF!)'
            // — not a function Excel recognizes.
            case FunctionCallNode f when f.FunctionName == "ANCHORARRAY" &&
                                         f.Arguments.Count is 1 or 2 &&
                                         f.Arguments.OfType<ErrorNode>().FirstOrDefault() is { } anchorError:
                sb.Append(anchorError.Error.Code);
                break;

            case FunctionCallNode f:
                sb.Append(f.FunctionName);
                sb.Append('(');
                for (int i = 0; i < f.Arguments.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteNode(f.Arguments[i], sb);
                }
                sb.Append(')');
                break;

            case BinaryOpNode bin:
                // ^ is right-associative: (2^3)^4 needs parens on the LHS to override the natural
                // right-to-left grouping; left-associative -, / never need LHS parens.
                bool lhsNeedsParens = bin.Operator is BinaryOperator.Power;
                WriteSubExpr(bin.Left, GetPrecedence(bin.Operator), lhsNeedsParens, sb);
                sb.Append(OpSymbols[bin.Operator]);
                WriteSubExpr(bin.Right, GetPrecedence(bin.Operator), bin.Operator is BinaryOperator.Subtract or BinaryOperator.Divide, sb);
                break;

            case UnaryOpNode u when u.Operator == UnaryOperator.ImplicitIntersection:
                sb.Append('@');
                if (u.Operand is BinaryOpNode)
                {
                    sb.Append('(');
                    WriteNode(u.Operand, sb);
                    sb.Append(')');
                }
                else
                {
                    WriteNode(u.Operand, sb);
                }
                break;

            case UnaryOpNode u when u.Operator is UnaryOperator.Negate or UnaryOperator.Plus:
                sb.Append(u.Operator == UnaryOperator.Negate ? '-' : '+');
                if (u.Operand is BinaryOpNode)
                {
                    sb.Append('(');
                    WriteNode(u.Operand, sb);
                    sb.Append(')');
                }
                else
                {
                    WriteNode(u.Operand, sb);
                }
                break;

            case IntersectionNode intersection:
                WriteNode(intersection.Left, sb);
                sb.Append(' ');
                WriteNode(intersection.Right, sb);
                break;

            case NamedRangeEndpointNode endpoint:
                WriteNode(endpoint.Start, sb);
                sb.Append(':');
                WriteNode(endpoint.End, sb);
                break;

            case UnionNode union:
                sb.Append('(');
                for (var i = 0; i < union.Areas.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteNode(union.Areas[i], sb);
                }
                sb.Append(')');
                break;

            case UnaryOpNode u when u.Operator == UnaryOperator.Percent:
                if (u.Operand is BinaryOpNode)
                {
                    sb.Append('(');
                    WriteNode(u.Operand, sb);
                    sb.Append(')');
                }
                else
                {
                    WriteNode(u.Operand, sb);
                }
                sb.Append('%');
                break;
        }
    }

    private static int GetPrecedence(BinaryOperator op) => op switch
    {
        BinaryOperator.Power                                         => 5,
        BinaryOperator.Multiply or BinaryOperator.Divide            => 4,
        BinaryOperator.Add or BinaryOperator.Subtract               => 3,
        BinaryOperator.Concatenate                                   => 2,
        _                                                            => 1,  // comparisons
    };

    private static void WriteSubExpr(FormulaNode node, int parentPrecedence, bool parentIsNonCommutative, StringBuilder sb)
    {
        if (node is BinaryOpNode child)
        {
            var childPrec = GetPrecedence(child.Operator);
            bool needsParens = childPrec < parentPrecedence
                || (parentIsNonCommutative && childPrec == parentPrecedence);
            if (needsParens)
            {
                sb.Append('(');
                WriteNode(node, sb);
                sb.Append(')');
                return;
            }
        }
        WriteNode(node, sb);
    }

    private static void WriteCellRef(CellRefNode cr, StringBuilder sb)
    {
        if (cr.SheetName is not null)
        {
            WriteSheetName(cr.SheetName, sb);
            sb.Append('!');
        }
        if (cr.IsColAbsolute) sb.Append('$');
        sb.Append(cr.ColumnName);
        if (cr.IsRowAbsolute) sb.Append('$');
        sb.Append(cr.Row);
    }

    private static void WriteRangeRef(RangeRefNode rr, StringBuilder sb)
    {
        if (rr.EndSheetName is not null)
        {
            // 3-D sheet-span reference (e.g. Sheet1:Sheet3!A1 or Sheet1:Sheet3!A1:B5). Excel quotes
            // the whole "Start:End" span as a single token when either name needs quoting (never
            // each name individually) — mirror that here so the Lexer (which reads a quoted
            // SheetQualifier token's embedded ':' as the span separator; see
            // Lexer.ReadQuotedSheetQualifier / Parser's SheetQualifier primary case) round-trips it.
            // Note: this normalizes an unusual "mixed quoting" input (e.g. Sheet1:'Last Sheet'!A1,
            // where only the end name was quoted) to the canonical whole-span-quoted form
            // ('Sheet1:Last Sheet'!A1) rather than preserving the original mixed style — the parsed
            // AST only records each sheet name, not which quoting style produced it, and Excel's own
            // canonical form is exactly this whole-span quoting, so this is the more correct output.
            WriteSheetSpanName(rr.SheetName!, rr.EndSheetName, sb);
            sb.Append('!');
            if (rr.SpanKind == SpanReferenceKind.FullColumn)
            {
                if (rr.Start.IsColAbsolute) sb.Append('$');
                sb.Append(rr.Start.ColumnName).Append(':');
                if (rr.End.IsColAbsolute) sb.Append('$');
                sb.Append(rr.End.ColumnName);
                return;
            }
            if (rr.SpanKind == SpanReferenceKind.FullRow)
            {
                if (rr.Start.IsRowAbsolute) sb.Append('$');
                sb.Append(rr.Start.Row).Append(':');
                if (rr.End.IsRowAbsolute) sb.Append('$');
                sb.Append(rr.End.Row);
                return;
            }
            WriteRefPart(rr.Start, sb);
            if (!rr.IsSingleCellSpan)
            {
                sb.Append(':');
                WriteRefPart(rr.End, sb);
            }
            return;
        }

        var sheetName = rr.SheetName ?? rr.Start.SheetName;
        if (sheetName is not null)
        {
            WriteSheetName(sheetName, sb);
            sb.Append('!');
        }
        // Write start without its SheetName prefix (already written above)
        WriteRefPart(rr.Start, sb);
        sb.Append(':');
        WriteRefPart(rr.End, sb);
    }

    private static void WriteSheetSpanName(string startSheetName, string endSheetName, StringBuilder sb)
    {
        if (!SheetNameFormatter.NeedsQuoting(startSheetName) && !SheetNameFormatter.NeedsQuoting(endSheetName))
        {
            sb.Append(startSheetName);
            sb.Append(':');
            sb.Append(endSheetName);
            return;
        }

        sb.Append('\'');
        sb.Append(startSheetName.Replace("'", "''", StringComparison.Ordinal));
        sb.Append(':');
        sb.Append(endSheetName.Replace("'", "''", StringComparison.Ordinal));
        sb.Append('\'');
    }

    private static void WriteFullColumnRangeRef(FullColumnRangeRefNode fcr, StringBuilder sb)
    {
        if (fcr.SheetName is not null)
        {
            WriteSheetName(fcr.SheetName, sb);
            sb.Append('!');
        }
        if (fcr.IsStartAbsolute) sb.Append('$');
        sb.Append(fcr.StartColumnName);
        sb.Append(':');
        if (fcr.IsEndAbsolute) sb.Append('$');
        sb.Append(fcr.EndColumnName);
    }

    private static void WriteFullRowRangeRef(FullRowRangeRefNode frr, StringBuilder sb)
    {
        if (frr.SheetName is not null)
        {
            WriteSheetName(frr.SheetName, sb);
            sb.Append('!');
        }
        if (frr.IsStartAbsolute) sb.Append('$');
        sb.Append(frr.StartRow);
        sb.Append(':');
        if (frr.IsEndAbsolute) sb.Append('$');
        sb.Append(frr.EndRow);
    }

    private static void WriteRefPart(CellRefNode cr, StringBuilder sb)
    {
        if (cr.IsColAbsolute) sb.Append('$');
        sb.Append(cr.ColumnName);
        if (cr.IsRowAbsolute) sb.Append('$');
        sb.Append(cr.Row);
    }

    private static void WriteSheetName(string sheetName, StringBuilder sb) =>
        sb.Append(SheetNameFormatter.QuoteIfNeeded(sheetName));

    // R72-io-external-links-4-2: a sheet-qualified defined-name reference (e.g. the "Sheet2" in
    // Sheet2!MyRange, or the bracketed external-link form "[1]Sheet1" in [1]Sheet1!ExchangeRate)
    // must round-trip its NamedRangeNode.SheetQualifier the same way WriteCellRef/WriteRangeRef
    // round-trip a CellRefNode/RangeRefNode's sheet name — dropping it here (the previous
    // behavior) silently deletes the external/sheet prefix whenever FormulaRewriter reserializes
    // the whole formula (e.g. because an unrelated cell reference elsewhere in the SAME formula
    // shifted), turning =[1]Sheet1!ExchangeRate*A1 into =ExchangeRate*A2 — a different, silently
    // wrong local name lookup. Reuses WriteSheetName's quoting rules; a bracketed qualifier always
    // needs quoting (SheetNameFormatter.NeedsQuoting rejects '[') so this naturally emits the
    // quoted "'[1]Sheet1'!ExchangeRate" form, which the Lexer's ReadQuotedSheetQualifier accepts
    // and reduces back to the identical "[1]Sheet1" SheetQualifier text on the next parse.
    private static void WriteNamedRangeName(NamedRangeNode nr, StringBuilder sb)
    {
        if (!string.IsNullOrEmpty(nr.SheetQualifier))
        {
            WriteSheetName(nr.SheetQualifier, sb);
            sb.Append('!');
        }

        sb.Append(nr.Name);
    }

    // R26-table-structured-ref-deep-1: sr.ColumnName is whatever selector text the parser produced
    // (Lexer.ReadStructuredReferenceSelectorSlow already stripped any apostrophe-escapes), so a bare
    // (non-combined) selector such as a literal column name must have its escapable characters
    // ('[', ']', '#', and an apostrophe itself — Lexer.IsEscapableStructuredReferenceChar's exact
    // set) re-escaped with a leading apostrophe before being written back out. Skipping this (the
    // previous behavior) turned a literal column named e.g. "#Data" back into the bare text
    // "#Data", which re-parses as the #Data section keyword instead of the literal column, and left
    // a literal name containing an unescaped '[' unparseable on the next read. A combined/bracketed
    // selector (e.g. "[#Data],[Amount]" or "[Amount]:[Tax]") is written through unescaped instead —
    // it is always wrapped in its own '[...]' pairs by the parser, so it is recognized by (and only
    // by) a leading '[', which no bare selector can start with under this convention. Mirrors
    // StructuredTableTotalsCommand.EscapeStructuredReferenceColumnName, the codebase's other writer
    // of structured-reference selector text.
    private static readonly char[] StructuredReferenceEscapableChars = ['[', ']', '#', '\''];

    // R27-meta-3: the lexer strips apostrophe-escapes on read (ReadStructuredReferenceSelectorSlow),
    // so a genuine "#Data" section keyword and a literal column escaped as "'#Data" both produce the
    // IDENTICAL ColumnName ("#Data") — this layer cannot tell them apart. Blindly re-escaping every
    // bare '#' (the round-26 behavior above) therefore corrupts the overwhelmingly common case — a
    // real #Data/#Headers/#Totals/#All/#This Row keyword reference — into a literal-column escape on
    // every reserialize, changing its meaning in Excel's structured-reference syntax. Recognize the
    // fixed set of section keywords (mirrors StructuredReferenceResolver's own #ALL/#HEADERS/#DATA/
    // #TOTALS/#THIS ROW handling) and pass them through unescaped, keeping the round-26 escaping only
    // for selectors that are NOT a recognized keyword spelling (e.g. a literal name containing '[',
    // ']', or an apostrophe). A literal column named exactly "#Data" is not distinguishable from the
    // keyword at this layer and is treated as the keyword, favoring the common case.
    private static readonly HashSet<string> StructuredReferenceSectionKeywords =
        new(StringComparer.OrdinalIgnoreCase) { "#All", "#Data", "#Headers", "#Totals", "#This Row" };

    /// <summary>
    /// Writes a combined selector such as <c>[#Headers],[Net #]</c>. The lexer stores the selector
    /// with column-name escapes already removed, so a literal '#' or apostrophe inside a column
    /// segment (but not a section keyword like <c>[#Headers]</c>) must get its escape apostrophe
    /// back, otherwise a table/column rename rewrites <c>[Net '#]</c> into the broken <c>[Net #]</c>.
    /// </summary>
    private static void AppendCombinedStructuredReferenceSelector(string selector, StringBuilder sb)
    {
        var depth = 0;
        var segmentStart = -1;
        for (var i = 0; i < selector.Length; i++)
        {
            var ch = selector[i];
            if (ch == '[')
            {
                if (depth == 0)
                    segmentStart = i + 1;
                depth++;
                sb.Append(ch);
                continue;
            }

            if (ch == ']' && depth > 0)
            {
                depth--;
                if (depth == 0)
                    segmentStart = -1;
                sb.Append(ch);
                continue;
            }

            if (depth > 0 && (ch == '#' || ch == '\'') && !IsSectionKeywordSegment(selector, segmentStart))
                sb.Append('\'');

            sb.Append(ch);
        }
    }

    private static bool IsSectionKeywordSegment(string selector, int contentStart)
    {
        var end = selector.IndexOf(']', contentStart);
        if (end < 0)
            end = selector.Length;
        return StructuredReferenceSectionKeywords.Contains(selector[contentStart..end].Trim());
    }

    private static void AppendStructuredReferenceSelector(string selector, StringBuilder sb)
    {
        if (selector.StartsWith('['))
        {
            AppendCombinedStructuredReferenceSelector(selector, sb);
            return;
        }

        if (selector.AsSpan().IndexOfAny(StructuredReferenceEscapableChars) < 0 ||
            StructuredReferenceSectionKeywords.Contains(selector.Trim()))
        {
            sb.Append(selector);
            return;
        }

        foreach (var ch in selector)
        {
            if (ch is '[' or ']' or '#' or '\'')
                sb.Append('\'');
            sb.Append(ch);
        }
    }
}
