using Avalonia;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool _viewportRulerHosted;
    internal event Action? RulerVisibilityChanged;

    internal void UseViewportRuler() => _viewportRulerHosted = true;
    internal ParagraphFormatting ViewportRulerFormatting => RulerParagraphFormatting();
    internal PageSettings ViewportRulerPage => _doc.Page;

    internal Rect ViewportRulerPageBounds(int page) => new(
        _surfacePlan.RenderedPageLeftDip(page),
        _surfacePlan.RenderedPageTopDip(page),
        _pageWidth,
        _pageHeightPx);

    internal IEnumerable<Rect> ViewportRulerPages(Rect viewport)
    {
        var count = Math.Max(1, PageCount);
        var columns = _surfacePlan.UsesHorizontalPageFlow ? count : Math.Max(1, _surfacePlan.PageGridColumns);
        var first = ViewportRulerPageBounds(0);
        var rowStride = _surfacePlan.PageStrideDip;
        var columnStride = _surfacePlan.HorizontalPageStrideDip;
        if (rowStride <= 0 || columnStride <= 0)
            yield break;

        var firstRow = Math.Max(0, (int)Math.Floor((viewport.Top - first.Top) / rowStride));
        var lastRow = Math.Min((count - 1) / columns, (int)Math.Floor((viewport.Bottom - first.Top) / rowStride));
        var firstColumn = Math.Max(0, (int)Math.Floor((viewport.Left - first.Left) / columnStride));
        var lastColumn = Math.Min(columns - 1, (int)Math.Floor((viewport.Right - first.Left) / columnStride));
        for (var row = firstRow; row <= lastRow; row++)
        for (var column = firstColumn; column <= lastColumn; column++)
        {
            var index = row * columns + column;
            if (index >= count)
                break;
            var page = ViewportRulerPageBounds(index);
            if (page.Right > viewport.Left && page.Left < viewport.Right
                && page.Bottom > viewport.Top && page.Top < viewport.Bottom)
                yield return page;
        }
    }

    internal void ApplyViewportRulerIndent(ParagraphFormatting start, DocumentRulerDragKind kind, double points)
    {
        var next = DocumentRulerInteractionPlanner.BuildIndentFormatting(start, kind, points);
        FormatSelectedParagraphs(formatting => Indentation.SetIndents(
            formatting, next.IndentLeftPt, next.IndentRightPt, next.FirstLineIndentPt));
    }

    internal void ApplyViewportRulerMargin(DocumentRulerDragKind kind, double margin)
    {
        if (kind == DocumentRulerDragKind.TopMargin)
            ApplyPageSettings(page => page.MarginTopPt = margin);
        else if (kind == DocumentRulerDragKind.BottomMargin)
            ApplyPageSettings(page => page.MarginBottomPt = margin);
    }
}
