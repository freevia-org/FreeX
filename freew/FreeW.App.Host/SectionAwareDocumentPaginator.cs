using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using WpfParagraph = System.Windows.Documents.Paragraph;
using WpfRun = System.Windows.Documents.Run;
using WpfTable = System.Windows.Documents.Table;
using WpfBlock = System.Windows.Documents.Block;

namespace FreeW.App.Host;

/// <summary>
/// Paginates documents whose sections do not share one page geometry or header/footer set. WPF's
/// normal <see cref="FlowDocument"/> paginator has one <see cref="DocumentPaginator.PageSize"/> for the
/// whole flow, so it cannot represent a portrait page followed by a landscape page. This paginator
/// exposes one physical page per page box of the section-aware page plan.
/// <para>
/// Each page's body is the real, line-level page the pagination engine laid out for that section
/// (<see cref="PaginationEngine.SegmentPagination"/>) -- not the page box's own block shard. A shard
/// holds whole blocks, so a paragraph running over a page boundary used to print clipped on its first
/// page and leave the page it continued onto blank (header only).
/// </para>
/// </summary>
internal sealed class SectionAwareDocumentPaginator : DocumentPaginator
{
    private readonly IReadOnlyList<PageBox> _pageBoxes;
    private readonly (PaginationEngine.SegmentPagination Segment, int LocalPage)?[] _bodyPages;
    private readonly int[] _sectionPageIndex;
    private readonly Dictionary<(HeaderFooter Slot, double Width), HeaderFooterBandMetrics> _bandMetrics = [];
    private readonly IDocumentPaginatorSource _source;
    private readonly TextDocument _model;
    private Size _pageSize;

    private SectionAwareDocumentPaginator(
        DocumentView sourceEditor,
        PaginatedEditorPanel panel,
        IReadOnlyList<PaginationEngine.SegmentPagination> segments)
    {
        _pageBoxes = panel.PageBoxes.ToArray();
        _model = sourceEditor.Model;
        var (width, height) = PageLayout.PageSizeDip(sourceEditor.Model.Page);
        _pageSize = new Size(width, height);
        _source = new PaginatorSource(this);

        // Body page k of the page plan is page (k - PageOffset) of the segment that owns it. Parity
        // blank pages and the synthetic endnote page own no body page.
        _bodyPages = new (PaginationEngine.SegmentPagination, int)?[_pageBoxes.Count];
        _sectionPageIndex = new int[_pageBoxes.Count];
        var bodyIndex = 0;
        for (var i = 0; i < _pageBoxes.Count; i++)
        {
            var box = _pageBoxes[i];
            _sectionPageIndex[i] = i > 0 && ReferenceEquals(_pageBoxes[i - 1].PageGeometry, box.PageGeometry)
                ? _sectionPageIndex[i - 1] + 1
                : 0;
            if (box.IsParitySyntheticPage || box.IsEndnoteSyntheticPage)
                continue;

            foreach (var segment in segments)
            {
                if (bodyIndex >= segment.PageOffset && bodyIndex < segment.PageOffset + segment.PageCount)
                {
                    _bodyPages[i] = (segment, bodyIndex - segment.PageOffset);
                    break;
                }
            }

            bodyIndex++;
        }

        // Footnote bands of the pages laid out under a footnote reserve, composed in page order so a long
        // note that overflows its band continues at the top of the next page's band.
        var bandPages = new List<(IReadOnlyList<int> FootnoteIds, double BandHeightDip, int PageNumber, double ContentWidthDip)>();
        var bandPageIndexes = new List<int>();
        for (var i = 0; i < _pageBoxes.Count; i++)
        {
            if (_bodyPages[i] is not { Segment.FootnoteReserveDip: > 0 } body)
                continue;
            // The engine records which notes it reserved each page for; that, not the block-level page
            // assignment, is what the band shows. Only a chunk's first page owns its notes.
            var ids = body.Segment.PageFootnoteIds is { } reserved
                ? (body.LocalPage == 0 ? reserved : Array.Empty<int>())
                : _pageBoxes[i].FootnoteIds;
            var (bandWidth, _) = PageLayout.ContentAreaDip(_pageBoxes[i].PageGeometry);
            bandPages.Add((ids, body.Segment.FootnoteReserveDip, _pageBoxes[i].PageNumber, bandWidth));
            bandPageIndexes.Add(i);
        }
        if (bandPages.Count > 0)
        {
            var bands = DocumentNoteRegionPlanner.BuildSequentialFootnoteBands(_model, bandPages, WpfNoteTextMeasure.Measure);
            for (var k = 0; k < bands.Count && k < bandPageIndexes.Count; k++)
                _footnoteBands[bandPageIndexes[k]] = bands[k];
        }
    }

    private readonly Dictionary<int, DocumentFootnoteContinuationPagePlan> _footnoteBands = [];

    internal static DocumentPaginator Build(DocumentView sourceEditor)
    {
        ArgumentNullException.ThrowIfNull(sourceEditor);
        var segments = new List<PaginationEngine.SegmentPagination>();
        var panel = PaginatedEditorPanel.Build(
            sourceEditor,
            includeParityBlankPages: true,
            segmentPaginations: segments);
        return new SectionAwareDocumentPaginator(sourceEditor, panel, segments);
    }

    public override bool IsPageCountValid => true;

    public override int PageCount => Math.Max(1, _pageBoxes.Count);

    public override Size PageSize
    {
        get => _pageSize;
        set
        {
            if (value.Width > 0 && value.Height > 0
                && !double.IsNaN(value.Width) && !double.IsNaN(value.Height))
                _pageSize = value;
        }
    }

    public override IDocumentPaginatorSource Source => _source;

    public override DocumentPage GetPage(int pageNumber)
    {
        if (pageNumber < 0 || pageNumber >= _pageBoxes.Count)
            return DocumentPage.Missing;

        var box = _pageBoxes[pageNumber];
        var page = box.PageGeometry;
        var (pageWidth, pageHeight) = PageLayout.PageSizeDip(page);
        var size = new Size(pageWidth, pageHeight);
        var (marginLeft, marginTop, _, marginBottom) = PageLayout.MarginsDip(page);
        var (contentWidth, contentHeight) = PageLayout.ContentAreaDip(page);
        var body = _bodyPages[pageNumber];
        var bodyTop = marginTop + (body?.Segment.TopInsetDip ?? 0);
        var bodyBottom = pageHeight - marginBottom - (body?.Segment.BottomInsetDip ?? 0);

        var visual = new ContainerVisual();
        var background = new DrawingVisual();
        using (var dc = background.RenderOpen())
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, pageWidth, pageHeight));
        visual.Children.Add(background);

        if (!string.IsNullOrEmpty(page.Watermark))
            visual.Children.Add(HeaderFooterPaginator.BuildWatermark(page.Watermark!, size));

        // "First page" / "all but first page" borders count pages within the section that owns them.
        var border = page.PageBorder;
        var hasBorder = border is not null
            && PageBorderVisibilityPlanner.ShouldRender(border.Display, _sectionPageIndex[pageNumber]);
        if (hasBorder && PageBorderVisibilityPlanner.LayerFor(border!.ZOrder) == PageBorderRenderLayer.BehindText)
            visual.Children.Add(HeaderFooterPaginator.BuildPageBorder(border, size, page, _model));

        if (body is { } bodyPage)
        {
            var continuesSection = pageNumber + 1 < _pageBoxes.Count
                && _bodyPages[pageNumber + 1] is not null
                && ReferenceEquals(page, _pageBoxes[pageNumber + 1].PageGeometry);
            AddSegmentBodyVisual(visual, bodyPage.Segment, bodyPage.LocalPage, continuesSection);
        }
        else
        {
            AddShardBodyVisual(visual, box, page, marginLeft, marginTop, contentWidth, contentHeight);
        }

        if (page.ColumnsLineBetween && page.ColumnCount > 1)
            visual.Children.Add(DocumentView.BuildColumnRuleVisual(
                page,
                marginLeft,
                bodyTop,
                contentWidth,
                bodyBottom));

        AddNoteRegionVisual(
            visual,
            pageNumber,
            box,
            marginLeft,
            bodyTop,
            contentWidth,
            Math.Max(0, bodyBottom - bodyTop),
            pageHeight,
            notesInsideBody: body is { Segment.FootnoteReserveDip: > 0 });

        AddHeaderFooterBand(visual, box, box.HeaderSlotContent, isHeader: true, page, pageHeight, marginLeft, contentWidth);
        AddHeaderFooterBand(visual, box, box.FooterSlotContent, isHeader: false, page, pageHeight, marginLeft, contentWidth);

        if (hasBorder && PageBorderVisibilityPlanner.LayerFor(border!.ZOrder) == PageBorderRenderLayer.InFrontOfText)
            visual.Children.Add(HeaderFooterPaginator.BuildPageBorder(border, size, page, _model));

        return new DocumentPage(
            visual,
            size,
            new Rect(0, 0, pageWidth, pageHeight),
            new Rect(marginLeft, bodyTop, contentWidth, Math.Max(0, bodyBottom - bodyTop)));
    }

    /// <summary>
    /// Adds the real laid-out page <paramref name="localPage"/> of <paramref name="segment"/>. The
    /// segment's flow is paginated at the full sheet size with the margins as padding, so its page
    /// visual is already in sheet coordinates.
    /// </summary>
    private static void AddSegmentBodyVisual(
        ContainerVisual container,
        PaginationEngine.SegmentPagination segment,
        int localPage,
        bool continuesSection)
    {
        var page = segment.Paginator.GetPage(localPage);
        if (page == DocumentPage.Missing || page.Visual is null)
            return;

        if (segment.Page.ColumnCount > 1
            && (segment.Page.VerticalAlignment is PageVerticalAlignment.Center or PageVerticalAlignment.Bottom
                || ShouldJustifyBody(segment.Page.VerticalAlignment, continuesSection))
            && TryAddAlignedColumnsVisual(container, segment, page))
            return;

        if (segment.Page.ColumnCount <= 1 && ShouldJustifyBody(segment.Page.VerticalAlignment, continuesSection)
            && TryAddJustifiedBodyVisual(container, segment, page, localPage))
            return;

        // A repeat GetPage (PDF export asks twice per page) hands back the same cached visual.
        if (VisualTreeHelper.GetParent(page.Visual) is ContainerVisual previous)
            previous.Children.Remove(page.Visual);
        // Native columns need separate alignment per column; a single translation would move
        // already-full columns beyond the body area.
        var offset = segment.Page.ColumnCount <= 1
            ? WpfPageBodyAlignment.ResolveOffset(segment.Paginator, page, localPage, segment.Page.VerticalAlignment)
            : 0;
        var body = new ContainerVisual { Offset = new Vector(0, offset) };
        body.Children.Add(page.Visual);

        // Outline / shadow / glow / reflection, painted over the body exactly as the single-flow print
        // path does (TextEffectsPrintPaginator); the segment page is already in sheet coordinates.
        if (segment.TextEffectPlans is { Count: > 0 } plans
            && TextEffectsPrintPaginator.BuildEffectsVisual(page.Visual, plans) is { } effects)
        {
            body.Children.Add(effects);
        }
        container.Children.Add(body);
    }

    internal static bool ShouldJustifyBody(PageVerticalAlignment alignment, bool continuesSection) =>
        alignment == PageVerticalAlignment.Justified
        && PageVerticalAlignmentPlanner.IsJustifiablePage([0], continuesSection ? [0] : []);

    // WPF paginates equal-width native columns independently. A page-wide translation or
    // accumulated gap would push a full earlier column out of the body on later columns.
    internal static bool TryAddAlignedColumnsVisual(
        ContainerVisual container, PaginationEngine.SegmentPagination segment, DocumentPage page)
    {
        var columns = segment.Page.ColumnCount;
        if (columns <= 1 || segment.Paginator.Source is not FlowDocument flow
            || page is not IContentHost host || page.Visual is not { } root
            || page.ContentBox.IsEmpty || !double.IsFinite(page.ContentBox.Bottom)
            || !double.IsFinite(page.Size.Width) || !double.IsFinite(page.Size.Height)
            || page.Size.Width <= 0 || page.Size.Height <= 0 || !flow.Blocks.All(IsSupportedBlock))
            return false;

        var gap = double.IsFinite(flow.ColumnGap) ? Math.Max(0, flow.ColumnGap) : 0;
        var stride = (page.ContentBox.Width + gap) / columns;
        if (!double.IsFinite(stride) || stride <= 0)
            return false;
        double Left(int column) => column == 0 ? 0 : page.ContentBox.Left + column * stride - gap / 2;
        double Right(int column) => column == columns - 1 ? page.Size.Width : Left(column + 1);
        int ColumnAt(double x) => Math.Clamp((int)((x - page.ContentBox.Left + 0.01) / stride), 0, columns - 1);
        var occupied = new List<(int Block, int Column, Rect Bounds)>();
        var blocks = flow.Blocks.ToArray();
        try
        {
            for (var index = 0; index < blocks.Length; index++)
            {
                foreach (var r in host.GetRectangles(blocks[index]).Where(r => !r.IsEmpty))
                {
                    if (!double.IsFinite(r.Left) || !double.IsFinite(r.Right)
                        || !double.IsFinite(r.Top) || !double.IsFinite(r.Bottom)
                        || r.Top < page.ContentBox.Top - 0.01 || r.Bottom > page.ContentBox.Bottom + 0.01)
                        return false;
                    var column = ColumnAt(r.Left);
                    if (r.Left < Left(column) - 0.01 || r.Right > Right(column) + 0.01)
                        return false;
                    occupied.Add((index, column, r));
                }
            }
        }
        catch (InvalidOperationException) { return false; }
        catch (NotSupportedException) { return false; }
        catch (ArgumentException) { return false; }
        if (occupied.Count == 0)
            return false;

        var drawing = new DrawingVisual();
        var source = CopyVisualDrawing(root);
        var effects = segment.TextEffectPlans is { Count: > 0 } plans
            ? TextEffectsPrintPaginator.BuildEffectsVisual(root, plans) : null;
        var effectDrawing = effects is null ? null : CopyVisualDrawing(effects);
        using (var dc = drawing.RenderOpen())
        {
            for (var column = 0; column < columns; column++)
            {
                var items = occupied.Where(item => item.Column == column).ToArray();
                var left = Left(column);
                var right = Right(column);
                var alignment = segment.Page.VerticalAlignment;
                var boundaries = new List<PageVerticalAlignmentPlanner.BodyFlowStart>();
                var cuts = new List<double>();
                var bottom = page.ContentBox.Top;
                foreach (var item in items)
                {
                    var previous = items.Where(other => other.Block != item.Block
                        && other.Bounds.Top < item.Bounds.Top).ToArray();
                    if (previous.Any(other => other.Bounds.Bottom > item.Bounds.Top + 0.01))
                        return false;
                    if (previous.Length > 0 && !boundaries.Any(b => b.BlockIndex == item.Block)
                        && !items.Any(other => other.Block == item.Block && other.Bounds.Top < item.Bounds.Top))
                    {
                        boundaries.Add(new(item.Block, 0, item.Bounds.Top));
                        cuts.Add((previous.Max(other => other.Bounds.Bottom) + item.Bounds.Top) / 2);
                    }
                    bottom = Math.Max(bottom, item.Bounds.Bottom +
                        (double.IsFinite(blocks[item.Block].Margin.Bottom) ? Math.Max(0, blocks[item.Block].Margin.Bottom) : 0));
                }
                var free = Math.Max(0, page.ContentBox.Bottom - bottom);
                var gapDip = PageVerticalAlignmentPlanner.ResolveJustifiedParagraphGap(alignment, free, boundaries.Count);
                var offset = PageVerticalAlignmentPlanner.ResolveBodyOffset(alignment, free);
                // Rectangles can be returned in flow order; keep the cuts in vertical order.
                var orderedCuts = cuts.OrderBy(cut => cut).ToArray();
                var top = 0d;
                for (var i = 0; i <= orderedCuts.Length; i++)
                {
                    var end = i == orderedCuts.Length ? page.Size.Height : orderedCuts[i];
                    var shift = offset + PageVerticalAlignmentPlanner.ResolveJustifiedFlowOffset(
                        boundaries, gapDip, 0, i == 0 ? double.NegativeInfinity
                            : boundaries.OrderBy(b => b.PageSpaceY).ElementAt(i - 1).PageSpaceY);
                    var height = Math.Min(end - top, page.Size.Height - top - shift);
                    if (height > 0)
                    {
                        var slice = new Rect(left, top, right - left, height);
                        dc.PushClip(new RectangleGeometry(new Rect(left, top + shift, right - left, height)));
                        dc.PushTransform(new TranslateTransform(0, shift));
                        dc.DrawDrawing(SelectSliceGlyphs(source, slice));
                        if (effectDrawing is not null)
                            dc.DrawDrawing(SelectSliceGlyphs(effectDrawing, slice));
                        dc.Pop();
                        dc.Pop();
                    }
                    top = end;
                }
            }
        }
        container.Children.Add(drawing);
        return true;
    }

    internal static bool TryAddJustifiedBodyVisual(
        ContainerVisual container,
        PaginationEngine.SegmentPagination segment,
        DocumentPage page,
        int localPage)
    {
        if (segment.Paginator is not DynamicDocumentPaginator paginator
            || segment.Paginator.Source is not FlowDocument flow
            || page is not IContentHost contentHost
            || page.Visual is not { } root || page.ContentBox.IsEmpty
            || !double.IsFinite(page.ContentBox.Bottom)
            || !double.IsFinite(page.Size.Width) || !double.IsFinite(page.Size.Height)
            || page.Size.Width <= 0 || page.Size.Height <= 0
            || !flow.Blocks.All(IsSupportedBlock))
            return false;

        // Do not guess at positions for floating content or a paginator without text geometry.
        // The original page remains the fallback; pagination is never repeated or modified.
        var starts = new List<PageVerticalAlignmentPlanner.BodyFlowStart>();
        var blocks = flow.Blocks.ToArray();
        var columns = Math.Max(1, segment.Page.ColumnCount);
        var gap = double.IsFinite(flow.ColumnGap) ? Math.Max(0, flow.ColumnGap) : 0;
        var stride = (page.ContentBox.Width + gap) / columns;
        if (!double.IsFinite(stride) || stride <= 0)
            return false;

        var beginsWithContinuation = false;
        var bottom = double.NegativeInfinity;
        var occupied = new List<(int Block, int Column, Rect Bounds)>();
        double ColumnLeft(int column) => column == 0 ? 0 : page.ContentBox.Left + column * stride - gap / 2;
        double ColumnRight(int column) => column == columns - 1 ? page.Size.Width : ColumnLeft(column + 1);
        int ColumnAt(double x) => Math.Clamp((int)((x - page.ContentBox.Left + 0.01) / stride), 0, columns - 1);
        try
        {
            for (var index = 0; index < blocks.Length; index++)
            {
                var block = blocks[index];
                var startPage = paginator.GetPageNumber(block.ContentStart);
                if (startPage < 0 || startPage > localPage)
                    continue;
                // The page's content host supplies page-relative rectangles even when the flow
                // is not attached to an editor or viewer. TextPointer geometry is not page-local.
                var rectangles = contentHost.GetRectangles(block).Where(r => !r.IsEmpty).ToArray();
                foreach (var r in rectangles)
                {
                    if (!double.IsFinite(r.Left) || !double.IsFinite(r.Top)
                        || !double.IsFinite(r.Right) || !double.IsFinite(r.Bottom)
                        || r.Top < page.ContentBox.Top - 0.01 || r.Bottom > page.ContentBox.Bottom + 0.01)
                        return false;
                    var column = ColumnAt(r.Left);
                    // A table or image may overhang its column. Do not slice it at a column edge.
                    if (r.Left < ColumnLeft(column) - 0.01 || r.Right > ColumnRight(column) + 0.01)
                        return false;
                    occupied.Add((index, column, r));
                    bottom = Math.Max(bottom, r.Bottom);
                }
                var end = block.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
                if (rectangles.Length > 0 && end is not null && paginator.GetPageNumber(end) == localPage
                    && double.IsFinite(block.Margin.Bottom))
                {
                    bottom = Math.Max(bottom, rectangles[^1].Bottom + Math.Max(0, block.Margin.Bottom));
                }
                if (startPage < localPage)
                {
                    if (rectangles.Length > 0)
                        beginsWithContinuation = true;
                    continue;
                }

                if (rectangles.Length == 0)
                    return false;
                var rect = rectangles.OrderBy(r => ColumnAt(r.Left)).ThenBy(r => r.Top).First();
                if (rect.IsEmpty || !double.IsFinite(rect.Top) || !double.IsFinite(rect.Left)
                    || rect.Top < page.ContentBox.Top - 0.01 || rect.Top > page.ContentBox.Bottom + 0.01
                    || rect.Left < page.ContentBox.Left - 0.01 || rect.Left > page.ContentBox.Right + 0.01)
                    return false;
                starts.Add(new(index, ColumnAt(rect.Left), rect.Top));
            }
        }
        catch (InvalidOperationException) { return false; }
        catch (NotSupportedException) { return false; }
        catch (ArgumentException) { return false; }

        // A continued block occupies the beginning of the page, but must not receive a gap.
        var ordered = PageVerticalAlignmentPlanner.OrderBodyStartsByColumn(starts);
        var boundaries = (beginsWithContinuation ? ordered : ordered.Skip(1)).ToArray();
        if (boundaries.Length == 0 || !double.IsFinite(bottom))
            return false;

        var gapDip = PageVerticalAlignmentPlanner.ResolveJustifiedParagraphGap(
            PageVerticalAlignment.Justified, page.ContentBox.Bottom - bottom, boundaries.Length);
        if (gapDip <= 0)
            return false;

        // Cut in the whitespace between atomic blocks, never through a table border or inline
        // object. Overlapping block geometry cannot safely be separated, so leave it untouched.
        var cuts = new Dictionary<int, double>();
        foreach (var boundary in boundaries)
        {
            var preceding = occupied.Where(item => item.Column == boundary.ColumnIndex
                && item.Block != boundary.BlockIndex && item.Bounds.Top < boundary.PageSpaceY).ToArray();
            if (preceding.Any(item => item.Bounds.Bottom > boundary.PageSpaceY + 0.01))
                return false;
            var previousBottom = preceding.Length == 0 ? 0 : preceding.Max(item => item.Bounds.Bottom);
            cuts[boundary.BlockIndex] = (previousBottom + boundary.PageSpaceY) / 2;
        }

        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            // Copy drawings rather than rasterizing: print and PDF text extraction still see glyphs.
            var source = CopyVisualDrawing(root);
            var effects = segment.TextEffectPlans is { Count: > 0 } plans
                ? TextEffectsPrintPaginator.BuildEffectsVisual(root, plans) : null;
            var effectDrawing = effects is null ? null : CopyVisualDrawing(effects);
            for (var column = 0; column < columns; column++)
            {
                var left = ColumnLeft(column);
                var right = ColumnRight(column);
                var columnBoundaries = boundaries.Where(b => b.ColumnIndex == column)
                    .OrderBy(b => b.PageSpaceY).ToArray();
                var top = 0d;
                var offset = PageVerticalAlignmentPlanner.ResolveJustifiedFlowOffset(
                    boundaries, gapDip, column, double.NegativeInfinity);
                for (var i = 0; i <= columnBoundaries.Length; i++)
                {
                    var bottomCut = i == columnBoundaries.Length ? page.Size.Height : cuts[columnBoundaries[i].BlockIndex];
                    var height = Math.Min(bottomCut - top, page.Size.Height - top - offset);
                    if (height > 0)
                    {
                        var clip = new RectangleGeometry(new Rect(left, top + offset, right - left, height));
                        dc.PushClip(clip);
                        dc.PushTransform(new TranslateTransform(0, offset));
                        // A clipped drawing still contains every glyph run in the source.
                        // Keep each run in exactly one source slice so PDF text extraction
                        // cannot recover the same run from adjacent clips.
                        var slice = new Rect(left, top, right - left, height);
                        dc.DrawDrawing(SelectSliceGlyphs(source, slice));
                        if (effectDrawing is not null)
                            dc.DrawDrawing(SelectSliceGlyphs(effectDrawing, slice));
                        dc.Pop();
                        dc.Pop();
                    }
                    if (i < columnBoundaries.Length)
                    {
                        top = bottomCut;
                        offset = PageVerticalAlignmentPlanner.ResolveJustifiedFlowOffset(
                            boundaries, gapDip, column, columnBoundaries[i].PageSpaceY);
                    }
                }
            }
        }
        container.Children.Add(drawing);
        return true;
    }

    private static bool IsSupportedBlock(WpfBlock block) => block switch
    {
        WpfParagraph paragraph => IsSupportedFlow(paragraph.Inlines),
        WpfTable table => table.RowGroups.SelectMany(group => group.Rows)
            .SelectMany(row => row.Cells).SelectMany(cell => cell.Blocks).All(IsSupportedBlock),
        _ => false
    };

    private static Drawing SelectSliceGlyphs(Drawing drawing, Rect slice)
    {
        Drawing? Select(Drawing item, Matrix transform)
        {
            if (item is GlyphRunDrawing { GlyphRun: { } run })
            {
                // Half-open source coordinates give a boundary run a single owner.
                // Use the baseline, not ink bounds: ascenders/descenders can cross a cut.
                var origin = transform.Transform(run.BaselineOrigin);
                return origin.X >= slice.Left && origin.X < slice.Right
                    && origin.Y >= slice.Top && origin.Y < slice.Bottom ? item : null;
            }
            if (item is not System.Windows.Media.DrawingGroup group)
                return item;

            var local = group.Transform is { } t
                ? Matrix.Multiply(t.Value, transform) : transform;
            var copy = group.CloneCurrentValue();
            copy.Children.Clear();
            foreach (var child in group.Children)
                if (Select(child, local) is { } selected)
                    copy.Children.Add(selected);
            return copy;
        }

        return Select(drawing, Matrix.Identity) ?? new System.Windows.Media.DrawingGroup();
    }

    private static bool IsSupportedFlow(InlineCollection inlines) => inlines.All(inline =>
        inline is WpfRun or LineBreak
        || inline is Span span && IsSupportedFlow(span.Inlines)
        || inline is InlineUIContainer { Child: System.Windows.Controls.Image image }
            && image.GetType() == typeof(System.Windows.Controls.Image)
            && image.Source is DrawingImage or System.Windows.Media.Imaging.BitmapSource
            && image.Effect is null);

    private static Drawing CopyVisualDrawing(Visual root)
    {
        var group = new System.Windows.Media.DrawingGroup();
        using var dc = group.Open();
        void Copy(Visual visual, bool isRoot)
        {
            var pushes = 0;
            if (!isRoot)
            {
                var offset = VisualTreeHelper.GetOffset(visual);
                dc.PushTransform(new TranslateTransform(offset.X, offset.Y));
                pushes++;
                if (VisualTreeHelper.GetTransform(visual) is { } transform)
                {
                    dc.PushTransform(transform);
                    pushes++;
                }
            }
            if (VisualTreeHelper.GetClip(visual) is { } clip)
            {
                dc.PushClip(clip);
                pushes++;
            }
            var opacity = VisualTreeHelper.GetOpacity(visual);
            if (opacity < 1)
            {
                dc.PushOpacity(opacity);
                pushes++;
            }
            if (VisualTreeHelper.GetOpacityMask(visual) is { } mask)
            {
                dc.PushOpacityMask(mask);
                pushes++;
            }
            if (VisualTreeHelper.GetDrawing(visual) is { } drawing)
                dc.DrawDrawing(drawing);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
                if (VisualTreeHelper.GetChild(visual, i) is Visual child)
                    Copy(child, false);
            while (pushes-- > 0)
                dc.Pop();
        }
        Copy(root, true);
        return group;
    }

    /// <summary>Fallback when no segment pagination is available: the page box's own block shard.</summary>
    private static void AddShardBodyVisual(
        ContainerVisual container,
        PageBox box,
        PageSettings page,
        double marginLeft,
        double marginTop,
        double contentWidth,
        double contentHeight)
    {
        var bodyPage = PaginateFlow(box.Body.Document, page, contentWidth, contentHeight);
        if (bodyPage is null)
            return;

        var bodyVisual = new DrawingVisual();
        using (var dc = bodyVisual.RenderOpen())
        {
            dc.DrawRectangle(
                new VisualBrush(bodyPage.Visual) { Stretch = Stretch.None },
                null,
                new Rect(marginLeft, marginTop, contentWidth, contentHeight));
        }
        container.Children.Add(bodyVisual);
    }

    private static DocumentPage? PaginateFlow(
        FlowDocument flow,
        PageSettings page,
        double width,
        double height)
    {
        flow.PageWidth = Math.Max(1, width);
        flow.PageHeight = Math.Max(1, height);
        flow.PagePadding = new Thickness(0);
        DocumentView.ApplyColumnLayout(flow, page, useNativeColumnRule: false);
        if (double.IsInfinity(flow.ColumnWidth))
            flow.ColumnWidth = Math.Max(1, width);

        var paginator = ((IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.PageSize = new Size(Math.Max(1, width), Math.Max(1, height));
        paginator.ComputePageCount();
        return paginator.PageCount > 0 ? paginator.GetPage(0) : null;
    }

    /// <summary>
    /// Paints this page box's footnote/endnote text. With <paramref name="notesInsideBody"/> the notes
    /// end at the bottom of the body area, inside the space the pagination reserved for them (where
    /// Word puts them); otherwise they follow the body area into the bottom margin, mirroring the note
    /// band the single-geometry print path draws (see <c>HeaderFooterPaginator.BuildNotesAtFoot</c>).
    /// </summary>
    private void AddNoteRegionVisual(
        ContainerVisual container,
        int pageIndex,
        PageBox box,
        double marginLeft,
        double marginTop,
        double contentWidth,
        double contentHeight,
        double pageHeight,
        bool notesInsideBody)
    {
        if (contentWidth <= 0)
            return;

        if (_footnoteBands.TryGetValue(pageIndex, out var band))
        {
            if (band.HasContent)
                AddFootnoteBandVisual(container, band, box, marginLeft, marginTop + contentHeight, contentWidth, pageIndex);
            return;
        }

        // Pages the per-page footnote engine laid out without a band carry no footnotes of their own:
        // their references were reserved on the page that shows them.
        if (_bodyPages[pageIndex] is { Segment.PageFootnoteIds: not null } && box.FootnoteIds.Count > 0)
            return;

        var footnoteIds = box.FootnoteIds;
        var endnoteIds = box.EndnoteIds;
        if (footnoteIds.Count == 0 && endnoteIds.Count == 0)
            return;

        var plan = footnoteIds.Count > 0
            ? DocumentNoteRegionPlanner.BuildFootnoteRegion(_model, footnoteIds, box.PageNumber, contentWidth, WpfNoteTextMeasure.Measure)
            : DocumentNoteRegionPlanner.BuildEndnoteRegion(
                _model, endnoteIds, box.PageNumber, contentWidth, box.IsEndnoteSyntheticPage, WpfNoteTextMeasure.Measure);
        if (plan.Rows.Count == 0)
            return;

        var visual = new ContainerVisual();
        var rules = new DrawingVisual();
        visual.Children.Add(rules);
        var noteFont = DocumentFontFamilies.Create(plan.TextFontFamily ?? "Calibri");
        // Inside the reserved band the notes follow Word's own stack: a separator line box (the rule sits
        // in its middle), then each note line by line with the note paragraph's own space after.
        var wordStack = notesInsideBody && footnoteIds.Count > 0;
        using (var dc = rules.RenderOpen())
        {
            var contentBottom = marginTop + contentHeight;
            var y = wordStack
                ? Math.Max(marginTop, contentBottom - plan.EstimatedHeightDip)
                : contentBottom + PageLayout.PointsToDip(3);
            if (footnoteIds.Count > 0
                && WpfFootnotePlacement.Resolve(_model, box.PageGeometry) == FootnotePlacement.BeneathText
                && _bodyPages[pageIndex] is { } body)
                y = WpfFootnotePlacement.BandTop(_model, box.PageGeometry, body.Segment.Paginator,
                    body.LocalPage, marginTop, contentBottom, plan.EstimatedHeightDip);
            var maxY = pageHeight - PageLayout.PointsToDip(4);

            if (plan.Kind == DocumentNoteRegionKind.Endnotes && box.IsEndnoteSyntheticPage
                && plan.Heading is { Length: > 0 } heading && y < maxY)
            {
                var headingText = PrintPlainText.Build(
                    heading,
                    noteFont,
                    PageLayout.PointsToDip(plan.TextFontSizePt + 2),
                    Brushes.Black,
                    contentWidth,
                    weight: FontWeights.Bold);
                y += PrintPlainText.Place(visual, headingText, marginLeft, y) + PageLayout.PointsToDip(2);
            }

            if (y < maxY)
            {
                var pen = new Pen(Brushes.Black, 0.75);
                var ruleY = wordStack ? y + plan.SeparatorHeightDip * WordSeparatorRuleFraction : y;
                dc.DrawLine(
                    pen,
                    new Point(marginLeft + plan.SeparatorXOffsetDip, ruleY),
                    new Point(marginLeft + plan.SeparatorXOffsetDip + plan.SeparatorWidthDip, ruleY));
                y += wordStack ? plan.SeparatorHeightDip : PageLayout.PointsToDip(2);
            }

            foreach (var row in plan.Rows)
            {
                if (y >= maxY)
                    break;

                var layout = row.Layout.IsSpecified ? row.Layout : RegionLayout(plan);
                var placed = PrintPlainText.PlaceNoteRow(
                    visual,
                    row.Label,
                    row.Text,
                    layout.FontFamily is { Length: > 0 } rowFamily ? DocumentFontFamilies.Create(rowFamily) : noteFont,
                    PageLayout.PointsToDip(layout.FontSizePt),
                    Brushes.Black,
                    marginLeft,
                    y,
                    Math.Max(1, contentWidth - layout.RightIndentDip),
                    layout.ExactLineHeightDip,
                    layout.IndentDip,
                    layout.HangingDip,
                    layout.Justified);
                y += wordStack
                    ? Math.Max(row.EstimatedHeightDip, placed) + (double.IsNaN(layout.GapAfterDip) ? plan.RowGapDip : layout.GapAfterDip)
                    : Math.Max(row.EstimatedHeightDip, placed) + PageLayout.PointsToDip(1);
            }
        }

        container.Children.Add(visual);
    }

    /// <summary>
    /// Where Word draws the footnote separator inside its line box, measured from the box top (the rule sits
    /// a little below the middle, about two points above the baseline of an 11pt line).
    /// </summary>
    private const double WordSeparatorRuleFraction = 0.6;

    /// <summary>The region-wide note layout, for a row or fragment that carries none of its own.</summary>
    private static NoteRowLayout RegionLayout(DocumentNoteRegionPlan plan) => new(
        plan.TextFontSizePt,
        plan.TextFontFamily,
        0,
        0,
        plan.RowGapDip,
        plan.ExactLineHeightDip,
        plan.TextIndentDip,
        plan.HangingDip,
        plan.Justified) { RightIndentDip = plan.RightIndentDip };

    /// <summary>
    /// Paints one page's footnote band, bottom-aligned in the space its pagination reserved: Word's
    /// separator (a continuation separator spanning the column when the band opens with the rest of an
    /// earlier page's note), then each note fragment line by line.
    /// </summary>
    private void AddFootnoteBandVisual(
        ContainerVisual container,
        DocumentFootnoteContinuationPagePlan band,
        PageBox box,
        double marginLeft,
        double bodyBottom,
        double contentWidth,
        int pageIndex)
    {
        var ids = box.FootnoteIds.Count > 0 ? box.FootnoteIds : band.Fragments.Select(f => f.NoteId).Distinct().ToList();
        var metricsPlan = DocumentNoteRegionPlanner.BuildFootnoteRegion(_model, ids, box.PageNumber, contentWidth, WpfNoteTextMeasure.Measure);
        var noteFont = DocumentFontFamilies.Create(metricsPlan.TextFontFamily ?? "Calibri");
        var visual = new ContainerVisual();
        var rules = new DrawingVisual();
        visual.Children.Add(rules);
        // Word sets the band flush against the body's bottom limit; the pagination reserve carries a sliver more
        // (the per-note line-growth charge), so anchor on the height the notes actually occupy.
        var bandHeight = band.EstimatedHeightDip > 0
            ? Math.Min(band.AvailableHeightDip, band.EstimatedHeightDip)
            : band.AvailableHeightDip;
        var y = _bodyPages[pageIndex] is { } body
            ? WpfFootnotePlacement.BandTop(_model, box.PageGeometry, body.Segment.Paginator, body.LocalPage,
                PageLayout.MarginsDip(box.PageGeometry).Top + body.Segment.TopInsetDip, bodyBottom, bandHeight)
            : bodyBottom - bandHeight;
        using (var dc = rules.RenderOpen())
        {
            var pen = new Pen(Brushes.Black, 0.75);
            var ruleWidth = band.SeparatorKind == DocumentFootnoteSeparatorKind.Continuation
                ? contentWidth
                : metricsPlan.SeparatorWidthDip;
            var ruleY = y + metricsPlan.SeparatorHeightDip * WordSeparatorRuleFraction;
            dc.DrawLine(pen, new Point(marginLeft, ruleY), new Point(marginLeft + ruleWidth, ruleY));
        }

        y += metricsPlan.SeparatorHeightDip;
        foreach (var fragment in band.Fragments)
        {
            var layout = fragment.Layout.IsSpecified ? fragment.Layout : RegionLayout(metricsPlan);
            PrintPlainText.PlaceNoteRow(
                visual,
                fragment.Label,
                fragment.Text,
                layout.FontFamily is { Length: > 0 } fragmentFamily ? DocumentFontFamilies.Create(fragmentFamily) : noteFont,
                PageLayout.PointsToDip(layout.FontSizePt),
                Brushes.Black,
                marginLeft,
                y,
                Math.Max(1, contentWidth - layout.RightIndentDip),
                layout.ExactLineHeightDip,
                layout.IndentDip,
                layout.HangingDip,
                layout.Justified);
            y += fragment.EstimatedHeightDip
                + (fragment.EndsNote ? (double.IsNaN(layout.GapAfterDip) ? metricsPlan.RowGapDip : layout.GapAfterDip) : 0);
        }

        container.Children.Add(visual);
    }

    /// <summary>
    /// Lays out the page's header or footer slot with <see cref="HeaderFooterBandRenderer"/> at the
    /// section's own "from edge" distance and natural height. (The page box's in-page sub-editor is a
    /// fixed 36-DIP strip; rasterising it stretched the text to the content width and clipped anything
    /// past the first lines.)
    /// </summary>
    private void AddHeaderFooterBand(
        ContainerVisual container,
        PageBox box,
        HeaderFooter? slot,
        bool isHeader,
        PageSettings page,
        double pageHeight,
        double marginLeft,
        double contentWidth)
    {
        if (slot is not { IsEmpty: false } || contentWidth <= 0)
            return;

        var maxHeight = HeaderFooterBandRenderer.MaxBandHeightDip(page);
        var context = new HeaderFooterBandContext(
            box.PageNumber,
            box.PageNumberText,
            Math.Max(1, box.FieldPageCount),
            Math.Max(1, box.SectionOrdinal),
            Math.Max(1, box.SectionPageCount),
            box.PageNumber - 1,
            box.BlockPageIndices, box.BlockPageSpans);
        HeaderFooterBandMetrics metrics;
        if (box.BlockPageIndices is not null && slot.Paragraphs.Any(p =>
                p.Runs.Any(r => r.ComplexField?.Keyword == "STYLEREF")))
        {
            metrics = HeaderFooterBandRenderer.Measure(_model, slot, isHeader, contentWidth, maxHeight,
                fieldContext: context);
        }
        else
        {
            if (!_bandMetrics.TryGetValue((slot, contentWidth), out var cachedMetrics))
                _bandMetrics[(slot, contentWidth)] = cachedMetrics =
                    HeaderFooterBandRenderer.Measure(_model, slot, isHeader, contentWidth, maxHeight);
            metrics = cachedMetrics;
        }

        var top = isHeader
            ? HeaderFooterBandRenderer.HeaderDistanceDip(page)
            : Math.Max(0, pageHeight - HeaderFooterBandRenderer.FooterDistanceDip(page) - metrics.HeightDip);
        if (HeaderFooterBandRenderer.Render(
                _model, slot, isHeader, context, contentWidth, metrics, maxHeight, page, new Point(marginLeft, top)) is not { } band)
            return;

        band.Offset = new Vector(marginLeft, top);
        container.Children.Add(band);
    }

    private sealed class PaginatorSource(DocumentPaginator paginator) : IDocumentPaginatorSource
    {
        public DocumentPaginator DocumentPaginator { get; } = paginator;
    }
}
