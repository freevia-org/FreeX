using FreeW.Core.Model;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.DocumentView;

public enum DrawingObjectVisualKind
{
    Image,
    Shape,
    Chart,
    WordArt,
    SmartArt,
    Group
}

public enum DrawingObjectGeometryKind
{
    Rectangle,
    RoundedRectangle,
    Ellipse,
    TextBox,
    Custom
}

public enum DrawingObjectFillKind
{
    None,
    Solid,
    Gradient,
    Pattern
}

public sealed record DrawingObjectGradientStopPlan(int Position, string ColorHex)
{
    public double Opacity { get; init; } = 1;
}

public sealed record DrawingObjectFillPlan(
    DrawingObjectFillKind Kind,
    string? ColorHex,
    int GradientAngle,
    IReadOnlyList<DrawingObjectGradientStopPlan> GradientStops,
    string? PatternPreset,
    string? PatternForegroundColorHex,
    string? PatternBackgroundColorHex)
{
    public static DrawingObjectFillPlan None { get; } = new(
        DrawingObjectFillKind.None,
        ColorHex: null,
        GradientAngle: 0,
        GradientStops: [],
        PatternPreset: null,
        PatternForegroundColorHex: null,
        PatternBackgroundColorHex: null);

    public string Summary
    {
        get
        {
            return Kind switch
            {
                DrawingObjectFillKind.Solid => "solid:" + (ColorHex ?? "none"),
                DrawingObjectFillKind.Gradient => "gradient:"
                    + GradientAngle.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ":"
                    + string.Join("/", GradientStops.Select(stop =>
                        stop.Position.ToString(System.Globalization.CultureInfo.InvariantCulture) + "=" + stop.ColorHex)),
                DrawingObjectFillKind.Pattern => "pattern:"
                    + (PatternPreset ?? "none")
                    + ":"
                    + (PatternForegroundColorHex ?? "none")
                    + "/"
                    + (PatternBackgroundColorHex ?? "none"),
                _ => "none"
            };
        }
    }
}

public sealed record DrawingObjectOutlinePlan(
    bool IsVisible,
    string? ColorHex,
    double WidthDip,
    string? DashStyle)
{
    /// <summary>Compound line type (<c>a:ln/@cmpd</c>, e.g. "dbl"); null is a single stroke.</summary>
    public string? CompoundStyle { get; init; }
}

public sealed record DrawingObjectTextRunPlan(
    string Text,
    RunFormatting Formatting,
    int ParagraphIndex,
    int RunIndex);

public sealed record DrawingObjectTextParagraphPlan(
    TextAlignment Alignment,
    IReadOnlyList<DrawingObjectTextRunPlan> Runs,
    ListKind ListKind = ListKind.None,
    int ListLevel = 0)
{
    public string? ListMarkerText { get; init; }
    public bool Rtl { get; init; }
    public bool AlignmentIsSet { get; init; }
    public ParagraphFormatting Formatting { get; init; } = ParagraphFormatting.Default;
    public string? StyleId { get; init; }
}

public sealed record DrawingObjectTextPlan(
    string Text,
    ShapeTextDirection Direction)
{
    public IReadOnlyList<DrawingObjectTextParagraphPlan> Paragraphs { get; init; } = [];
    public LinkedTextBoxFramePlan? LinkedFrame { get; init; }
    public double DefaultTabStopPt { get; init; } = PageSettings.WordDefaultTabStopPt;

    public bool IsRich => Paragraphs
        .SelectMany(paragraph => paragraph.Runs)
        .Any(run => run.Formatting != RunFormatting.Default);
}

public sealed record DrawingObjectTextGlyphPlan(
    char Character,
    int ParagraphIndex,
    int RunIndex,
    int Offset,
    int LineIndex,
    double X,
    double Y,
    double Width,
    double Height,
    RunFormatting Formatting)
{
    public string Text { get; init; } = Character.ToString();
    public bool RightToLeft { get; init; }
    public bool IsListMarker { get; init; }
    public double NativeTrackingDip { get; init; }
}

public sealed record DrawingObjectTextCaretStopPlan(
    int ParagraphIndex,
    int RunIndex,
    int Offset,
    int LineIndex,
    double X,
    double Y,
    double Height);

public sealed record DrawingObjectTabDecoration(
    double X1, double Y1, double X2, double Y2, TabLeader Leader, bool IsBar, int LineIndex)
{
    public RunFormatting Formatting { get; init; } = RunFormatting.Default;
}

public sealed record DrawingObjectTextLayoutPlan(
    double Width,
    double Height,
    IReadOnlyList<DrawingObjectTextGlyphPlan> Glyphs,
    IReadOnlyList<DrawingObjectTextCaretStopPlan> CaretStops)
{
    public IReadOnlyList<DrawingObjectTextLineBounds> Lines { get; init; } = [];
    public IReadOnlyList<DrawingObjectParagraphDecoration> Decorations { get; init; } = [];
    public IReadOnlyList<DrawingObjectTabDecoration> TabDecorations { get; init; } = [];
    public IReadOnlyList<DrawingObjectCharacterDecoration> CharacterDecorations { get; } =
        DrawingObjectCharacterDecorations.Build(Glyphs, Width, Height);
}

/// <summary>
/// Shared line breaking and glyph-position contract for floating shape text. Hosts supply only font
/// measurement; both renderers, caret maps, and selection highlights consume the resulting positions.
/// </summary>
public static class DrawingObjectTextLayoutPlanner
{
    public const double TextInsetDip = 4.0;

    public static double ResolveListIndent(int level, double markerWidth) =>
        Math.Max(24 * (Math.Clamp(level, 0, DocumentListMarkerSequencePlanner.MaximumDepth - 1) + 1),
            markerWidth + 8);

    public static DrawingObjectTextPlan BuildTextPlan(Shape shape, ReviewDisplayPolicy? review = null,
        IReadOnlyDictionary<string, string>? authorColors = null, TextDocument? document = null)
    {
        ArgumentNullException.ThrowIfNull(shape);
        var markers = new DocumentListMarkerSequencePlanner();
        var paragraphs = shape.TextParagraphs
            .Select((paragraph, paragraphIndex) =>
            {
                // Project the old paragraph properties and style together in Original view. The
                // source paragraph remains authoritative for edits and serialization.
                var displayParagraph = review?.DisplayParagraph(paragraph) ?? paragraph;
                var paragraphFormat = document is null ? displayParagraph.Formatting
                    : DocumentParagraphFormattingResolver.Resolve(document, displayParagraph);
                return new DrawingObjectTextParagraphPlan(
                    paragraphFormat.Alignment,
                    paragraph.Runs
                        .Select((run, runIndex) => new DrawingObjectTextRunPlan(
                            review is { } policy && !policy.IsRevisionTextVisible(run.Revision)
                                ? string.Empty : run.Text ?? string.Empty,
                            ReviewFormatting(run, review, authorColors, document, displayParagraph),
                            paragraphIndex,
                            runIndex))
                        .ToArray(),
                    paragraphFormat.ListKind,
                    paragraphFormat.ListLevel)
                {
                    ListMarkerText = paragraphFormat.ListKind == ListKind.None
                        ? null : markers.Advance(paragraphFormat).MarkerText,
                    Rtl = paragraphFormat.Rtl,
                    AlignmentIsSet = paragraphFormat.AlignmentIsSet,
                    Formatting = paragraphFormat,
                    StyleId = paragraph.StyleId
                };
            })
            .ToArray();
        var isCompactPlainText = paragraphs is [{ Runs: [{ } run] }]
            && run.Formatting == RunFormatting.Default
            && run.Text == shape.PlainText
            && paragraphs[0].Formatting == ParagraphFormatting.Default;
        return new DrawingObjectTextPlan(string.Join('\n', paragraphs.Select(p => string.Concat(p.Runs.Select(r => r.Text)))), shape.TextDirection)
        {
            Paragraphs = isCompactPlainText ? [] : paragraphs,
            DefaultTabStopPt = document?.Page.DefaultTabStopPt ?? PageSettings.WordDefaultTabStopPt
        };
    }

    private static RunFormatting ReviewFormatting(Run run, ReviewDisplayPolicy? review,
        IReadOnlyDictionary<string, string>? authorColors, TextDocument? document, Paragraph paragraph)
    {
        var direct = review?.DisplayRunFormatting(run.Formatting, run.FormatRevision) ?? run.Formatting;
        var formatting = document is null ? direct : DocumentRunFormattingResolver.ProjectForScript(
            DocumentRunFormattingResolver.Resolve(document, paragraph, direct, run.StyleId), run.Text);
        if (review is not { } policy)
            return formatting;
        var decision = policy.RevisionDecision(run.Revision);
        if (!decision.IsRevisionStylingApplied)
            return formatting;
        return formatting with
        {
            ColorHex = authorColors is null ? ReviewRevisionColorPlanner.FallbackColorHex
                : ReviewRevisionColorPlanner.ResolveColorHex(authorColors, run.RevisionAuthor),
            Underline = formatting.Underline || decision.IsInsertionDecorationApplied,
            Strikethrough = formatting.Strikethrough || decision.IsDeletionDecorationApplied
        };
    }

    public static IReadOnlyList<DrawingObjectTextGlyphPlan> Layout(
        DrawingObjectTextPlan plan,
        double widthDip,
        double heightDip,
        Func<string, RunFormatting, double> measure,
        Func<RunFormatting, double> lineHeight)
        => LayoutPlan(plan, widthDip, heightDip, measure, lineHeight).Glyphs;

    public static DrawingObjectTextLayoutPlan LayoutPlan(
        DrawingObjectTextPlan plan,
        double widthDip,
        double heightDip,
        Func<string, RunFormatting, double> measure,
        Func<RunFormatting, double> lineHeight,
        double defaultFontSizePt = 11)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(measure);
        ArgumentNullException.ThrowIfNull(lineHeight);

        if (plan.LinkedFrame is { } frame)
            return LinkedTextBoxFlowPlanner.Layout(plan with { LinkedFrame = null }, frame, widthDip, heightDip,
                measure, lineHeight, defaultFontSizePt);

        if (plan.Paragraphs.Count == 0)
        {
            plan = plan with
            {
                Paragraphs = [new DrawingObjectTextParagraphPlan(
                    TextAlignment.Left,
                    [new DrawingObjectTextRunPlan(plan.Text, RunFormatting.Default, 0, 0)])]
            };
        }

        var contentWidth = Math.Max(1, widthDip - TextInsetDip * 2);
        var lines = new List<TextLayoutLine>();
        var current = new TextLayoutLine(0, lineHeight(RunFormatting.Default), TextAlignment.Left);
        lines.Add(current);
        var lineIndex = 1;
        var paragraphIndent = 0d;
        var paragraphRtl = false;
        var paragraphFormat = ParagraphFormatting.Default;
        var activeParagraph = 0;
        var lineContentWidth = contentWidth;

        void StartLine(TextAlignment alignment)
        {
            current = new TextLayoutLine(lineIndex++, lineHeight(RunFormatting.Default), alignment);
            (current.Left, current.Right) = DrawingObjectParagraphGeometry.Insets(
                paragraphFormat, paragraphIndent, paragraphRtl, firstLine: false);
            current.Rtl = paragraphRtl;
            current.Formatting = paragraphFormat;
            current.ParagraphIndex = activeParagraph;
            lineContentWidth = Math.Max(1, contentWidth - current.Left - current.Right);
            lines.Add(current);
        }

        void FinishLine(bool justify = false)
        {
            current.Justify = justify && current.Alignment == TextAlignment.Justify;
        }

        for (var paragraphIndex = 0; paragraphIndex < plan.Paragraphs.Count; paragraphIndex++)
        {
            var paragraph = plan.Paragraphs[paragraphIndex];
            activeParagraph = paragraphIndex;
            paragraphRtl = paragraph.Rtl;
            paragraphFormat = paragraph.Formatting;
            current.Alignment = paragraph.Rtl && !paragraph.AlignmentIsSet && paragraph.Alignment == TextAlignment.Left
                ? TextAlignment.Right : paragraph.Alignment;
            paragraphIndent = 0;
            if (paragraph.ListMarkerText is { Length: > 0 } marker)
            {
                var formatting = paragraph.Runs.FirstOrDefault()?.Formatting ?? RunFormatting.Default;
                var markerWidth = Math.Max(1, measure(marker, formatting));
                paragraphIndent = DrawingObjectParagraphGeometry.ListIndent(paragraphFormat, paragraph.ListLevel, markerWidth);
                current.Marker = new TextLayoutMarker(marker, paragraphIndex, markerWidth, formatting);
            }
            (current.Left, current.Right) = DrawingObjectParagraphGeometry.Insets(
                paragraphFormat, paragraphIndent, paragraphRtl, firstLine: true);
            current.Rtl = paragraph.Rtl;
            current.Formatting = paragraphFormat;
            current.ParagraphIndex = paragraphIndex;
            current.GapBefore = DrawingObjectParagraphGeometry.GapBefore(
                paragraphIndex > 0 ? plan.Paragraphs[paragraphIndex - 1] : null, paragraph);
            lineContentWidth = Math.Max(1, contentWidth - current.Left - current.Right);
            if (paragraph.Runs.Count == 0)
            {
                current.CaretStops.Add(new TextLayoutCaret(paragraphIndex, 0, 0, current.Width, RunFormatting.Default));
            }
            else
            {
                var text = string.Concat(paragraph.Runs.Select(run => run.Text));
                var starts = new int[paragraph.Runs.Count];
                for (var index = 1; index < starts.Length; index++)
                    starts[index] = starts[index - 1] + paragraph.Runs[index - 1].Text.Length;

                // Text elements may span formatting runs. Resolve their endpoints back to source offsets.
                int RunAt(int offset, bool end)
                {
                    for (var index = 0; index < starts.Length - 1; index++)
                        if (offset < starts[index + 1] || (end && offset == starts[index + 1]))
                            return index;
                    return starts.Length - 1;
                }

                void AddCaret(int offset, bool end)
                {
                    var index = RunAt(offset, end);
                    var source = paragraph.Runs[index];
                    current.CaretStops.Add(new TextLayoutCaret(
                        source.ParagraphIndex, source.RunIndex, offset - starts[index], current.Width, source.Formatting));
                }

                double MeasureWord(int offset)
                {
                    var width = 0d;
                    while (offset < text.Length)
                    {
                        var element = System.Globalization.StringInfo.GetNextTextElement(text, offset);
                        if (char.IsWhiteSpace(element[0]))
                            break;
                        var f = paragraph.Runs[RunAt(offset, false)].Formatting;
                        var display = DrawingObjectTextTypography.Resolve(element, f, defaultFontSizePt);
                        width += Math.Max(1, measure(display.Text, display.Formatting)
                            + DrawingObjectTextTypography.Advance(element, f));
                        offset += element.Length;
                    }
                    return width;
                }

                double[]? tabMeasure = null;
                ParagraphTabStopPlacementPlan PlaceTab(int offset)
                {
                    if (tabMeasure is null)
                    {
                        tabMeasure = new double[text.Length];
                        for (var index = 0; index < text.Length;)
                        {
                            var element = System.Globalization.StringInfo.GetNextTextElement(text, index);
                            if (element[0] is '\t' or '\r' or '\n')
                            {
                                index += element.Length;
                                continue;
                            }
                            var formatting = paragraph.Runs[RunAt(index, false)].Formatting;
                            var display = DrawingObjectTextTypography.Resolve(element, formatting, defaultFontSizePt);
                            tabMeasure[index] = Math.Max(1, measure(display.Text, display.Formatting)
                                + DrawingObjectTextTypography.Advance(element, formatting));
                            index += element.Length;
                        }
                    }

                    var following = ParagraphTabStopLayoutPlanner.MeasureFollowingSegment(
                        offset + 1, text.Length, index => text[index], index => tabMeasure[index],
                        index => text[index] is '\r' or '\n');
                    // Stops are measured from the textbox text origin, including paragraph insets.
                    var pen = current.Left + current.Width;
                    var placement = ParagraphTabStopLayoutPlanner.BuildPlacementPlan(
                        pen, following.WidthDip, paragraphFormat.TabStops, plan.DefaultTabStopPt,
                        96.0 / 72.0, following.DecimalOffsetDip);
                    return ParagraphTabStopLayoutPlanner.ConstrainToLine(
                        placement, pen, following.WidthDip, contentWidth - current.Right);
                }

                AddCaret(0, false);
                for (var offset = 0; offset < text.Length;)
                {
                    var element = System.Globalization.StringInfo.GetNextTextElement(text, offset);
                    var character = element[0];
                    var run = paragraph.Runs[RunAt(offset, false)];
                    if (character is '\r' or '\n')
                    {
                        AddCaret(offset, false);
                        FinishLine();
                        StartLine(current.Alignment);
                        offset += element.Length;
                        AddCaret(offset, true);
                        continue;
                    }

                    if (character == '\t')
                    {
                        var placement = PlaceTab(offset);
                        // Keep the first following word on this line when it can fit. A tab
                        // alone must not create an invisible line at the right edge.
                        var followingWord = MeasureWord(offset + element.Length);
                        var required = Math.Min(followingWord, lineContentWidth);
                        if (current.Glyphs.Count > 0
                            && current.Width + placement.AdvanceDip + required > lineContentWidth)
                        {
                            FinishLine(justify: true);
                            StartLine(current.Alignment);
                            AddCaret(offset, false);
                            placement = PlaceTab(offset);
                            required = Math.Min(followingWord, lineContentWidth);
                        }

                        AddCaret(offset, false);
                        current.HasTab = true;
                        var room = Math.Max(0, lineContentWidth - current.Width - required);
                        var advance = Math.Min(placement.AdvanceDip, room);
                        if (placement.Leader != TabLeader.None && advance > ParagraphTabStopLayoutPlanner.SameStopToleranceDip)
                            current.TabLeaders.Add(new(current.Width, current.Width + advance, placement.Leader, run.Formatting));
                        current.Width += advance;
                        offset += element.Length;
                        AddCaret(offset, true);
                        continue;
                    }

                    if (!char.IsWhiteSpace(character)
                        && (offset == 0 || char.IsWhiteSpace(text[offset - 1])))
                    {
                        var wordWidth = MeasureWord(offset);

                        if (current.Width > 0
                            && wordWidth <= lineContentWidth
                            && current.Width + wordWidth > lineContentWidth)
                        {
                            FinishLine(justify: true);
                            StartLine(current.Alignment);
                            AddCaret(offset, false);
                        }
                    }

                    var display = DrawingObjectTextTypography.Resolve(element, run.Formatting, defaultFontSizePt);
                    var glyphWidth = Math.Max(1, measure(display.Text, display.Formatting)
                        + DrawingObjectTextTypography.Advance(element, run.Formatting));
                    if (current.Width > 0 && current.Width + glyphWidth > lineContentWidth)
                    {
                        FinishLine(justify: true);
                        StartLine(current.Alignment);
                        AddCaret(offset, false);
                    }

                    var sourceHeight = Math.Max(1, lineHeight(run.Formatting));
                    var glyphHeight = Math.Max(1, lineHeight(display.Formatting));
                    current.LineHeight = Math.Max(current.LineHeight, sourceHeight);
                    current.Glyphs.Add(new TextLayoutGlyph(
                        display.Text, run.ParagraphIndex, run.RunIndex, offset - starts[RunAt(offset, false)],
                        current.Width, glyphWidth, glyphHeight, display.Formatting,
                        display.IsSmallCapital ? Math.Max(0, sourceHeight - glyphHeight) : 0));
                    current.Width += glyphWidth;
                    offset += element.Length;
                    AddCaret(offset, true);
                }
            }

            // Paragraphs are hard line breaks even when the final run is empty. Keep the final line so
            // its caret stop remains addressable, but do not add a phantom line after the last paragraph.
            if (paragraphIndex < plan.Paragraphs.Count - 1)
            {
                FinishLine();
                StartLine(TextAlignment.Left);
            }
        }

        var glyphs = new List<DrawingObjectTextGlyphPlan>();
        var carets = new List<DrawingObjectTextCaretStopPlan>();
        var tabDecorations = new List<DrawingObjectTabDecoration>();
        var paragraphBounds = new Dictionary<int, (double Top, double Bottom)>();
        var lineBounds = new List<DrawingObjectTextLineBounds>();
        var y = 0d;
        for (var linePosition = 0; linePosition < lines.Count; linePosition++)
        {
            var line = lines[linePosition];
            y += line.GapBefore;
            System.Diagnostics.Debug.Assert(
                line.Index == linePosition,
                $"Floating shape text line indexes must be monotonic; expected {linePosition}, got {line.Index}.");
            var availableWidth = Math.Max(1, contentWidth - line.Left - line.Right);
            var effectiveHeight = DrawingObjectParagraphGeometry.LineHeight(line.Formatting, line.LineHeight);
            lineBounds.Add(new(line.Index, TextInsetDip + y, effectiveHeight));
            if (TextInsetDip + y < heightDip)
                paragraphBounds[line.ParagraphIndex] = paragraphBounds.TryGetValue(line.ParagraphIndex, out var bounds)
                    ? (bounds.Top, Math.Min(heightDip, TextInsetDip + y + effectiveHeight))
                    : (TextInsetDip + y, Math.Min(heightDip, TextInsetDip + y + effectiveHeight));
            var alignmentOffset = line.Alignment switch
            {
                TextAlignment.Center => Math.Max(0, (availableWidth - line.Width) / 2),
                TextAlignment.Right => Math.Max(0, availableWidth - line.Width),
                _ => 0
            };
            var lineTop = TextInsetDip + y;
            if (lineTop < heightDip)
            {
                var lineBottom = Math.Min(heightDip, lineTop + effectiveHeight);
                foreach (var leader in line.TabLeaders)
                {
                    var x1 = Math.Clamp(TextInsetDip + line.Left + alignmentOffset + leader.Start, 0, widthDip);
                    var x2 = Math.Clamp(TextInsetDip + line.Left + alignmentOffset + leader.End, 0, widthDip);
                    var strokeY = Math.Min(lineBottom, lineTop + effectiveHeight * (leader.Leader == TabLeader.MiddleDot ? 0.5 : 0.82));
                    if (x2 > x1)
                        tabDecorations.Add(new(x1, strokeY, x2, strokeY, leader.Leader, false, line.Index)
                            { Formatting = leader.Formatting });
                }

                foreach (var bar in ParagraphTabStopLayoutPlanner.BarPositionsDip(line.Formatting.TabStops, 96.0 / 72.0))
                {
                    var x = TextInsetDip + bar;
                    if (x >= 0 && x <= widthDip)
                        tabDecorations.Add(new(x, lineTop, x, lineBottom, TabLeader.None, true, line.Index)
                            { Formatting = plan.Paragraphs[line.ParagraphIndex].Runs.FirstOrDefault()?.Formatting ?? RunFormatting.Default });
                }
            }
            var lastInk = line.Glyphs.FindLastIndex(g => !string.IsNullOrWhiteSpace(g.Text));
            // Expanding spaces would move glyphs away from their resolved tab stops.
            var spaces = line.Justify && !line.HasTab
                ? line.Glyphs.Take(Math.Max(0, lastInk)).Where(g => g.Text == " ").Select(g => g.X + g.Width).ToArray()
                : [];
            var extra = spaces.Length > 0 ? Math.Max(0, availableWidth - line.Width) / spaces.Length : 0;
            double JustifyOffset(double x)
            {
                var index = Array.BinarySearch(spaces, x + 0.0001);
                return (index >= 0 ? index + 1 : ~index) * extra;
            }
            if (line.Marker is { } marker && y < heightDip)
                glyphs.Add(new DrawingObjectTextGlyphPlan(marker.Text[0], marker.ParagraphIndex, -1, 0,
                    line.Index, line.Rtl
                        ? TextInsetDip + line.Left + alignmentOffset + line.Width + JustifyOffset(line.Width)
                            + DrawingObjectParagraphGeometry.MarkerOffset(line.Formatting, marker.Width, true)
                        : TextInsetDip + line.Left + alignmentOffset
                            + DrawingObjectParagraphGeometry.MarkerOffset(line.Formatting, marker.Width, false),
                    TextInsetDip + y, marker.Width, effectiveHeight, marker.Formatting)
                    { Text = marker.Text, IsListMarker = true });
            foreach (var glyph in line.Glyphs)
            {
                if (y >= heightDip)
                    continue;
                glyphs.Add(new DrawingObjectTextGlyphPlan(
                    glyph.Text[0],
                    glyph.ParagraphIndex,
                    glyph.RunIndex,
                    glyph.Offset,
                    line.Index,
                    TextInsetDip + line.Left + alignmentOffset + glyph.X + JustifyOffset(glyph.X),
                    TextInsetDip + y + Math.Max(0, (effectiveHeight - line.LineHeight) / 2)
                        + RunBaselinePositionPlanner.ResolveOffsetDip(glyph.Formatting) + glyph.BaselineShift,
                    glyph.Width + JustifyOffset(glyph.X + glyph.Width) - JustifyOffset(glyph.X),
                    glyph.Height,
                    glyph.Formatting) { Text = glyph.Text });
            }
            foreach (var caret in line.CaretStops)
            {
                if (y >= heightDip)
                    continue;
                carets.Add(new DrawingObjectTextCaretStopPlan(
                    caret.ParagraphIndex,
                    caret.RunIndex,
                    caret.Offset,
                    line.Index,
                    TextInsetDip + line.Left + alignmentOffset + caret.X + JustifyOffset(caret.X),
                    TextInsetDip + y + RunBaselinePositionPlanner.ResolveOffsetDip(caret.Formatting),
                    effectiveHeight));
            }
            y += effectiveHeight;
        }

        var decorations = new List<DrawingObjectParagraphDecoration>();
        foreach (var (index, bounds) in paragraphBounds)
        {
            var p = plan.Paragraphs[index];
            var markerWidth = p.ListMarkerText is { Length: > 0 } marker
                ? Math.Max(1, measure(marker, p.Runs.FirstOrDefault()?.Formatting ?? RunFormatting.Default)) : 0;
            var indent = markerWidth > 0 ? DrawingObjectParagraphGeometry.ListIndent(p.Formatting, p.ListLevel, markerWidth) : 0;
            var (left, right) = DrawingObjectParagraphGeometry.Insets(p.Formatting, indent, p.Rtl, firstLine: false);
            if (DrawingObjectParagraphDecorations.ForParagraph(p.Formatting, contentWidth, left, right,
                    bounds.Top, bounds.Bottom - bounds.Top) is { } decoration)
                decorations.Add(decoration);
        }
        return new DrawingObjectTextLayoutPlan(widthDip, heightDip, glyphs, carets)
        { Decorations = DrawingObjectParagraphDecorations.Merge(decorations), Lines = lineBounds, TabDecorations = tabDecorations };
    }

    private sealed class TextLayoutLine(int index, double lineHeight, TextAlignment alignment)
    {
        public int Index { get; } = index;
        public int ParagraphIndex { get; set; }
        public double Width { get; set; }
        public double Left { get; set; }
        public double Right { get; set; }
        public double GapBefore { get; set; }
        public bool Justify { get; set; }
        public bool HasTab { get; set; }
        public ParagraphFormatting Formatting { get; set; } = ParagraphFormatting.Default;
        public bool Rtl { get; set; }
        public TextLayoutMarker? Marker { get; set; }
        public double LineHeight { get; set; } = Math.Max(1, lineHeight);
        public TextAlignment Alignment { get; set; } = alignment;
        public List<TextLayoutGlyph> Glyphs { get; } = [];
        public List<TextLayoutTabLeader> TabLeaders { get; } = [];
        public List<TextLayoutCaret> CaretStops { get; } = [];
    }

    private sealed record TextLayoutMarker(string Text, int ParagraphIndex, double Width, RunFormatting Formatting);
    private sealed record TextLayoutTabLeader(double Start, double End, TabLeader Leader, RunFormatting Formatting);

    private sealed record TextLayoutGlyph(
        string Text,
        int ParagraphIndex,
        int RunIndex,
        int Offset,
        double X,
        double Width,
        double Height,
        RunFormatting Formatting,
        double BaselineShift);

    private sealed record TextLayoutCaret(
        int ParagraphIndex,
        int RunIndex,
        int Offset,
        double X,
        RunFormatting Formatting);
}

public sealed record DrawingObjectEffectsPlan(
    bool HasShadow,
    string ShadowColorHex,
    double ShadowBlurDip,
    double ShadowDistanceDip,
    double ShadowDirectionDegrees,
    double ShadowOpacity,
    bool HasGlow,
    string GlowColorHex,
    double GlowRadiusDip,
    double GlowOpacity,
    bool HasSoftEdge,
    double SoftEdgeRadiusDip,
    bool HasReflection,
    bool HasBevel,
    double ReflectionOpacity = 0.38,
    double ReflectionDistanceDip = 4,
    double ReflectionDirectionDegrees = 90,
    double BevelWidthDip = 3,
    double BevelHeightDip = 3,
    double ReflectionBlurDip = 0.5,
    double ReflectionStartPosition = 0,
    double ReflectionEndOpacity = 0,
    double ReflectionEndPosition = 1,
    double ReflectionFadeDirectionDegrees = 90,
    double ReflectionScaleX = 1,
    double ReflectionScaleY = -1,
    double ReflectionSkewXDegrees = 0,
    double ReflectionSkewYDegrees = 0)
{
    public static DrawingObjectEffectsPlan None { get; } = new(
        HasShadow: false,
        ShadowColorHex: "#000000",
        ShadowBlurDip: 0,
        ShadowDistanceDip: 0,
        ShadowDirectionDegrees: 0,
        ShadowOpacity: 0,
        HasGlow: false,
        GlowColorHex: "#4472C4",
        GlowRadiusDip: 0,
        GlowOpacity: 0,
        HasSoftEdge: false,
        SoftEdgeRadiusDip: 0,
        HasReflection: false,
        HasBevel: false);

    public bool HasAny => HasShadow || HasGlow || HasSoftEdge || HasReflection || HasBevel;

    public string Summary
    {
        get
        {
            var parts = new List<string>(capacity: 5);
            if (HasShadow) parts.Add("shadow");
            if (HasGlow) parts.Add("glow");
            if (HasSoftEdge) parts.Add("soft-edge");
            if (HasReflection) parts.Add("reflection");
            if (HasBevel) parts.Add("bevel");
            return parts.Count == 0 ? "none" : string.Join(", ", parts);
        }
    }
}

public sealed record DrawingObjectWordArtPlan(
    string Text,
    WordArtStyle Style,
    WordArtWarp Warp,
    double FontSizeDip,
    string FontFamily,
    DrawingObjectFillPlan Fill,
    DrawingObjectOutlinePlan Outline,
    bool Bold,
    string WarpHint)
{
    public string FillColorHex =>
        Fill.ColorHex
        ?? Fill.GradientStops.FirstOrDefault()?.ColorHex
        ?? Fill.PatternForegroundColorHex
        ?? "#1F4E79";

    public string? OutlineColorHex => Outline.IsVisible ? Outline.ColorHex : null;

    public bool HasPatternFill => Fill.Kind == DrawingObjectFillKind.Pattern;

    public string StyleSummary =>
        "style:" + Style
        + ";fill:" + Fill.Summary
        + ";outline:" + (Outline.IsVisible ? Outline.ColorHex ?? "visible" : "none")
        + ";bold:" + (Bold ? "true" : "false")
        + ";warp:" + WarpHint;
}

public sealed record DrawingObjectWordArtGlyphPlacementPlan(
    double CenterXNormalized,
    double CenterYNormalized,
    double RotationRadians);

public sealed record DrawingObjectWordArtPlacementPlan(
    WordArtWarp Warp,
    IReadOnlyList<DrawingObjectWordArtGlyphPlacementPlan> Glyphs);

public sealed record DrawingObjectInlineWordArtPlan(
    DrawingObjectWordArtPlan WordArt,
    DrawingObjectEffectsPlan Effects)
{
    public string Summary => WordArt.StyleSummary + ";effects:" + Effects.Summary;
}

public sealed record DrawingObjectImagePlan(
    ImageFormat Format,
    int ByteLength,
    bool HasCrop,
    bool HasAdjustments,
    bool HasRecolor,
    bool HasEffects,
    bool HasArtisticEffect);

public sealed record DrawingObjectGroupChildVisualPlan(
    int ChildIndex,
    double OffsetXDip,
    double OffsetYDip,
    DrawingObjectVisualPlan Visual);

public sealed record DrawingObjectVisualPlan(
    DrawingObjectVisualKind Kind,
    DocumentFloatRect Rect,
    ImageWrapping Wrapping,
    int ZOrderIndex,
    bool BehindText,
    double RotationAngle,
    bool FlipH,
    bool FlipV,
    DrawingObjectGeometryKind? GeometryKind,
    CustomGeometry? CustomGeometry,
    DrawingObjectFillPlan Fill,
    DrawingObjectOutlinePlan Outline,
    DrawingObjectTextPlan? Text,
    DrawingObjectWordArtPlan? WordArt,
    DrawingObjectEffectsPlan Effects,
    IReadOnlyList<DrawingObjectGroupChildVisualPlan> GroupChildren,
    DrawingObjectImagePlan? Image,
    ChartVisualPlan? Chart,
    SmartArtVisualPlan? SmartArt);

public static class DrawingObjectVisualPlanner
{
    private const double DipPerPoint = 96.0 / 72.0;
    private const double WordArtOutlineWidthDip = DipPerPoint * 0.75;

    public static DrawingObjectVisualPlan BuildVisualPlan(
        Shape shape,
        DocumentFloatingObjectSnapshot snapshot,
        TextDocument? document = null,
        ReviewDisplayPolicy? review = null)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(snapshot);

        return new DrawingObjectVisualPlan(
            DrawingObjectVisualKind.Shape,
            snapshot.Rect,
            snapshot.Wrapping,
            snapshot.ZOrderIndex,
            snapshot.BehindText,
            shape.RotationAngle,
            shape.FlipH,
            shape.FlipV,
            shape.HasCustomGeometry ? DrawingObjectGeometryKind.Custom : ToGeometryKind(shape.Kind),
            // An intact DrawingML preset is re-synthesized for the shape's current size and outline.
            PresetShapeGeometry.ResolveRenderGeometry(shape),
            BuildFillPlan(shape),
            BuildOutlinePlan(shape),
            LinkedTextBoxFlowPlanner.BuildTextPlan(shape, document, review),
            WordArt: null,
            Effects: BuildEffectsPlan(shape.Effects),
            GroupChildren: [],
            Image: null,
            Chart: null,
            SmartArt: null);
    }

    public static DrawingObjectVisualPlan BuildVisualPlan(
        WordArt wordArt,
        DocumentFloatingObjectSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(wordArt);
        ArgumentNullException.ThrowIfNull(snapshot);
        var inlinePlan = BuildInlineWordArtPlan(wordArt);

        return new DrawingObjectVisualPlan(
            DrawingObjectVisualKind.WordArt,
            snapshot.Rect,
            snapshot.Wrapping,
            snapshot.ZOrderIndex,
            snapshot.BehindText,
            RotationAngle: wordArt.RotationAngle,
            FlipH: wordArt.FlipH,
            FlipV: wordArt.FlipV,
            GeometryKind: null,
            CustomGeometry: null,
            Fill: DrawingObjectFillPlan.None,
            Outline: new DrawingObjectOutlinePlan(false, null, 0, null),
            Text: null,
            WordArt: inlinePlan.WordArt,
            Effects: inlinePlan.Effects,
            GroupChildren: [],
            Image: null,
            Chart: null,
            SmartArt: null);
    }

    public static DrawingObjectVisualPlan BuildVisualPlan(
        InlineImage image,
        DocumentFloatingObjectSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(snapshot);

        return new DrawingObjectVisualPlan(
            DrawingObjectVisualKind.Image,
            snapshot.Rect,
            snapshot.Wrapping,
            snapshot.ZOrderIndex,
            snapshot.BehindText,
            image.RotationAngle,
            image.FlipH,
            image.FlipV,
            GeometryKind: null,
            CustomGeometry: null,
            Fill: DrawingObjectFillPlan.None,
            Outline: new DrawingObjectOutlinePlan(false, null, 0, null),
            Text: null,
            WordArt: null,
            Effects: DrawingObjectEffectsPlan.None,
            GroupChildren: [],
            Image: BuildImagePlan(image),
            Chart: null,
            SmartArt: null);
    }

    public static DrawingObjectVisualPlan BuildVisualPlan(
        Chart chart,
        DocumentFloatingObjectSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(snapshot);

        return new DrawingObjectVisualPlan(
            DrawingObjectVisualKind.Chart,
            snapshot.Rect,
            snapshot.Wrapping,
            snapshot.ZOrderIndex,
            snapshot.BehindText,
            RotationAngle: chart.RotationAngle,
            FlipH: chart.FlipH,
            FlipV: chart.FlipV,
            GeometryKind: null,
            CustomGeometry: null,
            Fill: DrawingObjectFillPlan.None,
            Outline: new DrawingObjectOutlinePlan(false, null, 0, null),
            Text: null,
            WordArt: null,
            Effects: DrawingObjectEffectsPlan.None,
            GroupChildren: [],
            Image: null,
            Chart: ChartSmartArtVisualPlanner.BuildChartPlan(chart),
            SmartArt: null);
    }

    public static DrawingObjectVisualPlan BuildVisualPlan(
        SmartArt smartArt,
        DocumentFloatingObjectSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(smartArt);
        ArgumentNullException.ThrowIfNull(snapshot);

        return new DrawingObjectVisualPlan(
            DrawingObjectVisualKind.SmartArt,
            snapshot.Rect,
            snapshot.Wrapping,
            snapshot.ZOrderIndex,
            snapshot.BehindText,
            RotationAngle: smartArt.RotationAngle,
            FlipH: smartArt.FlipH,
            FlipV: smartArt.FlipV,
            GeometryKind: null,
            CustomGeometry: null,
            Fill: DrawingObjectFillPlan.None,
            Outline: new DrawingObjectOutlinePlan(false, null, 0, null),
            Text: null,
            WordArt: null,
            Effects: DrawingObjectEffectsPlan.None,
            GroupChildren: [],
            Image: null,
            Chart: null,
            SmartArt: ChartSmartArtVisualPlanner.BuildSmartArtPlan(smartArt));
    }

    public static DrawingObjectInlineWordArtPlan BuildInlineWordArtPlan(WordArt wordArt)
    {
        ArgumentNullException.ThrowIfNull(wordArt);

        return new DrawingObjectInlineWordArtPlan(
            BuildWordArtPlan(wordArt),
            BuildWordArtEffectsPlan(wordArt.Style));
    }

    public static DrawingObjectWordArtPlacementPlan BuildWordArtPlacementPlan(
        WordArtWarp warp,
        IReadOnlyList<double> glyphWidths,
        double boundsWidthDip,
        double boundsHeightDip)
    {
        ArgumentNullException.ThrowIfNull(glyphWidths);
        if (glyphWidths.Count == 0 || boundsWidthDip <= 0 || boundsHeightDip <= 0)
            return new DrawingObjectWordArtPlacementPlan(warp, []);

        var totalWidth = glyphWidths.Sum();
        if (totalWidth <= 0 || warp is not (WordArtWarp.ArchUp or WordArtWarp.Wave1))
            return new DrawingObjectWordArtPlacementPlan(warp, []);

        var halfSpan = totalWidth / 2;
        var normalizedHalfSpan = Math.Max(1, halfSpan);
        var normalizedTotalWidth = Math.Max(1, totalWidth);
        var currentX = boundsWidthDip / 2 - halfSpan;
        var archDepth = Math.Min(boundsHeightDip * 0.28, Math.Max(3, totalWidth * 0.12));
        var waveAmplitude = Math.Min(boundsHeightDip * 0.08, Math.Max(2, totalWidth * 0.0275));
        var placements = new List<DrawingObjectWordArtGlyphPlacementPlan>(glyphWidths.Count);

        foreach (var width in glyphWidths)
        {
            var centerX = currentX + width / 2;
            var normalizedX = (centerX - boundsWidthDip / 2) / normalizedHalfSpan;
            double centerY;
            double tangent;
            if (warp == WordArtWarp.ArchUp)
            {
                centerY = boundsHeightDip / 2 - archDepth / 2 + archDepth * normalizedX * normalizedX;
                tangent = 2 * archDepth * normalizedX / normalizedHalfSpan;
            }
            else
            {
                var progress = (centerX - (boundsWidthDip / 2 - halfSpan)) / normalizedTotalWidth;
                var phase = Math.PI * 2 * progress;
                centerY = boundsHeightDip / 2 + waveAmplitude * Math.Sin(phase);
                tangent = waveAmplitude * Math.PI * 2 * Math.Cos(phase) / normalizedTotalWidth;
            }

            placements.Add(new DrawingObjectWordArtGlyphPlacementPlan(
                centerX / boundsWidthDip,
                centerY / boundsHeightDip,
                Math.Atan(tangent)));
            currentX += width;
        }

        return new DrawingObjectWordArtPlacementPlan(warp, placements);
    }

    public static DrawingObjectVisualPlan BuildVisualPlan(
        DrawingGroup group,
        DocumentFloatingObjectSnapshot snapshot,
        TextDocument? document = null,
        ReviewDisplayPolicy? review = null)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(snapshot);

        var children = new List<DrawingObjectGroupChildVisualPlan>();
        var childSnapshots = DocumentViewLayoutPlanner.BuildFloatingGroupChildSnapshots(group, snapshot.Rect);
        foreach (var childSnapshot in childSnapshots)
        {
            if (childSnapshot.ChildIndex < 0 || childSnapshot.ChildIndex >= group.Children.Count)
                continue;

            var child = group.Children[childSnapshot.ChildIndex];
            DrawingObjectVisualPlan? childPlan = child switch
            {
                InlineImage image => BuildVisualPlan(image, ChildSnapshot(snapshot, childSnapshot, image)),
                Shape shape => BuildVisualPlan(shape, ChildSnapshot(snapshot, childSnapshot, shape), document, review),
                Chart chart => BuildVisualPlan(chart, ChildSnapshot(snapshot, childSnapshot, chart)),
                WordArt wordArt => BuildVisualPlan(wordArt, ChildSnapshot(snapshot, childSnapshot, wordArt)),
                SmartArt smartArt => BuildVisualPlan(smartArt, ChildSnapshot(snapshot, childSnapshot, smartArt)),
                DrawingGroup nestedGroup => BuildVisualPlan(nestedGroup, ChildSnapshot(snapshot, childSnapshot, nestedGroup), document, review),
                _ => null
            };

            if (childPlan is null)
                continue;

            children.Add(new DrawingObjectGroupChildVisualPlan(
                childSnapshot.ChildIndex,
                childSnapshot.Rect.XDip - snapshot.Rect.XDip,
                childSnapshot.Rect.YDip - snapshot.Rect.YDip,
                childPlan));
        }

        return new DrawingObjectVisualPlan(
            DrawingObjectVisualKind.Group,
            snapshot.Rect,
            snapshot.Wrapping,
            snapshot.ZOrderIndex,
            snapshot.BehindText,
            RotationAngle: group.RotationAngle,
            FlipH: group.FlipH,
            FlipV: group.FlipV,
            GeometryKind: null,
            CustomGeometry: null,
            Fill: DrawingObjectFillPlan.None,
            Outline: new DrawingObjectOutlinePlan(false, null, 0, null),
            Text: null,
            WordArt: null,
            Effects: DrawingObjectEffectsPlan.None,
            GroupChildren: children,
            Image: null,
            Chart: null,
            SmartArt: null);
    }

    private static DocumentFloatingObjectSnapshot ChildSnapshot(
        DocumentFloatingObjectSnapshot groupSnapshot,
        DocumentFloatingGroupChildSnapshot childSnapshot,
        InlineImage image) =>
        new(
            DocumentFloatingObjectKind.Image,
            groupSnapshot.BlockIndex,
            groupSnapshot.RunIndex,
            childSnapshot.Rect,
            groupSnapshot.BehindText,
            groupSnapshot.ZOrderIndex,
            groupSnapshot.Wrapping,
            image.RotationAngle,
            image.FlipH,
            image.FlipV);

    private static DocumentFloatingObjectSnapshot ChildSnapshot(
        DocumentFloatingObjectSnapshot groupSnapshot,
        DocumentFloatingGroupChildSnapshot childSnapshot,
        Shape shape) =>
        new(
            DocumentFloatingObjectKind.Shape,
            groupSnapshot.BlockIndex,
            groupSnapshot.RunIndex,
            childSnapshot.Rect,
            groupSnapshot.BehindText,
            groupSnapshot.ZOrderIndex,
            groupSnapshot.Wrapping,
            shape.RotationAngle,
            shape.FlipH,
            shape.FlipV);

    private static DocumentFloatingObjectSnapshot ChildSnapshot(
        DocumentFloatingObjectSnapshot groupSnapshot,
        DocumentFloatingGroupChildSnapshot childSnapshot,
        Chart _) =>
        new(
            DocumentFloatingObjectKind.Chart,
            groupSnapshot.BlockIndex,
            groupSnapshot.RunIndex,
            childSnapshot.Rect,
            groupSnapshot.BehindText,
            groupSnapshot.ZOrderIndex,
            groupSnapshot.Wrapping);

    private static DocumentFloatingObjectSnapshot ChildSnapshot(
        DocumentFloatingObjectSnapshot groupSnapshot,
        DocumentFloatingGroupChildSnapshot childSnapshot,
        WordArt wordArt) =>
        new(
            DocumentFloatingObjectKind.WordArt,
            groupSnapshot.BlockIndex,
            groupSnapshot.RunIndex,
            childSnapshot.Rect,
            groupSnapshot.BehindText,
            groupSnapshot.ZOrderIndex,
            groupSnapshot.Wrapping,
            wordArt.RotationAngle,
            wordArt.FlipH,
            wordArt.FlipV);

    private static DocumentFloatingObjectSnapshot ChildSnapshot(
        DocumentFloatingObjectSnapshot groupSnapshot,
        DocumentFloatingGroupChildSnapshot childSnapshot,
        SmartArt _) =>
        new(
            DocumentFloatingObjectKind.SmartArt,
            groupSnapshot.BlockIndex,
            groupSnapshot.RunIndex,
            childSnapshot.Rect,
            groupSnapshot.BehindText,
            groupSnapshot.ZOrderIndex,
            groupSnapshot.Wrapping);

    private static DocumentFloatingObjectSnapshot ChildSnapshot(
        DocumentFloatingObjectSnapshot groupSnapshot,
        DocumentFloatingGroupChildSnapshot childSnapshot,
        DrawingGroup group) =>
        new(
            DocumentFloatingObjectKind.Group,
            groupSnapshot.BlockIndex,
            groupSnapshot.RunIndex,
            childSnapshot.Rect,
            groupSnapshot.BehindText,
            groupSnapshot.ZOrderIndex,
            groupSnapshot.Wrapping,
            group.RotationAngle,
            group.FlipH,
            group.FlipV);

    private static DrawingObjectGeometryKind ToGeometryKind(ShapeKind kind) =>
        kind switch
        {
            ShapeKind.Ellipse => DrawingObjectGeometryKind.Ellipse,
            ShapeKind.RoundedRectangle => DrawingObjectGeometryKind.RoundedRectangle,
            ShapeKind.TextBox => DrawingObjectGeometryKind.TextBox,
            _ => DrawingObjectGeometryKind.Rectangle
        };

    private static DrawingObjectFillPlan BuildFillPlan(Shape shape)
    {
        if (shape.ExtendedFill is { } fill)
        {
            return fill.Kind switch
            {
                ShapeFillKind.NoFill => DrawingObjectFillPlan.None,
                ShapeFillKind.Gradient => new DrawingObjectFillPlan(
                    DrawingObjectFillKind.Gradient,
                    ColorHex: null,
                    fill.GradientAngle,
                    fill.GradientStops
                        .Select(stop => new DrawingObjectGradientStopPlan(stop.Position, NormalizeHex(stop.ColorHex, "#000000")))
                        .ToList(),
                    PatternPreset: null,
                    PatternForegroundColorHex: null,
                    PatternBackgroundColorHex: null),
                ShapeFillKind.Pattern => new DrawingObjectFillPlan(
                    DrawingObjectFillKind.Pattern,
                    ColorHex: null,
                    GradientAngle: 0,
                    GradientStops: [],
                    fill.PatternPreset,
                    NormalizeHex(fill.PatternFgColorHex, "#4472C4"),
                    NormalizeHex(fill.PatternBgColorHex, "#FFFFFF")),
                _ => DrawingObjectFillPlan.None
            };
        }

        return string.IsNullOrWhiteSpace(shape.FillColorHex)
            ? DrawingObjectFillPlan.None
            : new DrawingObjectFillPlan(
                DrawingObjectFillKind.Solid,
                NormalizeHex(shape.FillColorHex, "#000000"),
                GradientAngle: 0,
                GradientStops: [],
                PatternPreset: null,
                PatternForegroundColorHex: null,
                PatternBackgroundColorHex: null);
    }

    private static DrawingObjectOutlinePlan BuildOutlinePlan(Shape shape)
    {
        if (string.IsNullOrWhiteSpace(shape.OutlineColorHex))
            return new DrawingObjectOutlinePlan(false, null, 0, shape.OutlineDash);

        return new DrawingObjectOutlinePlan(
            true,
            NormalizeHex(shape.OutlineColorHex, "#808080"),
            Math.Max(0.75, shape.OutlineWidthPt * DipPerPoint),
            shape.OutlineDash)
        {
            CompoundStyle = shape.OutlineCompound,
        };
    }

    private static DrawingObjectEffectsPlan BuildEffectsPlan(ShapeEffectLst? effects)
    {
        if (effects is null)
            return DrawingObjectEffectsPlan.None;

        return new DrawingObjectEffectsPlan(
            effects.HasShadow,
            NormalizeHex(effects.ShadowColorHex, "#000000"),
            EmuToDip(effects.ShadowBlurRad),
            EmuToDip(effects.ShadowDist),
            effects.ShadowDir / 60000.0,
            Math.Clamp(effects.ShadowAlpha / 100000.0, 0, 1),
            effects.HasGlow,
            NormalizeHex(effects.GlowColorHex, "#4472C4"),
            EmuToDip(effects.GlowRad),
            Math.Clamp(effects.GlowAlpha / 100000.0, 0, 1),
            effects.HasSoftEdge,
            EmuToDip(effects.SoftEdgeRad),
            effects.HasReflection,
            effects.HasBevel,
            Math.Clamp(effects.ReflectionStartAlpha / 100000.0, 0, 1),
            EmuToDip(effects.ReflectionDist),
            effects.ReflectionDir / 60000.0,
            EmuToDip(effects.BevelW),
            EmuToDip(effects.BevelH),
            EmuToDip(effects.ReflectionBlurRad),
            Math.Clamp(effects.ReflectionStartPosition / 100000.0, 0, 1),
            Math.Clamp(effects.ReflectionEndAlpha / 100000.0, 0, 1),
            Math.Clamp(effects.ReflectionEndPosition / 100000.0, 0, 1),
            effects.ReflectionFadeDir / 60000.0,
            Math.Clamp(effects.ReflectionScaleX / 100000.0, -4, 4),
            Math.Clamp(effects.ReflectionScaleY / 100000.0, -4, 4),
            effects.ReflectionSkewX / 60000.0,
            effects.ReflectionSkewY / 60000.0);
    }

    private static DrawingObjectWordArtPlan BuildWordArtPlan(WordArt wordArt)
    {
        var (fill, outline, _) = BuildWordArtStylePlan(wordArt.Style);
        var normalAutoFitScale = wordArt.TextFitMode == WordArtTextFitMode.NormalAutoFit
            && wordArt.NormalAutoFitFontScale is > 0
            ? Math.Clamp(wordArt.NormalAutoFitFontScale.Value, 1000, 100000) / 100000d
            : 1;
        return new DrawingObjectWordArtPlan(
            wordArt.Text,
            wordArt.Style,
            wordArt.Warp,
            Math.Max(1, wordArt.FontSizePt * DipPerPoint * normalAutoFitScale),
            string.IsNullOrWhiteSpace(wordArt.FontFamily) ? "Calibri" : wordArt.FontFamily,
            fill,
            outline,
            wordArt.Bold,
            BuildWordArtWarpHint(wordArt.Warp));
    }

    private static DrawingObjectImagePlan BuildImagePlan(InlineImage image) =>
        new(
            image.Format,
            image.DisplayBytes.Length,
            image.HasCrop,
            image.HasAdjustments,
            image.HasRecolor,
            image.HasEffects,
            image.HasArtisticEffect);

    private static DrawingObjectEffectsPlan BuildWordArtEffectsPlan(WordArtStyle style) =>
        style switch
        {
            WordArtStyle.Shadow => WordArtShadow("#2E2E2E", 50800, 38100, 0.4),
            WordArtStyle.ChromeTwo => WordArtShadow("#1F4E79", 38100, 25400, 0.3),
            WordArtStyle.ShadowOrange => WordArtShadow("#ED7D31", 50800, 38100, 0.5),
            WordArtStyle.GlowBlue or WordArtStyle.GlowGold => new DrawingObjectEffectsPlan(
                HasShadow: false,
                ShadowColorHex: "#000000",
                ShadowBlurDip: 0,
                ShadowDistanceDip: 0,
                ShadowDirectionDegrees: 0,
                ShadowOpacity: 0,
                HasGlow: true,
                GlowColorHex: style == WordArtStyle.GlowGold ? "#C09000" : "#2E75B6",
                GlowRadiusDip: EmuToDip(101600),
                GlowOpacity: 0.6,
                HasSoftEdge: false,
                SoftEdgeRadiusDip: 0,
                HasReflection: false,
                HasBevel: false),
            WordArtStyle.Reflection => DrawingObjectEffectsPlan.None with { HasReflection = true },
            WordArtStyle.Bevel => DrawingObjectEffectsPlan.None with { HasBevel = true },
            _ => DrawingObjectEffectsPlan.None
        };

    private static DrawingObjectEffectsPlan WordArtShadow(
        string colorHex,
        int blurRad,
        int dist,
        double opacity) =>
        new(
            HasShadow: true,
            ShadowColorHex: colorHex,
            ShadowBlurDip: EmuToDip(blurRad),
            ShadowDistanceDip: EmuToDip(dist),
            ShadowDirectionDegrees: 45,
            ShadowOpacity: opacity,
            HasGlow: false,
            GlowColorHex: "#4472C4",
            GlowRadiusDip: 0,
            GlowOpacity: 0,
            HasSoftEdge: false,
            SoftEdgeRadiusDip: 0,
            HasReflection: false,
            HasBevel: false);

    private static (DrawingObjectFillPlan Fill, DrawingObjectOutlinePlan Outline, bool Bold) BuildWordArtStylePlan(WordArtStyle style) =>
        style switch
        {
            WordArtStyle.GradientFill => (
                GradientFill(5400000, (0, "#4472C4"), (100000, "#ED7D31")),
                NoWordArtOutline(),
                true),
            WordArtStyle.GradFillMulti => (
                GradientFill(5400000, (0, "#FF6000"), (50000, "#C00000"), (100000, "#7030A0")),
                NoWordArtOutline(),
                true),
            WordArtStyle.FillGold => (
                GradientFill(5400000, (0, "#C09000"), (100000, "#8B6200")),
                NoWordArtOutline(),
                true),
            WordArtStyle.ChromeOne => (
                GradientFill(5400000, (0, "#C0C0C0"), (35000, "#FFFFFF"), (65000, "#A0A8B0"), (100000, "#E8E8E8")),
                WordArtOutline("#242424", WordArtOutlineWidthDip * 2),
                true),
            WordArtStyle.PatternFill => (
                new DrawingObjectFillPlan(
                    DrawingObjectFillKind.Pattern,
                    ColorHex: null,
                    GradientAngle: 0,
                    GradientStops: [],
                    PatternPreset: "diagCross",
                    PatternForegroundColorHex: "#1F4E79",
                    PatternBackgroundColorHex: "#FFFFFF"),
                WordArtOutline("#1F4E79"),
                true),
            WordArtStyle.Outline => (SolidFill("#1F4E79"), WordArtOutline("#2E2E2E"), true),
            WordArtStyle.ChromeTwo => (SolidFill("#FFFFFF"), WordArtOutline("#1F4E79", DipPerPoint), true),
            WordArtStyle.FillWhite => (SolidFill("#FFFFFF"), WordArtOutline("#242424"), true),
            WordArtStyle.ShadowOrange or WordArtStyle.Bevel => (SolidFill("#ED7D31"), NoWordArtOutline(), true),
            WordArtStyle.GlowBlue or WordArtStyle.GlowGold => (SolidFill("#242424"), NoWordArtOutline(), true),
            WordArtStyle.FillBlue or WordArtStyle.Shadow or WordArtStyle.Reflection => (SolidFill("#1F4E79"), NoWordArtOutline(), true),
            _ => (SolidFill("#1F4E79"), NoWordArtOutline(), true)
        };

    private static DrawingObjectFillPlan SolidFill(string colorHex) =>
        new(
            DrawingObjectFillKind.Solid,
            colorHex,
            GradientAngle: 0,
            GradientStops: [],
            PatternPreset: null,
            PatternForegroundColorHex: null,
            PatternBackgroundColorHex: null);

    private static DrawingObjectFillPlan GradientFill(int angle, params (int Position, string ColorHex)[] stops) =>
        new(
            DrawingObjectFillKind.Gradient,
            ColorHex: null,
            angle,
            stops.Select(stop => new DrawingObjectGradientStopPlan(stop.Position, stop.ColorHex)).ToList(),
            PatternPreset: null,
            PatternForegroundColorHex: null,
            PatternBackgroundColorHex: null);

    private static DrawingObjectOutlinePlan NoWordArtOutline() =>
        new(false, null, 0, null);

    private static DrawingObjectOutlinePlan WordArtOutline(string colorHex, double widthDip = WordArtOutlineWidthDip) =>
        new(true, colorHex, widthDip, null);

    private static string BuildWordArtWarpHint(WordArtWarp warp) =>
        warp switch
        {
            WordArtWarp.None => "none",
            WordArtWarp.ArchUp or WordArtWarp.ArchDown or WordArtWarp.Circle or WordArtWarp.Button => "arc",
            WordArtWarp.Wave1 or WordArtWarp.Wave2 => "wave",
            WordArtWarp.Inflate or WordArtWarp.Deflate or WordArtWarp.InflateBottom => "inflate",
            WordArtWarp.ChevronUp or WordArtWarp.ChevronDown => "chevron",
            WordArtWarp.FadeRight or WordArtWarp.FadeLeft => "fade",
            WordArtWarp.SlantUp or WordArtWarp.SlantDown => "slant",
            _ => "custom"
        };

    private static double EmuToDip(int emu) =>
        emu / 12700.0 * DipPerPoint;

    private static string NormalizeHex(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;

        var hex = value.Trim();
        if (hex.StartsWith('#'))
            hex = hex[1..];
        if (hex.Length == 8)
            hex = hex[2..];
        if (hex.Length != 6)
            return fallback;

        return int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out _)
            ? "#" + hex.ToUpperInvariant()
            : fallback;
    }
}
