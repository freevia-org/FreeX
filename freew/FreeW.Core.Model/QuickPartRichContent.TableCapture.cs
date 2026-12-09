namespace FreeW.Core.Model;

public static partial class QuickPartRichCapture
{
    /// <summary>Captures an exact contiguous BODY block interval. Tables are whole physical nodes;
    /// paragraph endpoints retain their existing explicit run/mark authority.</summary>
    public static QuickPartRichCaptureResult CaptureBlocks(TextDocument source, IReadOnlyList<QuickPartBlockSelection> selection)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(selection);
        var issues = new List<QuickPartRichIssue>(); var blocks = new List<QuickPartBlockData>();
        var tableIds = new List<string?>(); var previous = -1;
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (selection.Count == 0) return new(QuickPartRichCaptureStatus.InvalidSelection, null,
            [new(QuickPartRichIssueKind.InvalidData, "EmptyBlockSelection")]);
        for (var index = 0; index < selection.Count; index++)
        {
            var item = selection[index]; var position = item is null ? -1 : source.Blocks.FindIndex(b => ReferenceEquals(b, item.Block));
            if (item is null || position < 0 || !seen.Add(item.Block)
                || source.Blocks.Count(b => ReferenceEquals(b, item.Block)) != 1 || index > 0 && position != previous + 1)
                return new(QuickPartRichCaptureStatus.InvalidSelection, null, [new(QuickPartRichIssueKind.InvalidData, "BlockOwner")]);
            previous = position;
            if (item.Block is Paragraph p && item.ParagraphSelection is { } slice && ReferenceEquals(slice.Paragraph, p))
            {
                if (index > 0 && slice.From != 0 || index < selection.Count - 1 && !slice.IncludesParagraphMark)
                    return new(QuickPartRichCaptureStatus.InvalidSelection, null, [new(QuickPartRichIssueKind.InvalidData, "BlockParagraphBoundary")]);
                var paragraph = Capture(source, [slice]);
                if (paragraph.Status != QuickPartRichCaptureStatus.Captured) return paragraph;
                blocks.Add(new(QuickPartBlockKind.Paragraph, paragraph.Content!.ExportData().Paragraphs.Single(), null));
            }
            else if (item.Block is Table table && item.ParagraphSelection is null)
            {
                var value = CaptureTable(table, tableIds, seen, issues);
                if (value is not null) blocks.Add(new(QuickPartBlockKind.Table, null, value));
            }
            else issues.Add(new(QuickPartRichIssueKind.UnsupportedStructure, "BlockKind"));
        }
        if (issues.Count != 0) return Unsupported(issues);
        var paragraphs = QuickPartRichContent.BlockParagraphs(blocks).ToArray();
        tableIds.AddRange(source.Styles.Values.Where(style => style.IsDefault && style.Type == StyleType.Table).Select(style => style.Id));
        var context = CaptureContext(source, paragraphs, issues, additionalStyleIds: tableIds);
        if (context is null) return Unsupported(issues);
        if (!QuickPartRichContent.TryCreate(new(QuickPartRichContent.BlockVersion, [], context) { Blocks = blocks },
                out var content, out var invalid)) return new(QuickPartRichCaptureStatus.Unsupported, null, invalid);
        return new(QuickPartRichCaptureStatus.Captured, content, []);
    }

    private static QuickPartTableData? CaptureTable(Table table, List<string?> styles, HashSet<object> seen,
        List<QuickPartRichIssue> issues)
    {
        void Unsupported(string code) => issues.Add(new(QuickPartRichIssueKind.UnsupportedStructure, code));
        if (table.BlockContentControl is not null || table.BlockCustomXml is not null
            || table.FloatingPosition is not null || table.FloatingTableAllowsOverlap is not null)
            Unsupported("TableWrapperOrFloatingPosition");
        styles.Add(table.TableStyleId);
        var rows = new List<QuickPartTableRowData>();
        foreach (var row in table.Rows)
        {
            if (!seen.Add(row) || row.RowContentControl is not null || row.GridBefore != 0 || row.GridAfter != 0)
                Unsupported("TableRowStructure");
            if (row.RowRevision != RevisionKind.None || row.RowRevisionAuthor is not null || row.RowRevisionDateXml is not null)
                issues.Add(new(QuickPartRichIssueKind.UnsupportedRevision, "TableRowRevision"));
            var cells = new List<QuickPartTableCellData>();
            foreach (var cell in row.Cells)
            {
                if (!seen.Add(cell) || cell.CellContentControl is not null || cell.GridSpan != 1
                    || cell.VerticalMerge != VerticalMergeState.None || cell.NestedTables.Count != 0 || cell.NestedTableParagraphOffsets.Count != 0)
                    Unsupported("TableCellStructure");
                var paragraphs = new List<QuickPartParagraphData>();
                foreach (var p in cell.Paragraphs)
                {
                    if (!seen.Add(p)) Unsupported("TableParagraphOwner");
                    paragraphs.Add(CaptureCellParagraph(p, issues));
                }
                cells.Add(new(paragraphs, cell.PreferredWidth, cell.VerticalAlignment, cell.Margins, cell.Borders,
                    cell.ShadingColorHex, cell.TextDirection, cell.WrapText, cell.FitText));
            }
            rows.Add(new(cells, row.HeightPt, row.HeightRule, row.AllowBreakAcrossPages, row.IsRepeatingHeader));
        }
        return new(table.ColumnWidthsPt.ToArray(), rows, table.Formatting, table.TableStyleId, table.Borders,
            table.PreferredWidthPt, table.PreferredWidthPercent, table.Alignment, table.IndentFromLeftPt, table.RightToLeft,
            table.DefaultCellMargins, table.CellSpacingPt, table.AutoFit);
    }

    private static QuickPartParagraphData CaptureCellParagraph(Paragraph p, List<QuickPartRichIssue> issues)
    {
        if (p.BlockContentControl is not null || p.BlockCustomXml is not null || p.SectionBreak is not null
            || p.PreservedNumbering is not null || p.SpanningFieldStart is not null || p.SpanningFieldOwner is not null
            || p.EndsSpanningField || p.DropCap is not null || p.Frame is not null || p.LegacyTextBoxFrame is not null
            || p.FrameHorizontalAlignment is not null || p.BookmarkNames.Count != 0 || p.BookmarkBoundaries.Count != 0)
            issues.Add(new(QuickPartRichIssueKind.UnsupportedStructure, "TableParagraphStructure"));
        if (p.ParagraphFormatRevision is not null || p.MarkRevision != RevisionKind.None
            || p.MarkRevisionAuthor is not null || p.MarkRevisionDateXml is not null)
            issues.Add(new(QuickPartRichIssueKind.UnsupportedRevision, "TableParagraphRevision"));
        var runs = new List<QuickPartRunData>();
        foreach (var run in p.Runs)
        {
            var simple = IsSupportedSimpleField(run);
            if (StoryParagraphRunEditPlanner.IsAtomic(run) && !simple || run.Control is not null
                || run.FieldKind == RunFieldKind.None && (run.FieldLocked || run.FieldCodeVisible)
                || run.CommentId is not null || run.HyperlinkUrl is not null || run.HyperlinkAnchor is not null || run.HyperlinkTooltip is not null)
                issues.Add(new(QuickPartRichIssueKind.UnsupportedStructure, "TableRunStructure"));
            if (run.Revision != RevisionKind.None || run.RevisionAuthor is not null || run.RevisionDateXml is not null
                || run.FormatRevision is not null || run.NestedRevision is not null || run.MoveRevisionId is not null)
                issues.Add(new(QuickPartRichIssueKind.UnsupportedRevision, "TableRunRevision"));
            runs.Add(new(run.Text, run.Formatting, run.StyleId)
            { SimpleField = simple ? new(run.FieldKind, run.FieldLocked, run.FieldCodeVisible) : null });
        }
        return new(runs, p.Formatting, p.StyleId, new(p.MarkFormatting));
    }
}
