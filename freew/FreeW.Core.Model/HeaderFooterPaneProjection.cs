namespace FreeW.Core.Model;

/// <summary>Projects a header/footer into an independent editor document without flattening its layout table.</summary>
public static class HeaderFooterPaneProjection
{
    public static TextDocument CreateDocument(HeaderFooter? source, TextDocument parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        var document = TextDocument.CreateEmpty();
        document.DefaultRun = parent.DefaultRun;
        document.DefaultParagraph = parent.DefaultParagraph;
        foreach (var (id, style) in parent.Styles)
            document.Styles[id] = style;
        document.Blocks.Clear();

        var copy = DocumentModelCloner.CloneHeaderFooter(source, RevisionClonePolicy.Preserve);
        var tableAdded = false;
        if (copy is not null)
        {
            var tableParagraphs = copy.Table is { } table
                ? new HashSet<Paragraph>(HeaderFooterTableParagraphMap.EnumerateParagraphs(table), ReferenceEqualityComparer.Instance)
                : [];
            for (var i = 0; i < copy.Paragraphs.Count; i++)
            {
                if (tableParagraphs.Contains(copy.Paragraphs[i]))
                {
                    if (!tableAdded)
                    {
                        document.Blocks.Add(copy.Table!);
                        tableAdded = true;
                    }
                }
                else
                    document.Blocks.Add(copy.Paragraphs[i]);
            }
            if (!tableAdded && copy.Table is not null)
                document.Blocks.Add(copy.Table);
        }
        if (document.Blocks.Count == 0)
            document.Blocks.Add(new Paragraph());
        return document;
    }

    /// <summary>Rebuilds both paragraph projections from the edited blocks. Refuses unsupported structures.</summary>
    public static bool TryCreateStory(TextDocument edited, HeaderFooter? original, out HeaderFooter story)
    {
        ArgumentNullException.ThrowIfNull(edited);
        story = new HeaderFooter { WatermarkOptions = PageSettings.CloneWatermarkOptions(original?.WatermarkOptions) };
        if (edited.Blocks.Count(block => block is Table) > 1
            || edited.Blocks.Any(block => block is not Paragraph and not Table))
            return false;

        foreach (var block in edited.Blocks)
        {
            if (block is Paragraph paragraph)
                story.Paragraphs.Add(paragraph);
            else if (block is Table table)
            {
                story.Table = table;
                story.Paragraphs.AddRange(HeaderFooterTableParagraphMap.EnumerateParagraphs(table));
            }
        }
        return true;
    }
}
