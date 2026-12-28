using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using WpfParagraph = System.Windows.Documents.Paragraph;
using WpfBlock = System.Windows.Documents.Block;
using WpfRun = System.Windows.Documents.Run;

namespace FreeW.App.Host.Editing;

internal static class WpfPageBodyAlignment
{
    private static readonly DependencyProperty JustificationActiveProperty = DependencyProperty.RegisterAttached(
        "JustificationActive", typeof(bool), typeof(WpfPageBodyAlignment), new FrameworkPropertyMetadata(false));
    private static readonly DependencyProperty JustificationPaddingProperty = DependencyProperty.RegisterAttached(
        "JustificationPadding", typeof(Thickness), typeof(WpfPageBodyAlignment), new FrameworkPropertyMetadata(new Thickness(0)));

    // Implicit styles avoid setting a local Style on a live TextElement: Style has
    // AffectsMeasure metadata and its local changes participate in WPF text undo.
    internal static IDisposable? InstallJustificationStyles(FlowDocument flow)
    {
        var types = new[] { typeof(WpfParagraph), typeof(System.Windows.Documents.Table) };
        // Never shadow an existing implicit style or overwrite a resource owned by the caller.
        if (types.Any(type => flow.Resources.Contains(type)
            || System.Windows.Application.Current?.Resources.Contains(type) == true))
            return null;

        var styles = new Dictionary<Type, Style>();
        foreach (var type in types)
        {
            var style = new Style(type, flow.TryFindResource(type) as Style);
            var trigger = new Trigger { Property = JustificationActiveProperty, Value = true };
            trigger.Setters.Add(new Setter(WpfBlock.PaddingProperty, new System.Windows.Data.Binding
            {
                RelativeSource = System.Windows.Data.RelativeSource.Self,
                Path = new PropertyPath(JustificationPaddingProperty)
            }));
            style.Triggers.Add(trigger);
            styles.Add(type, style);
        }
        foreach (var (type, style) in styles)
            flow.Resources.Add(type, style);
        return new JustificationStyles(flow, styles);
    }

    private sealed class JustificationStyles(FlowDocument flow, Dictionary<Type, Style> styles) : IDisposable
    {
        public void Dispose()
        {
            foreach (var (type, style) in styles)
                if (ReferenceEquals(flow.Resources[type], style))
                    flow.Resources.Remove(type);
            styles.Clear();
        }
    }

    internal static void ApplyJustificationStyle(WpfParagraph paragraph, double gap) =>
        ApplyJustificationStyle(paragraph, new Thickness(0, gap, 0, 0));

    internal static void ApplyJustificationStyle(WpfParagraph paragraph, Thickness padding)
        => ApplyJustificationStyle((WpfBlock)paragraph, padding);

    internal static void ApplyJustificationStyle(WpfBlock block, Thickness padding)
    {
        block.SetValue(JustificationPaddingProperty, padding);
        block.SetValue(JustificationActiveProperty, true);
    }

    internal static void ClearJustificationStyle(WpfBlock block)
    {
        block.ClearValue(JustificationActiveProperty);
        block.ClearValue(JustificationPaddingProperty);
    }

    internal static bool IsJustifiablePage(PageBox page)
    {
        var next = page.NextBox;
        // A section break on this page makes its section ownership ambiguous. Do not
        // distribute space across it, a split block, or a synthetic page.
        if (page.IsEndnoteSyntheticPage || page.IsParitySyntheticPage || page.ContinuesPrevious
            || page.Pieces.Count != 0 || page.ModelBlocks is null
            || page.ModelBlocks.OfType<FreeW.Core.Model.Paragraph>().Any(p => p.SectionBreak is not null)
            || next is not { IsEndnoteSyntheticPage: false, IsParitySyntheticPage: false })
            return false;

        return PageVerticalAlignmentPlanner.IsJustifiablePage([page.SectionOrdinal], [next.SectionOrdinal]);
    }

    // Padding is presentation-only; authored paragraph spacing remains in Margin.
    internal static IReadOnlyDictionary<WpfBlock, Thickness> ResolveJustification(
        FlowDocument flow, double contentHeight, IReadOnlyList<int> pageSections,
        IReadOnlyList<int> nextPageSections)
    {
        var result = new Dictionary<WpfBlock, Thickness>();
        if (!PageVerticalAlignmentPlanner.IsJustifiablePage(pageSections, nextPageSections)
            || !double.IsFinite(contentHeight) || contentHeight <= 0
            || !double.IsPositiveInfinity(flow.ColumnWidth))
            return result;

        var blocks = flow.Blocks.ToArray();
        if (blocks.Length < 2 || blocks.Any(b => b is not (WpfParagraph or System.Windows.Documents.Table))
            || blocks.OfType<WpfParagraph>().Any(p => !IsTextOnly(p.Inlines) || p.Padding != new Thickness(0)
                || p.Background is not null
                || p.ReadLocalValue(FrameworkContentElement.StyleProperty) != DependencyProperty.UnsetValue
                || p.BorderThickness != new Thickness(0))
            || blocks.OfType<System.Windows.Documents.Table>().Any(t => t.Padding != new Thickness(0)
                || t.ReadLocalValue(FrameworkContentElement.StyleProperty) != DependencyProperty.UnsetValue))
            return result;

        // Tables remain atomic. Padding on the table itself creates a boundary
        // without changing cell formatting or adding document blocks.

        var starts = new List<PageVerticalAlignmentPlanner.BodyFlowStart>();
        var lastBottom = 0d;
        var previousBottom = double.NegativeInfinity;
        for (var i = 0; i < blocks.Length; i++)
        {
            var block = blocks[i];
            // Table element edges expose the table layout box rather than the last
            // cell's caret. Refuse the page if WPF cannot supply that box.
            var start = block is WpfParagraph
                ? block.ContentStart.GetCharacterRect(LogicalDirection.Forward)
                : block.ElementStart.GetPositionAtOffset(0, LogicalDirection.Forward)?.GetCharacterRect(LogicalDirection.Forward) ?? Rect.Empty;
            var end = block is WpfParagraph
                ? block.ContentEnd.GetCharacterRect(LogicalDirection.Backward)
                : block.ElementEnd.GetPositionAtOffset(0, LogicalDirection.Backward)?.GetCharacterRect(LogicalDirection.Backward) ?? Rect.Empty;
            if (start.IsEmpty || end.IsEmpty || !double.IsFinite(start.Top) || !double.IsFinite(end.Bottom))
                return result;
            if (start.Top < previousBottom - 0.01 || end.Bottom < start.Top)
                return result;
            if (block is System.Windows.Documents.Table &&
                (start.Height <= 0 || Math.Abs(start.Top - end.Top) > 0.01 || Math.Abs(start.Bottom - end.Bottom) > 0.01))
                return result;
            starts.Add(new(i, 0, start.Top));
            previousBottom = end.Bottom;
            lastBottom = Math.Max(lastBottom, end.Bottom + PositiveFinite(block.Margin.Bottom));
        }

        var firstTop = starts[0].PageSpaceY;
        var used = Math.Max(0, lastBottom - firstTop + PositiveFinite(blocks[0].Margin.Top));
        var boundaries = PageVerticalAlignmentPlanner.OrderBodyStartsByColumn(starts).Skip(1).ToArray();
        var gap = PageVerticalAlignmentPlanner.ResolveJustifiedParagraphGap(
            PageVerticalAlignment.Justified, contentHeight - used, boundaries.Length);
        return ResolveBoundaryPadding(blocks, boundaries, gap);
    }

    internal static IReadOnlyDictionary<WpfBlock, Thickness> ResolveBoundaryPadding(
        IReadOnlyList<System.Windows.Documents.Block> blocks, IReadOnlyList<PageVerticalAlignmentPlanner.BodyFlowStart> boundaries, double gap)
    {
        var result = new Dictionary<WpfBlock, Thickness>();
        if (!double.IsFinite(gap) || gap <= 0
            || boundaries.Any(b => b.BlockIndex <= 0 || b.BlockIndex >= blocks.Count
                || blocks[b.BlockIndex] is not (WpfParagraph or System.Windows.Documents.Table)
                || blocks[b.BlockIndex - 1] is not (WpfParagraph or System.Windows.Documents.Table)))
            return result;
        foreach (var boundary in boundaries)
        {
            var offset = PageVerticalAlignmentPlanner.ResolveJustifiedFlowOffset(boundaries, gap,
                boundary.ColumnIndex, boundary.PageSpaceY);
            var previous = PageVerticalAlignmentPlanner.ResolveJustifiedFlowOffset(boundaries, gap,
                boundary.ColumnIndex, boundary.PageSpaceY - 0.02);
            if (offset <= previous)
                continue;
            var gapAtBoundary = offset - previous;
            var index = boundary.BlockIndex;
            var target = blocks[index] is WpfParagraph || blocks[index - 1] is not WpfParagraph
                ? blocks[index] : blocks[index - 1];
            result.TryGetValue(target, out var padding);
            result[target] = ReferenceEquals(target, blocks[index])
                ? new Thickness(0, padding.Top + gapAtBoundary, 0, padding.Bottom)
                : new Thickness(0, padding.Top, 0, padding.Bottom + gapAtBoundary);
        }
        return result;
    }

    private static double PositiveFinite(double value) => double.IsFinite(value) ? Math.Max(0, value) : 0;

    // Measure the laid-out line boxes, not the flow's nominal page height. Keep the original
    // visual tree intact so glyphs remain available to print and PDF text extraction.
    internal static double ResolveOffset(DocumentPaginator paginator, DocumentPage page, int pageIndex,
        PageVerticalAlignment alignment)
    {
        if (alignment is not (PageVerticalAlignment.Center or PageVerticalAlignment.Bottom)
            || paginator.Source is not FlowDocument flow
            || paginator is not DynamicDocumentPaginator dynamicPaginator
            || page.Visual is not { } root || page.ContentBox.IsEmpty)
            return 0;

        if (!flow.Blocks.All(block => block is WpfParagraph paragraph && IsTextOnly(paragraph.Inlines)))
            return ResolveComplexBodyOffset(dynamicPaginator, flow, page, pageIndex, alignment);

        var lastBounds = Rect.Empty;
        var leading = 0d;
        var pending = new Stack<Visual>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var visual = pending.Pop();
            if (visual.GetType().Name == "LineVisual")
            {
                var bounds = VisualTreeHelper.GetDescendantBounds(visual);
                if (!bounds.IsEmpty)
                {
                    var inPage = visual.TransformToAncestor(root).TransformBounds(bounds);
                    if (lastBounds.IsEmpty || inPage.Bottom > lastBounds.Bottom)
                    {
                        lastBounds = inPage;
                        leading = Math.Max(0, bounds.Top);
                    }
                }
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
                if (VisualTreeHelper.GetChild(visual, i) is Visual child)
                    pending.Push(child);
        }
        if (lastBounds.IsEmpty)
            return 0;

        TextPointer? end = pageIndex + 1 < paginator.PageCount
            ? dynamicPaginator.GetPagePosition(paginator.GetPage(pageIndex + 1)) as TextPointer
            : flow.ContentEnd;
        var after = 0d;
        var pointer = end?.GetInsertionPosition(LogicalDirection.Backward);
        for (var parent = pointer?.Parent as TextElement; parent is not null; parent = parent.Parent as TextElement)
        {
            if (parent is not WpfParagraph paragraph)
                continue;
            if (end is not null && paragraph.ContentEnd.CompareTo(end) <= 0
                && double.IsFinite(paragraph.Margin.Bottom))
                after = Math.Max(0, paragraph.Margin.Bottom);
            break;
        }
        var free = Math.Max(0, page.ContentBox.Bottom - lastBounds.Bottom - leading - after);
        return PageVerticalAlignmentPlanner.ResolveBodyOffset(alignment, free);
    }

    private static double ResolveComplexBodyOffset(DynamicDocumentPaginator paginator, FlowDocument flow,
        DocumentPage page, int pageIndex, PageVerticalAlignment alignment)
    {
        if (page is not IContentHost host || page.ContentBox.IsEmpty
            || !double.IsFinite(page.ContentBox.Bottom))
            return 0;

        // The entire page moves as one visual. Use page-local layout rectangles so tables,
        // inline images and empty paragraphs contribute their full occupied height.
        var bottom = double.NegativeInfinity;
        try
        {
            foreach (var block in flow.Blocks)
            {
                var rectangles = host.GetRectangles(block).Where(r => !r.IsEmpty).ToArray();
                if (rectangles.Length == 0)
                    continue;
                if (rectangles.Any(r => !double.IsFinite(r.Bottom)
                    || r.Top < page.ContentBox.Top - 0.01 || r.Bottom > page.ContentBox.Bottom + 0.01))
                    return 0;
                var blockBottom = rectangles.Max(r => r.Bottom);
                var end = block.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
                if (end is not null && paginator.GetPageNumber(end) == pageIndex && double.IsFinite(block.Margin.Bottom))
                    blockBottom += Math.Max(0, block.Margin.Bottom);
                bottom = Math.Max(bottom, blockBottom);
            }
        }
        catch (InvalidOperationException) { return 0; }
        catch (NotSupportedException) { return 0; }
        catch (ArgumentException) { return 0; }

        return double.IsFinite(bottom)
            ? PageVerticalAlignmentPlanner.ResolveBodyOffset(alignment, page.ContentBox.Bottom - bottom)
            : 0;
    }

    private static bool IsTextOnly(InlineCollection inlines) =>
        inlines.All(inline => inline is WpfRun or LineBreak || inline is Span span && IsTextOnly(span.Inlines));
}
