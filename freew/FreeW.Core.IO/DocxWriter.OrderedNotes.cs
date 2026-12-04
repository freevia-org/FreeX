using System.Xml.Linq;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxWriter
{
    private static void ValidateOrderedNoteStories(TextDocument document)
    {
        var owners = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        foreach (var note in document.Footnotes.Values)
        {
            note.EnsureValidStructure();
            if (note.OrderedBlocks is { } roots) Validate(note, roots, note.Content);
        }
        foreach (var note in document.Endnotes.Values)
        {
            note.EnsureValidStructure();
            if (note.OrderedBlocks is { } roots) Validate(note, roots, note.Content);
        }

        void Own(object node, object owner)
        {
            if (owners.TryGetValue(node, out var previous) && !ReferenceEquals(previous, owner))
                throw new NoteStoryIntegrityException("An ordered note node belongs to more than one note.", owner);
            owners[node] = owner;
        }

        void Validate(object owner, IReadOnlyList<Block> roots, IReadOnlyList<Paragraph> aliases)
        {
            var pending = new Stack<(Block Block, int Depth)>();
            foreach (var block in roots) pending.Push((block, 0));
            while (pending.TryPop(out var item))
            {
                Own(item.Block, owner);
                if (item.Block.BlockContentControl is { } control) _ = BuildBlockSdtProperties(control);
                if (item.Block.BlockCustomXml is { PropertiesXml: { Length: > 0 } xml }
                    && XElement.Parse(xml, LoadOptions.PreserveWhitespace).Name != W + "customXmlPr")
                    throw new InvalidDataException("Ordered note custom XML properties must be a customXmlPr element.");
                if (item.Block is not Table table) continue;
                if (item.Depth > 64) throw new NotSupportedException("Ordered note export exceeds the supported nested-table depth of 64.");
                foreach (var row in table.Rows)
                {
                    Own(row, owner);
                    if (row.RowContentControl is { } rowControl) ValidateStructuralTableControlPayload(rowControl.Properties, "note/row");
                    foreach (var cell in row.Cells)
                    {
                        Own(cell, owner);
                        if (cell.CellContentControl is { } cellControl) ValidateStructuralTableControlPayload(cellControl.Properties, "note/cell");
                        foreach (var paragraph in cell.Paragraphs) pending.Push((paragraph, item.Depth));
                        foreach (var nested in cell.NestedTables) pending.Push((nested, item.Depth + 1));
                    }
                }
            }
            foreach (var run in aliases.SelectMany(paragraph => paragraph.Runs))
                if (run.Chart is not null || run.EmbeddedObject is not null || run.SmartArt is not null
                    || run.DrawingGroup is not null || run.SubDocument is not null)
                    throw new NotSupportedException("Ordered note chart, object, group and subdocument resources require a note-part resource writer.");
        }
    }
}
