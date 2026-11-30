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
    private static void ValidateOrderedHeaderFooterStories(TextDocument document, DocxWriteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ValidatePreservedHeaderFooterOwnership(document);
        var visited = new HashSet<HeaderFooter>(ReferenceEqualityComparer.Instance);
        ValidateSlots(document.FinalSectionHeadersFooters, document.Page);
        foreach (var block in document.Blocks)
            if (block is Paragraph { SectionBreak: { } section }) ValidateSlots(section.HeadersFooters, section.Page);
        ValidateStructuralTableControlContexts(document);

        void ValidateSlots(SectionHeadersFooters slots, PageSettings page)
        {
            HeaderFooter?[] stories = [slots.Header, slots.Footer, slots.EvenHeader, slots.EvenFooter, slots.FirstHeader, slots.FirstFooter];
            for (var index = 0; index < stories.Length; index++)
            {
                var story = stories[index];
                if (story?.OriginalSource is { } source)
                {
                    story.EnsurePreservedSourceProjectionUnchanged();
                    if (source.IsHeader != (index % 2 == 0))
                        throw new NotSupportedException("A preserved header/footer cannot be assigned to the opposite story kind.");
                    if (source.Constraints != HeaderFooterSourceConstraints.None)
                        throw new NotSupportedException("This preserved header/footer requires an unsupported reference or package-policy transformation.");
                    if (document.RemovePersonalInformation)
                        throw new NotSupportedException("Personal-information removal for preserved-only header/footer XML is not implemented.");
                    if (source.IsHeader && ResolveWordVisibleWatermark(page) is not null)
                        throw new NotSupportedException("A watermark cannot be overlaid onto a preserved-only header.");
                    if (!(options ?? DocxWriteOptions.Docx).IncludeMacroParts && source.PartNames.Any(DocxWriteOptions.IsMacroPart))
                        throw new NotSupportedException("The target would remove a macro part referenced by a preserved-only header/footer.");
                    if (!source.MatchesParts(document.Preserved.Parts, document.Preserved.ContentTypeDefaults))
                        throw new HeaderFooterIntegrityException("PreservedSourceGraphChanged", "The original header/footer package graph was changed or removed.");
                }
                if (story is { HasOrderedBlocks: true } && visited.Add(story))
                {
                    story.EnsureValidStructure();
                    ValidateOrderedHeaderFooterSerialization(story);
                }
            }
        }
    }

    private static void ValidateStructuralTableControlContexts(TextDocument document)
    {
        // Body/legacy import and native editing have not migrated. A new model mark must not be
        // silently stripped by the public save path; reject those contexts before any destination use.
        var pending = new Stack<(Table Table, bool Ordered, string Path)>();
        for (var index = 0; index < document.Blocks.Count; index++)
            if (document.Blocks[index] is Table table) pending.Push((table, false, $"body/{index}"));
        AddSlots(document.FinalSectionHeadersFooters, "final");
        for (var index = 0; index < document.Blocks.Count; index++)
            if (document.Blocks[index] is Paragraph { SectionBreak: { } section }) AddSlots(section.HeadersFooters, $"section/{index}");
        var orderedTables = new HashSet<Table>(ReferenceEqualityComparer.Instance);
        var legacyTables = new HashSet<Table>(ReferenceEqualityComparer.Instance);
        var controlOwners = new Dictionary<TableContentControl, object>(ReferenceEqualityComparer.Instance);
        while (pending.TryPop(out var entry))
        {
            if (!(entry.Ordered ? orderedTables : legacyTables).Add(entry.Table)) continue;
            for (var rowIndex = 0; rowIndex < entry.Table.Rows.Count; rowIndex++)
            {
                var row = entry.Table.Rows[rowIndex];
                Check(row.RowContentControl, entry.Table, $"{entry.Path}/rows/{rowIndex}/control");
                for (var cellIndex = 0; cellIndex < row.Cells.Count; cellIndex++)
                {
                    var cell = row.Cells[cellIndex];
                    var path = $"{entry.Path}/rows/{rowIndex}/cells/{cellIndex}";
                    Check(cell.CellContentControl, row, path + "/control");
                    for (var nested = 0; nested < cell.NestedTables.Count; nested++)
                        pending.Push((cell.NestedTables[nested], entry.Ordered, $"{path}/nested/{nested}"));
                }
            }
            void Check(TableContentControl? wrapper, object owner, string path)
            {
                if (wrapper is null) return;
                if (!entry.Ordered) throw new NotSupportedException($"Structural table controls are not supported outside ordered header/footer export at {path}.");
                if (controlOwners.TryGetValue(wrapper, out var previousOwner))
                {
                    if (!ReferenceEquals(previousOwner, owner))
                        throw new HeaderFooterIntegrityException("ControlOwnership", "A structural table control cannot own distinct table/row containers.",
                            path, previousOwner, owner, wrapper);
                    return;
                }
                controlOwners.Add(wrapper, owner);
                ValidateStructuralTableControlPayload(wrapper.Properties, path);
            }
        }
        void AddSlots(SectionHeadersFooters slots, string path)
        {
            HeaderFooter?[] stories = [slots.Header, slots.Footer, slots.EvenHeader, slots.EvenFooter, slots.FirstHeader, slots.FirstFooter];
            for (var slot = 0; slot < stories.Length; slot++)
            {
                if (stories[slot] is not { } story) continue;
                if (story.HasOrderedBlocks)
                {
                    for (var index = 0; index < story.OrderedBlocks!.Count; index++)
                        if (story.OrderedBlocks[index] is Table table) pending.Push((table, true, $"{path}/slots/{slot}/{index}"));
                }
                else if (story.Table is { } table) pending.Push((table, false, $"{path}/slots/{slot}/table"));
            }
        }
    }

    private static void ValidateStructuralTableControlPayload(ContentControl control, string path)
    {
        if (control.Kind is not (ContentControlKind.DatePicker or ContentControlKind.PlainText or ContentControlKind.RichText or ContentControlKind.Group)
            || !Enum.IsDefined(control.LockMode) || control.Checked || control.Items.Count != 0 || control.CheckBoxMetadata is not null
            || control.DocPartGallery is not null || control.DocPartCategory is not null || control.DocPartUnique || control.ListLastValue is not null
            || control.Kind != ContentControlKind.DatePicker && (control.DateFormat is not null || control.DateMetadata is not null)
            || control.Kind != ContentControlKind.PlainText && control.PlainTextMultiLine is not null)
            throw new NotSupportedException($"Structural table control payload cannot be preserved for its kind at {path}.");
        // Build/serialize the new payload now, not after File.Create or a stream Position/Write call.
        // The typed metadata preserves semantic values; it does not retain namespace-prefix or
        // attribute-order spelling. Empty strings that the shared codec would elide are unsupported.
        string?[] tokens = [control.Alias, control.Tag, control.DateFormat, control.DateMetadata?.FullDate,
            control.DateMetadata?.Calendar, control.DateMetadata?.LanguageId, control.DateMetadata?.StoreMappedDataAs,
            control.WordMetadata?.Id, control.WordMetadata?.PlaceholderDocPart, control.WordMetadata?.Appearance,
            control.WordMetadata?.Color, control.WordMetadata?.TabIndex, control.WordMetadata?.DataBinding?.StoreItemId,
            control.WordMetadata?.DataBinding?.XPath, control.WordMetadata?.DataBinding?.PrefixMappings];
        if (tokens.Any(token => token is { Length: 0 }))
            throw new NotSupportedException($"Structural table control has an unrepresentable empty metadata token at {path}.");
        _ = BuildSdtProperties(control).ToString(SaveOptions.DisableFormatting);
    }

    private static XElement StructuralTableMemberParent(XElement parent, TableContentControl? control,
        ref TableContentControl? activeControl, ref XElement? activeContent)
    {
        if (control is null) { activeControl = null; activeContent = null; return parent; }
        if (!ReferenceEquals(activeControl, control))
        {
            activeControl = control;
            activeContent = new XElement(W + "sdtContent");
            parent.Add(new XElement(W + "sdt", BuildSdtProperties(control.Properties), activeContent));
        }
        return activeContent!;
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
