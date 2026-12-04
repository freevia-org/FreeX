using System.Globalization;

namespace FreeW.Core.Model;

/// <summary>
/// Pure, WPF-free generation of a document Table of Contents from its heading outline (see
/// <see cref="DocumentOutline"/>). Lives in the model project so it is unit-testable without any UI.
/// <para>
/// <see cref="Build"/> produces ordinary styled <see cref="Paragraph"/>s — a "Contents" heading
/// followed by one entry per <see cref="OutlineEntry"/>, each carrying the heading's text, a tab,
/// a generated page reference, and a left indent proportional to its outline level. The paragraphs use dedicated TOC style ids
/// (<see cref="HeadingStyleId"/> and <c>TOC1</c>/<c>TOC2</c>/…) so they:
/// </para>
/// <list type="bullet">
/// <item>render with distinct TOC formatting once <see cref="EnsureStyles"/> has registered them;</item>
/// <item>round-trip through docx as normal styled paragraphs, while imported native fields retain
/// semantic ownership independently;</item>
/// <item>act as a marker so a "refresh" can locate and replace a previously inserted TOC region
/// via <see cref="IsTocParagraph"/>.</item>
/// </list>
/// </summary>
public static class TableOfContents
{
    /// <summary>
    /// Native Word field instruction declaring explicit Title/Heading style mappings. Built-in
    /// levels deeper than 3 are deliberately mapped to TOC level 3. Authored custom outline
    /// selection is retained by Build; aligning its native refresh scope is a separate open issue.
    /// </summary>
    public const string NativeFieldInstruction =
        " TOC \\h \\z \\t \"Title,1,Heading 1,1,Heading 2,2,Heading 3,3,Heading 4,3,Heading 5,3,Heading 6,3,Heading 7,3,Heading 8,3,Heading 9,3\" ";

    /// <summary>Style id of the TOC's "Contents" heading paragraph.</summary>
    public const string HeadingStyleId = "TOCHeading";

    /// <summary>Display text of the TOC's heading paragraph.</summary>
    public const string HeadingText = "Contents";

    /// <summary>Prefix of a per-entry TOC style id; the outline level is appended (e.g. <c>TOC2</c>).</summary>
    public const string EntryStylePrefix = "TOC";

    /// <summary>
    /// Default right-tab position for generated entries: Word's writable default letter-page width
    /// (8.5in page with 1in left/right margins).
    /// </summary>
    public const double DefaultEntryRightTabStopPt = 468;

    /// <summary>Left indent applied per outline level (points). Level 0 has no indent.</summary>
    public const double IndentPerLevelPt = 18;

    /// <summary>
    /// Highest TOC level explicitly mapped from built-in Heading styles. Existing authored custom
    /// outline entries retain their current cached formatting pending native-scope alignment.
    /// </summary>
    public const int MaxStyledLevel = 3;

    /// <summary>
    /// Builds the Table of Contents paragraphs for <paramref name="document"/>: a "Contents" heading
    /// (<see cref="HeadingStyleId"/>) followed by explicitly mapped style sources and retained authored
    /// outline sources in document order. Each entry's runs are the source text, a tab, and an explicit-
    /// break-based page reference; its <see cref="ParagraphFormatting.IndentLeftPt"/> is the selected
    /// TOC level times <see cref="IndentPerLevelPt"/>
    /// and it carries a right-aligned dotted leader tab stop at the writable width of the section the TOC is
    /// being inserted into (see <paramref name="insertionBlockIndex"/>) — not necessarily the document's
    /// final section, since <see cref="TextDocument.Page"/> only describes that last section and a TOC is
    /// normally inserted as front matter in the first one. Its style id is <c>TOC{level}</c> (clamped to
    /// <see cref="MaxStyledLevel"/>). A document with no headings yields just the heading paragraph.
    /// Deterministic and side-effect free — it never mutates <paramref name="document"/>.
    /// </summary>
    /// <param name="document">The document to build the TOC for.</param>
    /// <param name="pageTextOf">Optional per-heading page-text override; see <see cref="BuildPageReferences"/>.</param>
    /// <param name="insertionBlockIndex">
    /// The block index the generated TOC paragraphs are about to be inserted before, used to resolve which
    /// section's <see cref="PageSettings"/> sizes the entries' right tab stop (via
    /// <see cref="PageSettingsSectionResolver"/>). A negative value (the default) preserves the historical
    /// behavior of always using the final section's page settings, for callers that do not yet know (or
    /// care about) the insertion point.
    /// </param>
    public static IReadOnlyList<Paragraph> Build(
        TextDocument document,
        Func<int, string?>? pageTextOf = null,
        int insertionBlockIndex = -1)
    {
        ArgumentNullException.ThrowIfNull(document);

        var paragraphs = new List<Paragraph>
        {
            new(HeadingText) { StyleId = HeadingStyleId }
        };

        var outline = SelectGeneratedSources(document);
        var pageReferences = BuildPageReferences(document, outline);
        var tocSectionIndex = PageSettingsSectionResolver.ResolveSectionIndex(document, insertionBlockIndex);
        var entryRightTabStopPt = EntryRightTabStopPt(PageSettingsSectionResolver.Resolve(document, tocSectionIndex));

        foreach (var entry in outline)
        {
            var pageText = pageTextOf?.Invoke(entry.BlockIndex);
            if (string.IsNullOrEmpty(pageText))
                pageText = pageReferences[entry.BlockIndex].ToString(CultureInfo.InvariantCulture);

            paragraphs.Add(CreateEntryParagraph(entry, pageText, entryRightTabStopPt));
        }

        if (paragraphs.Count > 1)
        {
            var field = new ComplexField(NativeFieldInstructionFor(document));
            for (var index = 1; index < paragraphs.Count; index++)
                paragraphs[index].SpanningFieldOwner = field;
            paragraphs[1].SpanningFieldStart = field;
            paragraphs[^1].EndsSpanningField = true;
        }

        return paragraphs;
    }

    /// <summary>
    /// True when the currently generated TOC region has the same paragraph styles and visible text as
    /// <paramref name="paragraphs"/>. Hosts use this after relayout to detect page-reference convergence.
    /// </summary>
    public static bool MatchesGeneratedRegionAt(
        TextDocument document,
        int startIndex,
        IReadOnlyList<Paragraph> paragraphs)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paragraphs);

        var existing = document.Blocks
            .Skip(Math.Clamp(startIndex, 0, document.Blocks.Count))
            .Take(paragraphs.Count)
            .OfType<Paragraph>()
            .ToArray();
        return existing.Length == paragraphs.Count
            && existing.All(IsTocParagraph)
            && existing.Zip(paragraphs).All(pair =>
                string.Equals(pair.First.StyleId, pair.Second.StyleId, StringComparison.Ordinal)
                && string.Equals(pair.First.PlainText, pair.Second.PlainText, StringComparison.Ordinal));
    }

    private static Paragraph CreateEntryParagraph(
        OutlineEntry entry,
        string pageText,
        double entryRightTabStopPt)
    {
        var styledLevel = Math.Clamp(entry.Level, 1, MaxStyledLevel);
        var paragraph = new Paragraph
        {
            StyleId = EntryStyleId(styledLevel),
            Formatting = ParagraphFormatting.Default with
            {
                IndentLeftPt = entry.Level * IndentPerLevelPt,
                TabStops =
                [
                    new TabStop(
                        Math.Max(0, entryRightTabStopPt),
                        TabStopAlignment.Right,
                        TabLeader.Dots)
                ]
            }
        };
        paragraph.Runs.Add(new Run(entry.Text));
        paragraph.Runs.Add(new Run("\t"));
        paragraph.Runs.Add(new Run(pageText));
        return paragraph;
    }

    private static Dictionary<int, int> BuildPageReferences(
        TextDocument document,
        IReadOnlyList<OutlineEntry> outline)
    {
        var headingBlockIndexes = outline.Select(entry => entry.BlockIndex).ToHashSet();
        var pageReferences = new Dictionary<int, int>();
        var pageNumber = 1;

        for (var i = 0; i < document.Blocks.Count; i++)
        {
            if (document.Blocks[i] is not Paragraph paragraph)
            {
                // A non-paragraph block (a Table) can itself be a heading's OutlineEntry.BlockIndex when
                // the heading is styled inside one of its cells (see DocumentOutline.OfIncludingTableCells)
                // — anchor it to the page reached so far, since page breaks inside the table's own cells
                // aren't tracked by this block-level walk (matching CrossReferences.ExplicitPageNumberAtBlock's
                // same table-blind approximation).
                if (headingBlockIndexes.Contains(i))
                    pageReferences[i] = pageNumber;
                continue;
            }

            if (paragraph.Formatting.PageBreakBefore)
                pageNumber++;

            if (headingBlockIndexes.Contains(i))
                pageReferences[i] = pageNumber;

            foreach (var run in paragraph.Runs)
                if (run.IsPageBreak)
                    pageNumber++;

            if (paragraph.SectionBreak is { } sectionBreak)
                pageNumber = AdvanceForSectionBreak(pageNumber, sectionBreak.BreakKind);
        }

        return pageReferences;
    }

    private static int AdvanceForSectionBreak(int pageNumber, SectionBreakKind breakKind) => breakKind switch
    {
        SectionBreakKind.NextPage => pageNumber + 1,
        SectionBreakKind.EvenPage => pageNumber % 2 == 0 ? pageNumber + 2 : pageNumber + 1,
        SectionBreakKind.OddPage => pageNumber % 2 == 0 ? pageNumber + 1 : pageNumber + 2,
        _ => pageNumber
    };

    private static double EntryRightTabStopPt(PageSettings page) =>
        Math.Max(0, page.WidthPt - page.MarginLeftPt - page.MarginRightPt);

    /// <summary>The per-entry TOC style id for an outline <paramref name="level"/> (e.g. 2 → <c>TOC2</c>).</summary>
    public static string EntryStyleId(int level) =>
        EntryStylePrefix + level.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// True when <paramref name="styleId"/> is one of the TOC styles produced by <see cref="Build"/>
    /// (the heading style or a <c>TOCn</c> entry style). Used to recognise a previously inserted TOC
    /// region so a refresh can remove it.
    /// </summary>
    public static bool IsTocStyleId(string? styleId)
    {
        if (string.IsNullOrEmpty(styleId))
            return false;
        if (string.Equals(styleId, HeadingStyleId, StringComparison.Ordinal))
            return true;
        return styleId.StartsWith(EntryStylePrefix, StringComparison.Ordinal)
            && int.TryParse(
                styleId.AsSpan(EntryStylePrefix.Length),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var level)
            && level >= 0;
    }

    /// <summary>
    /// True when <paramref name="block"/> is a paragraph carrying a TOC style or owned by a native
    /// multi-paragraph <c>TOC</c> field.
    /// </summary>
    public static bool IsTocParagraph(Block block)
    {
        if (block is not Paragraph paragraph)
            return false;

        return HasNativeTableOfContentsField(paragraph, out var hasAnyTocField)
            || (!hasAnyTocField && IsTocStyleId(paragraph.StyleId));
    }

    private static bool HasNativeTableOfContentsField(Paragraph paragraph, out bool hasAnyTocField)
    {
        var sawTocField = false;
        if (IsMatchingTocField(paragraph.SpanningFieldOwner, ref sawTocField))
        {
            hasAnyTocField = sawTocField;
            return true;
        }
        foreach (var run in paragraph.Runs)
        {
            if (IsMatchingTocField(run.ComplexField, ref sawTocField))
            {
                hasAnyTocField = sawTocField;
                return true;
            }
        }
        hasAnyTocField = sawTocField;
        return false;
    }

    private static bool IsMatchingTocField(ComplexField? field, ref bool sawTocField)
    {
        if (field is not { Keyword: "TOC" })
            return false;
        sawTocField = true;
        return IsNativeTableOfContentsField(field);
    }

    private static bool IsNativeTableOfContentsField(ComplexField? field) =>
        field is { Keyword: "TOC" }
        && !ComplexFieldEngine.HasSwitch(field.Instruction, 'c')
        && !ComplexFieldEngine.HasSwitch(field.Instruction, 'a');

    /// <summary>
    /// Builds the native field instruction using the document's actual source-style names. Imported
    /// documents can rename a built-in Heading style while retaining its style id, and Word's
    /// <c>\t</c> switch resolves display names rather than ids.
    /// </summary>
    public static string NativeFieldInstructionFor(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var mappings = DeclaredStyleMappings(document);
        var pairs = mappings.SelectMany(pair => new[] { pair.Key, pair.Value.ToString(CultureInfo.InvariantCulture) });
        return $" TOC \\h \\z \\t \"{string.Join(',', pairs)}\" ";
    }

    // This is the generated TOC's declared policy, not the document's navigation outline and not a
    // parser for arbitrary imported field instructions. A mapped style wins once, then an unmapped
    // paragraph keeps its existing authored-outline selection. That retained custom selection is not
    // yet fully represented by the native field switches; do not claim native refresh parity here.
    // Both paths use the same single body walk, so a mapped heading is never emitted twice.
    private static IReadOnlyList<OutlineEntry> SelectGeneratedSources(TextDocument document)
    {
        var mappings = DeclaredStyleMappings(document);
        var entries = new List<OutlineEntry>();
        foreach (var location in DocumentBodyParagraphs.Enumerate(document))
        {
            var paragraph = location.Paragraph;
            var styleId = string.IsNullOrWhiteSpace(paragraph.StyleId)
                ? DocumentStyle.FindDefaultParagraphStyleId(document) : paragraph.StyleId;
            var styleName = SourceStyleName(document, styleId);
            int level;
            if (styleName is null || !mappings.TryGetValue(styleName, out level))
                if (!ParagraphOutlineResolver.TryGetLevel(paragraph, document, out level)) continue;
            entries.Add(new OutlineEntry(location.BlockIndex, level, paragraph.PlainText,
                styleId ?? string.Empty, location.TableParagraph));
        }
        return entries;
    }

    private static Dictionary<string, int> DeclaredStyleMappings(TextDocument document)
    {
        var mappings = new Dictionary<string, int>(StringComparer.Ordinal);
        Add("Title", "Title", 1);
        for (var level = 1; level <= DocumentOutline.MaxOutlineLevel; level++)
            Add($"Heading{level}", $"Heading {level}", Math.Min(level, MaxStyledLevel));
        return mappings;

        void Add(string id, string fallbackName, int level)
        {
            var name = document.Styles.TryGetValue(id, out var style) && !string.IsNullOrWhiteSpace(style.Name)
                ? style.Name : fallbackName;
            if (mappings.TryGetValue(name, out var previous) && previous != level)
                throw new InvalidOperationException("Generated TOC style names must not map to conflicting levels.");
            mappings[name] = level;
        }
    }

    private static string? SourceStyleName(TextDocument document, string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (document.Styles.TryGetValue(id, out var style) && !string.IsNullOrWhiteSpace(style.Name))
            return style.Name;
        if (id == "Title") return "Title";
        return ExactSourceHeadingLevel(id) is { } level ? $"Heading {level}" : id;
    }

    private static int? ExactSourceHeadingLevel(string id)
    {
        for (var level = 1; level <= DocumentOutline.MaxOutlineLevel; level++)
            if (string.Equals(id, $"Heading{level}", StringComparison.Ordinal)) return level;
        return null;
    }

    /// <summary>
    /// Registers the TOC styles (<see cref="HeadingStyleId"/> and <c>TOC1</c>..<c>TOC{MaxStyledLevel}</c>)
    /// in <paramref name="document"/>'s style catalog if they are not already present, so the inserted
    /// TOC paragraphs resolve their formatting. Idempotent — existing styles are left untouched.
    /// </summary>
    public static void EnsureStyles(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        foreach (var entry in SelectGeneratedSources(document))
        {
            if (document.Styles.ContainsKey(entry.StyleId)
                || BuiltInStyles.EnsureSeeded(document, entry.StyleId) is not null)
            {
                continue;
            }

            // The entry level is the mapped TOC output level, not the source heading's outline.
            // Source Heading6 still needs native outline5 even when its TOC entry is mapped to3.
            if (ExactSourceHeadingLevel(entry.StyleId) is { } sourceLevel)
            {
                document.Styles[entry.StyleId] = new DocumentStyle
                {
                    Id = entry.StyleId,
                    Name = $"Heading {sourceLevel}",
                    BasedOnStyleId = "Normal",
                    NextStyleId = "Normal",
                    OutlineLevel = sourceLevel - 1
                };
            }
        }

        document.Styles.TryAdd(HeadingStyleId, new DocumentStyle
        {
            Id = HeadingStyleId,
            Name = "TOC Heading",
            BasedOnStyleId = "Normal",
            Run = new RunFormatting { Bold = true, FontSizePt = 16, ColorHex = "#2F5496" },
            Paragraph = new ParagraphFormatting { SpaceBeforePt = 12, SpaceAfterPt = 6 }
        });

        for (var level = 1; level <= MaxStyledLevel; level++)
        {
            var id = EntryStyleId(level);
            document.Styles.TryAdd(id, new DocumentStyle
            {
                Id = id,
                Name = "TOC " + level.ToString(CultureInfo.InvariantCulture),
                BasedOnStyleId = "Normal",
                Paragraph = new ParagraphFormatting
                {
                    SpaceAfterPt = 2,
                    IndentLeftPt = level * IndentPerLevelPt
                }
            });
        }
    }
}
