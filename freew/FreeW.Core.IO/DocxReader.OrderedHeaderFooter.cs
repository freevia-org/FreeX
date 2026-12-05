using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxReader
{
    // Context is keyed by the exact new document, not ambient thread/process state. It exists only
    // during that synchronous read and is removed even when parsing throws. Nested packages receive
    // options explicitly; body tables never consult this switch to select cell parsing behavior.
    private static readonly ConditionalWeakTable<TextDocument, DocxReadOptions> ActiveDocumentReadOptions = new();

    private sealed class DocumentReadOptionsLease : IDisposable
    {
        private TextDocument? _document;
        internal DocumentReadOptionsLease(TextDocument document, DocxReadOptions options)
        {
            _document = document; ActiveDocumentReadOptions.Add(document, options);
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _document, null) is { } document) ActiveDocumentReadOptions.Remove(document);
        }
    }

    private static DocxReadOptions OptionsFor(TextDocument document)
        => ActiveDocumentReadOptions.TryGetValue(document, out var options) ? options : DocxReadOptions.Legacy;

    private sealed record OrderedHeaderFooterSourceBlock(XElement Element,
        BlockContentControl? Control = null, BlockCustomXml? CustomXml = null);

    private sealed class OrderedHeaderFooterSourcePlan
    {
        internal Dictionary<XElement, IReadOnlyList<OrderedHeaderFooterSourceBlock>> Containers { get; } = [];
        internal Dictionary<XElement, IReadOnlyList<XElement>> TableRows { get; } = [];
        internal Dictionary<XElement, IReadOnlyList<XElement>> RowCells { get; } = [];
        internal Dictionary<XElement, TableContentControl> StructuralControls { get; } = [];
    }

    private sealed record OrderedHeaderFooterReadContext(
        string PartPath, ZipArchive Archive, TextDocument Document,
        IReadOnlyDictionary<string, string> Relationships, IReadOnlyDictionary<string, string> Hyperlinks,
        IReadOnlyDictionary<int, ListKind> Numbering, NumberingRestartState StartOverrides,
        OrderedHeaderFooterSourcePlan Source, bool ModelPartLocalCharts = false);

    private static HeaderFooter ReadOrderedHeaderFooter(XElement root, string partPath, ZipArchive archive,
        TextDocument document, IReadOnlyDictionary<string, string> relationships,
        IReadOnlyDictionary<string, string> hyperlinks, IReadOnlyDictionary<int, ListKind> numbering)
    {
        var source = new OrderedHeaderFooterSourcePlan();
        PreflightOrderedHeaderFooterContainer(root, partPath, source, tableDepth: 0, isCell: false);
        var context = new OrderedHeaderFooterReadContext(partPath, archive, document, relationships,
            hyperlinks, numbering, new(EmptyStartOverrides, EmptyDefaultStarts), source);
        return HeaderFooter.FromOrderedBlocks(ReadOrderedHeaderFooterBlocks(root, context, tableDepth: 0));
    }

    private static IEnumerable<Block> ReadOrderedHeaderFooterBlocks(XElement container,
        OrderedHeaderFooterReadContext context, int tableDepth)
    {
        foreach (var source in context.Source.Containers[container])
        {
            Block block;
            if (source.Element.Name == W + "p")
                block = ReadParagraph(source.Element, context.Archive, context.Relationships,
                    context.Hyperlinks, context.Numbering, capturePreservedNumbering: true,
                    preservedDrawingTarget: context.Document, startOverrides: context.StartOverrides,
                    preservedDrawingRelationshipTargets: context.Relationships, modelPartLocalCharts: context.ModelPartLocalCharts);
            else
                block = ReadTable(source.Element, context.Archive, context.Relationships,
                    context.Hyperlinks, context.Numbering, context.StartOverrides,
                    preservedDrawingTarget: context.Document, tableDepth: tableDepth, orderedHeaderFooter: context);
            block.BlockContentControl = source.Control;
            block.BlockCustomXml = source.CustomXml;
            yield return block;
        }
    }

    private static void ReadOrderedHeaderFooterCell(XElement source, TableCell cell,
        OrderedHeaderFooterReadContext context, int tableDepth)
    {
        foreach (var block in ReadOrderedHeaderFooterBlocks(source, context, tableDepth + 1))
            if (block is Paragraph paragraph) cell.Paragraphs.Add(paragraph);
            else
            {
                cell.NestedTableParagraphOffsets.Add(cell.Paragraphs.Count);
                cell.NestedTables.Add((Table)block);
            }
    }

    private static void PreflightOrderedHeaderFooterContainer(XElement container, string partPath,
        OrderedHeaderFooterSourcePlan sourcePlan, int tableDepth, bool isCell)
    {
        if (container.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
            throw Unsupported(partPath, container, "NonBlockText");
        var blocks = new List<OrderedHeaderFooterSourceBlock>();
        foreach (var child in container.Elements())
        {
            if (isCell && child.Name == W + "tcPr") continue;
            if (child.Name == W + "p" || child.Name == W + "tbl") blocks.Add(new(child));
            else if (child.Name == W + "sdt" || child.Name == W + "customXml")
            {
                BlockContentControl? control = null; BlockCustomXml? custom = null;
                IEnumerable<XElement> content;
                if (child.Name == W + "sdt")
                {
                    if (child.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)
                        || child.Elements().Any(element => element.Name != W + "sdtPr" && element.Name != W + "sdtContent")
                        || child.Elements(W + "sdtContent").Count() != 1 || child.Elements(W + "sdtPr").Count() > 1)
                        throw Unsupported(partPath, child, "UnsupportedSdtStructure");
                    var properties = child.Element(W + "sdtPr");
                    PreflightOrderedBlockSdtProperties(properties, partPath);
                    control = ReadBlockContentControl(properties);
                    var contents = child.Element(W + "sdtContent")!;
                    if (contents.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)
                        || contents.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                        throw Unsupported(partPath, contents, "NonBlockText");
                    content = contents.Elements();
                }
                else
                {
                    if (child.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration
                        && attribute.Name != W + "element" && attribute.Name != W + "uri")
                        || child.Elements(W + "customXmlPr").Count() > 1)
                        throw Unsupported(partPath, child, "UnsupportedCustomXmlStructure");
                    if (child.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                        throw Unsupported(partPath, child, "NonBlockText");
                    custom = new(child.Attribute(W + "element")?.Value, child.Attribute(W + "uri")?.Value,
                        child.Element(W + "customXmlPr")?.ToString(SaveOptions.DisableFormatting));
                    content = child.Elements().Where(element => element.Name != W + "customXmlPr");
                }
                var children = content.ToArray();
                if (children.Length == 0) throw Unsupported(partPath, child, "EmptyWrapper");
                foreach (var wrapped in children)
                {
                    if (wrapped.Name != W + "p" && wrapped.Name != W + "tbl")
                        throw Unsupported(partPath, wrapped, "UnsupportedWrapperHierarchy");
                    blocks.Add(new(wrapped, control, custom));
                }
            }
            else throw Unsupported(partPath, child, "UnsupportedBlockElement");
        }
        if (isCell && (blocks.Count == 0 || blocks[^1].Element.Name != W + "p"))
            throw Unsupported(partPath, container, "CellMustEndInParagraph");
        sourcePlan.Containers.Add(container, blocks.AsReadOnly());
        foreach (var source in blocks)
        {
            if (source.Element.Name != W + "tbl") continue;
            if (tableDepth > MaxTableNestingDepth) throw Unsupported(partPath, source.Element, "TableNestingDepth");
            var rows = PreflightOrderedTableMembers(source.Element, W + "tr", [W + "tblPr", W + "tblGrid"], partPath, sourcePlan);
            sourcePlan.TableRows.Add(source.Element, rows);
            foreach (var row in rows)
            {
                var cells = PreflightOrderedTableMembers(row, W + "tc", [W + "trPr"], partPath, sourcePlan);
                sourcePlan.RowCells.Add(row, cells);
                foreach (var cell in cells)
                    PreflightOrderedHeaderFooterContainer(cell, partPath, sourcePlan, tableDepth + 1, isCell: true);
            }
        }
    }

    private static IReadOnlyList<XElement> PreflightOrderedTableMembers(XElement container, XName memberName,
        XName[] propertyNames, string partPath, OrderedHeaderFooterSourcePlan plan)
    {
        if (container.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
            throw Unsupported(partPath, container, "NonBlockText");
        var members = new List<XElement>();
        foreach (var child in container.Elements())
        {
            if (propertyNames.Contains(child.Name)) continue;
            if (child.Name == memberName) { members.Add(child); continue; }
            if (child.Name != W + "sdt")
                throw Unsupported(partPath, child, memberName == W + "tr" ? "UnsupportedTableContainer" : "UnsupportedRowContainer");
            if (child.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)
                || child.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value))
                || child.Elements().Any(element => element.Name != W + "sdtPr" && element.Name != W + "sdtContent")
                || child.Elements(W + "sdtPr").Count() != 1 || child.Elements(W + "sdtContent").Count() != 1)
                throw Unsupported(partPath, child, "UnsupportedStructuralSdtStructure");
            var properties = child.Element(W + "sdtPr")!;
            PreflightStructuralTableControlProperties(properties, partPath);
            var content = child.Element(W + "sdtContent")!;
            if (content.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)
                || content.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                throw Unsupported(partPath, content, "UnsupportedStructuralSdtStructure");
            var group = content.Elements().ToArray();
            if (group.Length == 0) throw Unsupported(partPath, content, "EmptyWrapper");
            foreach (var member in group)
                if (member.Name != memberName) throw Unsupported(partPath, member, "UnsupportedStructuralSdtHierarchy");
            var control = new TableContentControl(ReadContentControl(properties));
            foreach (var member in group)
            {
                members.Add(member);
                plan.StructuralControls.Add(member, control);
            }
        }
        return members.AsReadOnly();
    }

    private static void PreflightStructuralTableControlProperties(XElement properties, string partPath)
    {
        XName[] kinds = [W + "date", W + "text", W + "richText", W + "group"];
        XName[] common = [W + "alias", W + "lock", W + "id", W + "dataBinding", W + "placeholder",
            W + "showingPlcHdr", W + "temporary", W + "tag", W + "tabIndex", W15 + "appearance", W15 + "color"];
        if (properties.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)
            || properties.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value))
            || properties.Elements().GroupBy(element => element.Name).Any(group => group.Count() > 1)
            || properties.Elements().Count(element => kinds.Contains(element.Name)) != 1)
            throw Unsupported(partPath, properties, "UnsupportedStructuralSdtProperty");
        foreach (var element in properties.Elements())
        {
            if (!kinds.Contains(element.Name) && !common.Contains(element.Name))
                throw Unsupported(partPath, element, "UnsupportedStructuralSdtProperty");
            if (element.Name == W + "date")
            {
                Shape(element, [W + "fullDate"], [W + "dateFormat", W + "lid", W + "storeMappedDataAs", W + "calendar"]);
                if (element.Element(W + "dateFormat") is null) throw Unsupported(partPath, element, "MissingStructuralDateFormat");
                foreach (var value in element.Elements()) { Shape(value, [W + "val"], []); RequireValue(value, W + "val"); }
            }
            else if (element.Name == W + "text")
            {
                Shape(element, [W + "multiLine"], []);
                if (element.Attribute(W + "multiLine") is { Value: not ("1" or "0" or "true" or "false" or "on" or "off") })
                    throw Unsupported(partPath, element, "UnsupportedStructuralSdtProperty");
            }
            else
            {
                PreflightOrderedSdtPropertyShape(element, partPath);
                if (element.Name == W + "placeholder")
                {
                    if (element.Element(W + "docPart") is not { } part) throw Unsupported(partPath, element, "UnsupportedStructuralSdtProperty");
                    RequireValue(part, W + "val");
                }
                else if (element.Name == W + "showingPlcHdr" || element.Name == W + "temporary")
                {
                    if (element.Attribute(W + "val") is { Value: not ("1" or "true" or "on") })
                        throw Unsupported(partPath, element, "UnsupportedStructuralSdtProperty");
                }
                else if (element.Name != W + "dataBinding" && element.Name != W + "richText" && element.Name != W + "group")
                    RequireValue(element, element.Name == W15 + "appearance" ? W15 + "val"
                        : element.Name == W15 + "color" && element.Attribute(W + "val") is null ? W15 + "val" : W + "val");
            }
            foreach (var attribute in element.DescendantsAndSelf().Attributes().Where(attribute => !attribute.IsNamespaceDeclaration))
                if (attribute.Value.Length == 0) throw Unsupported(partPath, element, "UnsupportedEmptyStructuralSdtValue");
        }

        void RequireValue(XElement element, XName name)
        {
            if (string.IsNullOrEmpty(element.Attribute(name)?.Value))
                throw Unsupported(partPath, element, "UnsupportedStructuralSdtProperty");
        }
        void Shape(XElement element, XName[] attributes, XName[] children)
        {
            if (element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && !attributes.Contains(attribute.Name))
                || element.Elements().Any(child => !children.Contains(child.Name))
                || element.Elements().GroupBy(child => child.Name).Any(group => group.Count() > 1)
                || element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                throw Unsupported(partPath, element, "UnsupportedStructuralSdtProperty");
        }
    }

    private static void PreflightOrderedBlockSdtProperties(XElement? properties, string partPath)
    {
        if (properties is null) return;
        // These properties have an explicit BlockContentControl/WordMetadata representation and
        // writer. Run-only/date/picture controls and unmodelled defaults are not silently flattened.
        var allowed = new HashSet<XName>
        {
            W + "alias", W + "lock", W + "id", W + "dataBinding", W + "placeholder",
            W + "showingPlcHdr", W + "temporary", W + "tag", W + "tabIndex", W + "richText",
            W + "text", W + "group", W + "citation", W + "docPartObj", W + "docPartList",
            W15 + "appearance", W15 + "color", W15 + "repeatingSection", W15 + "repeatingSectionItem"
        };
        if (properties.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)
            || properties.Elements().GroupBy(element => element.Name).Any(group => group.Count() > 1))
            throw Unsupported(partPath, properties, "UnsupportedSdtProperty");
        foreach (var element in properties.Elements())
        {
            if (!allowed.Contains(element.Name)) throw Unsupported(partPath, element, "UnsupportedSdtProperty");
            if ((element.Name == W + "showingPlcHdr" || element.Name == W + "temporary")
                && element.Attribute(W + "val") is { Value: not ("1" or "true" or "on") })
                throw Unsupported(partPath, element, "UnsupportedSdtProperty");
            PreflightOrderedSdtPropertyShape(element, partPath);
        }
    }

    private static void PreflightOrderedSdtPropertyShape(XElement element, string partPath)
    {
        if (element.Name == W + "dataBinding")
            Shape(element, [W + "storeItemID", W + "xpath", W + "prefixMappings"], []);
        else if (element.Name == W + "placeholder")
        {
            Shape(element, [], [W + "docPart"]);
            foreach (var child in element.Elements()) Shape(child, [W + "val"], []);
        }
        else if (element.Name == W + "docPartObj" || element.Name == W + "docPartList")
        {
            Shape(element, [], [W + "docPartGallery", W + "docPartCategory", W + "docPartUnique"]);
            foreach (var child in element.Elements()) Shape(child, [W + "val"], []);
        }
        else if (element.Name == W15 + "repeatingSection")
        {
            Shape(element, [], [W15 + "sectionTitle", W15 + "doNotAllowInsertDeleteSection"]);
            foreach (var child in element.Elements()) Shape(child, [W + "val"], []);
        }
        else if (element.Name == W15 + "appearance") Shape(element, [W15 + "val"], []);
        else if (element.Name == W15 + "color")
        {
            Shape(element, [W + "val", W15 + "val"], []);
            if (element.Attributes().Count(attribute => !attribute.IsNamespaceDeclaration) > 1)
                throw Unsupported(partPath, element, "UnsupportedSdtProperty");
        }
        else if (element.Name == W + "richText" || element.Name == W + "text" || element.Name == W + "group"
            || element.Name == W + "citation" || element.Name == W15 + "repeatingSectionItem")
            Shape(element, [], []);
        else Shape(element, [W + "val"], []);

        if (element.Name == W + "lock" && element.Attribute(W + "val") is { Value: not ("unlocked" or "contentLocked" or "sdtLocked" or "sdtContentLocked") })
            throw Unsupported(partPath, element, "UnsupportedSdtProperty");

        void Shape(XElement node, XName[] attributes, XName[] children)
        {
            if (node.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && !attributes.Contains(attribute.Name))
                || node.Elements().Any(child => !children.Contains(child.Name))
                || node.Elements().GroupBy(child => child.Name).Any(group => group.Count() > 1)
                || node.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                throw Unsupported(partPath, node, "UnsupportedSdtProperty");
        }
    }

    private static OrderedHeaderFooterUnsupportedException Unsupported(string partPath, XElement element, string reason)
    {
        var path = "/" + string.Join("/", element.AncestorsAndSelf().Reverse().Select(node =>
            node.Name.LocalName + "[" + (node.ElementsBeforeSelf(node.Name).Count() + 1) + "]"));
        return new(partPath, path, reason);
    }
}
