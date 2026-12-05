using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private static int NoteRepeatedHeaderCount(Table table)
    {
        var count = 0;
        while (count < table.Rows.Count && (table.Rows[count].IsRepeatingHeader
            || count == 0 && table.Formatting.RepeatHeaderRow)) count++;
        return count;
    }

    private DocumentNoteBlockProjection PrepareNoteCellContinuations(DocumentNoteBlockProjection source, NoteRowLayout layout, string label)
    {
        var prepared = new List<DocumentNoteBlockUnit>();
        foreach (var unit in source.Units)
        {
            if (unit.Source is not Table table || unit.TableRowCount != 1 || unit.FirstTableRow < 0
                || unit.FirstTableRow < NoteRepeatedHeaderCount(table)
                || table.Rows[unit.FirstTableRow].HeightRule == TableRowHeightRule.Exact)
            { prepared.Add(unit); continue; }
            var row = table.Rows[unit.FirstTableRow];
            // Nested/vertically merged regions keep their canonical measured group until their
            // own structural cursors exist. Never replace them with flattened paragraph text.
            if (row.Cells.Any(cell => cell.VerticalMerge != VerticalMergeState.None
                || source.Owner.ContainerBlocks(source.Owner.CellContainer(cell)).Any(block => block is Table)))
            { prepared.Add(unit); continue; }
            var grid = HeaderFooterTableLayoutPlanner.Build(table, _contentWidth, _doc.UsesLegacyCompatibilityLayout);
            var cursors = new List<List<(DocumentNoteCellLineRange Range, double EndAdvance)>>();
            foreach (var cell in grid.Cells.Where(cell => cell.RowIndex == unit.FirstTableRow))
            {
                var lines = new List<(DocumentNoteCellLineRange Range, double EndAdvance)>();
                var cellAdvance = 0d;
                foreach (var paragraph in source.Owner.ContainerBlocks(source.Owner.CellContainer(cell.SourceCell)).Cast<Paragraph>())
                {
                    var snapshot = source.TextProjection.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, paragraph));
                    var range = source.TextProjection.Slice(snapshot.DisplayStartUtf16, snapshot.DisplayLengthUtf16);
                    var rich = NoteParagraph(range, snapshot);
                    if (cell.Fill.EffectiveBold)
                    {
                        RunFormatting Bold(RunFormatting f) => (f.ExplicitlyOff & RunToggleOverrides.Bold) == 0 ? f with { Bold = true } : f;
                        rich = rich with { Mark = Bold(rich.Mark),
                            Styles = rich.Styles.Select(style => style with { Formatting = Bold(style.Formatting) }).ToArray() };
                    }
                    var width = Math.Max(1, cell.ContentBounds.WidthDip
                        - (rich.Paragraph.IndentLeftPt + rich.Paragraph.IndentRightPt) * PxPerPoint);
                    var inset = rich.Paragraph.FirstLineIndentPt * PxPerPoint;
                    if (!source.TextProjection.HasExplicitReferenceMark && label.Length > 0
                        && ReferenceEquals(snapshot, source.TextProjection.Paragraphs[0]))
                    {
                        var marker = RunFormatting.Default with { VerticalAlign = VerticalAlign.Superscript,
                            FontSizePt = layout.IsSpecified ? layout.FontSizePt : NoteFontSizePt,
                            FontFamily = layout.IsSpecified ? layout.FontFamily : null };
                        var markerWidth = BuildForLayout(label + " ", marker).WidthIncludingTrailingWhitespace;
                        inset = inset < 0 ? 0 : inset + markerWidth;
                    }
                    var bounds = new List<(int End, bool Hyphen, double Advance)>();
                    var paragraphAdvance = 0d;
                    if (cell.SourceCell.WrapText && _doc.Page.AutoHyphenation && !rich.Paragraph.SuppressAutoHyphens
                        && rich.Text.Length > 0)
                    {
                        foreach (var piece in FormatHyphenatedNote(rich, width, inset))
                        {
                            using var plan = piece.Plan;
                            paragraphAdvance += plan.Lines.Sum(line => line.Height);
                            bounds.Add((piece.SourceStart + piece.SourceLength,
                                piece.Paragraph.Text.Length > piece.SourceLength, paragraphAdvance));
                        }
                    }
                    else
                    {
                        using var plan = FormatNoteParagraph(rich, width, inset, cell.SourceCell.WrapText);
                        foreach (var line in plan.Lines)
                        {
                            paragraphAdvance += line.Height;
                            bounds.Add((Math.Min(rich.Text.Length, line.Line.FirstTextSourceIndex + line.Line.Length), false, paragraphAdvance));
                        }
                    }
                    cellAdvance += Math.Max(0, rich.Paragraph.SpaceBeforePt) * PxPerPoint;
                    var start = 0;
                    foreach (var (visualEnd, hyphen, advance) in bounds)
                    {
                        var end = rich.SourceCase?.MapVisualToSemantic(visualEnd, MappingAffinity.Forward) ?? visualEnd;
                        // A case-expanded grapheme may occupy more than one prepared visual line.
                        // Keep that source cluster together until an exact visual/source stop.
                        if (rich.SourceCase is { } map && map.MapSemanticToVisual(end, MappingAffinity.Forward) != visualEnd) continue;
                        if (range.Spans.Any(span => span.IsAtomic && span.DisplayLengthUtf16 > 0
                            && span.DisplayStartUtf16 < snapshot.DisplayStartUtf16 + end
                            && snapshot.DisplayStartUtf16 + end < span.DisplayStartUtf16 + span.DisplayLengthUtf16)) continue;
                        if (end == start && snapshot.DisplayLengthUtf16 > 0) continue;
                        var after = end == snapshot.DisplayLengthUtf16 ? Math.Max(0, rich.Paragraph.SpaceAfterPt) * PxPerPoint : 0;
                        lines.Add((new(cell.SourceCell, paragraph, snapshot.DisplayStartUtf16 + start, end - start, hyphen),
                            cellAdvance + advance + after));
                        start = end;
                    }
                    if (start != snapshot.DisplayLengthUtf16)
                        throw new InvalidOperationException("Prepared note lines did not consume their captured source paragraph.");
                    cellAdvance += paragraphAdvance + Math.Max(0, rich.Paragraph.SpaceAfterPt) * PxPerPoint;
                }
                cursors.Add(lines);
            }
            // Independent cell cursors are ordered by their actual prepared advance, not by
            // character counts or a fabricated common line height. Prefix fitting remeasures the
            // selected ranges in parallel; the tallest selected cell determines physical height.
            var frontier = cursors.SelectMany((cursor, cell) => cursor.Select(line => (line.Range, line.EndAdvance, Cell: cell)))
                .OrderBy(line => line.EndAdvance).ThenBy(line => line.Cell).ToArray();
            if (frontier.Length == 0) { prepared.Add(unit); continue; }
            for (var index = 0; index < frontier.Length; index++)
            {
                var line = frontier[index].Range;
                prepared.Add(unit with { DisplayStartUtf16 = line.DisplayStartUtf16, DisplayLengthUtf16 = line.DisplayLengthUtf16,
                    CellLines = new[] { line }, CellLineOrdinal = index,
                    KeepRowTogetherWhenPossible = !row.AllowBreakAcrossPages });
            }
        }
        return source.WithMeasuredUnits(prepared);
    }
}
