using System.Xml.Linq;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxWriter
{
    private static IEnumerable<HeaderFooterOriginalSource> PreservedHeaderFooterSources(TextDocument document)
    {
        var stores = new[] { document.FinalSectionHeadersFooters }
            .Concat(document.Blocks.OfType<Paragraph>().Where(paragraph => paragraph.SectionBreak is not null)
                .Select(paragraph => paragraph.SectionBreak!.HeadersFooters));
        foreach (var store in stores)
            foreach (var story in new[] { store.Header, store.Footer, store.EvenHeader, store.EvenFooter, store.FirstHeader, store.FirstFooter })
                if (story?.OriginalSource is { } source) yield return source;
    }

    private static void ValidatePreservedHeaderFooterOwnership(TextDocument document)
    {
        var ownedNames = PreservedHeaderFooterSources(document).SelectMany(source => source.PartNames)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (document.Preserved.Parts.Any(part =>
                (part.ContentTypeOverride == HeaderContentType || part.ContentTypeOverride == FooterContentType)
                && !ownedNames.Contains(part.PartName)))
            throw new HeaderFooterIntegrityException("PreservedSourceOwnerRemoved",
                "A preserved header/footer source was detached without an explicit package-graph cleanup.");
    }

    private static void ValidatePreservedHeaderFooterPackagePlan(TextDocument document,
        IReadOnlyList<PreservedPart> parts, XDocument contentTypes)
    {
        var sources = PreservedHeaderFooterSources(document).ToArray();
        if (sources.Length == 0) return;
        var overrides = contentTypes.Root!.Elements(Ct + "Override").ToDictionary(
            element => (string)element.Attribute("PartName")!, element => (string)element.Attribute("ContentType")!, StringComparer.OrdinalIgnoreCase);
        var defaults = contentTypes.Root.Elements(Ct + "Default").ToDictionary(
            element => (string)element.Attribute("Extension")!, element => (string)element.Attribute("ContentType")!, StringComparer.OrdinalIgnoreCase);
        var byName = parts.ToDictionary(part => part.PartName, StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
        {
            if (!source.MatchesParts(parts, document.Preserved.ContentTypeDefaults))
                throw new HeaderFooterIntegrityException("PreservedSourcePolicyConflict",
                    "The output policy would change or remove a preserved header/footer dependency.");
            foreach (var name in source.PartNames)
            {
                var part = byName[name];
                var extension = Path.GetExtension(name).TrimStart('.');
                var expected = part.ContentTypeOverride ?? document.Preserved.ContentTypeDefaults.GetValueOrDefault(extension);
                var actual = overrides.GetValueOrDefault(name) ?? defaults.GetValueOrDefault(extension);
                if (expected is null || !string.Equals(expected, actual, StringComparison.Ordinal))
                    throw new NotSupportedException("The output content-type plan would change a preserved header/footer dependency.");
            }
        }
    }
}
