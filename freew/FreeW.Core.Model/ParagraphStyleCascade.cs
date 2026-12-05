namespace FreeW.Core.Model;

/// <summary>Resolves effective paragraph properties through document defaults, based-on styles and direct values.</summary>
public static class ParagraphStyleCascade
{
    public static ParagraphFormatting Resolve(TextDocument document, Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paragraph);

        var rtl = ResolveDirection(document, paragraph);
        var resolved = ApplyNumberingLevelIndent(ResolveCascade(document, paragraph, rtl), ParagraphLogicalIndents.Project(paragraph.Formatting, rtl));
        return resolved with
        { OutlineLevel = ParagraphOutlineResolver.ResolveValue(paragraph, document), Rtl = rtl,
            LogicalIndents = LogicalContext(document, paragraph),
            BorderDefinition = resolved.BorderDefinition?.Project(document.Theme.ColorScheme),
            Shading = resolved.Shading?.Project(document.Theme.ColorScheme) };
    }

    /// <summary>Resolves authored paragraph direction before mapping logical indent axes.</summary>
    public static bool ResolveDirection(TextDocument document, Paragraph paragraph)
    {
        foreach (var formatting in AuthoredLayers(document, paragraph))
            if (formatting.RtlIsSet || formatting.Rtl) return formatting.Rtl;
        return false;
    }

    private static ParagraphLogicalIndents? LogicalContext(TextDocument document, Paragraph paragraph) =>
        AuthoredLayers(document, paragraph).Select(formatting => formatting.LogicalIndents).FirstOrDefault(value => value is not null);

    private static IEnumerable<ParagraphFormatting> AuthoredLayers(TextDocument document, Paragraph paragraph)
    {
        yield return paragraph.Formatting;
        var id = string.IsNullOrWhiteSpace(paragraph.StyleId) ? DocumentStyle.FindDefaultParagraphStyleId(document) : paragraph.StyleId;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (id is not null && seen.Add(id) && document.Styles.TryGetValue(id, out var style))
        {
            yield return style.Paragraph; id = style.BasedOnStyleId;
        }
        yield return document.DefaultParagraph;
    }

    /// <summary>
    /// A list item with no direct <c>w:ind</c> takes its numbering level's indent (Word's cascade is direct
    /// paragraph &gt; numbering level &gt; paragraph style), which is what hangs the bullet/number out to the
    /// left of the text.
    /// </summary>
    private static ParagraphFormatting ApplyNumberingLevelIndent(ParagraphFormatting resolved, ParagraphFormatting direct)
    {
        if (direct.ListLevelIndentLeftPt is null && direct.ListLevelFirstLineIndentPt is null)
            return resolved;
        var left = !direct.IndentLeftIsSet && direct.ListLevelIndentLeftPt is { } levelLeft
            ? levelLeft
            : resolved.IndentLeftPt;
        var first = !direct.FirstLineIndentIsSet && direct.ListLevelFirstLineIndentPt is { } levelFirst
            ? levelFirst
            : resolved.FirstLineIndentPt;
        return resolved with { IndentLeftPt = left, FirstLineIndentPt = first };
    }

    private static ParagraphFormatting ResolveCascade(TextDocument document, Paragraph paragraph, bool rtl)
    {
        var direct = ParagraphLogicalIndents.Project(paragraph.Formatting, rtl);
        // A paragraph with no w:pStyle resolves through the document's default paragraph style.
        var style = ResolveStyleChain(
            document,
            string.IsNullOrWhiteSpace(paragraph.StyleId)
                ? DocumentStyle.FindDefaultParagraphStyleId(document)
                : paragraph.StyleId, rtl);
        if (style is null)
            return ApplyDocumentDefaults(direct, ParagraphLogicalIndents.Project(document.DefaultParagraph, rtl));
        if (direct == ParagraphFormatting.Default)
            return style;

        var defaults = ParagraphFormatting.Default;
        var lineFrom = direct.LineSpacingIsSet
            ? direct
            : style.LineSpacingIsSet
                ? style
                : document.DefaultParagraph.LineSpacingIsSet
                    ? document.DefaultParagraph
                    : direct;
        var shadingFrom = direct.Shading is not null ? direct : style;

        return direct with
        {
            ContextualSpacing = direct.ContextualSpacing
                ?? style.ContextualSpacing
                ?? document.DefaultParagraph.ContextualSpacing,
            SuppressAutoHyphens = (direct.SuppressAutoHyphensIsSet || direct.SuppressAutoHyphens)
                ? direct.SuppressAutoHyphens
                : style.SuppressAutoHyphens,
            SuppressAutoHyphensIsSet = direct.SuppressAutoHyphensIsSet
                || direct.SuppressAutoHyphens
                || style.SuppressAutoHyphensIsSet
                || style.SuppressAutoHyphens,
            SuppressLineNumbers = direct.SuppressLineNumbersIsSet
                ? direct.SuppressLineNumbers
                : style.SuppressLineNumbersIsSet && style.SuppressLineNumbers,
            SuppressLineNumbersIsSet = direct.SuppressLineNumbersIsSet || style.SuppressLineNumbersIsSet,
            Alignment = direct.AlignmentIsSet || direct.Alignment != defaults.Alignment
                ? direct.Alignment
                : style.Alignment,
            AlignmentIsSet = direct.AlignmentIsSet,
            // w:bidi on the style (Arabic/Hebrew "Normal") makes every paragraph using it right-to-left.
            Rtl = direct.RtlIsSet || direct.Rtl ? direct.Rtl : style.Rtl,
            RtlIsSet = direct.RtlIsSet || style.RtlIsSet,
            SpaceBeforePt = direct.SpaceBeforeIsSet
                ? direct.SpaceBeforePt
                : style.SpaceBeforeIsSet
                    ? style.SpaceBeforePt
                    : direct.SpaceBeforePt,
            SpaceAfterPt = direct.SpaceAfterIsSet
                ? direct.SpaceAfterPt
                : style.SpaceAfterIsSet
                    ? style.SpaceAfterPt
                    : direct.SpaceAfterPt,
            SpaceBeforeIsSet = direct.SpaceBeforeIsSet || style.SpaceBeforeIsSet,
            SpaceAfterIsSet = direct.SpaceAfterIsSet || style.SpaceAfterIsSet,
            // The automatic-spacing token travels with the spacing value it qualifies.
            BeforeAutoSpacing = direct.SpaceBeforeIsSet
                ? direct.BeforeAutoSpacing
                : style.SpaceBeforeIsSet ? style.BeforeAutoSpacing : direct.BeforeAutoSpacing,
            AfterAutoSpacing = direct.SpaceAfterIsSet
                ? direct.AfterAutoSpacing
                : style.SpaceAfterIsSet ? style.AfterAutoSpacing : direct.AfterAutoSpacing,
            LineSpacing = lineFrom.LineSpacing,
            LineRule = lineFrom.LineRule,
            LineHeightPt = lineFrom.LineHeightPt,
            LineSpacingIsSet = lineFrom.LineSpacingIsSet,
            IndentLeftPt = direct.IndentLeftIsSet || direct.IndentLeftPt != defaults.IndentLeftPt
                ? direct.IndentLeftPt
                : style.IndentLeftPt,
            IndentRightPt = direct.IndentRightIsSet || direct.IndentRightPt != defaults.IndentRightPt
                ? direct.IndentRightPt
                : style.IndentRightPt,
            FirstLineIndentPt = direct.FirstLineIndentIsSet || direct.FirstLineIndentPt != defaults.FirstLineIndentPt
                ? direct.FirstLineIndentPt
                : style.FirstLineIndentPt,
            IndentLeftIsSet = direct.IndentLeftIsSet || style.IndentLeftIsSet,
            IndentRightIsSet = direct.IndentRightIsSet || style.IndentRightIsSet,
            FirstLineIndentIsSet = direct.FirstLineIndentIsSet || style.FirstLineIndentIsSet,
            BorderDefinition = ParagraphBorder.Overlay(style.BorderDefinition, direct.BorderDefinition),
            // Flow-control toggles (w:keepNext, w:keepLines, w:pageBreakBefore) inherited from the style apply
            // even when the paragraph carries other direct formatting: a heading style's keep-with-next must not
            // vanish just because the heading also states its own spacing, or it strands at a page bottom.
            PageBreakBefore = direct.PageBreakBeforeIsSet || direct.PageBreakBefore ? direct.PageBreakBefore : style.PageBreakBefore,
            PageBreakBeforeIsSet = direct.PageBreakBeforeIsSet || direct.PageBreakBefore || style.PageBreakBeforeIsSet || style.PageBreakBefore,
            KeepWithNext = direct.KeepWithNextIsSet || direct.KeepWithNext ? direct.KeepWithNext : style.KeepWithNext,
            KeepWithNextIsSet = direct.KeepWithNextIsSet || direct.KeepWithNext || style.KeepWithNextIsSet || style.KeepWithNext,
            KeepLinesTogether = direct.KeepLinesTogetherIsSet || direct.KeepLinesTogether ? direct.KeepLinesTogether : style.KeepLinesTogether,
            KeepLinesTogetherIsSet = direct.KeepLinesTogetherIsSet || direct.KeepLinesTogether || style.KeepLinesTogetherIsSet || style.KeepLinesTogether,
            WidowControl = direct.WidowControlIsSet ? direct.WidowControl : style.WidowControl,
            WidowControlIsSet = direct.WidowControlIsSet || style.WidowControlIsSet,
            Shading = shadingFrom.Shading,
            TabStops = MergeTabStops(style.TabStops, direct.TabStops),
        };
    }

    private static ParagraphFormatting ApplyDocumentDefaults(
        ParagraphFormatting direct,
        ParagraphFormatting documentDefaults)
    {
        // Seed only authored default axes. An omitted 1.15 model placeholder must not become an
        // explicit 276 rule, while an authored 276 remains significant even though its value matches.
        // Legacy programmatic line values remain usable when no authored default overrides them.
        var lineFrom = direct.LineSpacingIsSet || !documentDefaults.LineSpacingIsSet
            ? direct
            : documentDefaults;
        var beforeFrom = direct.SpaceBeforeIsSet || !documentDefaults.SpaceBeforeIsSet
            ? direct
            : documentDefaults;
        var afterFrom = direct.SpaceAfterIsSet || !documentDefaults.SpaceAfterIsSet
            ? direct
            : documentDefaults;
        var defaults = ParagraphFormatting.Default;
        var shadingFrom = direct.Shading is not null ? direct : documentDefaults;
        return direct with
        {
            Alignment = direct.AlignmentIsSet || direct.Alignment != defaults.Alignment
                ? direct.Alignment
                : documentDefaults.Alignment,
            // Alignment's presence remains local, as in the named-style projection above.
            AlignmentIsSet = direct.AlignmentIsSet,
            IndentLeftPt = direct.IndentLeftIsSet || direct.IndentLeftPt != defaults.IndentLeftPt
                ? direct.IndentLeftPt : documentDefaults.IndentLeftPt,
            IndentRightPt = direct.IndentRightIsSet || direct.IndentRightPt != defaults.IndentRightPt
                ? direct.IndentRightPt : documentDefaults.IndentRightPt,
            FirstLineIndentPt = direct.FirstLineIndentIsSet || direct.FirstLineIndentPt != defaults.FirstLineIndentPt
                ? direct.FirstLineIndentPt : documentDefaults.FirstLineIndentPt,
            IndentLeftIsSet = direct.IndentLeftIsSet || documentDefaults.IndentLeftIsSet,
            IndentRightIsSet = direct.IndentRightIsSet || documentDefaults.IndentRightIsSet,
            FirstLineIndentIsSet = direct.FirstLineIndentIsSet || documentDefaults.FirstLineIndentIsSet,
            BorderDefinition = ParagraphBorder.Overlay(documentDefaults.BorderDefinition, direct.BorderDefinition),
            Shading = shadingFrom.Shading,
            WidowControl = direct.WidowControlIsSet || !documentDefaults.WidowControlIsSet
                ? direct.WidowControl : documentDefaults.WidowControl,
            WidowControlIsSet = direct.WidowControlIsSet || documentDefaults.WidowControlIsSet,
            SuppressAutoHyphens = direct.SuppressAutoHyphensIsSet || direct.SuppressAutoHyphens
                ? direct.SuppressAutoHyphens : documentDefaults.SuppressAutoHyphens,
            SuppressAutoHyphensIsSet = direct.SuppressAutoHyphensIsSet || direct.SuppressAutoHyphens
                || documentDefaults.SuppressAutoHyphensIsSet || documentDefaults.SuppressAutoHyphens,
            SuppressLineNumbers = direct.SuppressLineNumbersIsSet || !documentDefaults.SuppressLineNumbersIsSet
                ? direct.SuppressLineNumbers : documentDefaults.SuppressLineNumbers,
            SuppressLineNumbersIsSet = direct.SuppressLineNumbersIsSet || documentDefaults.SuppressLineNumbersIsSet,
            // RTL's false value does not distinguish an authored off choice from omission.
            Rtl = direct.RtlIsSet || direct.Rtl ? direct.Rtl : documentDefaults.Rtl,
            RtlIsSet = direct.RtlIsSet || documentDefaults.RtlIsSet,
            TabStops = documentDefaults.TabStops.Count == 0 && direct.TabStops.Count == 0
                ? direct.TabStops : MergeTabStops(documentDefaults.TabStops, direct.TabStops),
            PageBreakBefore = direct.PageBreakBeforeIsSet || direct.PageBreakBefore ? direct.PageBreakBefore : documentDefaults.PageBreakBefore,
            PageBreakBeforeIsSet = direct.PageBreakBeforeIsSet || direct.PageBreakBefore || documentDefaults.PageBreakBeforeIsSet || documentDefaults.PageBreakBefore,
            KeepWithNext = direct.KeepWithNextIsSet || direct.KeepWithNext ? direct.KeepWithNext : documentDefaults.KeepWithNext,
            KeepWithNextIsSet = direct.KeepWithNextIsSet || direct.KeepWithNext || documentDefaults.KeepWithNextIsSet || documentDefaults.KeepWithNext,
            KeepLinesTogether = direct.KeepLinesTogetherIsSet || direct.KeepLinesTogether ? direct.KeepLinesTogether : documentDefaults.KeepLinesTogether,
            KeepLinesTogetherIsSet = direct.KeepLinesTogetherIsSet || direct.KeepLinesTogether || documentDefaults.KeepLinesTogetherIsSet || documentDefaults.KeepLinesTogether,
            ContextualSpacing = direct.ContextualSpacing ?? documentDefaults.ContextualSpacing,
            SpaceBeforePt = beforeFrom.SpaceBeforePt,
            SpaceBeforeIsSet = beforeFrom.SpaceBeforeIsSet,
            BeforeAutoSpacing = beforeFrom.BeforeAutoSpacing,
            SpaceAfterPt = afterFrom.SpaceAfterPt,
            SpaceAfterIsSet = afterFrom.SpaceAfterIsSet,
            AfterAutoSpacing = afterFrom.AfterAutoSpacing,
            LineSpacing = lineFrom.LineSpacing,
            LineRule = lineFrom.LineRule,
            LineHeightPt = lineFrom.LineHeightPt,
            LineSpacingIsSet = lineFrom.LineSpacingIsSet,
        };
    }

    private static ParagraphFormatting? ResolveStyleChain(TextDocument document, string? styleId, bool rtl)
    {
        if (string.IsNullOrWhiteSpace(styleId))
            return null;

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

        ParagraphFormatting? resolved = null;
        for (var index = chain.Count - 1; index >= 0; index--)
        {
            resolved = resolved is null
                ? ApplyDocumentDefaults(ParagraphLogicalIndents.Project(chain[index].Paragraph, rtl), ParagraphLogicalIndents.Project(document.DefaultParagraph, rtl))
                : OverlayStyle(resolved, ParagraphLogicalIndents.Project(chain[index].Paragraph, rtl));
        }
        return resolved;
    }

    private static ParagraphFormatting OverlayStyle(
        ParagraphFormatting inherited,
        ParagraphFormatting over)
    {
        if (over == ParagraphFormatting.Default)
            return inherited;

        var defaults = ParagraphFormatting.Default;
        var lineFrom = over.LineSpacingIsSet ? over : inherited;
        var shadingFrom = over.Shading is not null ? over : inherited;
        return over with
        {
            Alignment = over.AlignmentIsSet || over.Alignment != defaults.Alignment
                ? over.Alignment
                : inherited.Alignment,
            AlignmentIsSet = false,
            Rtl = over.RtlIsSet || over.Rtl ? over.Rtl : inherited.Rtl,
            RtlIsSet = over.RtlIsSet || inherited.RtlIsSet,
            SpaceBeforePt = over.SpaceBeforeIsSet ? over.SpaceBeforePt : inherited.SpaceBeforePt,
            SpaceAfterPt = over.SpaceAfterIsSet ? over.SpaceAfterPt : inherited.SpaceAfterPt,
            SpaceBeforeIsSet = inherited.SpaceBeforeIsSet || over.SpaceBeforeIsSet,
            SpaceAfterIsSet = inherited.SpaceAfterIsSet || over.SpaceAfterIsSet,
            BeforeAutoSpacing = over.SpaceBeforeIsSet ? over.BeforeAutoSpacing : inherited.BeforeAutoSpacing,
            AfterAutoSpacing = over.SpaceAfterIsSet ? over.AfterAutoSpacing : inherited.AfterAutoSpacing,
            ContextualSpacing = over.ContextualSpacing ?? inherited.ContextualSpacing,
            LineSpacing = lineFrom.LineSpacing,
            LineRule = lineFrom.LineRule,
            LineHeightPt = lineFrom.LineHeightPt,
            LineSpacingIsSet = lineFrom.LineSpacingIsSet,
            IndentLeftPt = over.IndentLeftIsSet || over.IndentLeftPt != defaults.IndentLeftPt
                ? over.IndentLeftPt
                : inherited.IndentLeftPt,
            IndentRightPt = over.IndentRightIsSet || over.IndentRightPt != defaults.IndentRightPt
                ? over.IndentRightPt
                : inherited.IndentRightPt,
            FirstLineIndentPt = over.FirstLineIndentIsSet || over.FirstLineIndentPt != defaults.FirstLineIndentPt
                ? over.FirstLineIndentPt
                : inherited.FirstLineIndentPt,
            IndentLeftIsSet = over.IndentLeftIsSet || inherited.IndentLeftIsSet,
            IndentRightIsSet = over.IndentRightIsSet || inherited.IndentRightIsSet,
            FirstLineIndentIsSet = over.FirstLineIndentIsSet || inherited.FirstLineIndentIsSet,
            ListKind = over.ListKind != defaults.ListKind ? over.ListKind : inherited.ListKind,
            ListLevel = over.ListLevel != defaults.ListLevel ? over.ListLevel : inherited.ListLevel,
            ListStartOverride = over.ListStartOverride ?? inherited.ListStartOverride,
            BorderDefinition = ParagraphBorder.Overlay(inherited.BorderDefinition, over.BorderDefinition),
            PageBreakBefore = over.PageBreakBeforeIsSet || over.PageBreakBefore ? over.PageBreakBefore : inherited.PageBreakBefore,
            PageBreakBeforeIsSet = over.PageBreakBeforeIsSet || over.PageBreakBefore || inherited.PageBreakBeforeIsSet || inherited.PageBreakBefore,
            KeepWithNext = over.KeepWithNextIsSet || over.KeepWithNext ? over.KeepWithNext : inherited.KeepWithNext,
            KeepWithNextIsSet = over.KeepWithNextIsSet || over.KeepWithNext || inherited.KeepWithNextIsSet || inherited.KeepWithNext,
            KeepLinesTogether = over.KeepLinesTogetherIsSet || over.KeepLinesTogether ? over.KeepLinesTogether : inherited.KeepLinesTogether,
            KeepLinesTogetherIsSet = over.KeepLinesTogetherIsSet || over.KeepLinesTogether || inherited.KeepLinesTogetherIsSet || inherited.KeepLinesTogether,
            WidowControl = over.WidowControlIsSet ? over.WidowControl : inherited.WidowControl,
            WidowControlIsSet = inherited.WidowControlIsSet || over.WidowControlIsSet,
            SuppressAutoHyphens = (over.SuppressAutoHyphensIsSet || over.SuppressAutoHyphens)
                ? over.SuppressAutoHyphens
                : inherited.SuppressAutoHyphens,
            SuppressAutoHyphensIsSet = inherited.SuppressAutoHyphensIsSet
                || inherited.SuppressAutoHyphens
                || over.SuppressAutoHyphensIsSet
                || over.SuppressAutoHyphens,
            SuppressLineNumbers = over.SuppressLineNumbersIsSet
                ? over.SuppressLineNumbers
                : inherited.SuppressLineNumbers,
            SuppressLineNumbersIsSet = inherited.SuppressLineNumbersIsSet || over.SuppressLineNumbersIsSet,
            Shading = shadingFrom.Shading,
            TabStops = MergeTabStops(inherited.TabStops, over.TabStops),
        };
    }

    private static IReadOnlyList<TabStop> MergeTabStops(
        IReadOnlyList<TabStop> inherited,
        IReadOnlyList<TabStop> operations)
    {
        var effective = inherited.Where(stop => !stop.IsClear).ToList();
        foreach (var operation in operations)
        {
            effective.RemoveAll(stop => Math.Abs(stop.PositionPt - operation.PositionPt) <= 0.01);
            if (!operation.IsClear)
                effective.Add(operation);
        }

        effective.Sort((left, right) => left.PositionPt.CompareTo(right.PositionPt));
        return effective;
    }
}

