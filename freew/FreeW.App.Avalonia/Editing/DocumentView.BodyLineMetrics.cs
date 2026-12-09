using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Imported origin comes from the typed reader snapshot, never a font name or placeholder
    // spacing value. Explicit harness overrides remain separate from automatic eligibility.
    private BodyApplicationLineSpacingProfile? _bodyLineSpacingProfile;
    internal BodyApplicationLineSpacingProfile BodyLineSpacingProfile
    {
        get => _bodyLineSpacingProfile ?? (_doc.Preserved.DocumentDefaults is not null
            ? BodyApplicationLineSpacingProfile.WordReferenceApplicationDefault
            : BodyApplicationLineSpacingProfile.ExistingBehavior);
        set
        {
            if (_bodyLineSpacingProfile == value) return;
            _bodyLineSpacingProfile = value;
            InvalidateLayoutAndVisual();
        }
    }

    private readonly Dictionary<Paragraph, BodyLineMetricContext> _bodyLineMetricContexts = new(ReferenceEqualityComparer.Instance);
    private bool _bodyLineMetricsHaveExclusionSources;

    private readonly record struct BodyLineMetricResult(double NaturalHeight, double AdvanceHeight);

    private readonly record struct BodyLineMetricContext(double MinimumNaturalHeight,
        BodyParagraphLineSpacingPlan? SpacingPlan = null)
    {
        internal static BodyLineMetricContext Legacy => new(DefaultFontSizePt * PxPerPoint * 1.3);

        internal BodyLineMetricResult Measure(double measuredHeight, ParagraphFormatting formatting, double scale = 1)
        {
            var natural = Math.Max(MinimumNaturalHeight, measuredHeight);
            return new(natural, SpacingPlan is { } plan
                ? plan.Advance(natural, PxPerPoint)
                : ApplyLineSpacing(natural * scale, formatting));
        }
    }

    private void ResetBodyLineMetricContexts()
    {
        _bodyLineMetricContexts.Clear();
        // Eligibility is a source snapshot for the complete relayout, including look-ahead and note
        // passes. Runtime exclusions are populated later and must not change a paragraph's policy.
        _bodyLineMetricsHaveExclusionSources = BodyHasExclusionSources(_doc.Blocks);
    }

    private static bool BodyHasExclusionSources(IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
        {
            if (block is Paragraph paragraph)
            {
                if (paragraph.Frame is not null || paragraph.LegacyTextBoxFrame is not null
                    || paragraph.FrameHorizontalAlignment is not null || paragraph.Runs.Any(IsFloatingDrawingRun))
                    return true;
            }
            else if (block is Table table)
            {
                // TextWrapping is the compatibility facade over FloatingPosition.
                if (table.FloatingPosition is not null)
                    return true;
                foreach (var cell in table.Rows.SelectMany(row => row.Cells))
                    if (BodyHasExclusionSources(cell.Paragraphs) || BodyHasExclusionSources(cell.NestedTables))
                        return true;
            }
        }
        return false;
    }

    private BodyLineMetricContext BodyLineMetrics(Paragraph paragraph, ParagraphFormatting formatting)
    {
        if (_bodyLineMetricContexts.TryGetValue(paragraph, out var cached))
            return cached;
        var result = BodyLineMetricContext.Legacy;
        var hasNaturalStrut = TryGetNaturalBodyStrutFormatting(paragraph, formatting, out var runFormatting);
        if (hasNaturalStrut)
            result = new BodyLineMetricContext(BuildForLayout("Ag", runFormatting).Height);
        if (BodyLineSpacingProfile != BodyApplicationLineSpacingProfile.ExistingBehavior
            && (_bodyLineSpacingProfile is not null || hasNaturalStrut))
            result = result with { SpacingPlan = BodyParagraphLineSpacingPlanner.Resolve(_doc, formatting, BodyLineSpacingProfile) };
        _bodyLineMetricContexts.Add(paragraph, result);
        return result;
    }

    // Only an already admitted SmallCaps retained plan uses this source-sized context.
    // Existing AllCaps/scalar contexts and their source eligibility remain unchanged.
    private double MeasureBodyCaseAdvance(Paragraph paragraph, ParagraphFormatting formatting, double naturalHeight)
    {
        var explicitMultiple = formatting.LineRule == LineSpacingRule.Multiple && formatting.LineSpacing > 0
            && (formatting.LineSpacingIsSet || Math.Abs(formatting.LineSpacing - ParagraphFormatting.Default.LineSpacing) > 0.0001);
        var referenceApplication = BodyLineSpacingProfile == BodyApplicationLineSpacingProfile.WordReferenceApplicationDefault
            && (BodyParagraphLineSpacingPlanner.Resolve(_doc, formatting, BodyLineSpacingProfile).Intent == BodyLineSpacingIntent.ApplicationDefault
                || _doc.Preserved.DocumentDefaults is not null);
        var naturalSourceContext = (explicitMultiple || referenceApplication) && !_bodyLineMetricsHaveExclusionSources;
        var existing = BodyLineMetrics(paragraph, formatting);
        var context = new BodyLineMetricContext(naturalSourceContext ? naturalHeight : Math.Max(existing.MinimumNaturalHeight, naturalHeight));
        if (BodyLineSpacingProfile != BodyApplicationLineSpacingProfile.ExistingBehavior
            && (_bodyLineSpacingProfile is not null || naturalSourceContext))
            context = context with { SpacingPlan = BodyParagraphLineSpacingPlanner.Resolve(_doc, formatting, BodyLineSpacingProfile) };
        return context.Measure(naturalHeight, formatting,
            context.SpacingPlan is null ? BodyNaturalLineHeightScale(paragraph, formatting) : 1).AdvanceHeight;
    }

    private bool TryGetNaturalBodyStrutFormatting(Paragraph paragraph, ParagraphFormatting formatting, out RunFormatting strut)
    {
        strut = RunFormatting.Default;
        var explicitMultiple = formatting.LineRule == LineSpacingRule.Multiple && formatting.LineSpacing > 0
            && (formatting.LineSpacingIsSet
                || Math.Abs(formatting.LineSpacing - ParagraphFormatting.Default.LineSpacing) > 0.0001);
        var referenceApplicationMultiple = BodyLineSpacingProfile == BodyApplicationLineSpacingProfile.WordReferenceApplicationDefault
            && BodyParagraphLineSpacingPlanner.Resolve(_doc, formatting, BodyLineSpacingProfile).Intent == BodyLineSpacingIntent.ApplicationDefault;
        var importedReference = _doc.Preserved.DocumentDefaults is not null
            && BodyLineSpacingProfile == BodyApplicationLineSpacingProfile.WordReferenceApplicationDefault;
        if (!(explicitMultiple || referenceApplicationMultiple || importedReference) || _bodyLineMetricsHaveExclusionSources
            || paragraph.DropCap is not null || formatting.Rtl || ContainsUnsupportedBodyDirection(paragraph.PlainText))
            return false;

        if (paragraph.Runs.Count == 0 && paragraph.SectionBreak is null
            && paragraph.SpanningFieldStart is null && paragraph.SpanningFieldOwner is null && !paragraph.EndsSpanningField
            && paragraph.MarkRevision == RevisionKind.None && paragraph.ParagraphFormatRevision is null
            && formatting.ListKind == ListKind.None && paragraph.PreservedNumbering is null)
        {
            // A runless paragraph still has a formatted paragraph mark. Measure its
            // resolved style/direct mark with the same font metrics as ordinary text;
            // the strut remains display-only and never becomes a model run.
            var mark = ResolveRunFmt(paragraph.MarkFormatting ?? RunFormatting.Default, paragraph, null);
            if (mark.Hidden || mark.WebHidden || mark.Rtl || mark.VerticalAlign != VerticalAlign.Baseline
                || mark.PositionPt != 0 || mark.SmallCaps || mark.AllCaps || mark.SymbolFont is not null
                || mark.TextEffects is not null || mark.CharacterSpacingPt != 0
                || mark.CharacterScalePercent is not (0 or 100)
                || mark.Underline || mark.Strikethrough || mark.DoubleStrikethrough)
                return false;
            strut = mark;
            return true;
        }
        if (paragraph.MarkFormatting is not null)
            return false;

        RunFormatting? uniform = null;
        var hasText = false;
        foreach (var run in paragraph.Runs)
        {
            if (!IsUnicodeLiteralRun(run) || run.Control is not null || run.TableFormula is not null
                || run.CrossReference is not null || run.Citation is not null || run.Ruby is not null
                || run.PreservedDrawing is not null || run.SubDocument is not null
                || run.IsPageBreak || run.IsColumnBreak || run.Revision != RevisionKind.None
                || run.FormatRevision is not null || run.NestedRevision is not null || run.MoveRevisionId is not null)
                return false;
            if (run.IsCommentReference)
            {
                if (run.Text.Length != 0 || run.CommentId is null) return false;
                continue;
            }
            if (run.Text.Any(character => character == '\t' || char.IsControl(character) && !IsBodySoftLineBreak(character)))
                return false;
            var resolved = ResolveRunFmt(run, paragraph);
            // PDF decoration placement still depends on the legacy advance. Hyperlinks synthesize
            // underline in BodyDisplayFormatting even when the authored run has no decoration.
            if (resolved.Underline || resolved.Strikethrough || resolved.DoubleStrikethrough || BodyHyperlink(run) is not null)
                return false;
            if (resolved.Hidden || resolved.WebHidden || resolved.Rtl || resolved.VerticalAlign != VerticalAlign.Baseline
                || resolved.PositionPt != 0 || resolved.SmallCaps || resolved.AllCaps || resolved.SymbolFont is not null
                || resolved.TextEffects is not null || resolved.CharacterSpacingPt != 0
                || resolved.CharacterScalePercent is not (0 or 100))
                return false;
            if (uniform is { } previous && (previous.FontFamily != resolved.FontFamily
                || previous.FontSizePt != resolved.FontSizePt || previous.Bold != resolved.Bold || previous.Italic != resolved.Italic))
                return false;
            uniform ??= resolved;
            hasText |= !string.IsNullOrWhiteSpace(run.Text);
        }
        if (!hasText || uniform is null)
            return false;
        strut = uniform;
        return true;
    }
}
