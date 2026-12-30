namespace FreeW.Core.Model;

/// <summary>Inclusive zero-based physical pages occupied by a body block. Negative values mean unknown.</summary>
public readonly record struct StyleReferencePageSpan(int FirstPage, int LastPage);

/// <summary>Resolves a header/footer STYLEREF against the physical page, without changing its cached run.</summary>
public static class StyleReferencePageResolver
{
    /// <param name="blockPageIndices">Zero-based physical start page of each body block; -1 means unknown.</param>
    public static string Resolve(
        TextDocument document, ComplexField field, int physicalPageIndex,
        IReadOnlyList<int> blockPageIndices, string cached)
    {
        ArgumentNullException.ThrowIfNull(blockPageIndices);
        return Resolve(document, field, physicalPageIndex,
            blockPageIndices.Select(page => new StyleReferencePageSpan(page, page)).ToArray(), cached);
    }

    /// <summary>Resolves against inclusive block spans, including paragraphs continued onto the current page.</summary>
    public static string Resolve(
        TextDocument document, ComplexField field, int physicalPageIndex,
        IReadOnlyList<StyleReferencePageSpan> blockPageSpans, string cached)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(blockPageSpans);
        if (field.Keyword != "STYLEREF" || field.IsLocked || physicalPageIndex < 0
            || blockPageSpans.Count != document.Blocks.Count)
            return cached;

        var argument = ComplexFieldEngine.Argument(field.Instruction);
        if (argument.Length == 0 || ComplexFieldEngine.HasSwitch(field.Instruction, 'p'))
            return cached;
        var headingStyleId = argument.Length == 1 && argument[0] is >= '1' and <= '9'
            ? "Heading" + argument
            : null;
        var lastOnPage = ComplexFieldEngine.HasSwitch(field.Instruction, 'l');
        if (CharacterStyleReferences.StyleId(document, argument) is { } characterStyle)
        {
            string? firstOnPage = null, lastOnPageText = null, previous = null, next = null;
            foreach (var location in DocumentBodyParagraphs.Enumerate(document))
            {
                foreach (var characterMatch in CharacterStyleReferences.Matches(location.Paragraph, characterStyle))
                {
                    var span = blockPageSpans[location.BlockIndex];
                    // A block spanning pages does not identify which page owns a character range.
                    if (span.FirstPage < 0 || span.LastPage < span.FirstPage
                        || (span.FirstPage != span.LastPage && span.FirstPage <= physicalPageIndex
                            && physicalPageIndex <= span.LastPage))
                        return cached;
                    if (span.FirstPage == physicalPageIndex)
                    {
                        firstOnPage ??= characterMatch.Text;
                        lastOnPageText = characterMatch.Text;
                    }
                    else if (span.LastPage < physicalPageIndex)
                        previous = characterMatch.Text;
                    else
                        next ??= characterMatch.Text;
                }
            }
            return (lastOnPage ? lastOnPageText : firstOnPage) ?? previous ?? next ?? cached;
        }
        var wantsNumber = ComplexFieldEngine.HasSwitch(field.Instruction, 'n')
            || ComplexFieldEngine.HasSwitch(field.Instruction, 'w');
        DocumentBodyParagraphLocation? onPage = null;
        DocumentBodyParagraphLocation? preceding = null;
        DocumentBodyParagraphLocation? following = null;
        foreach (var location in DocumentBodyParagraphs.Enumerate(document))
        {
            if (!ComplexFieldEngine.StyleRefMatches(document, location.Paragraph, argument, headingStyleId))
                continue;
            var span = blockPageSpans[location.BlockIndex];
            // An unassigned matching block could change the result. Keep the authored cache until layout is known.
            if (span.FirstPage < 0 || span.LastPage < span.FirstPage)
                return cached;
            if (span.FirstPage <= physicalPageIndex && physicalPageIndex <= span.LastPage)
            {
                if (onPage is null || lastOnPage)
                    onPage = location;
            }
            else if (span.LastPage < physicalPageIndex)
                preceding = location;
            else
                following ??= location;
        }

        var match = onPage ?? preceding ?? following;
        return match is { } found
            ? ComplexFieldEngine.StyleRefResult(document, found.Paragraph, found.BlockIndex, wantsNumber, cached)
            : cached;
    }
}
