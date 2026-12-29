using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

// Undo after a save. A save drops the anchor of a picture, shape or text box the user deleted, and
// the saved package becomes the one objects loaded from the file are kept from on the next save. If
// undo then brings the object back, that package no longer has it, and the model can't rebuild all
// of it (a picture's outline, shadow and shape, a shape's effects, its place in a group). So each
// dropped anchor is remembered with the package it came from, and the next save puts it back: the
// writer first writes the object as a new one from the model (so the drawing part and its
// relationships exist even when the sheet had no drawing left), and the remembered anchor then takes
// its place, back inside its group when the group is still there. What the model holds (where it
// sits and how big it is, its name, alt text and link, the image and crop, and edited text) comes
// from the new anchor, so an edit made after the undo is kept; the rest of the formatting comes from
// the remembered one.
internal static partial class XlsxWorksheetDrawingPartMerger
{
    private sealed record RetiredSource(Func<Stream> OpenPackage, string DrawingPath);

    private sealed class RetiredAnchors
    {
        // By the anchor's name in the file (a picture's or renamed object's source name).
        public Dictionary<string, RetiredSource> Sources { get; } = new(StringComparer.Ordinal);

        // Anchors this save dropped, by name, with the drawing part they were in.
        public Dictionary<string, string> DroppedThisSave { get; } = new(StringComparer.Ordinal);

        // Objects brought back by undo that this save writes from their remembered anchor.
        public List<(object Item, string Name)> Restoring { get; } = [];
    }

    private static readonly ConditionalWeakTable<Sheet, RetiredAnchors> Retired = new();

    // Parts copied from an earlier package during one restore, so the ones the model's own parts
    // replaced (an image) can be taken out again. Saves are serialized, so one list is enough.
    [ThreadStatic]
    private static List<string>? copiedParts;

    private static List<string> CopiedParts => copiedParts ??= [];

    private static string? SourceName(PictureModel picture) => picture.SourceXlsxName ?? picture.Name;
    private static string? SourceName(TextBoxModel textBox) => textBox.SourceXlsxName ?? textBox.Name;
    private static string? SourceName(DrawingShapeModel shape) => shape.SourceXlsxName ?? shape.Name;

    /// <summary>
    /// Before a full save: an object loaded from the file whose anchor an earlier save dropped (it
    /// was deleted, then brought back by undo) is written as a new object for this save, so the
    /// writer gives the drawing part a place for it. Disposing puts the flags back.
    /// </summary>
    internal static IDisposable BeginRetiredAnchorSave(Workbook workbook)
    {
        var changed = new List<Action>();
        foreach (var sheet in workbook.Sheets)
        {
            if (!Retired.TryGetValue(sheet, out var retired))
                continue;

            retired.DroppedThisSave.Clear();
            retired.Restoring.Clear();
            if (retired.Sources.Count == 0)
                continue;

            foreach (var picture in sheet.Pictures)
            {
                if (picture.IsSourceLoaded && SourceName(picture) is { } name && retired.Sources.ContainsKey(name))
                {
                    picture.IsSourceLoaded = false;
                    retired.Restoring.Add((picture, name));
                    changed.Add(() => picture.IsSourceLoaded = true);
                }
            }

            foreach (var textBox in sheet.TextBoxes)
            {
                if (textBox.IsSourceLoaded && SourceName(textBox) is { } name && retired.Sources.ContainsKey(name))
                {
                    textBox.IsSourceLoaded = false;
                    retired.Restoring.Add((textBox, name));
                    changed.Add(() => textBox.IsSourceLoaded = true);
                }
            }

            foreach (var shape in sheet.DrawingShapes)
            {
                if (shape.IsSourceLoaded && SourceName(shape) is { } name && retired.Sources.ContainsKey(name))
                {
                    shape.IsSourceLoaded = false;
                    retired.Restoring.Add((shape, name));
                    changed.Add(() => shape.IsSourceLoaded = true);
                }
            }
        }

        return new Restore(changed);
    }

    private sealed class Restore(List<Action> actions) : IDisposable
    {
        public void Dispose() => actions.ForEach(action => action());
    }

    internal static bool HasRetiredAnchorsToRestore(Workbook workbook) =>
        workbook.Sheets.Any(sheet => Retired.TryGetValue(sheet, out var retired) && retired.Restoring.Count > 0);

    /// <summary>
    /// After a full save succeeded: the anchors it dropped are remembered with the package they
    /// came from, and the ones it put back are in the new package, so they are forgotten.
    /// </summary>
    internal static void CommitRetiredAnchors(Workbook workbook, Func<Stream>? openPreviousPackage)
    {
        foreach (var sheet in workbook.Sheets)
        {
            if (!Retired.TryGetValue(sheet, out var retired))
                continue;

            foreach (var (_, name) in retired.Restoring)
                retired.Sources.Remove(name);
            if (openPreviousPackage is not null)
            {
                foreach (var (name, drawingPath) in retired.DroppedThisSave)
                    retired.Sources[name] = new RetiredSource(openPreviousPackage, drawingPath);
            }

            retired.DroppedThisSave.Clear();
            retired.Restoring.Clear();
        }
    }

    private static void NoteDroppedAnchor(Sheet sheet, string name, string sourceDrawingPath) =>
        Retired.GetOrCreateValue(sheet).DroppedThisSave[name] = sourceDrawingPath;

    private static string? MemberName(XElement member, XNamespace xdr) =>
        member.Elements()
            .FirstOrDefault(element => element.Name.Namespace == xdr && element.Name.LocalName.StartsWith("nv", StringComparison.Ordinal))?
            .Element(xdr + "cNvPr")?.Attribute("name")?.Value;

    private static bool IsGroupMember(XElement element, XNamespace xdr) =>
        element.Name != xdr + "nvGrpSpPr" && element.Name != xdr + "grpSpPr";

    /// <summary>Puts each object this save brings back by undo at its remembered anchor.</summary>
    private static void RestoreRetiredAnchors(
        Sheet sheet,
        ZipArchive targetArchive,
        string targetDrawingPath,
        XNamespace relNs,
        XNamespace packageRelNs)
    {
        if (!Retired.TryGetValue(sheet, out var retired) || retired.Restoring.Count == 0 ||
            targetArchive.GetEntry(targetDrawingPath) is not { } targetEntry)
        {
            return;
        }

        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        var targetXml = XlsxPackageXmlEditor.LoadXml(targetEntry);
        if (targetXml.Root is not { } targetRoot)
            return;

        CopiedParts.Clear();
        var changed = false;
        var items = retired.Restoring.ToDictionary(item => item.Name, item => item.Item, StringComparer.Ordinal);
        foreach (var bySource in retired.Restoring.GroupBy(item => retired.Sources[item.Name]))
        {
            var source = bySource.Key;
            var names = bySource.Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
            using var oldStream = source.OpenPackage();
            using var oldArchive = new ZipArchive(oldStream, ZipArchiveMode.Read);
            if (oldArchive.GetEntry(source.DrawingPath) is not { } oldEntry ||
                XlsxPackageXmlEditor.LoadXml(oldEntry).Root is not { } oldRoot)
            {
                continue;
            }

            var rebuiltGroups = new HashSet<XElement>();
            foreach (var name in names)
            {
                var fresh = targetRoot.Elements().FirstOrDefault(anchor => ReadFirstNonVisualPropertyName(anchor, xdr) == name);
                var topLevel = oldRoot.Elements().FirstOrDefault(anchor =>
                    anchor.Element(xdr + "grpSp") is null && ReadFirstNonVisualPropertyName(anchor, xdr) == name);
                if (topLevel is not null)
                {
                    var copy = CopyWithRelationships(topLevel, oldArchive, source.DrawingPath, targetArchive, targetDrawingPath, relNs, packageRelNs);
                    if (fresh is not null)
                    {
                        TakeModelPartsOfAnchor(sheet, items[name], copy, fresh, xdr);
                        fresh.ReplaceWith(copy);
                    }
                    else
                        targetRoot.Add(copy);
                    changed = true;
                    continue;
                }

                var member = oldRoot.Descendants(xdr + "grpSp").SelectMany(group => group.Elements())
                    .FirstOrDefault(element => !IsGroupMember(element, xdr) ? false : element.Name != xdr + "grpSp" && MemberName(element, xdr) == name);
                if (member?.Parent is not { } oldGroup)
                    continue;

                var oldAnchor = oldGroup.AncestorsAndSelf().Last(element => element.Parent == oldRoot);
                if (rebuiltGroups.Contains(oldAnchor))
                {
                    // Already back with the group this save rebuilt.
                    fresh?.Remove();
                    changed = true;
                    continue;
                }

                var groupName = oldGroup.Element(xdr + "nvGrpSpPr")?.Element(xdr + "cNvPr")?.Attribute("name")?.Value;
                var targetGroup = groupName is null ? null : targetRoot.Descendants(xdr + "grpSp")
                    .FirstOrDefault(group => group.Element(xdr + "nvGrpSpPr")?.Element(xdr + "cNvPr")?.Attribute("name")?.Value == groupName);
                if (targetGroup is not null)
                {
                    // Back into its group, after the member it followed.
                    var memberCopy = CopyWithRelationships(member, oldArchive, source.DrawingPath, targetArchive, targetDrawingPath, relNs, packageRelNs);
                    if (ObjectOf(fresh, xdr) is { } freshMember)
                        TakeModelParts(memberCopy, freshMember, xdr, withPlacement: false);
                    var previous = member.ElementsBeforeSelf().Reverse()
                        .Select(sibling => IsGroupMember(sibling, xdr) ? MemberName(sibling, xdr) : null)
                        .Where(siblingName => siblingName is not null)
                        .Select(siblingName => targetGroup.Elements().FirstOrDefault(element => IsGroupMember(element, xdr) && MemberName(element, xdr) == siblingName))
                        .FirstOrDefault(element => element is not null);
                    if (previous is not null)
                        previous.AddAfterSelf(memberCopy);
                    else if (targetGroup.Element(xdr + "grpSpPr") is { } groupProperties)
                        groupProperties.AddAfterSelf(memberCopy);
                    else
                        targetGroup.Add(memberCopy);
                    fresh?.Remove();
                    changed = true;
                    continue;
                }

                // The whole group was deleted: bring it back with the members being restored.
                rebuiltGroups.Add(oldAnchor);

                var groupCopy = CopyWithRelationships(oldAnchor, oldArchive, source.DrawingPath, targetArchive, targetDrawingPath, relNs, packageRelNs);
                if (groupCopy.Element(xdr + "grpSp") is { } copiedGroup)
                {
                    KeepOnlyGroupMembers(copiedGroup, names, xdr);
                    foreach (var copiedMember in copiedGroup.Descendants().Where(element => element.Parent?.Name == xdr + "grpSp" && element.Name != xdr + "grpSp" && IsGroupMember(element, xdr)).ToList())
                    {
                        if (MemberName(copiedMember, xdr) is { } memberName &&
                            ObjectOf(targetRoot.Elements().FirstOrDefault(anchor => ReadFirstNonVisualPropertyName(anchor, xdr) == memberName), xdr) is { } freshMember)
                        {
                            TakeModelParts(copiedMember, freshMember, xdr, withPlacement: false);
                        }
                    }
                }
                if (fresh is not null)
                    fresh.ReplaceWith(groupCopy);
                else
                    targetRoot.Add(groupCopy);
                changed = true;
            }
        }

        if (!changed)
            return;

        EnsureUniqueDrawingObjectIds(targetRoot);
        XlsxPackageXmlEditor.ReplaceXml(targetArchive, targetDrawingPath, targetXml);
        PruneUnreferencedDrawingRelationships(targetArchive, targetDrawingPath, targetRoot, relNs, packageRelNs);

        // A copied part no relationship of this drawing points at any more is not needed.
        var relsEntry = targetArchive.GetEntry(XlsxPackagePath.GetRelationshipPartPath(targetDrawingPath));
        var targets = relsEntry is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : (XlsxPackageXmlEditor.LoadXml(relsEntry).Root?.Elements(packageRelNs + "Relationship") ?? [])
                .Where(rel => !string.Equals(rel.Attribute("TargetMode")?.Value, "External", StringComparison.OrdinalIgnoreCase))
                .Select(rel => XlsxPackagePath.ResolveRelationshipTarget(targetDrawingPath, rel.Attribute("Target")?.Value ?? ""))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var part in CopiedParts.Where(part => !targets.Contains(part)))
            targetArchive.GetEntry(part)?.Delete();
        CopiedParts.Clear();
    }

    // The object (pic, sp, cxnSp) of a top-level anchor.
    private static XElement? ObjectOf(XElement? anchor, XNamespace xdr) =>
        anchor?.Elements().FirstOrDefault(element =>
            element.Name == xdr + "pic" || element.Name == xdr + "sp" || element.Name == xdr + "cxnSp");

    // Where the anchor sits comes from the model, written into the remembered anchor the way an
    // object kept from the file is (so it keeps its kind: how it moves and sizes with cells).
    private static void TakeModelPartsOfAnchor(Sheet sheet, object item, XElement remembered, XElement fresh, XNamespace xdr)
    {
        switch (item)
        {
            case PictureModel picture:
                XlsxSourceDrawingGeometryRewriter.RewriteAnchorGeometry(remembered, sheet, picture.Anchor, picture.Width, picture.Height,
                    picture.AnchorOffsetX, picture.AnchorOffsetY, picture.SourceLoadedWidthPixels, picture.SourceLoadedHeightPixels);
                break;
            case TextBoxModel textBox:
                XlsxSourceDrawingGeometryRewriter.RewriteAnchorGeometry(remembered, sheet, textBox.Anchor, textBox.Width, textBox.Height,
                    textBox.AnchorOffsetX, textBox.AnchorOffsetY, textBox.SourceLoadedWidthPixels, textBox.SourceLoadedHeightPixels);
                break;
            case DrawingShapeModel shape:
                XlsxSourceDrawingGeometryRewriter.RewriteAnchorGeometry(remembered, sheet, shape.Anchor, shape.Width, shape.Height,
                    shape.AnchorOffsetX, shape.AnchorOffsetY, shape.SourceLoadedWidthPixels, shape.SourceLoadedHeightPixels);
                break;
        }

        if (ObjectOf(remembered, xdr) is { } rememberedObject && ObjectOf(fresh, xdr) is { } freshObject)
            TakeModelParts(rememberedObject, freshObject, xdr, withPlacement: true);
    }

    // What the model holds of the object itself: its name, alt text and link (cNvPr), its size,
    // rotation and flips when it is not inside a group (a member's place is in the group's
    // coordinates), the image and crop, and its text when that was edited.
    private static void TakeModelParts(XElement remembered, XElement fresh, XNamespace xdr, bool withPlacement)
    {
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var rememberedProperties = remembered.Elements().FirstOrDefault(element => element.Name.LocalName.StartsWith("nv", StringComparison.Ordinal))?.Element(xdr + "cNvPr");
        var freshProperties = fresh.Elements().FirstOrDefault(element => element.Name.LocalName.StartsWith("nv", StringComparison.Ordinal))?.Element(xdr + "cNvPr");
        if (rememberedProperties is not null && freshProperties is not null)
        {
            var id = rememberedProperties.Attribute("id")?.Value;
            var copy = new XElement(freshProperties);
            if (id is not null)
                copy.SetAttributeValue("id", id);
            rememberedProperties.ReplaceWith(copy);
        }

        // Size, rotation and flips; a:off follows the anchor, so it stays.
        if (withPlacement &&
            remembered.Element(xdr + "spPr")?.Element(a + "xfrm") is { } rememberedTransform &&
            fresh.Element(xdr + "spPr")?.Element(a + "xfrm") is { } freshTransform)
        {
            foreach (var attribute in new[] { "rot", "flipH", "flipV" })
                rememberedTransform.SetAttributeValue(attribute, freshTransform.Attribute(attribute)?.Value);
            if (freshTransform.Element(a + "ext") is { } freshExtent && rememberedTransform.Element(a + "ext") is { } rememberedExtent)
                rememberedExtent.ReplaceWith(new XElement(freshExtent));
        }

        if (remembered.Element(xdr + "blipFill") is { } rememberedFill && fresh.Element(xdr + "blipFill") is { } freshFill)
            rememberedFill.ReplaceWith(new XElement(freshFill));

        if (remembered.Element(xdr + "txBody") is { } rememberedText && fresh.Element(xdr + "txBody") is { } freshText &&
            !string.Equals(PlainText(rememberedText, a), PlainText(freshText, a), StringComparison.Ordinal))
        {
            rememberedText.ReplaceWith(new XElement(freshText));
        }
    }

    private static string PlainText(XElement body, XNamespace a) =>
        string.Join("\n", body.Elements(a + "p").Select(paragraph => string.Concat(paragraph.Descendants(a + "t").Select(text => text.Value))));

    // Keeps only the named members (and nested groups that still have one).
    private static bool KeepOnlyGroupMembers(XElement group, IReadOnlySet<string> names, XNamespace xdr)
    {
        foreach (var member in group.Elements().Where(element => IsGroupMember(element, xdr)).ToList())
        {
            if (member.Name == xdr + "grpSp")
            {
                if (!KeepOnlyGroupMembers(member, names, xdr))
                    member.Remove();
            }
            else if (MemberName(member, xdr) is not { } name || !names.Contains(name))
            {
                member.Remove();
            }
        }

        return group.Elements().Any(element => IsGroupMember(element, xdr));
    }

    // Copies an anchor or group member, with the parts its relationships point at (an image), from
    // the earlier package into the drawing being saved.
    private static XElement CopyWithRelationships(
        XElement element,
        ZipArchive sourceArchive,
        string sourceDrawingPath,
        ZipArchive targetArchive,
        string targetDrawingPath,
        XNamespace relNs,
        XNamespace packageRelNs)
    {
        var copy = new XElement(element);
        var ids = copy.DescendantsAndSelf().Attributes().Where(attribute => attribute.Name.Namespace == relNs)
            .Select(attribute => attribute.Value).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0)
            return copy;

        var sourceRels = sourceArchive.GetEntry(XlsxPackagePath.GetRelationshipPartPath(sourceDrawingPath)) is { } sourceRelsEntry
            ? XlsxPackageXmlEditor.LoadXml(sourceRelsEntry).Root
            : null;
        var targetRelsPath = XlsxPackagePath.GetRelationshipPartPath(targetDrawingPath);
        var targetRelsXml = targetArchive.GetEntry(targetRelsPath) is { } targetRelsEntry
            ? XlsxPackageXmlEditor.LoadXml(targetRelsEntry)
            : new XDocument(new XElement(packageRelNs + "Relationships"));
        var targetRels = targetRelsXml.Root!;
        var usedIds = targetRels.Elements(packageRelNs + "Relationship")
            .Select(rel => rel.Attribute("Id")?.Value).Where(id => id is not null).Select(id => id!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            var relationship = sourceRels?.Elements(packageRelNs + "Relationship")
                .FirstOrDefault(rel => string.Equals(rel.Attribute("Id")?.Value, id, StringComparison.Ordinal));
            var type = relationship?.Attribute("Type")?.Value;
            var target = relationship?.Attribute("Target")?.Value;
            if (type is null || target is null)
                continue;

            var mode = relationship!.Attribute("TargetMode")?.Value;
            var external = string.Equals(mode, "External", StringComparison.OrdinalIgnoreCase);
            string newTarget;
            if (external)
            {
                newTarget = target;
            }
            else
            {
                var sourcePartPath = XlsxPackagePath.ResolveRelationshipTarget(sourceDrawingPath, target);
                if (sourceArchive.GetEntry(sourcePartPath) is not { } sourcePart)
                    continue;

                var targetPartPath = CopyPart(sourceArchive, sourcePart, sourcePartPath, targetArchive);
                newTarget = XlsxPackagePath.GetRelationshipTarget(targetDrawingPath, targetPartPath);
            }

            var newId = NextPreservedRelationshipId(usedIds);
            usedIds.Add(newId);
            targetRels.Add(new XElement(packageRelNs + "Relationship",
                new XAttribute("Id", newId),
                new XAttribute("Type", type),
                new XAttribute("Target", newTarget),
                mode is null ? null : new XAttribute("TargetMode", mode)));
            map[id] = newId;
        }

        XlsxPackageXmlEditor.ReplaceXml(targetArchive, targetRelsPath, targetRelsXml);
        RemapRelationshipReferences(copy, relNs, map);
        return copy;
    }

    // An image part keeps its path when the saved package has none there or the same bytes;
    // otherwise it gets a free name beside it. Its content type comes along when the package has
    // none for it.
    private static string CopyPart(ZipArchive sourceArchive, ZipArchiveEntry sourcePart, string sourcePartPath, ZipArchive targetArchive)
    {
        byte[] bytes;
        using (var stream = sourcePart.Open())
        using (var buffer = new MemoryStream())
        {
            stream.CopyTo(buffer);
            bytes = buffer.ToArray();
        }

        var path = sourcePartPath;
        if (targetArchive.GetEntry(path) is { } existing)
        {
            using var existingStream = existing.Open();
            using var existingBuffer = new MemoryStream();
            existingStream.CopyTo(existingBuffer);
            if (existingBuffer.ToArray().AsSpan().SequenceEqual(bytes))
                return path;

            var directory = path[..(path.LastIndexOf('/') + 1)];
            var extension = Path.GetExtension(path);
            var stem = Path.GetFileNameWithoutExtension(path);
            var index = 1;
            do
            {
                path = $"{directory}{stem}_{index++}{extension}";
            }
            while (targetArchive.GetEntry(path) is not null);
        }

        using (var output = targetArchive.CreateEntry(path).Open())
            output.Write(bytes);
        CopiedParts.Add(path);
        EnsureContentType(sourceArchive, sourcePartPath, targetArchive, path);
        return path;
    }

    private static void EnsureContentType(ZipArchive sourceArchive, string sourcePartPath, ZipArchive targetArchive, string targetPartPath)
    {
        const string ContentTypesPath = "[Content_Types].xml";
        if (targetArchive.GetEntry(ContentTypesPath) is not { } targetEntry ||
            sourceArchive.GetEntry(ContentTypesPath) is not { } sourceEntry)
        {
            return;
        }

        var targetXml = XlsxPackageXmlEditor.LoadXml(targetEntry);
        var sourceRoot = XlsxPackageXmlEditor.LoadXml(sourceEntry).Root;
        if (targetXml.Root is not { } targetRoot || sourceRoot is null)
            return;

        var ns = targetRoot.Name.Namespace;
        var extension = Path.GetExtension(targetPartPath).TrimStart('.');
        bool HasDefault(XElement root) => root.Elements(ns + "Default")
            .Any(element => string.Equals(element.Attribute("Extension")?.Value, extension, StringComparison.OrdinalIgnoreCase));
        if (HasDefault(targetRoot) || targetRoot.Elements(ns + "Override")
                .Any(element => string.Equals(element.Attribute("PartName")?.Value, "/" + targetPartPath, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var sourceOverride = sourceRoot.Elements(ns + "Override")
            .FirstOrDefault(element => string.Equals(element.Attribute("PartName")?.Value, "/" + sourcePartPath, StringComparison.OrdinalIgnoreCase));
        var sourceDefault = sourceRoot.Elements(ns + "Default")
            .FirstOrDefault(element => string.Equals(element.Attribute("Extension")?.Value, extension, StringComparison.OrdinalIgnoreCase));
        if (sourceOverride?.Attribute("ContentType")?.Value is { } overrideType)
            targetRoot.Add(new XElement(ns + "Override", new XAttribute("PartName", "/" + targetPartPath), new XAttribute("ContentType", overrideType)));
        else if (sourceDefault is not null)
            targetRoot.AddFirst(new XElement(sourceDefault));
        else
            return;

        XlsxPackageXmlEditor.ReplaceXml(targetArchive, ContentTypesPath, targetXml);
    }
}
