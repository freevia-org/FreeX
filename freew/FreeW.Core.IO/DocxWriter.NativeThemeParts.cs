using System.Xml.Linq;
using Free.Shared.Opc;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxWriter
{
    private static void WriteNativeThemePart(System.IO.Compression.ZipArchive archive, string entryPath, XDocument document)
    {
        // XML Base/MC provenance can include xml:space="preserve". Do not invent indentation text.
        Free.Shared.IO.XmlTextSanitizer.SanitizeInPlace(document);
        using var output = new MemoryStream();
        document.Save(output, SaveOptions.DisableFormatting);
        WriteBinaryPart(archive, entryPath, output.ToArray());
    }

    // Pure package planning must precede both destination creation and data-binding publication.
    private static (string PartName, XDocument Theme, IReadOnlyList<PreservedPart> Parts, IReadOnlyList<PreservedPart> ThemeParts)
        PrepareNativeThemeWrite(TextDocument document, DocxWriteOptions options)
    {
        var parts = options.IncludeMacroParts ? (IReadOnlyList<PreservedPart>)document.Preserved.Parts
            : document.Preserved.Parts.Where(part => !DocxWriteOptions.IsMacroPart(part.PartName)).ToList();
        parts = RemoveCurrentBibliographyCustomXml(parts);
        var reserved = parts.Select(part => "/" + OpcPathHelper.NormalizeZipEntryPath(part.PartName))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var destination = ThemePartName;
        for (var index = 2; reserved.Contains(destination)
            || reserved.Contains(OpcPathHelper.GetRelationshipPartName(destination)); index++)
            destination = $"/word/theme/theme{index}.xml";
        var theme = BuildTheme(document.Theme, destination);
        var planned = PlanNativeThemeParts(document.Theme, theme, parts, destination);
        return (destination, theme, parts, planned.Skip(parts.Count).ToArray());
    }

    // Theme-owned graphs follow the same capture/name-map/own-rels protocol as preserved drawings.
    // They stay on the immutable theme value so applying a theme to another document carries its graph.
    private static IReadOnlyList<PreservedPart> PlanNativeThemeParts(
        DocumentTheme theme, XDocument themeDocument, IReadOnlyList<PreservedPart> existing, string destinationRoot)
    {
        var reserved = existing.Select(part => "/" + OpcPathHelper.NormalizeZipEntryPath(part.PartName)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var destinationRootRels = OpcPathHelper.GetRelationshipPartName(destinationRoot);
        var source = theme.NativeResources.Select(resource => resource.CopyPart())
            .ToDictionary(part => PartName(part.PartName), StringComparer.OrdinalIgnoreCase);
        var references = themeDocument.Descendants().Attributes()
            .Where(attribute => attribute.Name.Namespace == R && attribute.Name.LocalName is "embed" or "link" or "id")
            .Select(attribute => attribute.Value).Distinct(StringComparer.Ordinal).ToArray();
        if (source.Count == 0)
        {
            if (references.Length != 0) throw new InvalidDataException("The native theme has references without its relationship graph.");
            return existing;
        }
        var sourceRoot = PartName(theme.NativeThemePartName ?? ThemePartName);
        var sourceRootRels = OpcPathHelper.GetRelationshipPartName(sourceRoot);
        if (!source.TryGetValue(sourceRootRels, out var rootRelationships))
            throw new InvalidDataException("The native theme relationship part is missing.");
        var rootRelsXml = Relationships(rootRelationships.Bytes);
        var rootIds = rootRelsXml.Root!.Elements(OpcRelationships.Namespace + "Relationship")
            .Select(relationship => (string?)relationship.Attribute("Id")).ToHashSet(StringComparer.Ordinal);
        if (references.Any(reference => !rootIds.Contains(reference)))
            throw new InvalidDataException("A native theme reference has no matching relationship.");

        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [sourceRootRels] = sourceRoot };
        foreach (var name in source.Keys)
        {
            var rels = OpcPathHelper.GetRelationshipPartName(name);
            if (source.ContainsKey(rels)) owners[rels] = name;
        }
        reserved.Add(destinationRoot); reserved.Add(destinationRootRels);
        foreach (var fixedPart in new[]
        {
            "/[Content_Types].xml", "/_rels/.rels", "/docProps/core.xml", "/docProps/app.xml", "/docProps/custom.xml",
            "/word/document.xml", "/word/styles.xml", "/word/settings.xml", "/word/numbering.xml", "/word/footnotes.xml",
            "/word/endnotes.xml", "/word/comments.xml", "/word/commentsExtended.xml", "/word/bibliography.xml", "/word/fontTable.xml",
        })
        {
            reserved.Add(fixedPart); reserved.Add(OpcPathHelper.GetRelationshipPartName(fixedPart));
        }
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [sourceRoot] = destinationRoot, [sourceRootRels] = destinationRootRels,
        };
        foreach (var name in source.Keys.Where(name => !owners.ContainsKey(name) && !string.Equals(name, sourceRoot, StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            var hasRelationships = source.ContainsKey(OpcPathHelper.GetRelationshipPartName(name));
            // Retain original directories for opaque XML's own relative context. Rename only a real
            // collision, including fixed writer outputs and collectors with deterministic names.
            var baseName = name;
            var candidate = baseName; var index = 0;
            while (reserved.Contains(candidate) || DeterministicWriterPart(candidate)
                || hasRelationships && reserved.Contains(OpcPathHelper.GetRelationshipPartName(candidate)))
            {
                var extension = Path.GetExtension(baseName);
                candidate = baseName[..^extension.Length] + "-freew-theme" + ++index + extension;
            }
            names[name] = candidate; reserved.Add(candidate);
            if (hasRelationships)
            {
                var rels = OpcPathHelper.GetRelationshipPartName(candidate);
                names[OpcPathHelper.GetRelationshipPartName(name)] = rels; reserved.Add(rels);
            }
        }
        var result = existing.ToList();
        foreach (var pair in source.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(pair.Key, sourceRoot, StringComparison.OrdinalIgnoreCase)) continue;
            if (!names.TryGetValue(pair.Key, out var destination))
                throw new InvalidDataException("A native theme satellite relationship has no package owner.");
            var part = pair.Value;
            var bytes = part.Bytes;
            if (owners.TryGetValue(pair.Key, out var owner))
            {
                var relationships = Relationships(bytes); var changed = false;
                foreach (var relationship in relationships.Root!.Elements(OpcRelationships.Namespace + "Relationship"))
                {
                    if (string.Equals((string?)relationship.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)) continue;
                    var target = relationship.Attribute("Target") ?? throw new InvalidDataException("A native theme relationship has no target.");
                    var original = "/" + OpcPathHelper.ResolveRelationshipTargetZipPath(OpcPathHelper.GetDirectoryName(owner), target.Value);
                    if (!names.TryGetValue(original, out var relocated))
                        throw new InvalidDataException("A native theme relationship targets a missing captured part.");
                    var hash = target.Value.IndexOf('#');
                    var fragment = hash >= 0 ? target.Value[hash..] : "";
                    var rewritten = OpcPathHelper.EscapeRelationshipPathSegments(OpcPathHelper.GetRelativeZipPath(
                        OpcPathHelper.GetDirectoryName(names[owner]), relocated)) + fragment;
                    changed |= target.Value != rewritten; target.Value = rewritten;
                }
                if (changed)
                {
                    using var output = new MemoryStream(); relationships.Save(output, SaveOptions.DisableFormatting); bytes = output.ToArray();
                }
            }
            if (part.ContentTypeOverride is null && !destination.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("A native theme resource has no content type.");
            result.Add(part with { PartName = destination, Bytes = bytes, RelationshipType = null, PackageRelationshipType = null });
        }
        return result;

        static bool DeterministicWriterPart(string name)
        {
            var stem = Path.GetFileNameWithoutExtension(name);
            string[] prefixes = name.StartsWith("/word/diagrams/", StringComparison.OrdinalIgnoreCase)
                ? new[] { "data", "layout", "quickStyle", "colors", "drawing" }
                : name.StartsWith("/word/fonts/", StringComparison.OrdinalIgnoreCase) ? new[] { "font" } : [];
            return prefixes.Any(prefix => stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && stem.Length > prefix.Length && stem[prefix.Length..].All(char.IsDigit));
        }

        static string PartName(string value)
        {
            var normalized = "/" + OpcPathHelper.NormalizeZipEntryPath(value);
            if (normalized != value || value.Contains('\\') || value.IndexOfAny([':', '?', '#']) >= 0)
                throw new InvalidDataException("A native theme resource must use a normalized package part name.");
            return normalized;
        }
        static XDocument Relationships(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var xml = OpcXml.LoadXml(stream, LoadOptions.PreserveWhitespace);
            if (xml.Root?.Name != OpcRelationships.Namespace + "Relationships")
                throw new InvalidDataException("Invalid native theme relationship XML.");
            var ids = xml.Root!.Elements(OpcRelationships.Namespace + "Relationship").Select(relationship => (string?)relationship.Attribute("Id")).ToArray();
            if (ids.Any(string.IsNullOrEmpty) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
                throw new InvalidDataException("Native theme relationship identities must be unique and nonempty.");
            return xml;
        }
    }
}
