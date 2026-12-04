using System.Xml.Linq;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxWriter
{
    private static void ValidateOrderedNoteStories(TextDocument document)
    {
        var owners = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        var wrapperOwners = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        foreach (var note in document.Footnotes.Values)
        {
            note.EnsureValidStructure();
            Validate(note, note.OrderedBlocks ?? note.Content.Cast<Block>().ToArray(), note.HasOrderedBlocks);
        }
        foreach (var note in document.Endnotes.Values)
        {
            note.EnsureValidStructure();
            Validate(note, note.OrderedBlocks ?? note.Content.Cast<Block>().ToArray(), note.HasOrderedBlocks);
        }

        void Own(object node, object owner)
        {
            if (!owners.TryAdd(node, owner))
                throw new NoteStoryIntegrityException("An authored note node belongs to more than one position or note.", owner);
        }

        void OwnWrapper(object? wrapper, object container, object owner)
        {
            if (wrapper is null) return;
            if (wrapperOwners.TryGetValue(wrapper, out var previous) && !ReferenceEquals(previous, container))
                throw new NoteStoryIntegrityException("A note control or custom XML envelope belongs to more than one container.", owner);
            wrapperOwners[wrapper] = container;
        }

        void Validate(object owner, IReadOnlyList<Block> roots, bool ordered)
        {
            var pending = new Stack<(Block Block, int Depth, object Container, int TextBoxDepth)>();
            foreach (var block in roots) pending.Push((block, 0, owner, 0));
            while (pending.TryPop(out var item))
            {
                Own(item.Block, owner);
                OwnWrapper(item.Block.BlockContentControl, item.Container, owner);
                OwnWrapper(item.Block.BlockCustomXml, item.Container, owner);
                if (ordered && item.TextBoxDepth > 0
                    && (item.Block.BlockContentControl is not null || item.Block.BlockCustomXml is not null))
                    throw new NotSupportedException("Ordered note text-box block wrappers are not yet supported for DOCX export.");
                if (ordered && item.Block.BlockContentControl is { } control)
                    _ = BuildBlockSdtProperties(control).ToString(SaveOptions.DisableFormatting);
                if (ordered && item.Block.BlockCustomXml is { PropertiesXml: { Length: > 0 } xml }
                    && XElement.Parse(xml, LoadOptions.PreserveWhitespace).Name != W + "customXmlPr")
                    throw new InvalidDataException("Ordered note custom XML properties must be a customXmlPr element.");
                if (item.Block is Paragraph paragraph)
                {
                    foreach (var run in paragraph.Runs)
                    {
                        if (ordered && (run.Chart is not null || run.EmbeddedObject is not null || run.SmartArt is not null
                            || run.DrawingGroup is not null || run.SubDocument is not null))
                            throw new NotSupportedException("Ordered notes containing charts, objects, groups or subdocuments are not yet supported for DOCX export.");
                        if (run.Shape is { } shape) AddText(shape, item.Depth, item.TextBoxDepth);
                        // Legacy text-box paragraphs participate in ownership checks without being
                        // promoted to canonical ordered roots or counted as compatibility aliases.
                        if (run.DrawingGroup is { } group)
                            foreach (var child in group.Children.OfType<Shape>()) AddText(child, item.Depth, item.TextBoxDepth);
                    }
                    continue;
                }
                if (item.Block is not Table table) continue;
                if (item.Depth > 64) throw new NotSupportedException("Ordered note export exceeds the supported nested-table depth of 64.");
                foreach (var row in table.Rows)
                {
                    Own(row, owner);
                    OwnWrapper(row.RowContentControl, table, owner);
                    if (ordered && row.RowContentControl is { } rowControl) ValidateStructuralTableControlPayload(rowControl.Properties, "note/row");
                    foreach (var cell in row.Cells)
                    {
                        Own(cell, owner);
                        OwnWrapper(cell.CellContentControl, row, owner);
                        if (ordered && cell.CellContentControl is { } cellControl) ValidateStructuralTableControlPayload(cellControl.Properties, "note/cell");
                        foreach (var child in cell.Paragraphs) pending.Push((child, item.Depth, cell, item.TextBoxDepth));
                        foreach (var nested in cell.NestedTables) pending.Push((nested, item.Depth + 1, cell, item.TextBoxDepth));
                    }
                }

            }

            void AddText(Shape shape, int tableDepth, int textBoxDepth)
            {
                if (textBoxDepth >= 64)
                    throw new NotSupportedException("Note export exceeds the supported text-box nesting depth of 64.");
                foreach (var child in shape.TextParagraphs)
                    pending.Push((child, tableDepth, shape, textBoxDepth + 1));
            }
        }
    }
}
