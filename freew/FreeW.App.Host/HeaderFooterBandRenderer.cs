using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FreeW.App.Host.Editing;
using FreeW.Core.Model;
using DocumentFloatingObjectSnapshot = FreeW.App.Presentation.DocumentView.DocumentFloatingObjectSnapshot;
using ModelParagraph = FreeW.Core.Model.Paragraph;
using ModelTextAlignment = FreeW.Core.Model.TextAlignment;

namespace FreeW.App.Host;

/// <summary>Field values a header/footer band resolves PAGE/NUMPAGES/SECTION fields against.</summary>
internal readonly record struct HeaderFooterBandContext(
    int PageNumber,
    string? PageNumberText,
    int PageCount,
    int SectionOrdinal = 1,
    int SectionPageCount = 0);

/// <summary>
/// Layout of one header/footer slot at a given width: the height its in-flow paragraphs occupy and
/// the vertical offset of every framed paragraph (see <see cref="ModelParagraph.FrameHorizontalAlignment"/>).
/// Independent of the page number, so one measurement serves every page that shows the slot.
/// </summary>
internal sealed record HeaderFooterBandMetrics(double HeightDip, IReadOnlyList<double> FrameTopsDip);

/// <summary>
/// A header/footer slot's anchored drawings in page coordinates, split into the layer drawn behind the
/// page text and the layer drawn in front of it. <paramref name="Retainer"/> keeps the paginated text-box
/// flows alive for as long as the layers are shown.
/// </summary>
internal sealed record HeaderFooterAnchoredLayers(Visual? Behind, Visual? Front, object Retainer);

/// <summary>Hosts one page-space <see cref="Visual"/> layer in a WPF layout tree (no hit testing).</summary>
internal sealed class PageVisualLayerElement : FrameworkElement
{
    private readonly Visual _visual;
    private readonly object _retainer;

    internal PageVisualLayerElement(Visual visual, object retainer)
    {
        _visual = visual;
        _retainer = retainer;
        IsHitTestVisible = false;
        AddVisualChild(visual);
    }

    internal Visual Layer => _visual;

    internal object Retainer => _retainer;

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) =>
        index == 0 ? _visual : throw new ArgumentOutOfRangeException(nameof(index));
}

/// <summary>
/// Renders a header or footer slot for Print / Print Preview / PDF / XPS the way the body is rendered:
/// through the same model-to-FlowDocument mapping (<see cref="DocumentView"/>), so every paragraph, its
/// alignment, indents and spacing, tab stops (including the Header/Footer styles' centre and right
/// stops), run formatting, fields, inline images and Word's no-kerning default match the body text —
/// instead of the single flattened 11pt Calibri line the print overlay used to draw.
/// </summary>
internal static class HeaderFooterBandRenderer
{
    private const double MeasureToleranceDip = 0.5;
    private const double SentinelLineHeightDip = 1.0;

    /// <summary>
    /// Text ending exactly on a right tab stop at the right margin (the Footer style's right stop) must
    /// not wrap for a sub-pixel measuring difference, so the line box gets this much slack.
    /// </summary>
    private const double TabStopSlackDip = 1.5;

    /// <summary>Word's own "Header/Footer from edge" default (0.5") for a section that leaves it unspecified.</summary>
    private const double DefaultEdgeDistancePt = 36;

    internal static double HeaderDistanceDip(PageSettings page) =>
        PageLayout.PointsToDip(page.HeaderDistancePt > 0 ? page.HeaderDistancePt : DefaultEdgeDistancePt);

    internal static double FooterDistanceDip(PageSettings page) =>
        PageLayout.PointsToDip(page.FooterDistancePt > 0 ? page.FooterDistancePt : DefaultEdgeDistancePt);

    /// <summary>A header/footer can never claim more than this share of the sheet.</summary>
    internal static double MaxBandHeightDip(PageSettings page) =>
        Math.Max(1, PageLayout.PageSizeDip(page).Height / 2);

    /// <summary>
    /// How far a header taller than the top margin (or a footer taller than the bottom margin) pushes
    /// the body text area in, matching Word: the body starts below the header's last line rather than
    /// at the margin, and ends above the footer's first line.
    /// </summary>
    internal static (double TopDip, double BottomDip) ResolveBodyInsetsDip(
        TextDocument model,
        PageSettings page,
        HeaderFooter? header,
        HeaderFooter? footer,
        bool includeEmptyParagraphs = false)
    {
        var (contentWidthDip, _) = PageLayout.ContentAreaDip(page);
        if (contentWidthDip <= 0)
            return (0, 0);

        var (_, marginTop, _, marginBottom) = PageLayout.MarginsDip(page);
        var maxHeight = MaxBandHeightDip(page);
        var top = 0.0;
        var bottom = 0.0;
        if (header is not null && (header.HasContent || (includeEmptyParagraphs && HasLayoutContent(header)))
            && page.MarginTopPt >= 0)
        {
            var height = Measure(model, header, isHeader: true, contentWidthDip, maxHeight, includeEmptyParagraphs).HeightDip;
            top = Math.Max(0, HeaderDistanceDip(page) + height - marginTop);
        }

        if (footer is { HasContent: true } && page.MarginBottomPt >= 0)
        {
            var height = Measure(model, footer, isHeader: false, contentWidthDip, maxHeight).HeightDip;
            bottom = Math.Max(0, FooterDistanceDip(page) + height - marginBottom);
        }

        return (top, bottom);
    }

    /// <summary>
    /// True when the slot has paragraphs or a layout table, even if every paragraph is empty: Word lays an
    /// empty header paragraph out at its own line height, so a first-page header made of blank paragraphs
    /// still pushes the body down.
    /// </summary>
    internal static bool HasLayoutContent(HeaderFooter slot) => slot.HasOrderedBlocks
        ? slot.OrderedBlocks!.Count > 0 : slot.Paragraphs.Count > 0 || slot.Table is not null;

    /// <summary>Measures <paramref name="slot"/> at <paramref name="widthDip"/>, capped at <paramref name="maxHeightDip"/>.</summary>
    internal static HeaderFooterBandMetrics Measure(
        TextDocument model,
        HeaderFooter slot,
        bool isHeader,
        double widthDip,
        double maxHeightDip,
        bool includeEmptyParagraphs = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(slot);
        if (widthDip <= 0 || maxHeightDip <= 0
            || (!slot.HasContent && !(includeEmptyParagraphs && HasLayoutContent(slot))))
            return new HeaderFooterBandMetrics(0, []);

        var context = new HeaderFooterBandContext(1, null, 1);
        var (inFlow, framed) = Partition(slot);
        var layoutTable = slot.HasOrderedBlocks ? null : slot.Table;
        var flowHeight = inFlow.Count == 0 && layoutTable is null
            ? 0
            : MeasureFlowHeight(
                BuildFlow(model, inFlow, layoutTable, isHeader, context, widthDip + TableOverflowDip(layoutTable, widthDip), null),
                widthDip + TableOverflowDip(layoutTable, widthDip),
                maxHeightDip);

        var frameTops = new List<double>(framed.Count);
        var height = flowHeight;
        foreach (var (paragraph, precedingInFlowCount) in framed)
        {
            // A text-anchored frame starts level with the paragraph that follows it in the story.
            var top = precedingInFlowCount == 0
                ? 0
                : MeasureFlowHeight(
                    BuildFlow(model, inFlow.Take(precedingInFlowCount).ToList(), null, isHeader, context, widthDip, null),
                    widthDip,
                    maxHeightDip);
            frameTops.Add(top);
            var frameHeight = MeasureFlowHeight(
                BuildFlow(model, [paragraph], null, isHeader, context, widthDip, paragraph.FrameHorizontalAlignment),
                widthDip,
                maxHeightDip);
            height = Math.Max(height, Math.Min(maxHeightDip, top + frameHeight));
        }

        return new HeaderFooterBandMetrics(height, frameTops);
    }

    /// <summary>
    /// Builds the visual for <paramref name="slot"/> with its top-left corner at the origin; the caller
    /// positions it. Returns null when there is nothing to draw.
    /// </summary>
    internal static ContainerVisual? Render(
        TextDocument model,
        HeaderFooter slot,
        bool isHeader,
        HeaderFooterBandContext context,
        double widthDip,
        HeaderFooterBandMetrics metrics,
        double maxHeightDip,
        PageSettings? page = null,
        Point bandOriginDip = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(metrics);
        if (widthDip <= 0 || maxHeightDip <= 0 || !slot.HasContent)
            return null;

        var band = new BandVisual();
        var (inFlow, framed) = Partition(slot);
        var layoutTable = slot.HasOrderedBlocks ? null : slot.Table;
        if (inFlow.Count > 0 || layoutTable is not null)
        {
            // A table wider than the band (Word lets it hang into the margin) must not be clipped at the
            // band edge: a right-to-left table anchors at the right margin and so overflows to the left.
            var overflowDip = TableOverflowDip(layoutTable, widthDip);
            AddFlowPage(
                band,
                band,
                BuildFlow(model, inFlow, layoutTable, isHeader, context, widthDip + overflowDip, null),
                widthDip + overflowDip,
                maxHeightDip,
                0,
                layoutTable is { RightToLeft: true } ? -overflowDip : 0);
        }

        for (var index = 0; index < framed.Count; index++)
        {
            var paragraph = framed[index].Paragraph;
            var top = index < metrics.FrameTopsDip.Count ? metrics.FrameTopsDip[index] : 0;
            AddFlowPage(
                band,
                band,
                BuildFlow(model, [paragraph], null, isHeader, context, widthDip, paragraph.FrameHorizontalAlignment),
                widthDip,
                Math.Max(1, maxHeightDip - top),
                top);
        }

        if (page is not null)
        {
            var (behind, front) = BuildFloatingLayers(
                band, model, slot, inFlow, isHeader, context, page, bandOriginDip, widthDip, maxHeightDip);
            if (behind is not null)
                band.Children.Insert(0, behind);
            if (front is not null)
                band.Children.Add(front);
        }

        return band.Children.Count == 0 ? null : band;
    }

    /// <summary>True when the slot holds anything <see cref="BuildFloatingLayers"/> draws.</summary>
    internal static bool HasAnchoredObjects(HeaderFooter? slot) =>
        slot is not null && (slot.HasOrderedBlocks || slot.Table is null)
        && RootParagraphs(slot).Any(entry =>
            entry.Paragraph.LegacyTextBoxFrame is not null || entry.Paragraph.Runs.Any(IsFloatingRun));

    private static IEnumerable<(ModelParagraph Paragraph, int Index)> RootParagraphs(HeaderFooter slot) =>
        (slot.HasOrderedBlocks ? slot.OrderedBlocks! : slot.Paragraphs)
            .Select((block, index) => (Block: block, Index: index))
            .Where(entry => entry.Block is ModelParagraph)
            .Select(entry => ((ModelParagraph)entry.Block, entry.Index));

    /// <summary>
    /// The slot's anchored drawings (positioned legacy VML text boxes and DrawingML floating objects),
    /// in page coordinates, for a page surface that lays out the slot's in-flow text itself -- the live
    /// editor's page view, whose header/footer sub-editors show only the in-flow paragraphs. The band
    /// is placed exactly where Print / Print Preview place it (header distance from the top edge;
    /// footer distance from the bottom edge), so the drawings land where they print. Null when the slot
    /// has nothing anchored.
    /// </summary>
    internal static HeaderFooterAnchoredLayers? RenderAnchoredObjects(
        TextDocument model,
        HeaderFooter? slot,
        bool isHeader,
        HeaderFooterBandContext context,
        PageSettings page)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(page);
        if (slot is null || !slot.HasContent || !HasAnchoredObjects(slot))
            return null;

        var (contentWidth, _) = PageLayout.ContentAreaDip(page);
        if (contentWidth <= 0)
            return null;
        var (marginLeft, _, _, _) = PageLayout.MarginsDip(page);
        var (_, pageHeight) = PageLayout.PageSizeDip(page);
        var maxHeight = MaxBandHeightDip(page);
        var metrics = Measure(model, slot, isHeader, contentWidth, maxHeight);
        var origin = isHeader
            ? new Point(marginLeft, HeaderDistanceDip(page))
            : new Point(marginLeft, Math.Max(0, pageHeight - FooterDistanceDip(page) - metrics.HeightDip));

        var retainer = new BandVisual();
        var (inFlow, _) = Partition(slot);
        var (behind, front) = BuildFloatingLayers(
            retainer, model, slot, inFlow, isHeader, context, page, origin, contentWidth, maxHeight);
        if (behind is null && front is null)
            return null;

        // The layers are offset by -origin for a band placed at origin; undo that for page space.
        ContainerVisual? ToPageSpace(ContainerVisual? layer)
        {
            if (layer is null)
                return null;
            var pageSpace = new ContainerVisual { Offset = new Vector(origin.X, origin.Y) };
            pageSpace.Children.Add(layer);
            return pageSpace;
        }

        return new HeaderFooterAnchoredLayers(ToPageSpace(behind), ToPageSpace(front), retainer);
    }

    /// <summary>
    /// Draws the slot's anchored drawings -- DrawingML floating pictures/shapes in its paragraphs and
    /// positioned legacy VML text boxes (<see cref="ModelParagraph.LegacyTextBoxFrame"/>, e.g. Word's
    /// circled page number in the bottom margin) -- at their page/margin/paragraph-relative positions.
    /// Positions are computed in page space and the layers are offset by -<paramref name="bandOriginDip"/>,
    /// since the caller places the band at that origin. Behind-text objects go under the band's text,
    /// the rest above it. Fields inside a text box resolve against <paramref name="context"/> (this page).
    /// </summary>
    private static (ContainerVisual? Behind, ContainerVisual? Front) BuildFloatingLayers(
        BandVisual band,
        TextDocument model,
        HeaderFooter slot,
        IReadOnlyList<FreeW.Core.Model.Block> inFlow,
        bool isHeader,
        HeaderFooterBandContext context,
        PageSettings page,
        Point bandOriginDip,
        double widthDip,
        double maxHeightDip)
    {
        var behind = new ContainerVisual { Offset = new Vector(-bandOriginDip.X, -bandOriginDip.Y) };
        var front = new ContainerVisual { Offset = new Vector(-bandOriginDip.X, -bandOriginDip.Y) };

        // Paragraph tops inside the band (by in-flow position), measured lazily: only a paragraph that
        // anchors something needs one.
        double ParagraphTop(ModelParagraph paragraph)
        {
            var index = -1;
            for (var i = 0; i < inFlow.Count; i++)
            {
                if (ReferenceEquals(inFlow[i], paragraph))
                {
                    index = i;
                    break;
                }
            }

            return index <= 0
                ? 0
                : MeasureFlowHeight(
                    BuildFlow(model, inFlow.Take(index).ToList(), null, isHeader, context, widthDip, null),
                    widthDip,
                    maxHeightDip);
        }

        // DrawingML anchors (wp:anchor pictures, shapes, charts...) in the slot's own paragraphs.
        var surface = FreeW.App.Presentation.DocumentView.DocumentViewLayoutPlanner.BuildFloatingOverlaySurfacePlan(
            page, printLayout: true, plainInsetDip: 0);
        var snapshots = new List<(DocumentFloatingObjectSnapshot Snapshot, FreeW.Core.Model.Run Run)>();
        foreach (var (paragraph, paragraphIndex) in RootParagraphs(slot))
        {
            if (paragraph.LegacyTextBoxFrame is not null || !paragraph.Runs.Any(IsFloatingRun))
                continue;

            var anchorContentY = bandOriginDip.Y + ParagraphTop(paragraph) - surface.MarginTopDip;
            foreach (var snapshot in FreeW.App.Presentation.DocumentView.DocumentViewLayoutPlanner.BuildFloatingObjectSnapshots(
                         paragraph, paragraphIndex, anchorContentY, surface, columnCount: 1))
            {
                snapshots.Add((snapshot, paragraph.Runs[snapshot.RunIndex]));
            }
        }

        foreach (var behindText in new[] { true, false })
        {
            var ordered = snapshots
                .Where(entry => entry.Snapshot.BehindText == behindText)
                .OrderBy(entry => entry.Snapshot.ZOrderIndex)
                .ThenBy(entry => entry.Snapshot.BlockIndex)
                .ThenBy(entry => entry.Snapshot.RunIndex)
                .ToList();
            if (ordered.Count == 0)
                continue;

            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen())
            {
                foreach (var (snapshot, run) in ordered)
                {
                    if (!TryDrawConnectorLine(dc, snapshot, run))
                        HeaderFooterPaginator.DrawFloatingRun(dc, snapshot, run);
                }
            }

            (behindText ? behind : front).Children.Add(drawing);
        }

        // Positioned legacy VML text boxes: consecutive paragraphs share one frame instance.
        var groups = new List<(LegacyTextBoxFrame Frame, List<ModelParagraph> Paragraphs)>();
        foreach (var (paragraph, _) in RootParagraphs(slot))
        {
            if (paragraph.LegacyTextBoxFrame is not { } frame)
                continue;
            if (groups.Count > 0 && ReferenceEquals(groups[^1].Frame, frame))
                groups[^1].Paragraphs.Add(paragraph);
            else
                groups.Add((frame, [paragraph]));
        }

        foreach (var (frame, paragraphs) in groups)
        {
            var rect = ResolveLegacyFrameRect(frame, page, bandOriginDip.Y, isHeader ? null : bandOriginDip.Y);
            if (rect.Width <= 0 || rect.Height <= 0)
                continue;

            var frameVisual = new ContainerVisual();
            var shape = new DrawingVisual();
            using (var dc = shape.RenderOpen())
            {
                var fill = BrushFromHex(frame.FillColorHex);
                var pen = BrushFromHex(frame.StrokeColorHex) is { } strokeBrush
                    ? new Pen(strokeBrush, Math.Max(0.5, PageLayout.PointsToDip(frame.StrokeWidthPt)))
                    : null;
                if (fill is not null || pen is not null)
                {
                    if (frame.IsEllipse)
                        dc.DrawEllipse(fill, pen, new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), rect.Width / 2, rect.Height / 2);
                    else
                        dc.DrawRectangle(fill, pen, rect);
                }

                if (frame.TableRuleWidthPt > 0 && frame.TableRuleOffsetPt > 0)
                {
                    // The rule of a layout table the text box wraps (a header's bottom border), sitting at the
                    // table's own exact height, which is shorter than the box.
                    var rulePen = new Pen(
                        BrushFromHex(frame.TableRuleColorHex ?? "#000000") ?? Brushes.Black,
                        Math.Max(0.5, PageLayout.PointsToDip(frame.TableRuleWidthPt)));
                    var ruleY = rect.Y + PageLayout.PointsToDip(frame.TableRuleOffsetPt);
                    dc.DrawLine(rulePen, new Point(rect.X, ruleY), new Point(rect.Right, ruleY));
                }
            }

            frameVisual.Children.Add(shape);

            var insetLeft = PageLayout.PointsToDip(frame.InsetLeftPt);
            var insetTop = PageLayout.PointsToDip(frame.InsetTopPt);
            var innerWidth = Math.Max(1, rect.Width - insetLeft - PageLayout.PointsToDip(frame.InsetRightPt));
            var innerHeight = Math.Max(1, rect.Height - insetTop - PageLayout.PointsToDip(frame.InsetBottomPt));
            var textHeight = MeasureFlowHeight(
                BuildFlow(model, paragraphs, null, isHeader, context, innerWidth, null),
                innerWidth,
                Math.Max(innerHeight, maxHeightDip));
            var textTop = frame.TextAnchor switch
            {
                LegacyFrameTextAnchor.Middle => rect.Y + insetTop + (innerHeight - textHeight) / 2,
                LegacyFrameTextAnchor.Bottom => rect.Y + insetTop + innerHeight - textHeight,
                _ => rect.Y + insetTop
            };
            var textHost = new ContainerVisual { Offset = new Vector(rect.X + insetLeft, 0) };
            AddFlowPage(
                band,
                textHost,
                BuildFlow(model, paragraphs, null, isHeader, context, innerWidth, null),
                innerWidth,
                Math.Max(1, Math.Max(innerHeight, textHeight) + 1),
                textTop);
            frameVisual.Children.Add(textHost);

            (frame.BehindText ? behind : front).Children.Add(frameVisual);
        }

        return (behind.Children.Count > 0 ? behind : null, front.Children.Count > 0 ? front : null);
    }

    /// <summary>
    /// A straight connector (<c>prst="line"</c>, e.g. the rule under a header) has a zero-height or
    /// zero-width extent; the snapshot sizes it with the 80pt placeholder default, which would draw a
    /// large box. Draw it as the line it is, in its outline colour and weight.
    /// </summary>
    private static bool TryDrawConnectorLine(DrawingContext dc, DocumentFloatingObjectSnapshot snapshot, FreeW.Core.Model.Run run)
    {
        if (run.Shape is not { } shape || (shape.WidthPt > 0 && shape.HeightPt > 0))
            return false;

        var brush = BrushFromHex(shape.OutlineColorHex ?? "#000000");
        var pen = new Pen(brush, Math.Max(0.75, PageLayout.PointsToDip(shape.OutlineWidthPt > 0 ? shape.OutlineWidthPt : 0.75)));
        var start = new Point(snapshot.Rect.XDip, snapshot.Rect.YDip);
        var end = shape.HeightPt > 0
            ? new Point(start.X, start.Y + PageLayout.PointsToDip(shape.HeightPt))
            : new Point(start.X + PageLayout.PointsToDip(Math.Max(0, shape.WidthPt)), start.Y);
        if (string.Equals(shape.OutlineCompound, "dbl", StringComparison.OrdinalIgnoreCase) && pen.Thickness >= 1.5)
        {
            // Compound double line (a:ln cmpd="dbl"): two strokes a third of the weight each, a third apart.
            var band = pen.Thickness / 3.0;
            var bandPen = new Pen(brush, band);
            var offset = (pen.Thickness - band) / 2.0;
            var normal = end.X == start.X ? new Vector(offset, 0) : new Vector(0, offset);
            dc.DrawLine(bandPen, start - normal, end - normal);
            dc.DrawLine(bandPen, start + normal, end + normal);
            return true;
        }

        dc.DrawLine(pen, start, end);
        return true;
    }

    private static bool IsFloatingRun(FreeW.Core.Model.Run run) =>
        run.Image is { IsFloating: true }
        || run.Shape is { IsFloating: true }
        || run.Chart is { IsFloating: true }
        || run.WordArt is { IsFloating: true }
        || run.SmartArt is { IsFloating: true }
        || run.DrawingGroup is not null;

    /// <summary>
    /// The page-space rectangle of a positioned legacy text box: its alignment (or absolute offset)
    /// against the margin box, the page, one of the four margin areas, or -- for "text" -- the band.
    /// </summary>
    internal static Rect ResolveLegacyFrameRect(
        LegacyTextBoxFrame frame,
        PageSettings page,
        double bandTopDip,
        double? footerTopDip = null)
    {
        var (pageWidth, pageHeight) = PageLayout.PageSizeDip(page);
        var (marginLeft, marginTop, marginRight, marginBottom) = PageLayout.MarginsDip(page);
        var width = PageLayout.PointsToDip(frame.WidthPt);
        var height = PageLayout.PointsToDip(frame.HeightPt);

        var (left, right) = frame.HorizontalReference switch
        {
            LegacyFrameReference.Page => (0.0, pageWidth),
            LegacyFrameReference.LeftMarginArea => (0.0, marginLeft),
            LegacyFrameReference.RightMarginArea => (pageWidth - marginRight, pageWidth),
            _ => (marginLeft, pageWidth - marginRight)
        };
        var (top, bottom) = frame.VerticalReference switch
        {
            LegacyFrameReference.Page => (0.0, pageHeight),
            LegacyFrameReference.Margin => (marginTop, pageHeight - marginBottom),
            LegacyFrameReference.TopMarginArea => (0.0, marginTop),
            // A footer taller than the bottom margin pushes the body up, and Word's bottom margin area
            // grows with it: it spans from the footer's top (when higher) to the bottom of the sheet.
            LegacyFrameReference.BottomMarginArea => (
                Math.Min(pageHeight - marginBottom, footerTopDip ?? double.MaxValue), pageHeight),
            _ => (bandTopDip, bandTopDip)
        };

        var x = frame.HorizontalAlignment switch
        {
            LegacyFrameHorizontalAlignment.Left => left,
            LegacyFrameHorizontalAlignment.Center => left + (right - left - width) / 2,
            LegacyFrameHorizontalAlignment.Right => right - width,
            _ => left + PageLayout.PointsToDip(frame.LeftPt)
        };
        var y = frame.VerticalAlignment switch
        {
            LegacyFrameVerticalAlignment.Top => top,
            LegacyFrameVerticalAlignment.Center => top + (bottom - top - height) / 2,
            LegacyFrameVerticalAlignment.Bottom => bottom - height,
            _ => top + PageLayout.PointsToDip(frame.TopPt)
        };

        return new Rect(x, y, width, height);
    }

    private static SolidColorBrush? BrushFromHex(string? hex)
    {
        if (string.IsNullOrEmpty(hex))
            return null;
        var brush = new SolidColorBrush(WpfRgbColorAdapter.ParseDrawingMlOrDefault(hex, Colors.Black));
        brush.Freeze();
        return brush;
    }

    private static (List<FreeW.Core.Model.Block> InFlow, List<(ModelParagraph Paragraph, int PrecedingInFlowCount)> Framed) Partition(
        HeaderFooter slot)
    {
        var inFlow = new List<FreeW.Core.Model.Block>();
        var framed = new List<(ModelParagraph, int)>();
        if (!slot.HasOrderedBlocks && slot.Table is not null)
            return (inFlow, framed);

        foreach (var block in slot.HasOrderedBlocks ? slot.OrderedBlocks! : slot.Paragraphs)
        {
            if (block is not ModelParagraph paragraph)
            {
                inFlow.Add(block);
                continue;
            }
            // A positioned legacy text box's paragraphs are drawn inside its shape (see
            // AddFloatingObjects), not in the band's flow.
            if (paragraph.LegacyTextBoxFrame is not null)
                continue;
            if (paragraph.FrameHorizontalAlignment is not null && paragraph.Runs.Count > 0)
                framed.Add((paragraph, inFlow.Count));
            else
                inFlow.Add(paragraph);
        }

        return (inFlow, framed);
    }

    private static FlowDocument BuildFlow(
        TextDocument model,
        IReadOnlyList<FreeW.Core.Model.Block> paragraphs,
        FreeW.Core.Model.Table? table,
        bool isHeader,
        HeaderFooterBandContext context,
        double widthDip,
        ModelTextAlignment? forcedAlignment)
    {
        var blocks = new List<FreeW.Core.Model.Block>();
        if (table is { Rows.Count: > 0 })
        {
            // A story cannot end with a table: Word always follows it with a paragraph, which the
            // reader drops as filler but which still takes a line of the header/footer height.
            blocks.Add(table);
            var fillerStyleId = isHeader ? "Header" : "Footer";
            blocks.Add(new ModelParagraph
            {
                StyleId = model.Styles.ContainsKey(fillerStyleId) ? fillerStyleId : null
            });
        }
        else
        {
            blocks.AddRange(paragraphs);
        }

        var sub = PageBox.BuildHfSubEditor(
            model,
            slot: null,
            marginLeft: 0,
            marginRight: 0,
            isHeader,
            isActivated: true,
            hfPageNumber: Math.Max(1, context.PageNumber),
            hfPageNumberText: context.PageNumberText,
            hfPageCount: Math.Max(1, context.PageCount),
            hfSectionOrdinal: Math.Max(1, context.SectionOrdinal),
            hfSectionPageCount: context.SectionPageCount > 0 ? context.SectionPageCount : Math.Max(1, context.PageCount),
            inheritSourceStyles: true,
            blocksOverride: blocks);

        // Take the rendered document away from the (never shown) editor so it can be paginated.
        var flow = sub.Document;
        sub.Document = new FlowDocument();
        flow.PagePadding = new Thickness(0);
        flow.PageWidth = Math.Max(1, widthDip) + TabStopSlackDip;
        flow.ColumnWidth = Math.Max(1, widthDip) + TabStopSlackDip;
        flow.ColumnGap = 0;
        flow.Background = null;

        if (forcedAlignment is { } alignment)
        {
            var wpfAlignment = alignment switch
            {
                ModelTextAlignment.Right => System.Windows.TextAlignment.Right,
                ModelTextAlignment.Center => System.Windows.TextAlignment.Center,
                _ => System.Windows.TextAlignment.Left
            };
            foreach (var block in flow.Blocks)
                block.TextAlignment = wpfAlignment;
        }

        return flow;
    }

    private static bool FitsOnOnePage(FlowDocument flow, double widthDip, double heightDip)
    {
        flow.PageHeight = heightDip;
        var paginator = ((IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.PageSize = new Size(Math.Max(1, widthDip) + TabStopSlackDip, heightDip);
        paginator.ComputePageCount();
        return paginator.PageCount <= 1;
    }

    /// <summary>
    /// The smallest page height at which the flow still paginates to one page — i.e. its laid-out
    /// height including paragraph spacing and trailing empty paragraphs, which ink bounds would miss.
    /// </summary>
    private static double MeasureFlowHeight(FlowDocument flow, double widthDip, double maxHeightDip)
    {
        if (!FitsOnOnePage(flow, widthDip, maxHeightDip))
            return maxHeightDip;

        // WPF always places at least one line on a page, so the content's own last line "fits" at any
        // height. A one-DIP sentinel line after the content is the line whose fit is actually probed;
        // it also keeps the last paragraph's space-after inside the measured height, as Word does.
        var sentinel = new System.Windows.Documents.Paragraph
        {
            Margin = new Thickness(0),
            Padding = new Thickness(0),
            FontSize = 1,
            LineHeight = SentinelLineHeightDip,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight
        };
        flow.Blocks.Add(sentinel);
        try
        {
            var low = 0.0;
            var high = maxHeightDip;
            while (high - low > MeasureToleranceDip)
            {
                var middle = (low + high) / 2;
                if (middle >= 1 && FitsOnOnePage(flow, widthDip, middle))
                    high = middle;
                else
                    low = middle;
            }

            return Math.Max(0, high - SentinelLineHeightDip);
        }
        finally
        {
            flow.Blocks.Remove(sentinel);
        }
    }

    /// <summary>How far a header/footer table's authored width exceeds the band it is drawn in.</summary>
    internal static double TableOverflowDip(FreeW.Core.Model.Table? table, double bandWidthDip)
    {
        if (table is null)
            return 0;
        var tableWidthDip = FreeW.App.Presentation.DocumentView.TableColumnLayoutPlanner.ResolveTableWidthDip(table);
        return Math.Max(0, tableWidthDip - bandWidthDip);
    }

    private static void AddFlowPage(
        BandVisual band,
        ContainerVisual parent,
        FlowDocument flow,
        double widthDip,
        double heightDip,
        double topDip,
        double leftDip = 0)
    {
        flow.PageHeight = heightDip;
        var paginator = ((IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.PageSize = new Size(Math.Max(1, widthDip) + TabStopSlackDip, heightDip);
        paginator.ComputePageCount();
        if (paginator.PageCount <= 0)
            return;

        var page = paginator.GetPage(0);
        if (page == DocumentPage.Missing || page.Visual is null)
            return;

        var host = new ContainerVisual { Offset = new Vector(leftDip, topDip) };
        host.Children.Add(page.Visual);
        parent.Children.Add(host);
        band.Retain(flow, page);
    }

    /// <summary>Keeps the paginated flow and page alive for as long as their visual is on a page.</summary>
    private sealed class BandVisual : ContainerVisual
    {
        private readonly List<object> _retained = [];

        public void Retain(params object[] owners) => _retained.AddRange(owners);
    }
}
