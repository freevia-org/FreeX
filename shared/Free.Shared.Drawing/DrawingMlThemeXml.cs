using System.Xml;
using System.Xml.Linq;

namespace Free.Shared.Drawing;

/// <summary>
/// Preserves native DrawingML theme details while applying modeled theme edits.
/// </summary>
public static class DrawingMlThemeXml
{
    private static readonly XNamespace DrawingNamespace =
        "http://schemas.openxmlformats.org/drawingml/2006/main";

    // ---- generated theme parts -------------------------------------------------------------------
    //
    // FreeX (xl/theme/theme1.xml), FreeW (word/theme/theme1.xml) and FreeP (ppt/theme/themeN.xml) each
    // carried a private copy of the same a:theme scaffold: the twelve-slot a:clrScheme, the
    // latin/ea/cs a:fontScheme and the phClr placeholder a:fmtScheme entries. The pieces below are that
    // scaffold. What each app puts INTO it stays the caller's decision and is an explicit parameter, never
    // a silent default: which supplement elements follow a:themeElements, whether a generated a:ln carries
    // cap/cmpd/algn (FreeX and FreeW emit them, FreeP does not), and which fmtScheme a writer starts from.
    // A short native fmtScheme (fewer than three entries in a style list) is padded by the shared
    // PadStyleListEntries / PadNativeFormatScheme, because Excel and PowerPoint both reject it: FreeP pads
    // its modeled style lists and FreeX pads its verbatim native a:fmtScheme through the same logic.

    /// <summary>A generated <c>a:clrScheme</c>: one <c>a:{slot}/a:srgbClr</c> per (slot, hex) pair, in order.</summary>
    public static XElement CreateColorScheme(string name, IEnumerable<KeyValuePair<string, string>> slotColors)
    {
        ArgumentNullException.ThrowIfNull(slotColors);

        return new XElement(DrawingNamespace + "clrScheme",
            new XAttribute("name", name),
            slotColors.Select(slot =>
                new XElement(DrawingNamespace + slot.Key,
                    new XElement(DrawingNamespace + "srgbClr", new XAttribute("val", slot.Value)))));
    }

    /// <summary>
    /// A generated <c>a:fontScheme</c>. CT_FontCollection requires <c>latin</c>, <c>ea</c> and <c>cs</c>
    /// in that order; the east-asian and complex-script faces are empty (inherit), as in Office's own
    /// built-in themes.
    /// </summary>
    public static XElement CreateFontScheme(string name, string majorLatinFont, string minorLatinFont) =>
        new(DrawingNamespace + "fontScheme",
            new XAttribute("name", name),
            CreateFontCollection("majorFont", majorLatinFont),
            CreateFontCollection("minorFont", minorLatinFont));

    private static XElement CreateFontCollection(string collectionName, string latinTypeface) =>
        new(DrawingNamespace + collectionName,
            new XElement(DrawingNamespace + "latin", new XAttribute("typeface", latinTypeface)),
            new XElement(DrawingNamespace + "ea", new XAttribute("typeface", string.Empty)),
            new XElement(DrawingNamespace + "cs", new XAttribute("typeface", string.Empty)));

    /// <summary>The <c>a:solidFill/a:schemeClr val="phClr"</c> placeholder fill every theme style list uses.</summary>
    public static XElement CreateSolidPhClrFill() =>
        new(DrawingNamespace + "solidFill",
            new XElement(DrawingNamespace + "schemeClr", new XAttribute("val", "phClr")));

    /// <summary>
    /// A generated <c>a:ln</c> style-list entry (phClr solid fill, solid dash). When
    /// <paramref name="includeCapCompoundAlign"/> is true the line also carries
    /// <c>cap="flat" cmpd="sng" algn="ctr"</c> (FreeX and FreeW); FreeP omits them.
    /// </summary>
    public static XElement CreateLineStyle(long widthEmu, bool includeCapCompoundAlign)
    {
        var line = new XElement(DrawingNamespace + "ln", new XAttribute("w", widthEmu));
        if (includeCapCompoundAlign)
        {
            line.Add(
                new XAttribute("cap", "flat"),
                new XAttribute("cmpd", "sng"),
                new XAttribute("algn", "ctr"));
        }

        line.Add(
            CreateSolidPhClrFill(),
            new XElement(DrawingNamespace + "prstDash", new XAttribute("val", "solid")));
        return line;
    }

    /// <summary>An <c>a:effectStyle</c> with an empty <c>a:effectLst</c> (no effects).</summary>
    public static XElement CreateEmptyEffectStyle() =>
        new(DrawingNamespace + "effectStyle", new XElement(DrawingNamespace + "effectLst"));

    /// <summary>
    /// The <c>a:fmtScheme</c> (CT_StyleMatrix) wrapper around its four style lists. Each list must hold at
    /// least three entries; supplying them is the caller's responsibility (this does not pad).
    /// </summary>
    public static XElement CreateFormatScheme(
        string name,
        IEnumerable<XElement> fillStyles,
        IEnumerable<XElement> lineStyles,
        IEnumerable<XElement> effectStyles,
        IEnumerable<XElement> backgroundFillStyles) =>
        new(DrawingNamespace + "fmtScheme",
            new XAttribute("name", name),
            new XElement(DrawingNamespace + "fillStyleLst", fillStyles),
            new XElement(DrawingNamespace + "lnStyleLst", lineStyles),
            new XElement(DrawingNamespace + "effectStyleLst", effectStyles),
            new XElement(DrawingNamespace + "bgFillStyleLst", backgroundFillStyles));

    /// <summary>The schema minimum (<c>minOccurs="3"</c>) for each <c>a:fmtScheme</c> style list.</summary>
    public const int MinimumStyleListEntries = 3;

    private static readonly string[] FormatSchemeStyleListNames =
        ["fillStyleLst", "lnStyleLst", "effectStyleLst", "bgFillStyleLst"];

    /// <summary>
    /// Clones <paramref name="source"/> and pads it to <see cref="MinimumStyleListEntries"/> by repeating its
    /// own LAST entry. A <c>fillRef</c>/<c>lnRef</c> <c>idx</c> is a 1-based index into the list, so entries
    /// 1..N keep their positions, and a reference past N gets the theme's own final style rather than a stock
    /// placeholder. An empty source stays empty (the caller supplies defaults).
    /// </summary>
    public static List<XElement> PadStyleListEntries(IReadOnlyList<XElement> source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var entries = source.Select(element => new XElement(element)).ToList();
        if (entries.Count == 0)
            return entries;

        while (entries.Count < MinimumStyleListEntries)
            entries.Add(new XElement(entries[^1]));

        return entries;
    }

    /// <summary>
    /// Pads, in place, every short <c>a:fmtScheme</c> style list of a native scheme to the schema minimum
    /// (see <see cref="PadStyleListEntries"/>). Returns <see langword="false"/> when the scheme cannot be made
    /// valid by padding (one of the four lists is missing or empty), so the caller can regenerate it.
    /// </summary>
    public static bool PadNativeFormatScheme(XElement formatScheme)
    {
        ArgumentNullException.ThrowIfNull(formatScheme);

        foreach (var listName in FormatSchemeStyleListNames)
        {
            var list = formatScheme.Element(DrawingNamespace + listName);
            if (list is null)
                return false;

            var entries = list.Elements().ToList();
            if (entries.Count == 0)
                return false;

            var padded = PadStyleListEntries(entries);
            for (var index = entries.Count; index < padded.Count; index++)
                list.Add(padded[index]);
        }

        return true;
    }

    /// <summary>
    /// Creates the <c>a:themeElements</c> container with the supplied schemes in their original order.
    /// An empty container supports staged repair of a preserved native theme before its model is read.
    /// </summary>
    public static XElement CreateThemeElements(params XElement[] schemes) =>
        new(DrawingNamespace + "themeElements", schemes);

    /// <summary>
    /// The <c>a:theme</c> document: <c>a:themeElements</c> (colour, font and format scheme) followed by
    /// the caller's <paramref name="supplementElements"/> (<c>a:objectDefaults</c>,
    /// <c>a:extraClrSchemeLst</c>, ...). <paramref name="declaration"/> is set on the document when not
    /// null (FreeX and FreeP write <c>standalone="yes"</c>; FreeW's part writer supplies its own).
    /// </summary>
    public static XDocument CreateThemeDocument(
        string themeName,
        XElement colorScheme,
        XElement fontScheme,
        XElement formatScheme,
        IEnumerable<XElement> supplementElements,
        XDeclaration? declaration)
    {
        var theme = new XElement(DrawingNamespace + "theme",
            new XAttribute(XNamespace.Xmlns + "a", DrawingNamespace),
            new XAttribute("name", themeName),
            CreateThemeElements(colorScheme, fontScheme, formatScheme),
            supplementElements);

        return declaration is null
            ? new XDocument(theme)
            : new XDocument(declaration, theme);
    }

    /// <summary>
    /// Parses a native <c>a:fontScheme</c> and patches only its major and minor Latin typefaces.
    /// Returns <see langword="null"/> when the source is blank, malformed, or is not a DrawingML
    /// font scheme.
    /// </summary>
    public static XElement? TryPatchNativeFontScheme(
        string? fontSchemeXml,
        string majorLatinFont,
        string minorLatinFont)
    {
        if (string.IsNullOrWhiteSpace(fontSchemeXml))
            return null;

        XElement fontScheme;
        try
        {
            fontScheme = XElement.Parse(fontSchemeXml);
        }
        catch (XmlException)
        {
            // Keep malformed native XML non-fatal for WorkbookTheme.WithFonts and
            // PptxPackageWriter. Audited malformed inputs in this lane (partial tags, lone
            // surrogates, and disallowed control characters) all surface here as XmlException,
            // so we intentionally keep the catch narrow and let unexpected failures escape.
            return null;
        }

        if (fontScheme.Name != DrawingNamespace + "fontScheme")
            return null;

        ApplyLatinTypeface(fontScheme, "majorFont", majorLatinFont);
        ApplyLatinTypeface(fontScheme, "minorFont", minorLatinFont);
        return fontScheme;
    }

    /// <summary>
    /// r351: sets one font collection's Latin typeface, creating whatever the source omitted.
    ///
    /// <para>This was a <c>?.</c> chain, so a source <c>a:fontScheme</c> missing <c>a:majorFont</c>
    /// or its <c>a:latin</c> silently swallowed the edit: the caller's chosen typeface was dropped
    /// and the unchanged XML returned as if patched. It also returned XML the schema rejects --
    /// <c>CT_FontCollection</c> requires <c>latin</c>, <c>ea</c> and <c>cs</c>, in that order --
    /// so the saved file was invalid on top of being wrong. Both apps patch through here
    /// (<c>WorkbookTheme.WithFonts</c> and <c>PptxPackageWriter</c>), so both lost the edit.</para>
    ///
    /// <para>Order matters and is enforced rather than assumed: the three required children are
    /// re-seated at the front in schema order, which leaves any script-specific <c>a:font</c>
    /// children that follow them untouched.</para>
    /// </summary>
    private static void ApplyLatinTypeface(XElement fontScheme, string collectionName, string typeface)
    {
        var collection = fontScheme.Element(DrawingNamespace + collectionName);
        if (collection is null)
        {
            collection = new XElement(DrawingNamespace + collectionName);

            // majorFont precedes minorFont in CT_FontScheme.
            if (collectionName == "majorFont")
                fontScheme.AddFirst(collection);
            else
                fontScheme.Add(collection);
        }

        var latin = EnsureChild(collection, "latin");
        var ea = EnsureChild(collection, "ea");
        var cs = EnsureChild(collection, "cs");

        latin.SetAttributeValue("typeface", typeface);

        // Re-seat in schema order (latin, ea, cs), preserving any a:font children after them.
        cs.Remove();
        ea.Remove();
        latin.Remove();
        collection.AddFirst(latin, ea, cs);
    }

    private static XElement EnsureChild(XElement parent, string name)
    {
        var existing = parent.Element(DrawingNamespace + name);
        if (existing is not null)
            return existing;

        var created = new XElement(DrawingNamespace + name, new XAttribute("typeface", string.Empty));
        parent.Add(created);
        return created;
    }
}
