using System.Xml.Linq;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxWriter
{
    /// <summary>
    /// Validate every owned slot, including inactive/unreferenced slots and shared identities, before
    /// touching a destination. No list rebuilding, demotion, collection or serialization precedes this.
    /// </summary>
    private static void ValidateOrderedHeaderFooterStories(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var visited = new HashSet<HeaderFooter>(ReferenceEqualityComparer.Instance);
        ValidateSlots(document.FinalSectionHeadersFooters);
        foreach (var block in document.Blocks)
            if (block is Paragraph { SectionBreak: { } section }) ValidateSlots(section.HeadersFooters);

        void ValidateSlots(SectionHeadersFooters slots)
        {
            HeaderFooter?[] stories = [slots.Header, slots.Footer, slots.EvenHeader, slots.EvenFooter, slots.FirstHeader, slots.FirstFooter];
            foreach (var story in stories)
                if (story is { HasOrderedBlocks: true } && visited.Add(story))
                {
                    story.EnsureValidStructure();
                    ValidateOrderedHeaderFooterSerialization(story);
                }
        }
    }

    private static void ValidateOrderedHeaderFooterSerialization(HeaderFooter story)
    {
        var pending = new Stack<(Block Block, int Depth)>();
        foreach (var root in story.OrderedBlocks!) pending.Push((root, 0));
        var customProperties = new HashSet<BlockCustomXml>(ReferenceEqualityComparer.Instance);
        while (pending.TryPop(out var item))
        {
            if (item.Block.BlockCustomXml is { PropertiesXml: { Length: > 0 } xml } custom && customProperties.Add(custom))
            {
                // The model records raw customXmlPr. Check its representability before the writer
                // opens/truncates a file or touches a supplied stream, not halfway through XML output.
                if (XElement.Parse(xml, LoadOptions.PreserveWhitespace).Name != W + "customXmlPr")
                    throw new InvalidDataException("Ordered header/footer custom XML properties must be a customXmlPr element.");
            }
            if (item.Block is not Table table) continue;
            if (item.Depth > 64)
                throw new NotSupportedException("Ordered header/footer export exceeds the supported nested-table depth of 64.");
            foreach (var row in table.Rows)
                foreach (var cell in row.Cells)
                {
                    foreach (var paragraph in cell.Paragraphs) pending.Push((paragraph, item.Depth));
                    foreach (var nested in cell.NestedTables) pending.Push((nested, item.Depth + 1));
                }
        }
    }

    private static IReadOnlyList<Block> OrderedHeaderFooterCellBlocks(TableCell cell)
    {
        // The entry boundary already validated these memberships and ordering hints. Missing hints
        // mean before the cell's own paragraphs, exactly as the ordered model's canonical traversal.
        var result = new List<Block>(); var nested = 0;
        for (var paragraph = 0; paragraph < cell.Paragraphs.Count; paragraph++)
        {
            while (nested < cell.NestedTables.Count
                && (nested < cell.NestedTableParagraphOffsets.Count ? cell.NestedTableParagraphOffsets[nested] : 0) == paragraph)
                result.Add(cell.NestedTables[nested++]);
            result.Add(cell.Paragraphs[paragraph]);
        }
        return result;
    }

    private static void AppendOrderedHeaderFooterBlocks(XElement parent, IReadOnlyList<Block> blocks,
        RunDrawings drawings, IReadOnlyDictionary<string, string> hyperlinks,
        PreservedNumberingPlan? preservedNumbering, RestartNumbering? restartOverrides)
    {
        for (var index = 0; index < blocks.Count;)
        {
            var block = blocks[index];
            var control = block.BlockContentControl; var custom = block.BlockCustomXml;
            XElement content = parent;
            var end = index + 1;
            if (control is not null || custom is not null)
            {
                while (end < blocks.Count && ReferenceEquals(blocks[end].BlockContentControl, control)
                    && ReferenceEquals(blocks[end].BlockCustomXml, custom)) end++;
                if (control is not null)
                {
                    content = new XElement(W + "sdtContent");
                    parent.Add(new XElement(W + "sdt", BuildBlockSdtProperties(control), content));
                }
                else
                {
                    content = new XElement(W + "customXml",
                        string.IsNullOrEmpty(custom!.Element) ? null : new XAttribute(W + "element", custom.Element),
                        string.IsNullOrEmpty(custom.Uri) ? null : new XAttribute(W + "uri", custom.Uri),
                        string.IsNullOrEmpty(custom.PropertiesXml) ? null : XElement.Parse(custom.PropertiesXml, LoadOptions.PreserveWhitespace));
                    parent.Add(content);
                }
            }
            for (; index < end; index++)
                if (blocks[index] is Paragraph paragraph)
                    // Serialize the actual paragraph. The legacy table-header bolding copy loses
                    // paragraph-mark metadata; ordered storage must retain original runs and marks.
                    content.Add(BuildParagraph(paragraph, drawings, hyperlinks,
                        preservedNumbering: preservedNumbering, restartOverrides: restartOverrides));
                else
                    content.Add(BuildTable((Table)blocks[index], drawings, hyperlinks,
                        preservedNumbering, restartOverrides, orderedHeaderFooter: true));
        }
    }
}
