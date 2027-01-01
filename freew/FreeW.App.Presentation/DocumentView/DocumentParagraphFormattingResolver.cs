using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>
/// Resolves effective paragraph formatting through the complete based-on style chain and document
/// defaults. Renderers retain only native projection; Word cascade policy lives here.
/// </summary>
public static class DocumentParagraphFormattingResolver
{
    public static ParagraphFormatting Resolve(TextDocument document, Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paragraph);

        return ApplyNumberingLevelIndent(ResolveCascade(document, paragraph), paragraph.Formatting);
    }

    /// <summary>
    /// A list item with no direct <c>w:ind</c> takes its numbering level's indent (Word's cascade is direct
    /// paragraph &gt; numbering level &gt; paragraph style), which is what hangs the bullet/number out to the
    /// left of the text.
    /// </summary>
    private static ParagraphFormatting ApplyNumberingLevelIndent(ParagraphFormatting resolved, ParagraphFormatting direct)
    {
        if (resolved.ListLevelIndentLeftPt is null && resolved.ListLevelFirstLineIndentPt is null)
            return resolved;
        var left = !direct.IndentLeftIsSet && resolved.ListLevelIndentLeftPt is { } levelLeft
            ? levelLeft
            : resolved.IndentLeftPt;
        var first = !direct.FirstLineIndentIsSet && resolved.ListLevelFirstLineIndentPt is { } levelFirst
            ? levelFirst
            : resolved.FirstLineIndentPt;
        return resolved with { IndentLeftPt = left, FirstLineIndentPt = first };
    }

    private static ParagraphFormatting ResolveCascade(TextDocument document, Paragraph paragraph)
    {
        var direct = paragraph.Formatting;
        // A paragraph with no w:pStyle resolves through the document's default paragraph style.
        var style = ResolveStyleChain(
            document,
            string.IsNullOrWhiteSpace(paragraph.StyleId)
                ? DocumentStyle.FindDefaultParagraphStyleId(document)
                : paragraph.StyleId);
        if (style is null)
            return ApplyDocumentDefaults(direct, document.DefaultParagraph);
        if (direct == ParagraphFormatting.Default)
            return style with { MirrorIndents = style.MirrorIndents ?? document.DefaultParagraph.MirrorIndents };

        var defaults = ParagraphFormatting.Default;
        var lineFrom = direct.LineSpacingIsSet
            ? direct
            : style.LineSpacingIsSet
                ? style
                : document.DefaultParagraph.LineSpacingIsSet
                    ? document.DefaultParagraph
                    : direct;
        var shadingFrom = direct.ShadingIsSet || direct.ShadingColorHex is not null ? direct : style;
        var listFrom = direct.ListKindIsSet || direct.ListKind != ListKind.None ? direct : style;

        return direct with
        {
            ListKind = listFrom.ListKind,
            ListKindIsSet = listFrom.ListKindIsSet,
            ListLevel = listFrom.ListLevel,
            ListStartOverride = listFrom.ListStartOverride,
            ListMarkerText = listFrom.ListMarkerText,
            ListNumberFormat = listFrom.ListNumberFormat,
            ImportedMultiLevelList = listFrom.ImportedMultiLevelList,
            ListLevelIndentLeftPt = listFrom.ListLevelIndentLeftPt,
            ListLevelFirstLineIndentPt = listFrom.ListLevelFirstLineIndentPt,
            MirrorIndents = direct.MirrorIndents ?? style.MirrorIndents ?? document.DefaultParagraph.MirrorIndents,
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
            Rtl = direct.Rtl || style.Rtl,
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
            LineSpacingIsSet = direct.LineSpacingIsSet
                || style.LineSpacingIsSet
                || document.DefaultParagraph.LineSpacingIsSet,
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
            Border = direct.BorderIsSet ? direct.Border : direct.Border ?? style.Border,
            BorderIsSet = direct.BorderIsSet || style.BorderIsSet,
            // Flow-control toggles (w:keepNext, w:keepLines, w:pageBreakBefore) inherited from the style apply
            // even when the paragraph carries other direct formatting: a heading style's keep-with-next must not
            // vanish just because the heading also states its own spacing, or it strands at a page bottom.
            PageBreakBefore = direct.PageBreakBefore || style.PageBreakBefore,
            KeepWithNext = direct.KeepWithNext || style.KeepWithNext,
            KeepLinesTogether = direct.KeepLinesTogether || style.KeepLinesTogether,
            WidowControl = direct.WidowControlIsSet ? direct.WidowControl : style.WidowControl,
            WidowControlIsSet = direct.WidowControlIsSet || style.WidowControlIsSet,
            ShadingColorHex = shadingFrom.ShadingColorHex,
            ShadingPattern = shadingFrom.ShadingPattern,
            ShadingIsSet = shadingFrom.ShadingIsSet,
            TabStops = MergeTabStops(style.TabStops, direct.TabStops),
        };
    }

    private static ParagraphFormatting ApplyDocumentDefaults(
        ParagraphFormatting direct,
        ParagraphFormatting documentDefaults)
    {
        if (direct.LineSpacingIsSet || !documentDefaults.LineSpacingIsSet)
        {
            return direct with
            {
                ContextualSpacing = direct.ContextualSpacing ?? documentDefaults.ContextualSpacing,
                MirrorIndents = direct.MirrorIndents ?? documentDefaults.MirrorIndents,
            };
        }

        return direct with
        {
            ContextualSpacing = direct.ContextualSpacing ?? documentDefaults.ContextualSpacing,
            MirrorIndents = direct.MirrorIndents ?? documentDefaults.MirrorIndents,
            LineSpacing = documentDefaults.LineSpacing,
            LineRule = documentDefaults.LineRule,
            LineHeightPt = documentDefaults.LineHeightPt,
            LineSpacingIsSet = true,
        };
    }

    private static ParagraphFormatting? ResolveStyleChain(TextDocument document, string? styleId)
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
                ? chain[index].Paragraph
                : OverlayStyle(resolved, chain[index].Paragraph);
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
        var shadingFrom = over.ShadingIsSet || over.ShadingColorHex is not null ? over : inherited;
        var listFrom = over.ListKindIsSet || over.ListKind != ListKind.None ? over : inherited;
        return over with
        {
            Alignment = over.AlignmentIsSet || over.Alignment != defaults.Alignment
                ? over.Alignment
                : inherited.Alignment,
            AlignmentIsSet = false,
            Rtl = inherited.Rtl || over.Rtl,
            SpaceBeforePt = over.SpaceBeforeIsSet ? over.SpaceBeforePt : inherited.SpaceBeforePt,
            SpaceAfterPt = over.SpaceAfterIsSet ? over.SpaceAfterPt : inherited.SpaceAfterPt,
            SpaceBeforeIsSet = inherited.SpaceBeforeIsSet || over.SpaceBeforeIsSet,
            SpaceAfterIsSet = inherited.SpaceAfterIsSet || over.SpaceAfterIsSet,
            BeforeAutoSpacing = over.SpaceBeforeIsSet ? over.BeforeAutoSpacing : inherited.BeforeAutoSpacing,
            AfterAutoSpacing = over.SpaceAfterIsSet ? over.AfterAutoSpacing : inherited.AfterAutoSpacing,
            ContextualSpacing = over.ContextualSpacing ?? inherited.ContextualSpacing,
            MirrorIndents = over.MirrorIndents ?? inherited.MirrorIndents,
            LineSpacing = lineFrom.LineSpacing,
            LineRule = lineFrom.LineRule,
            LineHeightPt = lineFrom.LineHeightPt,
            LineSpacingIsSet = inherited.LineSpacingIsSet || over.LineSpacingIsSet,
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
            ListKind = listFrom.ListKind,
            ListKindIsSet = listFrom.ListKindIsSet,
            ListLevel = listFrom.ListLevel,
            ListStartOverride = listFrom.ListStartOverride,
            ListMarkerText = listFrom.ListMarkerText,
            ListNumberFormat = listFrom.ListNumberFormat,
            ImportedMultiLevelList = listFrom.ImportedMultiLevelList,
            ListLevelIndentLeftPt = listFrom.ListLevelIndentLeftPt,
            ListLevelFirstLineIndentPt = listFrom.ListLevelFirstLineIndentPt,
            Border = over.BorderIsSet ? over.Border : over.Border ?? inherited.Border,
            BorderIsSet = over.BorderIsSet || inherited.BorderIsSet,
            PageBreakBefore = inherited.PageBreakBefore || over.PageBreakBefore,
            KeepWithNext = inherited.KeepWithNext || over.KeepWithNext,
            KeepLinesTogether = inherited.KeepLinesTogether || over.KeepLinesTogether,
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
            ShadingColorHex = shadingFrom.ShadingColorHex,
            ShadingPattern = shadingFrom.ShadingPattern,
            ShadingIsSet = shadingFrom.ShadingIsSet,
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

public sealed record DocumentEffectiveFormatting(
    RunFormatting Run,
    ParagraphFormatting Paragraph);

/// <summary>Builds the effective formatting state at a renderer-supplied model paragraph/offset.</summary>
public static class DocumentFormattingProbePlanner
{
    public static DocumentEffectiveFormatting Resolve(
        TextDocument document,
        Paragraph paragraph,
        int offset)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paragraph);

        var run = RevisionEditPlanner.RunAtOffset(paragraph, offset);
        var rawRun = run?.Formatting ?? RunFormatting.Default;
        return new DocumentEffectiveFormatting(
            DocumentRunFormattingResolver.Resolve(document, paragraph, rawRun, run?.StyleId),
            DocumentParagraphFormattingResolver.Resolve(document, paragraph));
    }
}
