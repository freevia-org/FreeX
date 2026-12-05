using System.Text;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Opc;

namespace FreeW.Core.Model;

/// <summary>
/// Pure helpers for merging the body blocks of one document into another — the model side of
/// "Insert Text from File", which opens a second .docx and drops its content at the caret. The clone
/// is deep enough that the inserted blocks are fully independent of the source: paragraphs get fresh
/// <see cref="Run"/> copies (carrying their formatting and run marks), tables get fresh rows/cells, so
/// editing the merged target never mutates the source and vice versa. The small immutable formatting
/// records (<see cref="RunFormatting"/>, <see cref="ParagraphFormatting"/>, <see cref="TableFormatting"/>,
/// <see cref="ContentControl"/>, <see cref="InlineImage"/> byte arrays) are shared by reference, which is
/// safe precisely because they are immutable/never reassigned through the cloned graph.
/// </summary>
public static class DocumentMerge
{
    private static readonly IReadOnlyDictionary<string, string> EmptyPartNameMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<int, int> EmptyNumberingIdMap =
        new Dictionary<int, int>();
    private static readonly XNamespace Wordprocessing =
        "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>
    /// Deep-clone the body blocks of <paramref name="source"/> so they can be inserted into another
    /// document without aliasing the source. Paragraphs and tables are copied; the source is left
    /// untouched. Returns a fresh list of fresh block instances, in document order.
    /// </summary>
    public static IReadOnlyList<Block> CloneBlocks(TextDocument source)
        => DocumentModelCloner.CloneBlocks(source, RevisionClonePolicy.Preserve);

    /// <summary>
    /// Clones source body blocks for insertion into <paramref name="target"/>, carrying every preserved package
    /// part reachable from a verbatim drawing or unresolved altChunk. Part-name collisions are resolved without
    /// overwriting the target package, and copied relationship parts are rewritten to their renamed descendants.
    /// </summary>
    public static IReadOnlyList<Block> CloneBlocksForInsertion(TextDocument target, TextDocument source)
    {
        ArgumentNullException.ThrowIfNull(target);
        var clones = CloneBlocks(source);
        var existingBookmarkNames = BookmarkNamesIn(target);
        var tables = EnumerateTables(clones).ToList();
        var allParagraphs = TransferAnnotations(target, source, clones, tables)
            .Concat(EnumerateSectionHeaderFooterParagraphs(clones))
            .ToList();
        allParagraphs.AddRange(EnumerateShapeTextParagraphs(allParagraphs).ToList());
        TransferCitationSources(target, source, allParagraphs);
        var sourceStyleIds = SourceStyleClosure(source, tables, allParagraphs);
        var numberingIds = TransferPreservedNumbering(target, source, allParagraphs, sourceStyleIds);
        TransferStyles(target, source, tables, allParagraphs, sourceStyleIds, numberingIds);
        RemapBookmarksAndInternalReferences(allParagraphs, existingBookmarkNames);
        var roots = allParagraphs
            .SelectMany(paragraph => paragraph.Runs)
            .Select(run => run.PreservedDrawing)
            .Where(drawing => drawing is not null)
            .SelectMany(drawing => drawing!.References)
            .Select(reference => reference.PreservedPartName)
            .Concat(clones.OfType<AltChunkBlock>().Select(altChunk => altChunk.PreservedPartName));
        var partNames = TransferPreservedPartGraph(target, source, roots);
        RewritePreservedDrawingReferences(allParagraphs, partNames);
        RewriteAltChunkPartNames(clones, partNames);
        return clones;
    }

    /// <summary>
    /// Insert <paramref name="blocks"/> into <paramref name="target"/>'s body starting at
    /// <paramref name="index"/> (clamped to the body), preserving their order. The blocks are inserted
    /// as-is (callers that need independence from another document pass the result of
    /// <see cref="CloneBlocks"/>).
    /// </summary>
    public static void InsertBlocksAt(TextDocument target, int index, IEnumerable<Block> blocks)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(blocks);
        var at = Math.Clamp(index, 0, target.Blocks.Count);
        foreach (var block in blocks)
            target.Blocks.Insert(at++, block);
    }

    /// <summary>
    /// Deep-clone the body blocks of <paramref name="source"/> and insert them into
    /// <paramref name="target"/> at <paramref name="index"/> (clamped). The source is left untouched and
    /// the target receives independent copies. Returns the cloned blocks that were inserted.
    /// </summary>
    public static IReadOnlyList<Block> Merge(TextDocument target, int index, TextDocument source)
    {
        ArgumentNullException.ThrowIfNull(target);
        var clones = CloneBlocksForInsertion(target, source);
        InsertBlocksAt(target, index, clones);
        return clones;
    }

    /// <summary>Deep-clone a single body block (paragraph or table). Unknown block kinds are passed through.</summary>
    public static Block CloneBlock(Block block)
        => DocumentModelCloner.CloneBlock(block, RevisionClonePolicy.Preserve);

    private static Paragraph CloneParagraph(Paragraph source)
        => DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);

    private static IReadOnlyDictionary<string, string> TransferPreservedPartGraph(
        TextDocument target,
        TextDocument source,
        IEnumerable<string> rootPartNames)
    {
        var sourceParts = source.Preserved.Parts
            .ToDictionary(part => part.PartName, StringComparer.OrdinalIgnoreCase);
        if (sourceParts.Count == 0)
            return EmptyPartNameMap;

        var roots = rootPartNames
            .Where(sourceParts.ContainsKey)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (roots.Count == 0)
            return EmptyPartNameMap;

        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>(roots);
        while (queue.Count > 0)
        {
            var partName = queue.Dequeue();
            if (!selected.Add(partName) || !sourceParts.TryGetValue(partName, out var part))
                continue;

            var relsName = OpcPathHelper.GetRelationshipPartName(part.PartName);
            if (!sourceParts.TryGetValue(relsName, out var relsPart))
                continue;

            selected.Add(relsName);
            foreach (var targetPartName in ReadInternalRelationshipTargets(part.PartName, relsPart.Bytes))
                if (!selected.Contains(targetPartName))
                    queue.Enqueue(targetPartName);
        }

        var sourceOwnersByRelsPart = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sourceName in selected)
        {
            var relsName = OpcPathHelper.GetRelationshipPartName(sourceName);
            if (selected.Contains(relsName) && sourceParts.ContainsKey(relsName))
                sourceOwnersByRelsPart.TryAdd(relsName, sourceName);
        }

        var targetParts = target.Preserved.Parts
            .ToDictionary(part => part.PartName, StringComparer.OrdinalIgnoreCase);
        var reservedNames = new HashSet<string>(targetParts.Keys, StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sourceName in selected
                     .Where(sourceName => !sourceOwnersByRelsPart.ContainsKey(sourceName))
                     .OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            var sourcePart = sourceParts[sourceName];
            var sourceRelsName = OpcPathHelper.GetRelationshipPartName(sourceName);
            var hasRels = sourceParts.TryGetValue(sourceRelsName, out var sourceRels)
                && selected.Contains(sourceRelsName);
            var canReuse = targetParts.TryGetValue(sourceName, out var existing)
                && existing.RelationshipType == sourcePart.RelationshipType
                && existing.PackageRelationshipType == sourcePart.PackageRelationshipType
                && existing.Bytes.AsSpan().SequenceEqual(sourcePart.Bytes)
                && (!hasRels || (targetParts.TryGetValue(sourceRelsName, out var existingRels)
                    && existingRels.Bytes.AsSpan().SequenceEqual(sourceRels!.Bytes)));
            if (canReuse)
            {
                names[sourceName] = existing!.PartName;
                if (hasRels)
                    names[sourceRelsName] = sourceRelsName;
                continue;
            }

            var targetName = AllocatePartName(sourceName, reservedNames, hasRels);
            names[sourceName] = targetName;
            reservedNames.Add(targetName);
            if (hasRels)
            {
                var targetRelsName = OpcPathHelper.GetRelationshipPartName(targetName);
                names[sourceRelsName] = targetRelsName;
                reservedNames.Add(targetRelsName);
            }
        }

        foreach (var sourceName in selected.OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            var targetName = names[sourceName];
            if (targetParts.ContainsKey(targetName))
                continue;

            var sourcePart = sourceParts[sourceName];
            var bytes = sourceOwnersByRelsPart.TryGetValue(sourceName, out var sourceOwner)
                ? RewriteRelationshipTargets(sourcePart.Bytes, sourceOwner, names)
                : (byte[])sourcePart.Bytes.Clone();
            target.Preserved.Parts.Add(sourcePart with { PartName = targetName, Bytes = bytes });
            targetParts[targetName] = target.Preserved.Parts[^1];
        }

        foreach (var (extension, contentType) in source.Preserved.ContentTypeDefaults)
            target.Preserved.ContentTypeDefaults.TryAdd(extension, contentType);

        return names;
    }

    private static void RewritePreservedDrawingReferences(
        IEnumerable<Paragraph> paragraphs,
        IReadOnlyDictionary<string, string> partNames)
    {
        foreach (var paragraph in paragraphs)
            foreach (var run in paragraph.Runs)
                if (run.PreservedDrawing is { } drawing)
                    run.PreservedDrawing = new PreservedDrawing(
                        drawing.Xml,
                        drawing.References
                            .Select(reference => partNames.TryGetValue(reference.PreservedPartName, out var partName)
                                ? reference with { PreservedPartName = partName }
                                : reference)
                            .ToArray());
    }

    private static void TransferStyles(
        TextDocument target,
        TextDocument source,
        IReadOnlyList<Table> tables,
        IReadOnlyList<Paragraph> paragraphs,
        IReadOnlyList<string> styleIds,
        IReadOnlyDictionary<int, int> numberingIds)
    {
        var sourceStyles = new Dictionary<string, DocumentStyle>(source.Styles, StringComparer.OrdinalIgnoreCase);
        if (styleIds.Count == 0)
            return;

        var usedIds = new HashSet<string>(target.Styles.Keys, StringComparer.OrdinalIgnoreCase);
        var styleNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var reusedTargetStyleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sourceId in styleIds)
        {
            // Word never allows two styles to share a display name in styles.xml (see
            // StyleManager.FindStyleIdByName's remarks): whenever the target already carries a style under
            // this exact Name — whether that style happens to sit under sourceId itself (the common case
            // for a built-in like Heading1, seeded identically into every document by BuiltInStyles) or
            // under a completely different id (two documents that each independently created a custom
            // style with the same name) — treat it as the same style and reuse the target's own definition
            // rather than importing a shadow copy under sourceId or a synthesized id. Importing the shadow
            // copy would give styles.xml two <w:style> elements sharing one <w:name>, invalid OOXML that
            // real Word collapses unpredictably on reload. This also matches Word's own paste behaviour:
            // pasting content whose style name already exists in the destination reuses the destination's
            // definition. This single name-first lookup is the one rule DocumentCompare's style union
            // applies too, via the same StyleManager.FindStyleIdByName call.
            if (StyleManager.FindStyleIdByName(target, sourceStyles[sourceId].Name) is { } existingTargetId)
            {
                styleNames[sourceId] = existingTargetId;
                reusedTargetStyleIds.Add(sourceId);
                usedIds.Add(existingTargetId);
                continue;
            }

            styleNames[sourceId] = usedIds.Add(sourceId) ? sourceId : AllocateStyleId(sourceId, usedIds);
        }

        foreach (var sourceId in styleIds)
        {
            if (reusedTargetStyleIds.Contains(sourceId))
                continue;

            var sourceStyle = sourceStyles[sourceId];
            target.Styles[styleNames[sourceId]] = new DocumentStyle
            {
                Id = styleNames[sourceId],
                Name = sourceStyle.Name,
                Type = sourceStyle.Type,
                HiddenFromUi = sourceStyle.HiddenFromUi,
                BasedOnStyleId = RemapStyleReference(sourceStyle.BasedOnStyleId, styleNames),
                NextStyleId = RemapStyleReference(sourceStyle.NextStyleId, styleNames),
                LinkedStyleId = RemapStyleReference(sourceStyle.LinkedStyleId, styleNames),
                OutlineLevel = sourceStyle.OutlineLevel,
                Run = sourceStyle.Run,
                Paragraph = sourceStyle.Paragraph with { TabStops = sourceStyle.Paragraph.TabStops.ToArray() },
                TableBorders = sourceStyle.TableBorders,
                PreservedTableStyleXml = RemapPreservedTableStyleXml(sourceStyle.PreservedTableStyleXml, styleNames),
                PreservedNumbering = RemapPreservedNumbering(sourceStyle.PreservedNumbering, numberingIds),
            };
        }

        foreach (var paragraph in paragraphs)
            if (paragraph.StyleId is { } styleId && styleNames.TryGetValue(styleId, out var mappedStyleId))
                paragraph.StyleId = mappedStyleId;
        foreach (var table in tables)
            if (table.TableStyleId is { } styleId && styleNames.TryGetValue(styleId, out var mappedStyleId))
                table.TableStyleId = mappedStyleId;
    }

    private static string? RemapPreservedTableStyleXml(
        string? preservedXml,
        IReadOnlyDictionary<string, string> styleNames)
    {
        if (string.IsNullOrEmpty(preservedXml))
            return null;

        var style = XElement.Parse(preservedXml, LoadOptions.PreserveWhitespace);
        if (style.Attribute(Wordprocessing + "styleId") is { } styleId
            && styleNames.TryGetValue(styleId.Value, out var mappedStyleId))
        {
            styleId.Value = mappedStyleId;
        }

        foreach (var referenceName in new[] { "basedOn", "next", "link" })
        {
            var value = style.Element(Wordprocessing + referenceName)?.Attribute(Wordprocessing + "val");
            if (value is not null && styleNames.TryGetValue(value.Value, out var mappedReference))
                value.Value = mappedReference;
        }

        return style.ToString(SaveOptions.DisableFormatting);
    }

    private static IEnumerable<Table> EnumerateTables(IEnumerable<Block> blocks)
    {
        foreach (var table in blocks.OfType<Table>())
        {
            yield return table;
            foreach (var nested in EnumerateTables(table.Rows.SelectMany(row => row.Cells)
                         .SelectMany(cell => cell.NestedTables)))
                yield return nested;
        }
    }

    private static IReadOnlyList<string> SourceStyleClosure(
        TextDocument source,
        IReadOnlyList<Table> tables,
        IReadOnlyList<Paragraph> paragraphs)
    {
        var sourceStyles = new Dictionary<string, DocumentStyle>(source.Styles, StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddStyle(string? id)
        {
            if (string.IsNullOrEmpty(id) || !sourceStyles.TryGetValue(id, out var style) || !selected.Add(id))
                return;
            result.Add(id);
            AddStyle(style.BasedOnStyleId);
            AddStyle(style.NextStyleId);
            AddStyle(style.LinkedStyleId);
        }

        foreach (var paragraph in paragraphs)
            AddStyle(paragraph.StyleId);
        foreach (var table in tables)
            AddStyle(table.TableStyleId);
        return result;
    }

    private static IReadOnlyDictionary<int, int> TransferPreservedNumbering(
        TextDocument target,
        TextDocument source,
        IReadOnlyList<Paragraph> paragraphs,
        IReadOnlyList<string> sourceStyleIds)
    {
        var referencedNumIds = new HashSet<int>();
        foreach (var paragraph in paragraphs)
            if (paragraph.PreservedNumbering is { } numbering)
                referencedNumIds.Add(numbering.NumId);

        var sourceStyles = new Dictionary<string, DocumentStyle>(source.Styles, StringComparer.OrdinalIgnoreCase);
        foreach (var styleId in sourceStyleIds)
            if (sourceStyles.TryGetValue(styleId, out var style) && style.PreservedNumbering is { } numbering)
                referencedNumIds.Add(numbering.NumId);

        var sourceNumbering = source.Preserved.OriginalNumbering;
        if (referencedNumIds.Count == 0 || sourceNumbering is null)
            return EmptyNumberingIdMap;

        var sourceNums = sourceNumbering.Elements(Wordprocessing + "num")
            .Select(element => (Id: NumberingId(element, Wordprocessing + "numId"), Element: element))
            .Where(item => item.Id is not null && referencedNumIds.Contains(item.Id.Value))
            .Select(item => (Id: item.Id!.Value, item.Element))
            .ToList();
        if (sourceNums.Count == 0)
            return EmptyNumberingIdMap;

        var sourceAbstracts = sourceNumbering.Elements(Wordprocessing + "abstractNum")
            .Select(element => (Id: NumberingId(element, Wordprocessing + "abstractNumId"), Element: element))
            .Where(item => item.Id is not null)
            .ToDictionary(item => item.Id!.Value, item => item.Element);
        var referencedAbstracts = sourceNums
            .Select(item => NumberingId(item.Element.Element(Wordprocessing + "abstractNumId"), Wordprocessing + "val"))
            .Where(id => id is not null && sourceAbstracts.ContainsKey(id.Value))
            .Select(id => id!.Value)
            .Distinct()
            .ToList();
        if (referencedAbstracts.Count == 0)
            return EmptyNumberingIdMap;

        var targetNumbering = target.Preserved.OriginalNumbering ?? new XElement(
            Wordprocessing + "numbering",
            new XAttribute(XNamespace.Xmlns + "w", Wordprocessing.NamespaceName));
        target.Preserved.OriginalNumbering = targetNumbering;
        CopyNumberingNamespaces(sourceNumbering, targetNumbering);

        var usedAbstractIds = targetNumbering.Elements(Wordprocessing + "abstractNum")
            .Select(element => NumberingId(element, Wordprocessing + "abstractNumId"))
            .Where(id => id is not null)
            .Select(id => id!.Value)
            .ToHashSet();
        var usedNumIds = targetNumbering.Elements(Wordprocessing + "num")
            .Select(element => NumberingId(element, Wordprocessing + "numId"))
            .Where(id => id is not null)
            .Select(id => id!.Value)
            .ToHashSet();
        var abstractIdAllocator = new IntegerIdAllocator(usedAbstractIds, firstFreshId: 0);
        var numberIdAllocator = new IntegerIdAllocator(usedNumIds, firstFreshId: 0);
        var abstractIds = new Dictionary<int, int>();
        foreach (var sourceAbstractId in referencedAbstracts)
            abstractIds[sourceAbstractId] = AllocateId(sourceAbstractId, abstractIdAllocator, firstId: 0);

        foreach (var sourceAbstractId in referencedAbstracts)
        {
            var clone = new XElement(sourceAbstracts[sourceAbstractId]);
            clone.SetAttributeValue(Wordprocessing + "abstractNumId", abstractIds[sourceAbstractId]);
            var firstNum = targetNumbering.Elements(Wordprocessing + "num").FirstOrDefault();
            if (firstNum is null)
                targetNumbering.Add(clone);
            else
                firstNum.AddBeforeSelf(clone);
        }

        var numberIds = new Dictionary<int, int>();
        foreach (var (sourceNumId, sourceNum) in sourceNums)
        {
            var sourceAbstractId = NumberingId(sourceNum.Element(Wordprocessing + "abstractNumId"), Wordprocessing + "val");
            if (sourceAbstractId is null || !abstractIds.TryGetValue(sourceAbstractId.Value, out var targetAbstractId))
                continue;

            var targetNumId = AllocateId(sourceNumId, numberIdAllocator, firstId: 0);
            var clone = new XElement(sourceNum);
            clone.SetAttributeValue(Wordprocessing + "numId", targetNumId);
            clone.Element(Wordprocessing + "abstractNumId")!.SetAttributeValue(Wordprocessing + "val", targetAbstractId);
            targetNumbering.Add(clone);
            numberIds[sourceNumId] = targetNumId;
        }

        foreach (var paragraph in paragraphs)
            paragraph.PreservedNumbering = RemapPreservedNumbering(paragraph.PreservedNumbering, numberIds);
        return numberIds;
    }

    private static void CopyNumberingNamespaces(XElement source, XElement target)
    {
        foreach (var attribute in source.Attributes().Where(attribute => attribute.IsNamespaceDeclaration))
        {
            if (attribute.Value == Wordprocessing.NamespaceName
                || target.Attributes().Any(existing => existing.Name == attribute.Name))
                continue;
            target.Add(new XAttribute(attribute));
        }
    }

    private static PreservedNumbering? RemapPreservedNumbering(
        PreservedNumbering? numbering,
        IReadOnlyDictionary<int, int> numberIds) =>
        numbering is { } value && numberIds.TryGetValue(value.NumId, out var mappedNumId)
            ? new PreservedNumbering(mappedNumId, value.Ilvl)
            : numbering;

    private static int? NumberingId(XElement? element, XName attribute) =>
        int.TryParse(element?.Attribute(attribute)?.Value, out var id) ? id : null;

    private static string? RemapStyleReference(string? styleId, IReadOnlyDictionary<string, string> styleNames) =>
        styleId is not null && styleNames.TryGetValue(styleId, out var mappedStyleId)
            ? mappedStyleId
            : styleId;

    private static string AllocateStyleId(string sourceId, HashSet<string> usedIds)
    {
        for (var index = 1; ; index++)
        {
            var candidate = sourceId + "_FreeW" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (usedIds.Add(candidate))
                return candidate;
        }
    }

    private static HashSet<string> BookmarkNamesIn(TextDocument document)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var paragraph in TextDocumentStoryTraversal.EnumerateBlockParagraphs(document.Blocks).Concat(EnumerateAnnotationParagraphs(document)))
            foreach (var name in paragraph.BookmarkNames)
                if (!string.IsNullOrEmpty(name))
                    names.Add(name);
        return names;
    }

    private static void RemapBookmarksAndInternalReferences(
        IReadOnlyList<Paragraph> paragraphs,
        HashSet<string> usedBookmarkNames)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var paragraph in paragraphs)
        {
            for (var index = 0; index < paragraph.BookmarkNames.Count; index++)
            {
                var name = paragraph.BookmarkNames[index];
                if (string.IsNullOrEmpty(name))
                    continue;

                if (!names.TryGetValue(name, out var mapped))
                {
                    mapped = usedBookmarkNames.Add(name)
                        ? name
                        : AllocateBookmarkName(name, usedBookmarkNames);
                    names[name] = mapped;
                }
                paragraph.BookmarkNames[index] = mapped;
            }
        }

        if (names.Count == 0)
            return;

        foreach (var paragraph in paragraphs)
        {
            for (var index = 0; index < paragraph.BookmarkBoundaries.Count; index++)
            {
                var boundary = paragraph.BookmarkBoundaries[index];
                if (boundary.Kind == BookmarkBoundaryKind.Start
                    && boundary.Name is { } boundaryName
                    && names.TryGetValue(boundaryName, out var mappedBoundaryName))
                {
                    paragraph.BookmarkBoundaries[index] = boundary with { Name = mappedBoundaryName };
                }
            }

            foreach (var run in paragraph.Runs)
            {
                if (run.HyperlinkAnchor is { } anchor && names.TryGetValue(anchor, out var mappedAnchor))
                    run.HyperlinkAnchor = mappedAnchor;
                if (run.CrossReference is { Kind: not CrossRefFieldKind.NoteRef } crossReference
                    && names.TryGetValue(crossReference.Target, out var mappedTarget))
                    run.CrossReference = crossReference with { Target = mappedTarget };
            }
        }
    }

    private static string AllocateBookmarkName(string sourceName, HashSet<string> usedNames)
    {
        for (var index = 1; ; index++)
        {
            var suffix = "_FreeW" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var prefixLength = Math.Max(1, 40 - suffix.Length);
            var candidate = sourceName.Length <= prefixLength
                ? sourceName + suffix
                : sourceName[..prefixLength] + suffix;
            if (usedNames.Add(candidate))
                return candidate;
        }
    }

    private static IReadOnlyList<Paragraph> TransferAnnotations(
        TextDocument target,
        TextDocument source,
        IReadOnlyList<Block> clones,
        List<Table> tables)
    {
        var paragraphs = TextDocumentStoryTraversal.EnumerateBlockParagraphs(clones).ToList();
        var footnoteIds = new Dictionary<int, int>();
        var endnoteIds = new Dictionary<int, int>();
        var commentIds = new Dictionary<int, int>();
        var copiedCommentRoots = new HashSet<int>();
        var sourceCommentRootsById = CommentThreadIndex.BuildTopLevelByCommentId(source);
        var usedFootnotes = target.Footnotes.Keys.ToHashSet();
        var usedEndnotes = target.Endnotes.Keys.ToHashSet();
        var usedComments = target.Comments.Values.SelectMany(comment => comment.ThreadInOrder()).Select(comment => comment.Id).ToHashSet();
        var footnoteIdAllocator = new IntegerIdAllocator(usedFootnotes, firstFreshId: 1);
        var endnoteIdAllocator = new IntegerIdAllocator(usedEndnotes, firstFreshId: 1);
        var commentIdAllocator = new IntegerIdAllocator(usedComments, firstFreshId: 0);

        for (var cursor = 0; cursor < paragraphs.Count; cursor++)
        {
            foreach (var run in paragraphs[cursor].Runs)
            {
                if (run.FootnoteId is { } footnoteId
                    && !footnoteIds.ContainsKey(footnoteId)
                    && source.Footnotes.TryGetValue(footnoteId, out var footnote))
                {
                    var mappedId = AllocateId(footnoteId, footnoteIdAllocator, firstId: 1);
                    footnoteIds[footnoteId] = mappedId;
                    Footnote clone;
                    if (footnote.HasOrderedBlocks)
                    {
                        var copiedNote = DocumentModelCloner.CloneFootnote(footnote, RevisionClonePolicy.Preserve);
                        clone = copiedNote.Id == mappedId ? copiedNote : Footnote.FromOrderedBlocks(mappedId, copiedNote.OrderedBlocks!);
                        clone.HasAutomaticReferenceMark = copiedNote.HasAutomaticReferenceMark;
                        // Aliases include every nested paragraph once, for the existing annotation,
                        // style, numbering and preserved-part remapping below; roots remain authoritative.
                        paragraphs.AddRange(clone.Content);
                        tables.AddRange(EnumerateTables(clone.OrderedBlocks!));
                    }
                    else
                    {
                        clone = new Footnote(mappedId) { HasAutomaticReferenceMark = footnote.HasAutomaticReferenceMark };
                        foreach (var content in footnote.Content)
                        {
                            var paragraph = CloneParagraph(content);
                            clone.Content.Add(paragraph);
                            paragraphs.Add(paragraph);
                        }
                    }
                    target.Footnotes[mappedId] = clone;
                }

                if (run.EndnoteId is { } endnoteId
                    && !endnoteIds.ContainsKey(endnoteId)
                    && source.Endnotes.TryGetValue(endnoteId, out var endnote))
                {
                    var mappedId = AllocateId(endnoteId, endnoteIdAllocator, firstId: 1);
                    endnoteIds[endnoteId] = mappedId;
                    Endnote clone;
                    if (endnote.HasOrderedBlocks)
                    {
                        var copiedNote = DocumentModelCloner.CloneEndnote(endnote, RevisionClonePolicy.Preserve);
                        clone = copiedNote.Id == mappedId ? copiedNote : Endnote.FromOrderedBlocks(mappedId, copiedNote.OrderedBlocks!);
                        clone.HasAutomaticReferenceMark = copiedNote.HasAutomaticReferenceMark;
                        paragraphs.AddRange(clone.Content);
                        tables.AddRange(EnumerateTables(clone.OrderedBlocks!));
                    }
                    else
                    {
                        clone = new Endnote(mappedId) { HasAutomaticReferenceMark = endnote.HasAutomaticReferenceMark };
                        foreach (var content in endnote.Content)
                        {
                            var paragraph = CloneParagraph(content);
                            clone.Content.Add(paragraph);
                            paragraphs.Add(paragraph);
                        }
                    }
                    target.Endnotes[mappedId] = clone;
                }

                if (run.CommentId is not { } commentId
                    || !sourceCommentRootsById.TryGetValue(commentId, out var topComment)
                    || !copiedCommentRoots.Add(topComment.Id))
                    continue;

                foreach (var node in topComment.ThreadInOrder())
                    commentIds[node.Id] = AllocateId(node.Id, commentIdAllocator, firstId: 0);
                var copied = CloneComment(topComment, id => commentIds[id], paragraphs);
                target.Comments[copied.Id] = copied;
            }
        }

        foreach (var paragraph in paragraphs)
            foreach (var run in paragraph.Runs)
            {
                if (run.FootnoteId is { } footnoteId && footnoteIds.TryGetValue(footnoteId, out var mappedFootnote))
                    run.FootnoteId = mappedFootnote;
                if (run.EndnoteId is { } endnoteId && endnoteIds.TryGetValue(endnoteId, out var mappedEndnote))
                    run.EndnoteId = mappedEndnote;
                if (run.CommentId is { } commentId && commentIds.TryGetValue(commentId, out var mappedComment))
                    run.CommentId = mappedComment;
            }

        return paragraphs;
    }

    private static int AllocateId(int sourceId, IntegerIdAllocator allocator, int firstId) =>
        sourceId >= firstId && allocator.TryReservePreferred(sourceId)
            ? sourceId
            : allocator.AllocateNext();

    private static void TransferCitationSources(
        TextDocument target,
        TextDocument source,
        IEnumerable<Paragraph> paragraphs)
    {
        var sourceByTag = source.Sources
            .Where(entry => SourceTagIdentity.HasIdentity(entry.Tag))
            .GroupBy(entry => SourceTagIdentity.Canonicalize(entry.Tag), SourceTagIdentity.Comparer)
            .ToDictionary(group => group.Key, group => group.First(), SourceTagIdentity.Comparer);
        if (sourceByTag.Count == 0)
            return;

        var usedTags = new HashSet<string>(SourceTagIdentity.Comparer);
        var targetSourcesByTag = new Dictionary<string, List<Source>>(SourceTagIdentity.Comparer);
        foreach (var entry in target.Sources)
        {
            var tag = SourceTagIdentity.Canonicalize(entry.Tag);
            if (tag.Length == 0)
                continue;

            usedTags.Add(tag);
            if (!targetSourcesByTag.TryGetValue(tag, out var matchingSources))
            {
                matchingSources = [];
                targetSourcesByTag.Add(tag, matchingSources);
            }

            matchingSources.Add(entry);
        }
        var mappings = new Dictionary<string, string>(SourceTagIdentity.Comparer);

        foreach (var run in paragraphs.SelectMany(paragraph => paragraph.Runs))
        {
            if (run.ComplexField is not { Keyword: "CITATION" } field)
                continue;

            var sourceTag = ComplexFieldEngine.Argument(field.Instruction).Trim();
            if (sourceTag.Length == 0 || !sourceByTag.TryGetValue(sourceTag, out var sourceEntry))
                continue;

            if (!mappings.TryGetValue(sourceTag, out var targetTag))
            {
                targetSourcesByTag.TryGetValue(sourceTag, out var matchingTargetSources);
                matchingTargetSources ??= [];
                var equivalent = matchingTargetSources.FirstOrDefault(entry => Citations.SameSource(entry, sourceEntry));
                if (equivalent is not null)
                {
                    targetTag = sourceTag;
                }
                else if (matchingTargetSources.Count == 0)
                {
                    targetTag = sourceTag;
                    AddTargetSource(sourceEntry.CloneWithTag(targetTag), targetTag);
                    usedTags.Add(targetTag);
                }
                else
                {
                    targetTag = AllocateSourceTag(sourceTag, usedTags);
                    AddTargetSource(sourceEntry.CloneWithTag(targetTag), targetTag);
                }

                mappings[sourceTag] = targetTag;
            }

            if (!string.Equals(sourceTag, targetTag, StringComparison.Ordinal))
                run.ComplexField = field with { Instruction = ComplexFieldEngine.ReplaceArgument(field.Instruction, targetTag) };
        }

        void AddTargetSource(Source entry, string tag)
        {
            target.Sources.Add(entry);
            if (!targetSourcesByTag.TryGetValue(tag, out var matchingSources))
            {
                matchingSources = [];
                targetSourcesByTag.Add(tag, matchingSources);
            }

            matchingSources.Add(entry);
        }
    }

    private static string AllocateSourceTag(string sourceTag, HashSet<string> usedTags)
    {
        for (var suffix = 1; ; suffix++)
        {
            var candidate = sourceTag + "_FreeW" + suffix;
            if (usedTags.Add(candidate))
                return candidate;
        }
    }

    private static Comment CloneComment(Comment source, Func<int, int> mapId, List<Paragraph> allParagraphs)
    {
        var clone = new Comment(mapId(source.Id))
        {
            Author = source.Author,
            Initials = source.Initials,
            DateXml = source.DateXml,
            Resolved = source.Resolved,
        };
        foreach (var content in source.Content)
        {
            var paragraph = CloneParagraph(content);
            clone.Content.Add(paragraph);
            allParagraphs.Add(paragraph);
        }
        foreach (var reply in source.Replies)
            clone.Replies.Add(CloneComment(reply, mapId, allParagraphs));
        return clone;
    }

    private static void RewriteAltChunkPartNames(
        IReadOnlyList<Block> clones,
        IReadOnlyDictionary<string, string> partNames)
    {
        if (clones is not IList<Block> mutableBlocks)
            return;

        for (var index = 0; index < mutableBlocks.Count; index++)
        {
            if (mutableBlocks[index] is not AltChunkBlock altChunk
                || !partNames.TryGetValue(altChunk.PreservedPartName, out var partName))
                continue;
            mutableBlocks[index] = new AltChunkBlock(partName)
            {
                BlockContentControl = altChunk.BlockContentControl,
                BlockCustomXml = altChunk.BlockCustomXml
            };
        }
    }

    private static IEnumerable<Paragraph> EnumerateSectionHeaderFooterParagraphs(IEnumerable<Block> blocks)
    {
        foreach (var section in blocks.OfType<Paragraph>().Select(paragraph => paragraph.SectionBreak))
        {
            if (section is null)
                continue;

            foreach (var headerFooter in new[]
            {
                section.HeadersFooters.Header,
                section.HeadersFooters.Footer,
                section.HeadersFooters.EvenHeader,
                section.HeadersFooters.EvenFooter,
                section.HeadersFooters.FirstHeader,
                section.HeadersFooters.FirstFooter
            })
            {
                if (headerFooter is null)
                    continue;

                foreach (var paragraph in headerFooter.Paragraphs)
                    yield return paragraph;
            }
        }
    }

    private static IEnumerable<Paragraph> EnumerateShapeTextParagraphs(IEnumerable<Paragraph> paragraphs)
    {
        var seen = new HashSet<Paragraph>();
        foreach (var paragraph in paragraphs)
        {
            foreach (var shape in paragraph.Runs.SelectMany(EnumerateShapes))
            {
                foreach (var shapeParagraph in EnumerateShapeTextParagraphs(shape, seen))
                    yield return shapeParagraph;
            }
        }
    }

    private static IEnumerable<Paragraph> EnumerateShapeTextParagraphs(Shape shape, ISet<Paragraph> seen)
    {
        foreach (var paragraph in shape.TextParagraphs)
        {
            if (!seen.Add(paragraph))
                continue;

            yield return paragraph;
            foreach (var nestedShape in paragraph.Runs.SelectMany(EnumerateShapes))
            {
                foreach (var nestedParagraph in EnumerateShapeTextParagraphs(nestedShape, seen))
                    yield return nestedParagraph;
            }
        }
    }

    private static IEnumerable<Shape> EnumerateShapes(Run run)
    {
        if (run.Shape is { } shape)
            yield return shape;
        if (run.DrawingGroup is not { } group)
            yield break;

        foreach (var groupShape in EnumerateGroupShapes(group))
            yield return groupShape;
    }

    private static IEnumerable<Shape> EnumerateGroupShapes(DrawingGroup group)
    {
        foreach (var child in group.Children)
        {
            if (child is Shape shape)
                yield return shape;
            else if (child is DrawingGroup nestedGroup)
                foreach (var nestedShape in EnumerateGroupShapes(nestedGroup))
                    yield return nestedShape;
        }
    }

    private static IEnumerable<Paragraph> EnumerateAnnotationParagraphs(TextDocument document)
    {
        foreach (var footnote in document.Footnotes.Values)
            foreach (var paragraph in footnote.Content)
                yield return paragraph;
        foreach (var endnote in document.Endnotes.Values)
            foreach (var paragraph in endnote.Content)
                yield return paragraph;
        foreach (var comment in document.Comments.Values.SelectMany(comment => comment.ThreadInOrder()))
            foreach (var paragraph in comment.Content)
                yield return paragraph;
    }

    private static IEnumerable<string> ReadInternalRelationshipTargets(string ownerPartName, byte[] relsBytes)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(Encoding.UTF8.GetString(relsBytes), LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            yield break;
        }

        var baseDirectory = OpcPathHelper.GetPartDirectoryName(ownerPartName);
        foreach (var relationship in OpcRelationships.Load(document))
        {
            if (relationship.IsExternal || string.IsNullOrWhiteSpace(relationship.Target))
                continue;
            var target = OpcPathHelper.ResolveAbsolutePartName(baseDirectory, relationship.Target);
            if (target is not null)
                yield return target;
        }
    }

    private static byte[] RewriteRelationshipTargets(
        byte[] relsBytes,
        string sourceOwnerPartName,
        IReadOnlyDictionary<string, string> names)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(Encoding.UTF8.GetString(relsBytes), LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            return (byte[])relsBytes.Clone();
        }

        var baseDirectory = OpcPathHelper.GetPartDirectoryName(sourceOwnerPartName);
        foreach (var relationship in document.Root?.Elements(OpcRelationships.Namespace + "Relationship") ?? [])
        {
            if (string.Equals(relationship.Attribute("TargetMode")?.Value, "External", StringComparison.OrdinalIgnoreCase))
                continue;
            var target = relationship.Attribute("Target");
            if (target is null)
                continue;
            var sourceTarget = OpcPathHelper.ResolveAbsolutePartName(baseDirectory, target.Value);
            if (sourceTarget is null || !names.TryGetValue(sourceTarget, out var destinationTarget))
                continue;
            var relativeTarget = OpcPathHelper.GetRelativeZipPath(baseDirectory, destinationTarget);
            target.Value = OpcPathHelper.EscapeRelationshipPathSegments(relativeTarget);
        }

        using var output = new MemoryStream();
        document.Save(output, SaveOptions.DisableFormatting);
        return output.ToArray();
    }

    private static string AllocatePartName(
        string sourceName,
        IReadOnlySet<string> reservedNames,
        bool requiresRelationshipPart)
    {
        if (!reservedNames.Contains(sourceName)
            && (!requiresRelationshipPart || !reservedNames.Contains(OpcPathHelper.GetRelationshipPartName(sourceName))))
            return sourceName;

        var slash = sourceName.LastIndexOf('/');
        var prefix = slash < 0 ? string.Empty : sourceName[..(slash + 1)];
        var fileName = slash < 0 ? sourceName : sourceName[(slash + 1)..];
        var extension = Path.GetExtension(fileName);
        var stem = extension.Length == 0 ? fileName : fileName[..^extension.Length];
        for (var number = 1; ; number++)
        {
            var candidate = $"{prefix}{stem}-freew-import{number}{extension}";
            if (!reservedNames.Contains(candidate)
                && (!requiresRelationshipPart || !reservedNames.Contains(OpcPathHelper.GetRelationshipPartName(candidate))))
                return candidate;
        }
    }
}
