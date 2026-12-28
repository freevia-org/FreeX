using System.Globalization;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>
/// Resolves effective character formatting through the document default and a paragraph's complete
/// based-on style chain. Renderers and accessibility projections consume this single cascade instead
/// of maintaining subtly different WPF/Avalonia copies.
/// </summary>
public static class DocumentRunFormattingResolver
{
    /// <summary>Whether a run or its explicitly named styles specify a font size, apart from document defaults.</summary>
    public static bool HasAuthoredFontSize(TextDocument document, Paragraph paragraph, Run run)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paragraph);
        ArgumentNullException.ThrowIfNull(run);
        return run.Formatting.FontSizePt is > 0
            || StyleChain(document, run.StyleId).Any(style => style.Run.FontSizePt is > 0)
            || StyleChain(document, paragraph.StyleId).Any(style => style.Run.FontSizePt is > 0);
    }

    public static RunFormatting Resolve(
        TextDocument document,
        Paragraph paragraph,
        RunFormatting directFormatting,
        string? runStyleId = null,
        ImportedTableStyleCellFormat? tableStyle = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paragraph);
        ArgumentNullException.ThrowIfNull(directFormatting);

        var resolved = tableStyle?.ApplyRunFormatting(document.DefaultRun) ?? document.DefaultRun;
        // A paragraph with no w:pStyle resolves through the document's default paragraph style.
        var paragraphStyleId = string.IsNullOrWhiteSpace(paragraph.StyleId)
            ? DocumentStyle.FindDefaultParagraphStyleId(document)
            : paragraph.StyleId;
        foreach (var style in StyleChain(document, paragraphStyleId))
            resolved = Overlay(resolved, style.Run);
        // The run's own linked character style (w:rPr/w:rStyle, e.g. "Intense Emphasis") layers on top
        // of the paragraph's style chain and under the run's direct formatting -- the same three-tier
        // cascade Word uses (paragraph style -> character style -> direct formatting).
        // Word does not paint the built-in "Hyperlink" character style (blue + underline) inside a table of
        // contents: a TOC entry keeps its TOC-level paragraph look even though Word tags every entry run
        // with rStyle=Hyperlink (inside w:hyperlink with \h). Ignore that one link style for TOC paragraphs.
        if (!(IsHyperlinkStyle(document, runStyleId) && TableOfContents.IsTocParagraph(paragraph)))
        {
            foreach (var style in StyleChain(document, runStyleId))
                resolved = Overlay(resolved, style.Run);
        }
        // Theme-font tokens and symbol fonts stay tokens in the model; they become font names only here,
        // against the document's current theme, so a theme change re-fonts the run.
        resolved = Overlay(resolved, ThemeFontTokenResolver.ApplyForRendering(directFormatting, document));
        // "Same as the Latin size" is modeled as null, so effective formatting copied back onto a run
        // (format painter, probes) does not grow a redundant complex-script size.
        return resolved.ComplexScriptFontSizePt == resolved.FontSizePt
            ? resolved with { ComplexScriptFontSizePt = null }
            : resolved;
    }

    /// <summary>Convenience overload that resolves a run's own <see cref="Run.StyleId"/> alongside its
    /// direct formatting, so callers holding the model <see cref="Run"/> don't have to unpack it.</summary>
    public static RunFormatting Resolve(TextDocument document, Paragraph paragraph, Run run,
        ImportedTableStyleCellFormat? tableStyle = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        return Resolve(document, paragraph, run.Formatting, run.StyleId, tableStyle);
    }

    private static bool IsHyperlinkStyle(TextDocument document, string? runStyleId)
    {
        if (string.IsNullOrWhiteSpace(runStyleId))
            return false;
        if (string.Equals(runStyleId, "Hyperlink", StringComparison.OrdinalIgnoreCase))
            return true;
        return document.Styles.TryGetValue(runStyleId, out var style)
            && string.Equals(style.Name, "Hyperlink", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<DocumentStyle> StyleChain(TextDocument document, string? styleId)
    {
        if (string.IsNullOrWhiteSpace(styleId))
            yield break;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var chain = new List<DocumentStyle>();
        var current = styleId;
        while (!string.IsNullOrWhiteSpace(current)
            && seen.Add(current)
            && document.Styles.TryGetValue(current, out var style))
        {
            chain.Add(style);
            current = style.BasedOnStyleId;
        }

        for (var index = chain.Count - 1; index >= 0; index--)
            yield return chain[index];
    }

    private static RunFormatting Overlay(RunFormatting inherited, RunFormatting direct) => inherited with
    {
        FontFamily = direct.FontFamily ?? inherited.FontFamily,
        FontSizePt = direct.FontSizePt ?? inherited.FontSizePt,
        // Complex-script typeface/size cascade on their own track (w:rFonts/@w:cs, w:szCs). A level that
        // sets w:sz with an equal (unmodeled) w:szCs moves the complex-script size with it.
        ComplexScriptFontFamily = direct.ComplexScriptFontFamily ?? inherited.ComplexScriptFontFamily,
        EastAsiaFontFamily = direct.EastAsiaFontFamily ?? inherited.EastAsiaFontFamily,
        ComplexScriptFontSizePt = direct.ComplexScriptFontSizePt
            ?? direct.FontSizePt
            ?? inherited.ComplexScriptFontSizePt,
        ColorHex = direct.ColorHex ?? inherited.ColorHex,
        ThemeColor = direct.ColorHex is not null ? direct.ThemeColor : inherited.ThemeColor,
        HighlightColorHex = direct.HighlightColorHex ?? inherited.HighlightColorHex,
        CharacterBorder = direct.CharacterBorder ?? inherited.CharacterBorder,
        CharacterShadingHex = direct.CharacterShadingHex ?? inherited.CharacterShadingHex,
        CharacterShadingPattern = direct.CharacterShadingHex is not null
            ? direct.CharacterShadingPattern
            : inherited.CharacterShadingPattern,
        LanguageTag = direct.LanguageTag ?? inherited.LanguageTag,
        VerticalAlign = direct.VerticalAlign != VerticalAlign.Baseline
            ? direct.VerticalAlign
            : inherited.VerticalAlign,
        Rtl = inherited.Rtl || direct.Rtl,
        CharacterSpacingPt = direct.CharacterSpacingPt != 0
            ? direct.CharacterSpacingPt
            : inherited.CharacterSpacingPt,
        KerningMinSizePt = direct.KerningMinSizePt ?? inherited.KerningMinSizePt,
        CharacterScalePercent = direct.CharacterScalePercent != 0
            ? direct.CharacterScalePercent
            : inherited.CharacterScalePercent,
        PositionPt = direct.PositionPt != 0 ? direct.PositionPt : inherited.PositionPt,
        Ligatures = direct.Ligatures != LigatureMode.None ? direct.Ligatures : inherited.Ligatures,
        NumberForm = direct.NumberForm != NumberForm.Default ? direct.NumberForm : inherited.NumberForm,
        NumberSpacing = direct.NumberSpacing != NumberSpacing.Default ? direct.NumberSpacing : inherited.NumberSpacing,
        StylisticSet = direct.StylisticSet ?? inherited.StylisticSet,
        TextEffects = RunTextEffects.Merge(direct.TextEffects, inherited.TextEffects),
        // A toggle the overlaying level switches off explicitly (<w:b w:val="0"/>) wins over an inherited
        // "on"; otherwise the non-nullable toggles keep their logical-OR inheritance.
        ExplicitlyOff = RunToggleOverrides.None,
        Bold = Toggle(inherited.Bold, direct.Bold, direct, RunToggleOverrides.Bold),
        // w:bCs bolds complex-script (RTL) text only; it cascades like the other toggles.
        ComplexScriptBold = inherited.ComplexScriptBold || direct.ComplexScriptBold,
        Italic = Toggle(inherited.Italic, direct.Italic, direct, RunToggleOverrides.Italic),
        Underline = Toggle(inherited.Underline, direct.Underline, direct, RunToggleOverrides.Underline),
        Strikethrough = Toggle(inherited.Strikethrough, direct.Strikethrough, direct, RunToggleOverrides.Strikethrough),
        // Double strikethrough and hidden text keep their pinned logical-OR contract.
        DoubleStrikethrough = inherited.DoubleStrikethrough || direct.DoubleStrikethrough,
        Hidden = inherited.Hidden || direct.Hidden,
        WebHidden = inherited.WebHidden || direct.WebHidden,
        NoProof = inherited.NoProof || direct.NoProof,
        SmallCaps = Toggle(inherited.SmallCaps, direct.SmallCaps, direct, RunToggleOverrides.SmallCaps),
        AllCaps = Toggle(inherited.AllCaps, direct.AllCaps, direct, RunToggleOverrides.AllCaps),
    };

    /// <summary>
    /// Projects resolved formatting onto the script of <paramref name="text"/>: right-to-left script text
    /// (Arabic/Hebrew, or any run marked w:rtl) takes its typeface from w:rFonts/@w:cs and its size from
    /// w:szCs, exactly as Word does, instead of the Latin (ascii/hAnsi + w:sz) pair. A complex-script
    /// typeface that <paramref name="isFontAvailable"/> rejects falls back to the face Word substitutes
    /// for it (see <see cref="MissingComplexScriptFallbackFontFamily"/>), so line counts track Word rather
    /// than the platform's wider UI fallback font. Other text is returned unchanged.
    /// </summary>
    public static RunFormatting ProjectForScript(
        RunFormatting resolved,
        string? text,
        Func<string, bool>? isFontAvailable = null,
        IReadOnlyDictionary<string, string>? fontGenericFamilies = null)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        if (!resolved.Rtl && !ContainsComplexScript(text))
            return resolved;

        var family = resolved.ComplexScriptFontFamily ?? resolved.FontFamily;
        var sizePt = resolved.ComplexScriptFontSizePt ?? resolved.FontSizePt;
        if (family is { Length: > 0 }
            && isFontAvailable is not null
            && !isFontAvailable(family))
        {
            // Classic Arabic text faces draw far smaller than Times New Roman at the same point size;
            // scale the substitute to the missing face's advance widths so paragraphs wrap where Word's do.
            if (sizePt is { } authoredSize
                && MissingComplexScriptFontAdvanceScale.TryGetValue(family, out var advanceScale))
            {
                sizePt = authoredSize * advanceScale;
            }
            family = MissingComplexScriptFallbackFontFamily(family, fontGenericFamilies);
        }

        return resolved with
        {
            FontFamily = family,
            FontSizePt = sizePt,
            // Complex-script text is bolded by w:bCs (Word's TOC1 style sets only bCs, so a level-1 row of
            // an Arabic table of contents is bold while the ascii/hAnsi bold flag stays off).
            Bold = resolved.Bold || resolved.ComplexScriptBold,
        };
    }

    /// <summary>
    /// The face Word draws a missing complex-script font with, chosen from the font's generic family in
    /// word/fontTable.xml: a roman (serif) face — or one the table does not describe — becomes Times New
    /// Roman, a fixed-pitch ("modern") face Courier New, and every other class (swiss, script, decorative
    /// and the "auto" most Persian/Arabic faces such as B Lotus or IRMitra declare) Arial. Word's own PDFs
    /// of the fidelity corpus confirm the split: missing "auto" Persian faces come out as ArialMT, the
    /// roman IranNastaliq as Times New Roman.
    /// </summary>
    public static string MissingComplexScriptFallbackFontFamily(
        string family,
        IReadOnlyDictionary<string, string>? fontGenericFamilies)
    {
        if (fontGenericFamilies is null
            || !fontGenericFamilies.TryGetValue(family, out var genericFamily)
            || string.IsNullOrWhiteSpace(genericFamily))
        {
            return ComplexScriptFallbackFontFamily;
        }

        return genericFamily.Trim().ToLowerInvariant() switch
        {
            "roman" => ComplexScriptFallbackFontFamily,
            "modern" => "Courier New",
            _ => SansComplexScriptFallbackFontFamily,
        };
    }

    public const string SansComplexScriptFallbackFontFamily = "Arial";

    /// <summary>
    /// Advance-width ratio of a not-installed Arabic text face to the Times New Roman substitute at the
    /// same point size, measured against Word's own output for the fidelity corpus.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, double> MissingComplexScriptFontAdvanceScale =
        new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["Traditional Arabic"] = 0.83,
        };

    public const string ComplexScriptFallbackFontFamily = "Times New Roman";

    /// <summary>True when the text holds Hebrew or Arabic-script characters (incl. presentation forms).</summary>
    public static bool ContainsComplexScript(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return false;
        foreach (var ch in text)
        {
            if (ch is (>= '\u0590' and <= '\u08FF') or (>= '\uFB1D' and <= '\uFDFF') or (>= '\uFE70' and <= '\uFEFF'))
                return true;
        }
        return false;
    }

    private static bool Toggle(bool inherited, bool direct, RunFormatting overlay, RunToggleOverrides flag) =>
        direct || (inherited && (overlay.ExplicitlyOff & flag) == 0);
}

/// <summary>
/// Converts effective character formatting into a stable spoken fallback for automation stacks that
/// cannot expose WPF's TextPattern formatting attributes.
/// </summary>
public static class DocumentRunAccessibilityFormatter
{
    public static string Describe(RunFormatting formatting, Run run)
    {
        ArgumentNullException.ThrowIfNull(formatting);
        ArgumentNullException.ThrowIfNull(run);

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(formatting.FontFamily))
            parts.Add(formatting.FontFamily.Trim());
        if (formatting.FontSizePt is { } size)
            parts.Add($"{size.ToString("0.##", CultureInfo.InvariantCulture)} point");
        Add(formatting.Bold, "bold");
        Add(formatting.Italic, "italic");
        Add(formatting.Underline, "underlined");
        Add(formatting.DoubleStrikethrough, "double strikethrough");
        Add(!formatting.DoubleStrikethrough && formatting.Strikethrough, "strikethrough");
        Add(formatting.SmallCaps, "small caps");
        Add(formatting.AllCaps, "all caps");
        Add(formatting.Rtl, "right to left");
        Add(formatting.Hidden, "hidden text");
        Add(formatting.WebHidden, "hidden in web layout");
        Add(formatting.NoProof, "proofing disabled");
        if (formatting.VerticalAlign != VerticalAlign.Baseline)
            parts.Add(formatting.VerticalAlign == VerticalAlign.Superscript ? "superscript" : "subscript");
        if (formatting.PositionPt != 0)
            parts.Add(formatting.PositionPt > 0
                ? $"raised {Points(formatting.PositionPt)}"
                : $"lowered {Points(-formatting.PositionPt)}");
        if (!string.IsNullOrWhiteSpace(formatting.ColorHex))
            parts.Add($"text color {formatting.ColorHex}");
        if (formatting.ThemeColor is { } themeColor)
            parts.Add(DescribeThemeColor(themeColor));
        if (!string.IsNullOrWhiteSpace(formatting.CharacterShadingHex))
            parts.Add(DescribeShading(formatting.CharacterShadingHex, formatting.CharacterShadingPattern));
        else if (!string.IsNullOrWhiteSpace(formatting.HighlightColorHex))
            parts.Add($"highlight {formatting.HighlightColorHex}");
        if (formatting.CharacterBorder is { } border)
            parts.Add(DescribeBorder(border));
        if (formatting.CharacterSpacingPt != 0)
            parts.Add(formatting.CharacterSpacingPt > 0
                ? $"expanded by {Points(formatting.CharacterSpacingPt)}"
                : $"condensed by {Points(-formatting.CharacterSpacingPt)}");
        if (formatting.KerningMinSizePt is { } kerning)
            parts.Add(kerning <= 0
                ? "kerning disabled"
                : $"kerning at {Points(kerning)} and above");
        if (formatting.Ligatures != LigatureMode.None)
            parts.Add(DescribeLigatures(formatting.Ligatures));
        if (formatting.NumberForm != NumberForm.Default)
            parts.Add(formatting.NumberForm == NumberForm.OldStyle ? "old-style numerals" : "lining numerals");
        if (formatting.NumberSpacing != NumberSpacing.Default)
            parts.Add(formatting.NumberSpacing == NumberSpacing.Tabular
                ? "tabular numeral spacing"
                : "proportional numeral spacing");
        if (formatting.StylisticSet is { } stylisticSet)
            parts.Add($"stylistic set {stylisticSet.ToString(CultureInfo.InvariantCulture)}");
        if (!string.IsNullOrWhiteSpace(formatting.LanguageTag))
            parts.Add($"language {formatting.LanguageTag}");
        if (run.Revision != RevisionKind.None)
            parts.Add(run.Revision == RevisionKind.Inserted ? "tracked insertion" : "tracked deletion");
        if (run.FormatRevision is not null)
            parts.Add("tracked formatting change");

        return parts.Count == 0 ? "Character formatting" : string.Join(", ", parts);

        void Add(bool condition, string description)
        {
            if (condition)
                parts.Add(description);
        }
    }

    private static string Points(double value) =>
        $"{value.ToString("0.##", CultureInfo.InvariantCulture)} point";

    private static string DescribeThemeColor(WordThemeColor themeColor)
    {
        var description = $"theme color {themeColor.ThemeToken}";
        if (!string.IsNullOrWhiteSpace(themeColor.TintHex))
            description += $" tint {themeColor.TintHex}";
        if (!string.IsNullOrWhiteSpace(themeColor.ShadeHex))
            description += $" shade {themeColor.ShadeHex}";
        return description;
    }

    private static string DescribeShading(string colorHex, ShadingPattern pattern) => pattern switch
    {
        ShadingPattern.Pct10 => $"character shading {colorHex}, 10 percent pattern",
        ShadingPattern.Pct25 => $"character shading {colorHex}, 25 percent pattern",
        ShadingPattern.Pct50 => $"character shading {colorHex}, 50 percent pattern",
        ShadingPattern.Solid => $"character shading {colorHex}, solid pattern",
        _ => $"character shading {colorHex}",
    };

    private static string DescribeBorder(ParagraphBorder border)
    {
        var edges = border.BottomOnly || (!border.Top && !border.Left && border.Bottom && !border.Right)
            ? "bottom edge"
            : border.Top && border.Left && border.Bottom && border.Right
                ? "box"
                : DescribeBorderEdges(border);
        return $"character border {BorderLineStyles.ToToken(border.LineStyle)}, " +
               $"{Points(border.WidthPt)}, {border.ColorHex}, {edges}";
    }

    private static string DescribeBorderEdges(ParagraphBorder border)
    {
        var edges = new List<string>(4);
        if (border.Top)
            edges.Add("top");
        if (border.Left)
            edges.Add("left");
        if (border.Bottom)
            edges.Add("bottom");
        if (border.Right)
            edges.Add("right");
        return edges.Count == 0 ? "no edges" : $"{string.Join(" and ", edges)} edges";
    }

    private static string DescribeLigatures(LigatureMode mode) => mode switch
    {
        LigatureMode.NoneExplicit => "ligatures disabled",
        LigatureMode.Standard => "standard ligatures",
        LigatureMode.Contextual => "contextual ligatures",
        LigatureMode.StandardContextual => "standard and contextual ligatures",
        LigatureMode.Historical => "historical ligatures",
        LigatureMode.Discretional => "discretionary ligatures",
        LigatureMode.StandardHistorical => "standard and historical ligatures",
        LigatureMode.ContextualHistorical => "contextual and historical ligatures",
        LigatureMode.StandardContextualHistorical => "standard, contextual, and historical ligatures",
        LigatureMode.ContextualDiscretional => "contextual and discretionary ligatures",
        LigatureMode.StandardDiscretional => "standard and discretionary ligatures",
        LigatureMode.StandardContextualDiscretional => "standard, contextual, and discretionary ligatures",
        LigatureMode.HistoricalDiscretional => "historical and discretionary ligatures",
        LigatureMode.StandardHistoricalDiscretional => "standard, historical, and discretionary ligatures",
        LigatureMode.ContextualHistoricalDiscretional => "contextual, historical, and discretionary ligatures",
        LigatureMode.All => "all ligatures",
        _ => "ligatures inherited",
    };
}
