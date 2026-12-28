namespace FreeW.Core.Model;

/// <summary>Resolves a header/footer STYLEREF against the physical page, without changing its cached run.</summary>
public static class StyleReferencePageResolver
{
    /// <param name="blockPageIndices">Zero-based physical start page of each body block; -1 means unknown.</param>
    public static string Resolve(
        TextDocument document, ComplexField field, int physicalPageIndex,
        IReadOnlyList<int> blockPageIndices, string cached)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(blockPageIndices);
        if (field.Keyword != "STYLEREF" || field.IsLocked || physicalPageIndex < 0
            || blockPageIndices.Count != document.Blocks.Count)
            return cached;

        var argument = ComplexFieldEngine.Argument(field.Instruction);
        if (argument.Length == 0 || ComplexFieldEngine.HasSwitch(field.Instruction, 'p'))
            return cached;
        var headingStyleId = argument.Length == 1 && argument[0] is >= '1' and <= '9'
            ? "Heading" + argument
            : null;
        var lastOnPage = ComplexFieldEngine.HasSwitch(field.Instruction, 'l');
        var wantsNumber = ComplexFieldEngine.HasSwitch(field.Instruction, 'n')
            || ComplexFieldEngine.HasSwitch(field.Instruction, 'w');
        DocumentBodyParagraphLocation? onPage = null;
        DocumentBodyParagraphLocation? preceding = null;
        DocumentBodyParagraphLocation? following = null;
        foreach (var location in DocumentBodyParagraphs.Enumerate(document))
        {
            if (!ComplexFieldEngine.StyleRefMatches(document, location.Paragraph, argument, headingStyleId))
                continue;
            var page = blockPageIndices[location.BlockIndex];
            // An unassigned matching block could change the result. Keep the authored cache until layout is known.
            if (page < 0)
                return cached;
            if (page == physicalPageIndex)
            {
                if (onPage is null || lastOnPage)
                    onPage = location;
            }
            else if (page < physicalPageIndex)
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
