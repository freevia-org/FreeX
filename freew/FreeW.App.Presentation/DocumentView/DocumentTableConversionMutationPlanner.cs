using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>
/// Plans text/table block replacements without toolkit state. Renderers supply only model selection or
/// caret coordinates, execute the returned plan through their undo bus, and update native caret visuals.
/// </summary>
public static class DocumentTableConversionMutationPlanner
{
    public static DocumentBlockReplacementPlan? PlanTextToTable(
        TextDocument document,
        IReadOnlyList<int> selectedParagraphIndices,
        char delimiter)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(selectedParagraphIndices);
        if (selectedParagraphIndices.Count == 0)
            return null;

        var first = selectedParagraphIndices[0];
        var last = selectedParagraphIndices[^1];
        if (first < 0 || last < first || last >= document.Blocks.Count
            || selectedParagraphIndices.Count != last - first + 1
            || selectedParagraphIndices.Where((index, offset) => index != first + offset).Any())
            return null;

        var paragraphs = new List<Paragraph>();
        for (var index = first; index <= last; index++)
        {
            // The replacement removes the entire range. A table or other block inside it
            // cannot be converted as text without losing its structure.
            if (document.Blocks[index] is not Paragraph paragraph)
                return null;
            paragraphs.Add(paragraph);
        }

        var replacement = new List<Block>();
        var group = new List<Paragraph>();
        foreach (var paragraph in paragraphs)
        {
            group.Add(paragraph);
            if (paragraph.SectionBreak is null)
                continue;

            replacement.Add(TextTableConvert.TextToTable(group, delimiter));
            // A section break must remain a body paragraph between the resulting tables.
            var boundary = new Paragraph
            {
                SectionBreak = DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve).SectionBreak
            };
            replacement.Add(boundary);
            group.Clear();
        }
        if (group.Count > 0)
            replacement.Add(TextTableConvert.TextToTable(group, delimiter));
        return new DocumentBlockReplacementPlan(first, last - first + 1, replacement);
    }

    public static DocumentBlockReplacementPlan? PlanTableToText(
        TextDocument document,
        int tableBlockIndex,
        char delimiter)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (tableBlockIndex < 0 || tableBlockIndex >= document.Blocks.Count
            || document.Blocks[tableBlockIndex] is not Table table)
        {
            return null;
        }

        var paragraphs = TextTableConvert.TableToText(table, delimiter);
        return new DocumentBlockReplacementPlan(tableBlockIndex, 1, [.. paragraphs]);
    }
}
