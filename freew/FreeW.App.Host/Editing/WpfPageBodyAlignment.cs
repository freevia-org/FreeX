using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using WpfParagraph = System.Windows.Documents.Paragraph;
using WpfRun = System.Windows.Documents.Run;

namespace FreeW.App.Host.Editing;

internal static class WpfPageBodyAlignment
{
    // Measure the laid-out line boxes, not the flow's nominal page height. Keep the original
    // visual tree intact so glyphs remain available to print and PDF text extraction.
    internal static double ResolveOffset(DocumentPaginator paginator, DocumentPage page, int pageIndex,
        PageVerticalAlignment alignment)
    {
        if (alignment is not (PageVerticalAlignment.Center or PageVerticalAlignment.Bottom)
            || paginator.Source is not FlowDocument flow
            || paginator is not DynamicDocumentPaginator dynamicPaginator
            || page.Visual is not { } root || page.ContentBox.IsEmpty
            || !flow.Blocks.All(block => block is WpfParagraph paragraph && IsTextOnly(paragraph.Inlines)))
            return 0;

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

    private static bool IsTextOnly(InlineCollection inlines) =>
        inlines.All(inline => inline is WpfRun or LineBreak || inline is Span span && IsTextOnly(span.Inlines));
}
