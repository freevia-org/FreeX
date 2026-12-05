using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

/// <summary>
/// Writes a <see cref="TextDocument"/> as Rich Text Format (<c>.rtf</c>). Emits a
/// <c>\rtf1\ansi\ansicpg1252</c> header with a deterministic, SORTED <c>\fonttbl</c> and <c>\colortbl</c>,
/// then walks the model body (paragraphs and tables) mapping run/paragraph formatting to the corresponding
/// control words. The output is deterministic — two writes of the same model produce byte-identical RTF —
/// so it round-trips cleanly with <see cref="RtfReader"/>.
///
/// <para>
/// Scope is intentionally the FreeW-modelled subset (per the file-format design doc §5.3): character
/// formatting (<c>\b \i \ul \strike \fsN \cfN \fN</c>, super/subscript), paragraph formatting
/// (alignment, indents, spacing) and tables (<c>\trowd \cellxN \cell \row</c>, incl. nested tables).
/// Non-ASCII characters are written byte-exact via <c>\uN</c> with a single ASCII fallback char and the
/// default <c>\uc1</c> skip count. Exotic constructs FreeW does not model are not emitted.
/// </para>
/// </summary>
public static class RtfWriter
{
    // ---- list-table constants ------------------------------------------------------------------
    // \ls{id} references are emitted per paragraph. MultiLevel has no per-paragraph marker identity to
    // key on (ListNumberFormat/ListMarkerText are never populated for it), so it keeps this single fixed
    // id -- internal so RtfReader can use it for round-trip MultiLevel detection (ResolveListKind).
    // Bullet/Number identities are keyed on their actual marker (see ListMarkerTable) and get dynamically
    // assigned ids starting at DynamicListIdBase, well clear of this fixed id.
    internal const int ListIdMultiLevel = 3; // multilevel decimal (1., 1.1., …)
    private const int DynamicListIdBase = 10;

    public static void Write(TextDocument document, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(stream);

        // Collect the font and colour tables first so the header can be emitted with stable, sorted indexes.
        var fonts = new FontTable();
        var colors = new ColorTable();
        foreach (var block in document.Blocks)
            CollectBlock(block, document, fonts, colors);

        // Collect the distinct list marker identities actually used (round 163, meta U1: keyed on the full
        // identity -- a Bullet's marker glyph, a Number's counter format -- not just the ListKind, so a
        // foreign lower-roman/lettered numbered list (or a custom bullet glyph carried over from another
        // format) gets its own \list entry instead of collapsing onto one hardcoded style per kind. Mirrors
        // OdtFileAdapter.OdtStyleWriter.ListStyleName (round 163, meta F2).
        var listTable = new ListMarkerTable();
        foreach (var block in document.Blocks)
            CollectListMarkers(block, listTable);

        var sb = new StringBuilder();
        sb.Append(@"{\rtf1\ansi\ansicpg1252\deff0");
        WriteFontTable(sb, fonts);
        WriteColorTable(sb, colors);
        if (listTable.HasBullet || listTable.HasNumber || listTable.HasMultiLevel)
            WriteListTable(sb, listTable, document.MultiLevelList);

        // \uc1: every \uN Unicode escape is followed by exactly one ASCII fallback byte.
        sb.Append(@"\uc1");

        // Section column count/spacing (round 167, F2): only emitted when the document is actually
        // multi-column, so a single-column document's RTF bytes are unchanged. Without this, a \column
        // break run (below) still round-trips, but the reader has nothing to restore
        // PageSettings.ColumnCount from and defaults it back to 1 -- so on reload the break run lands in a
        // single-column section and silently becomes a page break instead of a column break (WPF's
        // Block.BreakColumnBefore falls back to a page break when ColumnCount==1). Multi-section documents
        // (Paragraph.SectionBreak) aren't modelled by this writer at all yet -- this covers only
        // document.Page, the same single implicit section the rest of RtfWriter already assumes.
        if (document.Page.ColumnCount > 1)
        {
            sb.Append(@"\cols").Append(document.Page.ColumnCount.ToString(CultureInfo.InvariantCulture));
            AppendTwipControl(sb, @"\colsx", document.Page.ColumnSpacingPt);
        }

        foreach (var block in document.Blocks)
            WriteBlock(sb, block, document, fonts, colors, listTable);

        sb.Append('}');

        // RTF is a 7-bit ASCII container; all non-ASCII has already been escaped to \uN / \'XX.
        var bytes = Encoding.ASCII.GetBytes(sb.ToString());
        stream.Write(bytes, 0, bytes.Length);
    }

    // ---- table collection -------------------------------------------------------------------------------

    private static void CollectBlock(Block block, TextDocument document, FontTable fonts, ColorTable colors)
    {
        switch (block)
        {
            case Paragraph paragraph:
                CollectParagraph(paragraph, document, fonts, colors);
                break;
            case Table table:
                foreach (var row in table.Rows)
                    foreach (var cell in row.Cells)
                    {
                        foreach (var p in cell.Paragraphs)
                            CollectParagraph(p, document, fonts, colors);
                        foreach (var nested in cell.NestedTables)
                            CollectBlock(nested, document, fonts, colors);
                    }
                break;
        }
    }

    private static void CollectParagraph(Paragraph paragraph, TextDocument document, FontTable fonts, ColorTable colors)
    {
        var effective = ParagraphDecorationExport.Resolve(document, paragraph);
        if (effective.Shading?.Foreground?.ColorHex is { } foreground) colors.Intern(foreground);
        if (effective.Shading?.Background?.ColorHex is { } background) colors.Intern(background);
        if (effective.BorderDefinition is { } border)
            foreach (var edge in border.Edges.Values)
                if (edge.IsVisible && edge.Color?.ColorHex is { } color) colors.Intern(color);
        foreach (var run in paragraph.Runs)
        {
            var f = run.Formatting;
            if (!string.IsNullOrEmpty(f.FontFamily))
                fonts.Intern(f.FontFamily);
            if (!string.IsNullOrEmpty(f.ColorHex))
                colors.Intern(f.ColorHex);
            if (!string.IsNullOrEmpty(f.HighlightColorHex))
                colors.Intern(f.HighlightColorHex);
        }
    }

    /// <summary>
    /// Interns each list paragraph's full marker identity into <paramref name="table"/>: a Bullet's
    /// <see cref="ParagraphFormatting.ListMarkerText"/> glyph, or a Number's
    /// <see cref="ParagraphFormatting.ListNumberFormat"/> counter format. MultiLevel has no per-paragraph
    /// identity to key on (see <see cref="ListMarkerTable"/>'s doc comment), so it's just flagged present.
    /// </summary>
    private static void CollectListMarkers(Block block, ListMarkerTable table)
    {
        IEnumerable<Paragraph> paragraphs = block switch
        {
            Paragraph p => [p],
            Table t => t.Rows.SelectMany(r => r.Cells).SelectMany(c => c.Paragraphs),
            _ => []
        };
        foreach (var p in paragraphs)
        {
            switch (p.Formatting.ListKind)
            {
                case ListKind.Bullet:     table.InternBullet(p.Formatting.ListMarkerText); break;
                case ListKind.Number:     table.InternNumber(p.Formatting.ListNumberFormat); break;
                case ListKind.MultiLevel: table.InternMultiLevel(); break;
            }
        }
    }

    // ---- header tables ----------------------------------------------------------------------------------

    private static void WriteFontTable(StringBuilder sb, FontTable fonts)
    {
        sb.Append(@"{\fonttbl");
        foreach (var (name, index) in fonts.Ordered())
        {
            sb.Append(@"{\f").Append(index.ToString(CultureInfo.InvariantCulture));
            sb.Append(@"\fnil ");
            AppendEscaped(sb, name);
            sb.Append(";}");
        }
        sb.Append('}');
    }

    private static void WriteColorTable(StringBuilder sb, ColorTable colors)
    {
        // Index 0 is always the implicit "auto" colour (an empty entry: ";").
        sb.Append(@"{\colortbl;");
        foreach (var (r, g, b) in colors.Ordered())
        {
            sb.Append(@"\red").Append(r.ToString(CultureInfo.InvariantCulture));
            sb.Append(@"\green").Append(g.ToString(CultureInfo.InvariantCulture));
            sb.Append(@"\blue").Append(b.ToString(CultureInfo.InvariantCulture));
            sb.Append(';');
        }
        sb.Append('}');
    }

    /// <summary>
    /// Emits <c>{\listtable … }{\listoverridetable … }</c> header groups. One <c>\list</c> per distinct
    /// list marker identity actually used (round 163, meta U1) — every Bullet glyph and every Number
    /// counter format gets its own entry, not just one hardcoded style per <see cref="ListKind"/> — each
    /// with 9 levels. Each list gets a matching <c>\listoverride</c> so paragraphs can reference it via
    /// <c>\ls{id}</c>.
    /// </summary>
    private static void WriteListTable(StringBuilder sb, ListMarkerTable listTable, MultiLevelListFormat multiLevelList)
    {
        sb.Append(@"{\listtable");

        // Emit one \list per identity that is actually used. Each defines 9 levels (\listlevel) so that
        // \ilvl 0..8 are valid references from paragraph \ls\ilvl control words.
        foreach (var (id, markerText) in listTable.BulletEntries())
            WriteListEntry(sb, id, numFmt: 23, levelText: BulletLevelText(markerText)); // 23 = bullet
        foreach (var (id, format) in listTable.NumberEntries())
            WriteListEntry(sb, id, numFmt: MapListNumberFormatToRtfLevelNfc(format), levelText: "%1.");
        if (listTable.HasMultiLevel)
            // Per-level text: use the document's own captured lvlText pattern (round-tripped from a
            // foreign DOCX/ODT via TextDocument.MultiLevelList.LevelTexts -- see DocxReader) when the
            // level has one, falling back to the fixed "%{level+1}." dotted-outline placeholder for a
            // level that never had a pattern captured (FreeW's own "Define new Multilevel list" styles).
            WriteListEntry(sb, ListIdMultiLevel, numFmt: 0, levelText: null,
                levelTextForLevel: level => MultiLevelLevelText(multiLevelList, level));

        sb.Append('}');

        // \listoverridetable: one \listoverride per list, mapping \ls{id} → the list.
        sb.Append(@"{\listoverridetable");
        foreach (var (id, _) in listTable.BulletEntries())
            WriteListOverride(sb, id);
        foreach (var (id, _) in listTable.NumberEntries())
            WriteListOverride(sb, id);
        if (listTable.HasMultiLevel)
            WriteListOverride(sb, ListIdMultiLevel);
        sb.Append('}');
    }

    /// <summary>Inverse of <see cref="RtfReader"/>'s <c>MapRtfLevelNfc</c> — the round-trip partner that
    /// lets a captured <see cref="ListNumberFormat"/> survive a save with no edits (round 163, meta U1;
    /// previously <see cref="WriteListEntry"/> hardcoded <c>numFmt: 0</c> for every Number list, silently
    /// normalizing a foreign lower-roman/letter numbered list back to decimal the moment it was saved).
    /// Every <see cref="ListNumberFormat"/> value maps onto a standard RTF <c>\levelnfc</c> code, so there
    /// is no "no representation" case here.</summary>
    private static int MapListNumberFormatToRtfLevelNfc(ListNumberFormat format) => format switch
    {
        ListNumberFormat.UpperRoman  => 1,
        ListNumberFormat.LowerRoman  => 2,
        ListNumberFormat.UpperLetter => 3,
        ListNumberFormat.LowerLetter => 4,
        _                            => 0, // Decimal
    };

    /// <summary>
    /// The <c>\leveltext</c> body for a Bullet list: the literal marker glyph carried over from another
    /// format's reader (ODT/DOCX/HTML all capture <see cref="ParagraphFormatting.ListMarkerText"/> for a
    /// bullet; RTF's own reader deliberately does not — see <see cref="RtfReader"/>'s
    /// <c>_listNumberFormatTable</c> doc comment — so a marker reaching this writer never came from RTF
    /// itself), escaped the same way run text is so any Unicode glyph survives. Falls back to FreeW's own
    /// default round bullet only when no marker was captured at all (null/empty) — the one case that
    /// genuinely has nothing to represent, as opposed to substituting the default over real data.
    /// </summary>
    private static string BulletLevelText(string? markerText)
    {
        if (string.IsNullOrEmpty(markerText))
            return @"\'b7"; // FreeW's own default: round bullet, •
        var text = new StringBuilder();
        AppendEscaped(text, markerText);
        return text.ToString();
    }

    /// <summary>
    /// The <c>\leveltext</c> body for one level of the MultiLevel list: <see
    /// cref="MultiLevelListFormat.GetLevelText"/>'s captured DOCX-style <c>%1</c>..<c>%9</c> pattern
    /// (round-tripped from a foreign document by <see cref="DocxReader"/>), escaped the same way run text
    /// is so any literal characters in the pattern survive. Falls back to FreeW's own fixed dotted-outline
    /// placeholder only when the level has no captured pattern at all -- the same "nothing to represent"
    /// case <see cref="BulletLevelText"/> falls back for.
    /// </summary>
    private static string MultiLevelLevelText(MultiLevelListFormat multiLevelList, int level)
    {
        var pattern = multiLevelList.GetLevelText(level);
        if (string.IsNullOrEmpty(pattern))
            return $"%{level + 1}.";
        var text = new StringBuilder();
        AppendEscaped(text, pattern);
        return text.ToString();
    }

    private static void WriteListEntry(
        StringBuilder sb, int listId, int numFmt, string? levelText, Func<int, string>? levelTextForLevel = null)
    {
        // \listid must be non-zero and unique per document. We use the fixed IDs 1/2/3.
        // \listhybrid tells Word to use per-level formatting rather than "legacy" mode.
        sb.Append(@"{\list\listhybrid");
        sb.Append(@"\listid").Append(listId.ToString(CultureInfo.InvariantCulture));

        for (var level = 0; level < 9; level++)
        {
            sb.Append(@"{\listlevel");
            sb.Append(@"\levelnfc").Append(numFmt.ToString(CultureInfo.InvariantCulture));
            sb.Append(@"\levelnfcn").Append(numFmt.ToString(CultureInfo.InvariantCulture));
            sb.Append(@"\leveljc0"); // left-justify list marker

            // Indent: 360 twips (0.25 in) per level for left indent, -360 twips hanging.
            var leftTwips = (level + 1) * 360;
            sb.Append(@"\li").Append(leftTwips.ToString(CultureInfo.InvariantCulture));
            sb.Append(@"\fi-360");

            // Level text: for multilevel this is per-level (levelTextForLevel), falling back to
            // "%{level+1}." so readers can render "1.1." etc. when the level has no captured pattern.
            var text = levelTextForLevel?.Invoke(level) ?? levelText ?? $"%{level + 1}.";
            sb.Append(@"{\leveltext ").Append(text).Append(";}");
            sb.Append(@"{\levelnumbers;}");
            sb.Append('}');
        }
        sb.Append('}');
    }

    private static void WriteListOverride(StringBuilder sb, int listId)
    {
        // listoverridecount 0 means no per-level overrides (just maps \ls{id} → \listid{id}).
        sb.Append(@"{\listoverride\listid").Append(listId.ToString(CultureInfo.InvariantCulture));
        sb.Append(@"\listoverridecount0");
        sb.Append(@"\ls").Append(listId.ToString(CultureInfo.InvariantCulture));
        sb.Append('}');
    }

    // ---- body -------------------------------------------------------------------------------------------

    private static void WriteBlock(StringBuilder sb, Block block, TextDocument document, FontTable fonts, ColorTable colors, ListMarkerTable listTable)
    {
        switch (block)
        {
            case Paragraph paragraph:
                WriteParagraph(sb, paragraph, document, fonts, colors, listTable);
                break;
            case Table table:
                WriteTable(sb, table, document, fonts, colors, listTable);
                break;
        }
    }

    private static void WriteParagraph(StringBuilder sb, Paragraph paragraph, TextDocument document, FontTable fonts, ColorTable colors, ListMarkerTable listTable)
    {
        sb.Append(@"\pard");
        WriteParagraphProperties(sb, ParagraphDecorationExport.Resolve(document, paragraph), listTable, colors);
        WriteRuns(sb, paragraph.Runs, fonts, colors);
        sb.Append(@"\par");
        sb.Append('\n');
    }

    private static void WriteParagraphProperties(StringBuilder sb, ParagraphFormatting f, ListMarkerTable listTable, ColorTable colors)
    {
        if (f.PageBreakBefore || f.PageBreakBeforeIsSet) sb.Append(@"\pagebb").Append(f.PageBreakBefore ? "" : "0");
        if (f.KeepWithNext || f.KeepWithNextIsSet) sb.Append(@"\keepn").Append(f.KeepWithNext ? "" : "0");
        if (f.KeepLinesTogether || f.KeepLinesTogetherIsSet) sb.Append(@"\keep").Append(f.KeepLinesTogether ? "" : "0");
        WriteParagraphDecorations(sb, f, colors);
        switch (f.Alignment)
        {
            case TextAlignment.Center: sb.Append(@"\qc"); break;
            case TextAlignment.Right: sb.Append(@"\qr"); break;
            case TextAlignment.Justify: sb.Append(@"\qj"); break;
            default: sb.Append(@"\ql"); break;
        }

        // List identity: \ls{id}\ilvl{level} map to the \listtable entries above. The listId now resolves
        // to the specific marker identity this paragraph uses (round 163, meta U1), not just a fixed
        // per-kind id, so distinct Bullet glyphs / Number counter formats in the same document each get
        // the \list entry that actually matches them.
        // Emitted before indents so the indent values the author set override the list-level defaults.
        if (f.ListKind != ListKind.None)
        {
            var listId = f.ListKind switch
            {
                ListKind.Number     => listTable.NumberId(f.ListNumberFormat),
                ListKind.MultiLevel => ListIdMultiLevel,
                _                   => listTable.BulletId(f.ListMarkerText)
            };
            var level = Math.Clamp(f.ListLevel, 0, 8);
            sb.Append(@"\ls").Append(listId.ToString(CultureInfo.InvariantCulture));
            sb.Append(@"\ilvl").Append(level.ToString(CultureInfo.InvariantCulture));
        }

        // Indents and spacing in twips (points x 20).
        AppendTwipControl(sb, @"\li", f.IndentLeftPt);
        AppendTwipControl(sb, @"\ri", f.IndentRightPt);
        AppendTwipControl(sb, @"\fi", f.FirstLineIndentPt);
        AppendTwipControl(sb, @"\sb", f.SpaceBeforePt);
        AppendTwipControl(sb, @"\sa", f.SpaceAfterPt);
    }

    private static void WriteParagraphDecorations(StringBuilder sb, ParagraphFormatting formatting, ColorTable colors)
    {
        if (formatting.Shading is { } shading)
        {
            // RTF supplies a percentage plus independent pattern foreground/background references.
            // Arbitrary OOXML hatch patterns have no mapping in this interchange subset yet.
            int? amount = shading.IsNil || shading.PatternToken is null or "clear" ? 0
                : shading.PatternToken == "solid" ? 10000 : null;
            if (shading.PatternToken is { } token && token.StartsWith("pct", StringComparison.Ordinal)
                && int.TryParse(token.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var percent))
                amount = Math.Clamp(percent, 0, 100) * 100;
            if (amount is { } mapped)
            {
                sb.Append(@"\shading").Append(mapped.ToString(CultureInfo.InvariantCulture));
                sb.Append(@"\cfpat").Append(ColorIndex(shading.IsNil ? null : shading.Foreground).ToString(CultureInfo.InvariantCulture));
                sb.Append(@"\cbpat").Append(ColorIndex(shading.IsNil ? null : shading.Background).ToString(CultureInfo.InvariantCulture));
            }
        }
        if (formatting.BorderDefinition is not { } border) return;
        Edge("brdrt", border.Edges.Top); Edge("brdrl", border.Edges.Left);
        Edge("brdrb", border.Edges.Bottom); Edge("brdrr", border.Edges.Right);
        Edge("brdrbtw", border.Edges.Between); Edge("brdrbar", border.Edges.Bar);

        int ColorIndex(WordParagraphColor? color) => color?.ColorHex is { } hex ? colors.IndexOf(hex) : 0;
        void Edge(string name, ParagraphBorderStroke? edge)
        {
            if (edge is null) return;
            var style = edge.StyleToken switch
            {
                "nil" or "none" => "brdrnone", "single" => "brdrs", "double" => "brdrdb",
                "dotted" => "brdrdot", "dashed" => "brdrdash", "thick" => "brdrth", "wave" => "brdrwavy",
                _ => null,
            };
            if (style is null) return; // richer native edge styles remain a separate fidelity requirement
            sb.Append('\\').Append(name).Append('\\').Append(style);
            if (!edge.IsVisible) return;
            if (edge.WidthPt is { } width && double.IsFinite(width))
                sb.Append(@"\brdrw").Append(((int)Math.Round(Math.Clamp(width * 20, 0, 75))).ToString(CultureInfo.InvariantCulture));
            if (edge.SpacePt is { } space && double.IsFinite(space)) AppendTwipControl(sb, @"\brsp", space);
            if (edge.Color is not null) sb.Append(@"\brdrcf").Append(ColorIndex(edge.Color));
        }
    }

    private static void WriteRuns(StringBuilder sb, IReadOnlyList<Run> runs, FontTable fonts, ColorTable colors)
    {
        foreach (var run in runs)
        {
            if (run.IsPageBreak)
            {
                sb.Append(@"\page ");
                continue;
            }
            if (run.IsColumnBreak)
            {
                sb.Append(@"\column ");
                continue;
            }
            if (run.Text.Length == 0)
                continue;

            sb.Append('{');
            var beforeProps = sb.Length;
            WriteRunProperties(sb, run.Formatting, fonts, colors);
            // A trailing space ends the last control word so the text is not glued onto it — but ONLY when a
            // run-property control word was actually emitted; otherwise the space would be literal leading text.
            if (sb.Length > beforeProps)
                sb.Append(' ');
            AppendEscaped(sb, run.Text);
            sb.Append('}');
        }
    }

    private static void WriteRunProperties(StringBuilder sb, RunFormatting f, FontTable fonts, ColorTable colors)
    {
        if (!string.IsNullOrEmpty(f.FontFamily))
            sb.Append(@"\f").Append(fonts.IndexOf(f.FontFamily).ToString(CultureInfo.InvariantCulture));
        if (f.FontSizePt.HasValue)
            // Half-points: \fsN where N = pt x 2.
            sb.Append(@"\fs").Append(((int)Math.Round(f.FontSizePt.Value * 2)).ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(f.ColorHex))
            sb.Append(@"\cf").Append(colors.IndexOf(f.ColorHex).ToString(CultureInfo.InvariantCulture));
        if (f.Bold)
            sb.Append(@"\b");
        if (f.Italic)
            sb.Append(@"\i");
        if (f.Underline)
            sb.Append(@"\ul");
        if (f.Strikethrough)
            sb.Append(@"\strike");
        switch (f.VerticalAlign)
        {
            case VerticalAlign.Superscript: sb.Append(@"\super"); break;
            case VerticalAlign.Subscript: sb.Append(@"\sub"); break;
        }
        // CC2: highlight / caps / rtl — previously omitted, causing data-loss on RTF round-trip.
        if (!string.IsNullOrEmpty(f.HighlightColorHex))
        {
            var idx = colors.IndexOf(f.HighlightColorHex);
            if (idx > 0) // 0 = auto (unset); only emit when the colour is actually in the table
                sb.Append(@"\highlight").Append(idx.ToString(CultureInfo.InvariantCulture));
        }
        if (f.AllCaps)
            sb.Append(@"\caps");
        if (f.SmallCaps)
            sb.Append(@"\scaps");
        if (f.Rtl)
            sb.Append(@"\rtlch");
    }

    // ---- tables ----------------------------------------------------------------------------------------

    private static void WriteTable(StringBuilder sb, Table table, TextDocument document, FontTable fonts, ColorTable colors, ListMarkerTable listTable)
    {
        foreach (var row in table.Rows)
            WriteTableRow(sb, table, row, document, fonts, colors, listTable);
    }

    private static void WriteTableRow(StringBuilder sb, Table table, TableRow row, TextDocument document, FontTable fonts, ColorTable colors, ListMarkerTable listTable)
    {
        // Compute cumulative cell boundaries (\cellxN) in twips. Use the explicit grid when present,
        // otherwise fall back to a uniform division of a default 6-inch (8640 twip) text width.
        var boundaries = ComputeCellBoundaries(table, row);

        sb.Append(@"\trowd");
        for (var i = 0; i < row.Cells.Count; i++)
        {
            sb.Append(@"\cellx").Append(boundaries[i].ToString(CultureInfo.InvariantCulture));
        }

        for (var i = 0; i < row.Cells.Count; i++)
        {
            var cell = row.Cells[i];
            WriteCellContent(sb, cell, document, fonts, colors, listTable);
            sb.Append(@"\cell");
        }

        sb.Append(@"\row");
        sb.Append('\n');
    }

    private static int[] ComputeCellBoundaries(Table table, TableRow row)
    {
        var count = row.Cells.Count;
        var boundaries = new int[count];

        // Prefer explicit per-cell widths, then the table grid, then a uniform fallback.
        const int defaultRowWidthTwips = 8640; // 6 inches
        var cumulative = 0;
        for (var i = 0; i < count; i++)
        {
            double widthPt;
            if (row.Cells[i].WidthPt is { } w && w > 0)
                widthPt = w;
            else if (i < table.ColumnWidthsPt.Count && table.ColumnWidthsPt[i] > 0)
                widthPt = table.ColumnWidthsPt[i];
            else
                widthPt = defaultRowWidthTwips / 20.0 / count;

            cumulative += (int)Math.Round(widthPt * 20);
            boundaries[i] = cumulative;
        }
        return boundaries;
    }

    private static void WriteCellContent(StringBuilder sb, TableCell cell, TextDocument document, FontTable fonts, ColorTable colors, ListMarkerTable listTable)
    {
        for (var i = 0; i < cell.Paragraphs.Count; i++)
        {
            var paragraph = cell.Paragraphs[i];

            sb.Append(@"\pard\intbl");
            WriteParagraphProperties(sb, ParagraphDecorationExport.Resolve(document, paragraph), listTable, colors);
            sb.Append(' ');
            WriteRuns(sb, paragraph.Runs, fonts, colors);
            // Paragraphs inside a cell are separated by \par; the final one is terminated by \cell.
            if (i < cell.Paragraphs.Count - 1)
                sb.Append(@"\par");
        }

        // A table nested inside this cell cannot be interleaved into the cell's own \trowd..\row group (RTF
        // row/cell groups aren't reentrant), so it is written INLINE as part of this cell's own content,
        // right before the \cell that closes it -- wrapped in its own brace-delimited {\nestedtbl ...} group.
        // The braces give RtfReader (see BeginNestedTable/EndNestedTableGroup) an unambiguous, self-delimiting
        // boundary for "this \trowd..\row table belongs INSIDE this cell", which a bare sibling \trowd..\row
        // sequence right after the outer \row cannot express -- RTF has no positional nesting for tables, so
        // any reader (including our own) would read a bare sibling sequence as more rows of the outer table.
        // WriteTable recurses, so tables nested to any depth are all still reached and none are dropped.
        foreach (var nestedTable in cell.NestedTables)
        {
            sb.Append(@"{\nestedtbl ");
            WriteTable(sb, nestedTable, document, fonts, colors, listTable);
            sb.Append('}');
        }
    }

    // ---- escaping --------------------------------------------------------------------------------------

    /// <summary>
    /// Appends <paramref name="text"/> to <paramref name="sb"/> with RTF escaping: the special characters
    /// <c>\ { }</c> are backslash-escaped, ASCII is emitted verbatim, and any non-ASCII character is emitted
    /// as <c>\uN</c> (signed 16-bit) followed by a single <c>?</c> ASCII fallback byte (matching <c>\uc1</c>).
    /// Surrogate pairs are emitted as two <c>\uN</c> escapes so astral characters survive.
    /// </summary>
    private static void AppendEscaped(StringBuilder sb, string text)
    {
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '\\': sb.Append(@"\\"); break;
                case '{': sb.Append(@"\{"); break;
                case '}': sb.Append(@"\}"); break;
                case '\t': sb.Append(@"\tab "); break;
                case '\n': sb.Append(@"\line "); break;
                case '\r': break; // normalise CRLF -> single \line via the \n case
                default:
                    if (ch < 0x80)
                    {
                        sb.Append(ch);
                    }
                    else
                    {
                        // \uN takes a SIGNED 16-bit code unit; values > 32767 are written as negative.
                        int code = ch;
                        if (code > 32767)
                            code -= 65536;
                        sb.Append(@"\u").Append(code.ToString(CultureInfo.InvariantCulture)).Append('?');
                    }
                    break;
            }
        }
    }

    private static void AppendTwipControl(StringBuilder sb, string control, double valuePt)
    {
        if (valuePt == 0)
            return;
        sb.Append(control).Append(((int)Math.Round(valuePt * 20)).ToString(CultureInfo.InvariantCulture));
    }

    // ---- header table helpers --------------------------------------------------------------------------

    /// <summary>Interns font-family names and assigns deterministic, sorted <c>\fN</c> indexes.</summary>
    private sealed class FontTable
    {
        private readonly SortedSet<string> _names = new(StringComparer.Ordinal);
        private Dictionary<string, int>? _indexes;

        public void Intern(string name) => _names.Add(name);

        public IEnumerable<(string Name, int Index)> Ordered()
        {
            Build();
            foreach (var kvp in _indexes!.OrderBy(p => p.Value))
                yield return (kvp.Key, kvp.Value);
        }

        public int IndexOf(string name)
        {
            Build();
            return _indexes!.TryGetValue(name, out var idx) ? idx : 0;
        }

        private void Build()
        {
            if (_indexes is not null)
                return;
            _indexes = new Dictionary<string, int>(StringComparer.Ordinal);
            var i = 0;
            foreach (var name in _names)
                _indexes[name] = i++;
            // Guarantee \f0 exists even when no run named a font (deff0 references it).
            if (_indexes.Count == 0)
                _indexes["Calibri"] = 0;
        }
    }

    /// <summary>Interns RRGGBB colours and assigns deterministic, sorted <c>\cfN</c> indexes (index 0 = auto).</summary>
    private sealed class ColorTable
    {
        private readonly SortedSet<(byte R, byte G, byte B)> _colors = new();
        private Dictionary<(byte, byte, byte), int>? _indexes;

        public void Intern(string hex)
        {
            if (TryParse(hex, out var rgb))
                _colors.Add(rgb);
        }

        public IEnumerable<(byte R, byte G, byte B)> Ordered()
        {
            Build();
            // Entries are written after the auto entry (index 0), in sorted order = index 1..N.
            return _colors;
        }

        public int IndexOf(string hex)
        {
            Build();
            return TryParse(hex, out var rgb) && _indexes!.TryGetValue(rgb, out var idx) ? idx : 0;
        }

        private void Build()
        {
            if (_indexes is not null)
                return;
            _indexes = new Dictionary<(byte, byte, byte), int>();
            var i = 1; // index 0 is the implicit auto colour
            foreach (var c in _colors)
                _indexes[c] = i++;
        }

        private static bool TryParse(string hex, out (byte R, byte G, byte B) rgb)
        {
            rgb = default;
            if (string.IsNullOrEmpty(hex))
                return false;
            var s = hex.TrimStart('#');
            if (s.Length != 6)
                return false;
            if (byte.TryParse(s.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
                && byte.TryParse(s.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
                && byte.TryParse(s.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                rgb = (r, g, b);
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Interns and assigns deterministic <c>\listid</c>s for every distinct Bullet marker glyph / Number
    /// counter format used in the document (round 163, meta U1). Mirrors
    /// <c>OdtFileAdapter.OdtStyleWriter.ListStyleName</c> (round 163, meta F2): the cache key is the full
    /// marker identity, not just the <see cref="ListKind"/>, so a save-and-reload of an untouched foreign
    /// document reproduces the exact <c>\levelnfc</c>/glyph it read instead of collapsing every list of a
    /// kind onto FreeW's own hardcoded default.
    /// <para>
    /// MultiLevel is deliberately NOT keyed here: no reader (RtfReader included) ever populates
    /// <see cref="ParagraphFormatting.ListNumberFormat"/> or <see cref="ParagraphFormatting.ListMarkerText"/>
    /// for a MultiLevel paragraph, so its identity never varies. It keeps <see cref="ListIdMultiLevel"/>,
    /// a fixed id <see cref="RtfReader"/> also relies on to detect MultiLevel on our own round trip.
    /// </para>
    /// </summary>
    private sealed class ListMarkerTable
    {
        // Bullet identity = the marker glyph; "" (StringComparer.Ordinal-sorted first) stands in for "no
        // marker captured" (ListMarkerText null), i.e. FreeW's own default bullet.
        private readonly SortedSet<string> _bulletKeys = new(StringComparer.Ordinal);
        // Number identity = the counter format.
        private readonly SortedSet<ListNumberFormat> _numberKeys = new();
        private bool _hasMultiLevel;

        private Dictionary<string, int>? _bulletIds;
        private Dictionary<ListNumberFormat, int>? _numberIds;

        public void InternBullet(string? markerText) => _bulletKeys.Add(markerText ?? "");
        public void InternNumber(ListNumberFormat format) => _numberKeys.Add(format);
        public void InternMultiLevel() => _hasMultiLevel = true;

        public bool HasBullet => _bulletKeys.Count > 0;
        public bool HasNumber => _numberKeys.Count > 0;
        public bool HasMultiLevel => _hasMultiLevel;

        public int BulletId(string? markerText)
        {
            Build();
            return _bulletIds!.TryGetValue(markerText ?? "", out var id) ? id : DynamicListIdBase;
        }

        public int NumberId(ListNumberFormat format)
        {
            Build();
            return _numberIds!.TryGetValue(format, out var id) ? id : DynamicListIdBase;
        }

        public IEnumerable<(int Id, string? MarkerText)> BulletEntries()
        {
            Build();
            foreach (var key in _bulletKeys)
                yield return (_bulletIds![key], key.Length == 0 ? null : key);
        }

        public IEnumerable<(int Id, ListNumberFormat Format)> NumberEntries()
        {
            Build();
            foreach (var format in _numberKeys)
                yield return (_numberIds![format], format);
        }

        private void Build()
        {
            if (_bulletIds is not null)
                return;
            _bulletIds = new Dictionary<string, int>(StringComparer.Ordinal);
            _numberIds = new Dictionary<ListNumberFormat, int>();
            var id = DynamicListIdBase;
            foreach (var key in _bulletKeys)
                _bulletIds[key] = id++;
            foreach (var format in _numberKeys)
                _numberIds[format] = id++;
        }
    }
}
