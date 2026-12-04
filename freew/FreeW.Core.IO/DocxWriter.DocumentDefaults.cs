using System.Xml.Linq;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxWriter
{
    private static bool ShouldWriteLineSpacing(ParagraphFormatting formatting)
    {
        if (formatting.LineSpacingIsSet) return true;
        if (formatting.InheritedLineSpacing.HasValue)
            return !formatting.InheritedLineSpacing.Matches(formatting);
        // Preserve legacy programmatic setters that supply a value without a presence flag.
        return formatting.LineRule != LineSpacingRule.Multiple
            || Math.Abs(formatting.LineSpacing - ParagraphFormatting.Default.LineSpacing) > 0.0001;
    }

    internal static PreservedDocumentDefaults CaptureDocumentDefaultsSource(TextDocument document, XElement? original) =>
        new(original, BuildDocDefaultRunProperties(document.DefaultRun), BuildDocDefaultParagraphProperties(document.DefaultParagraph));

    private static XElement? BuildDocumentDefaults(TextDocument document)
    {
        var run = BuildDocDefaultRunProperties(document.DefaultRun);
        var paragraph = BuildDocDefaultParagraphProperties(document.DefaultParagraph);
        if (document.Preserved.DocumentDefaults is not { } source)
        {
            return run is null && paragraph is null ? null : new XElement(W + "docDefaults",
                run is null ? null : new XElement(W + "rPrDefault", run),
                paragraph is null ? null : new XElement(W + "pPrDefault", paragraph));
        }

        var root = source.Original is null ? new XElement(W + "docDefaults") : new XElement(source.Original);
        // Normalize only an already-authored run component to the established known baseline before
        // applying edits. This keeps literal/theme resolution and highlight fallbacks compatible.
        NormalizeAuthoredRunDefaults(root, source.RunProjection);
        OverlayComponent(root, "rPrDefault", "rPr", source.RunProjection, run);
        OverlayComponent(root, "pPrDefault", "pPr", source.ParagraphProjection, paragraph);
        NormalizeAuthoredRunDefaults(root, run);
        return source.Original is null && !root.HasAttributes && !root.Nodes().Any() ? null : root;
    }

    private static void NormalizeAuthoredRunDefaults(XElement root, XElement? known)
    {
        if (known is null || root.Element(W + "rPrDefault")?.Element(W + "rPr") is not { } existing) return;
        var literalReady = new XElement(existing);
        // These are known mutually exclusive font attributes. Keep the legacy resolved-literal
        // projection against the theme part the writer emits, while retaining unmodeled attributes.
        var fonts = literalReady.Element(W + "rFonts"); var canonicalFonts = known.Element(W + "rFonts");
        foreach (var pair in new[] { ("ascii", "asciiTheme"), ("hAnsi", "hAnsiTheme"),
                     ("eastAsia", "eastAsiaTheme"), ("cs", "cstheme") })
            if (canonicalFonts?.Attribute(W + pair.Item1) is not null) fonts?.Attribute(W + pair.Item2)?.Remove();
        // Compound properties retain their source payload during normalization (for example
        // text-effect gradient stops and multi-set typography). Actual edits still use the overlay.
        var scalarProjection = new XElement(known);
        scalarProjection.Elements().Where(element => element.HasElements).Remove();
        var normalized = MergeDefaultProperty(literalReady, null, scalarProjection)!;
        var order = known.Elements().Select((element, index) => (element.Name, index))
            .ToDictionary(item => item.Name, item => item.index);
        var slots = normalized.Elements().Where(element => order.ContainsKey(element.Name)).ToArray();
        var sorted = slots.OrderBy(element => order[element.Name]).Select(element => new XElement(element)).ToArray();
        for (var index = 0; index < slots.Length; index++) slots[index].ReplaceWith(sorted[index]);
        existing.ReplaceWith(normalized);
    }

    private static void OverlayComponent(XElement root, string wrapperName, string propertyName, XElement? before, XElement? after)
    {
        if (XNode.DeepEquals(before, after)) return;
        var wrappers = root.Elements(W + wrapperName).ToList();
        if (wrappers.Count > 1) throw UnsafeDefaultOverlay(wrapperName);
        var wrapper = wrappers.SingleOrDefault();
        var properties = wrapper?.Elements(W + propertyName).ToList() ?? [];
        if (properties.Count > 1) throw UnsafeDefaultOverlay(propertyName);
        var existing = properties.SingleOrDefault();
        var merged = MergeDefaultProperty(existing, before, after);
        if (wrapper is null)
        {
            if (merged is null) return;
            wrapper = new XElement(W + wrapperName, merged);
            if (wrapperName == "rPrDefault" && root.Element(W + "pPrDefault") is { } following)
                following.AddBeforeSelf(wrapper);
            else root.Add(wrapper);
        }
        else if (existing is not null)
        {
            if (merged is null) existing.Remove(); else existing.ReplaceWith(merged);
        }
        else if (merged is not null) wrapper.Add(merged);
    }

    private static XElement? MergeDefaultProperty(XElement? source, XElement? before, XElement? after)
    {
        if (XNode.DeepEquals(before, after)) return source is null ? null : new XElement(source);
        if (source is null) return after is null ? null : new XElement(after);
        if (after is null)
        {
            // A removed toggle can be represented explicitly false while retaining its extensions.
            if (IsDefaultToggle(source.Name))
            {
                var disabled = new XElement(source); disabled.SetAttributeValue(W + "val", "0"); return disabled;
            }
            if (HasUnknownDefaultContent(source, before)) throw UnsafeDefaultOverlay(source.Name.LocalName);
            return null;
        }

        var result = new XElement(source);
        var attributeNames = (before?.Attributes() ?? []).Concat(after.Attributes())
            .Where(attribute => !attribute.IsNamespaceDeclaration).Select(attribute => attribute.Name).Distinct().ToArray();
        foreach (var name in attributeNames)
        {
            var oldValue = (string?)before?.Attribute(name); var newValue = (string?)after.Attribute(name);
            if (oldValue != newValue) result.SetAttributeValue(name, newValue);
        }
        // A newly enabled positive bidi projection must replace a preserved explicit-off token.
        // This does not infer a new authored-off/absence distinction for the model's RTL boolean.
        if (before is null && (IsDefaultToggle(result.Name) || result.Name == W + "bidi")
            && after.Attribute(W + "val") is null)
            result.Attribute(W + "val")?.Remove();

        // Replacing a literal beneath an unprojected theme or logical-direction attribute is unsafe.
        foreach (var pair in new[] { ("ascii", "asciiTheme"), ("hAnsi", "hAnsiTheme"),
                     ("eastAsia", "eastAsiaTheme"), ("cs", "cstheme"), ("val", "themeColor"),
                     ("fill", "themeFill"), ("color", "themeColor"), ("left", "start"), ("right", "end") })
            if (source.Attribute(W + pair.Item2) is not null && before?.Attribute(W + pair.Item2) is null
                && after.Attribute(W + pair.Item2) is null
                && (string?)before?.Attribute(W + pair.Item1) != (string?)after.Attribute(W + pair.Item1))
                throw UnsafeDefaultOverlay(source.Name.LocalName);

        var names = (before?.Elements() ?? []).Concat(after.Elements()).Select(element => element.Name).Distinct().ToArray();
        foreach (var name in names)
        {
            var previous = before?.Elements(name).ToList() ?? []; var next = after.Elements(name).ToList();
            if (previous.Count == next.Count && previous.Zip(next).All(pair => XNode.DeepEquals(pair.First, pair.Second))) continue;
            var existing = result.Elements(name).ToList();
            if (source.Name == W + "tabs" && name == W + "tab")
            {
                MergeDefaultTabStops(result, previous, next, existing);
                continue;
            }
            if (previous.Count > 1 || next.Count > 1 || existing.Count > 1) throw UnsafeDefaultOverlay(name.LocalName);
            var replacement = MergeDefaultProperty(existing.SingleOrDefault(), previous.SingleOrDefault(), next.SingleOrDefault());
            if (existing.SingleOrDefault() is { } old)
            {
                if (replacement is null) old.Remove(); else old.ReplaceWith(replacement);
            }
            else if (replacement is not null)
            {
                var followingNames = after.Elements().SkipWhile(element => element.Name != name).Skip(1).Select(element => element.Name).ToHashSet();
                if (result.Elements().FirstOrDefault(element => followingNames.Contains(element.Name)) is { } following)
                    following.AddBeforeSelf(replacement);
                else result.Add(replacement);
            }
        }
        return result;
    }

    private static void MergeDefaultTabStops(XElement tabs, IReadOnlyList<XElement> before,
        IReadOnlyList<XElement> after, IReadOnlyList<XElement> existing)
    {
        // Ordinary multi-stop edits have a stable position key. Duplicate/invalid positions remain
        // ambiguous and keep the existing refusal policy rather than dropping unmodeled payloads.
        static Dictionary<int, XElement> Index(IReadOnlyList<XElement> elements)
        {
            var result = new Dictionary<int, XElement>();
            foreach (var element in elements)
                if (!int.TryParse((string?)element.Attribute(W + "pos"),
                        System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var position)
                    || !result.TryAdd(position, element))
                    throw UnsafeDefaultOverlay("tabs/tab");
            return result;
        }
        var oldStops = Index(before); var newStops = Index(after); var sourceStops = Index(existing);
        foreach (var (position, old) in oldStops)
            if (!newStops.ContainsKey(position))
                // This also checks that removing a stop would not discard unknown attributes/children.
                _ = MergeDefaultProperty(sourceStops.GetValueOrDefault(position), old, null);

        var replacements = new List<XElement>();
        foreach (var next in after)
        {
            var position = int.Parse(next.Attribute(W + "pos")!.Value, System.Globalization.CultureInfo.InvariantCulture);
            var source = sourceStops.GetValueOrDefault(position); var old = oldStops.GetValueOrDefault(position);
            if (source is not null && old is null) throw UnsafeDefaultOverlay("tabs/tab");
            replacements.Add(MergeDefaultProperty(source, old, next)!);
        }
        // Unprojected source stops retain their payload, just like unknown siblings in the generic overlay.
        replacements.AddRange(existing.Where(element => !oldStops.ContainsKey(
            int.Parse(element.Attribute(W + "pos")!.Value, System.Globalization.CultureInfo.InvariantCulture)))
            .Select(element => new XElement(element)));
        if (existing.Count == 0) tabs.Add(replacements);
        else
        {
            existing[0].AddBeforeSelf(replacements);
            foreach (var element in existing) element.Remove();
        }
    }

    private static bool HasUnknownDefaultContent(XElement source, XElement? known) =>
        source.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && known?.Attribute(attribute.Name) is null)
        || source.Elements().Any(element => known?.Elements(element.Name).Any(candidate => XNode.DeepEquals(candidate, element)) != true);

    private static bool IsDefaultToggle(XName name) => name.Namespace == W && name.LocalName is
        "b" or "bCs" or "i" or "iCs" or "caps" or "smallCaps" or "strike" or "dstrike" or "noProof"
        or "vanish" or "webHidden" or "rtl" or "contextualSpacing";

    private static InvalidDataException UnsafeDefaultOverlay(string property) =>
        new($"Cannot safely update preserved document-default property '{property}' without losing source XML.");
}
