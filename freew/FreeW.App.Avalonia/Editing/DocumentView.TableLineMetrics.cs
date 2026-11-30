using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Evaluate owner-wide exclusions once for this table layout, not once per cell paragraph.
    private bool UsesImportedOrdinaryTableCellSpacing(Table table) =>
        _doc.Preserved.DocumentDefaults is not null && _doc.UseWordApplicationDefaultLineSpacing
        && table.FloatingPosition is null && table.CellSpacingPt is not > 0
        && table.BlockContentControl is null && table.BlockCustomXml is null
        && !table.Rows.Any(row => row.RowContentControl is not null || row.RowRevision != RevisionKind.None
            || row.GridBefore != 0 || row.GridAfter != 0
            || row.Cells.Any(candidate => candidate.NestedTables.Count != 0));

    /// <summary>
    /// Applies the established Word application default only to imported ordinary body cells.
    /// Authored rules, native model documents and unsupported structures retain the existing cell
    /// metric path. This display-only plan neither changes source formatting nor uses the separate
    /// body-paragraph profile override.
    /// </summary>
    private BodyParagraphLineSpacingPlan? ImportedCellLineSpacing(
        bool eligibleTable, TableCell cell, Paragraph paragraph, ParagraphFormatting formatting)
    {
        if (!eligibleTable
            || formatting.LineRule != LineSpacingRule.Multiple || formatting.LineSpacingIsSet
            || Math.Abs(formatting.LineSpacing - ParagraphFormatting.Default.LineSpacing) > 0.0001)
            return null;

        if (cell.TextDirection != CellTextDirection.Horizontal || cell.FitText || !cell.WrapText
            || cell.Paragraphs.Count != 1 || cell.CellContentControl is not null || cell.VerticalMerge == VerticalMergeState.Continue)
            return null;

        if (paragraph.DropCap is not null || paragraph.MarkFormatting is not null
            || paragraph.Frame is not null || paragraph.LegacyTextBoxFrame is not null
            || paragraph.FrameHorizontalAlignment is not null || formatting.Rtl
            || formatting.ListKind != ListKind.None || paragraph.PreservedNumbering is not null
            || paragraph.BlockContentControl is not null || paragraph.BlockCustomXml is not null
            || paragraph.MarkRevision != RevisionKind.None || paragraph.ParagraphFormatRevision is not null
            || paragraph.SpanningFieldStart is not null || paragraph.SpanningFieldOwner is not null || paragraph.EndsSpanningField
            || ContainsUnsupportedBodyDirection(paragraph.PlainText))
            return null;

        RunFormatting? uniform = null;
        var hasText = false;
        foreach (var run in paragraph.Runs)
        {
            if (!IsUnicodeLiteralRun(run) || run.Control is not null || run.TableFormula is not null
                || run.CrossReference is not null || run.Citation is not null || run.Ruby is not null
                || run.PreservedDrawing is not null || run.SubDocument is not null || run.EmbeddedObject is not null
                || run.IsPageBreak || run.IsColumnBreak || run.Revision != RevisionKind.None
                || run.FormatRevision is not null || run.NestedRevision is not null || run.MoveRevisionId is not null
                || run.IsCommentReference)
                return null;
            if (run.Text.Any(character => character == '\t' || char.IsControl(character) && character is not ('\r' or '\n')))
                return null;
            var resolved = ResolveRunFmt(run, paragraph);
            if (resolved.Hidden || resolved.WebHidden || resolved.Rtl || resolved.VerticalAlign != VerticalAlign.Baseline
                || resolved.PositionPt != 0 || resolved.SmallCaps || resolved.AllCaps || resolved.SymbolFont is not null
                || resolved.TextEffects is not null || resolved.CharacterSpacingPt != 0
                || resolved.CharacterScalePercent is not (0 or 100)
                || resolved.Underline || resolved.Strikethrough || resolved.DoubleStrikethrough || BodyHyperlink(run) is not null)
                return null;
            if (uniform is { } previous && (previous.FontFamily != resolved.FontFamily
                || previous.FontSizePt != resolved.FontSizePt || previous.Bold != resolved.Bold || previous.Italic != resolved.Italic))
                return null;
            uniform ??= resolved;
            hasText |= !string.IsNullOrWhiteSpace(run.Text);
        }
        if (!hasText)
            return null;

        var plan = BodyParagraphLineSpacingPlanner.Resolve(
            _doc, formatting, BodyApplicationLineSpacingProfile.WordReferenceApplicationDefault);
        return plan.Intent == BodyLineSpacingIntent.ApplicationDefault ? plan : null;
    }
}
