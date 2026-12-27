using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

/// <summary>Hosts rulers outside the scrolling document, at unscaled viewport coordinates.</summary>
internal sealed class DocumentRulerWorkspace : Grid
{
    private readonly DocumentView _editor;
    private readonly DocumentViewportRuler _horizontal;
    private readonly DocumentViewportRuler _vertical;
    private readonly Border _corner;

    internal DocumentRulerWorkspace(DocumentView editor, ScrollViewer scroller)
    {
        _editor = editor;
        editor.UseViewportRuler();
        RowDefinitions = new RowDefinitions("Auto,*");
        ColumnDefinitions = new ColumnDefinitions("Auto,*");
        _horizontal = new DocumentViewportRuler(editor, scroller, horizontal: true);
        _vertical = new DocumentViewportRuler(editor, scroller, horizontal: false);
        var tabLabel = new TextBlock
        {
            Text = "L", FontSize = 9, HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center
        };
        _corner = new Border
        {
            Width = 16, Height = 16, Background = DocumentViewportRuler.BackgroundBrush, Child = tabLabel
        };
        _corner.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_corner).Properties.IsLeftButtonPressed)
                return;
            _horizontal.CycleTabAlignment();
            tabLabel.Text = _horizontal.TabAlignment switch
            {
                TabStopAlignment.Center => "C",
                TabStopAlignment.Right => "R",
                TabStopAlignment.Decimal => "D",
                TabStopAlignment.Bar => "|",
                _ => "L"
            };
            e.Handled = true;
        };
        SetColumn(_horizontal, 1);
        SetRow(_vertical, 1);
        SetRow(scroller, 1);
        SetColumn(scroller, 1);
        Children.Add(_corner);
        Children.Add(_horizontal);
        Children.Add(_vertical);
        Children.Add(scroller);
        editor.RulerVisibilityChanged += UpdateVisibility;
        editor.ViewModeChanged += UpdateVisibility;
        editor.CaretMoved += RefreshRulers;
        editor.DocumentChanged += RefreshRulers;
        scroller.ScrollChanged += (_, _) => RefreshRulers();
        scroller.SizeChanged += (_, _) => RefreshRulers();
        editor.LayoutUpdated += (_, _) => RefreshRulers();
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        var visible = _editor.ShowRuler && _editor.ViewMode == DocumentViewMode.PrintLayout;
        _horizontal.IsVisible = _vertical.IsVisible = _corner.IsVisible = visible;
        RefreshRulers();
    }

    private void RefreshRulers()
    {
        _horizontal.InvalidateVisual();
        _vertical.InvalidateVisual();
    }
}

internal sealed class DocumentViewportRuler : Control
{
    internal static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#F3F3F3"));
    private static readonly IBrush MarginBrush = new SolidColorBrush(Color.Parse("#D9D9D9"));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#606060"));
    private static readonly IBrush MarkerBrush = new SolidColorBrush(Color.Parse("#2B579A"));
    private static readonly IPen TickPen = new Pen(new SolidColorBrush(Color.Parse("#808080")), 1);
    private static readonly IPen MarkerPen = new Pen(MarkerBrush, 1.5);
    private readonly DocumentView _editor;
    private readonly ScrollViewer _scroller;
    private readonly bool _horizontal;
    private TabStopAlignment _tabAlignment = TabStopAlignment.Left;
    private Drag? _drag;

    private sealed record Drag(DocumentRulerDragKind Kind, int TabIndex, ParagraphFormatting Formatting,
        Point Start, double StartMargin, DocumentRulerHorizontalMetrics? Horizontal,
        DocumentRulerVerticalMetrics? Vertical);
    private double? _previewMargin;

    internal DocumentViewportRuler(DocumentView editor, ScrollViewer scroller, bool horizontal)
    {
        _editor = editor;
        _scroller = scroller;
        _horizontal = horizontal;
        if (horizontal)
            Height = 16;
        else
            Width = 16;
        ClipToBounds = true;
    }

    internal IEnumerable<Rect> VisiblePageRects()
    {
        var a = _scroller.TranslatePoint(new Point(0, 0), _editor);
        var b = _scroller.TranslatePoint(new Point(_scroller.Bounds.Width, _scroller.Bounds.Height), _editor);
        if (a is null || b is null)
            yield break;

        foreach (var page in _editor.ViewportRulerPages(new Rect(a.Value.X, a.Value.Y,
                     b.Value.X - a.Value.X, b.Value.Y - a.Value.Y)))
        {
            var topLeft = _editor.TranslatePoint(new Point(page.Left, page.Top), this);
            var bottomRight = _editor.TranslatePoint(new Point(page.Right, page.Bottom), this);
            if (topLeft is { } p && bottomRight is { } q && q.X > p.X && q.Y > p.Y)
                yield return new Rect(p.X, p.Y, q.X - p.X, q.Y - p.Y);
        }
    }

    private double Zoom(Rect page) => page.Height / PageLayout.PointsToDip(_editor.ViewportRulerPage.HeightPt);

    internal DocumentRulerHorizontalMetrics? HorizontalMetrics(Rect page)
    {
        var settings = _editor.ViewportRulerPage;
        var zoom = Zoom(page);
        return DocumentRulerInteractionPlanner.TryBuildHorizontalMetrics(
            page.Left + PageLayout.PointsToDip(settings.MarginLeftPt) * zoom,
            page.Right - PageLayout.PointsToDip(settings.MarginRightPt) * zoom, zoom, page.Left, page.Right);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(BackgroundBrush, new Rect(0, 0, Bounds.Width, Bounds.Height));
        if (_horizontal)
        {
            var page = VisiblePageRects().FirstOrDefault();
            if (HorizontalMetrics(page) is { } metrics)
                DrawHorizontal(context, page, metrics);
            return;
        }

        var seen = new HashSet<double>();
        foreach (var page in VisiblePageRects())
        {
            if (!seen.Add(Math.Round(page.Top, 2)))
                continue;
            DrawVertical(context, page);
        }
    }

    private void DrawHorizontal(DrawingContext context, Rect page, DocumentRulerHorizontalMetrics metrics)
    {
        context.FillRectangle(Brushes.White, new Rect(page.Left, 0, page.Width, Bounds.Height));
        context.FillRectangle(MarginBrush, new Rect(page.Left, 0, Math.Max(0, metrics.ContentStart - page.Left), Bounds.Height));
        context.FillRectangle(MarginBrush, new Rect(metrics.ContentEnd, 0, Math.Max(0, page.Right - metrics.ContentEnd), Bounds.Height));
        DrawTicks(context, metrics.ContentStart, metrics.ContentEnd, 96 * metrics.Zoom, horizontal: true);
        var formatting = _editor.ViewportRulerFormatting;
        var left = metrics.ContentPointToX(formatting.IndentLeftPt);
        var first = metrics.ContentPointToX(formatting.IndentLeftPt + formatting.FirstLineIndentPt);
        var right = metrics.ContentEnd - PageLayout.PointsToDip(formatting.IndentRightPt) * metrics.Zoom;
        context.DrawLine(MarkerPen, new Point(left, 9), new Point(left, 16));
        context.DrawLine(MarkerPen, new Point(first, 0), new Point(first, 7));
        context.DrawLine(MarkerPen, new Point(right, 9), new Point(right, 16));
        foreach (var tab in formatting.TabStops)
        {
            var x = metrics.ContentPointToX(tab.PositionPt);
            context.DrawLine(MarkerPen, new Point(x, 8), new Point(x, 15));
            context.DrawLine(MarkerPen, new Point(x, 15), new Point(x + 4, 15));
        }
    }

    private void DrawVertical(DrawingContext context, Rect page)
    {
        var settings = _editor.ViewportRulerPage;
        var zoom = Zoom(page);
        var top = page.Top + PageLayout.PointsToDip(settings.MarginTopPt) * zoom;
        var bottom = page.Bottom - PageLayout.PointsToDip(settings.MarginBottomPt) * zoom;
        context.FillRectangle(Brushes.White, new Rect(0, page.Top, Bounds.Width, page.Height));
        context.FillRectangle(MarginBrush, new Rect(0, page.Top, Bounds.Width, Math.Max(0, top - page.Top)));
        context.FillRectangle(MarginBrush, new Rect(0, bottom, Bounds.Width, Math.Max(0, page.Bottom - bottom)));
        DrawTicks(context, top, bottom, 96 * zoom, horizontal: false);
        if (_previewMargin is { } preview && _drag is { Vertical: { } dragMetrics } drag
            && dragMetrics.PageTopDip == page.Top)
        {
            var y = drag.Kind == DocumentRulerDragKind.TopMargin
                ? page.Top + PageLayout.PointsToDip(preview) * zoom
                : page.Bottom - PageLayout.PointsToDip(preview) * zoom;
            context.DrawLine(MarkerPen, new Point(0, y), new Point(Bounds.Width, y));
        }
    }

    private void DrawTicks(DrawingContext context, double start, double end, double inch, bool horizontal)
    {
        if (inch <= 0 || !double.IsFinite(inch))
            return;
        for (var i = 0; start + i * inch / 8 <= end + 0.1; i++)
        {
            var position = start + i * inch / 8;
            var length = i % 8 == 0 ? 8 : i % 4 == 0 ? 6 : 3;
            if (horizontal)
                context.DrawLine(TickPen, new Point(position, 16 - length), new Point(position, 16));
            else
                context.DrawLine(TickPen, new Point(16 - length, position), new Point(16, position));
            if (i > 0 && i % 8 == 0)
                DrawLabel(context, (i / 8).ToString(CultureInfo.CurrentCulture),
                    horizontal ? position - 3 : 1, horizontal ? 0 : position - 5);
        }
    }

    private static void DrawLabel(DrawingContext context, string label, double x, double y) =>
        context.DrawText(new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 8, LabelBrush), new Point(x, y));

    internal void CycleTabAlignment()
    {
        _tabAlignment = _tabAlignment switch
        {
            TabStopAlignment.Left => TabStopAlignment.Center,
            TabStopAlignment.Center => TabStopAlignment.Right,
            TabStopAlignment.Right => TabStopAlignment.Decimal,
            TabStopAlignment.Decimal => TabStopAlignment.Bar,
            _ => TabStopAlignment.Left
        };
        InvalidateVisual();
    }

    internal TabStopAlignment TabAlignment => _tabAlignment;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        var point = e.GetPosition(this);
        var formatting = _editor.ViewportRulerFormatting;
        if (_horizontal)
        {
            var page = VisiblePageRects().FirstOrDefault();
            if (HorizontalMetrics(page) is not { } metrics)
                return;
            var kind = DocumentRulerInteractionPlanner.HitTestHorizontal(
                new DocumentRulerPoint(point.X, point.Y), 16, metrics, formatting, out var index);
            if (kind == DocumentRulerDragKind.None)
                return;
            _drag = new Drag(kind, index, formatting, point, 0, metrics, null);
        }
        else
        {
            var page = VisiblePageRects().FirstOrDefault(rect => point.Y >= rect.Top && point.Y <= rect.Bottom);
            if (page.Height <= 0 || DocumentRulerInteractionPlanner.TryBuildVerticalMetrics(
                    _editor.ViewportRulerPage, Zoom(page), page.Top) is not { } metrics)
                return;
            var kind = DocumentRulerInteractionPlanner.HitTestVertical(point.Y, metrics);
            if (kind == DocumentRulerDragKind.None)
                return;
            var settings = _editor.ViewportRulerPage;
            _drag = new Drag(kind, -1, formatting, point,
                kind == DocumentRulerDragKind.TopMargin ? settings.MarginTopPt : settings.MarginBottomPt, null, metrics);
        }

        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (_drag is { Vertical: { } vertical } drag)
        {
            _previewMargin = DocumentRulerInteractionPlanner.ResolveVerticalMargin(
                drag.Kind, drag.StartMargin, point.Y - drag.Start.Y,
                drag.Kind == DocumentRulerDragKind.TopMargin
                    ? _editor.ViewportRulerPage.MarginBottomPt : _editor.ViewportRulerPage.MarginTopPt, vertical);
            InvalidateVisual();
            return;
        }
        if (_drag is not null)
            return;

        var pages = VisiblePageRects();
        var kind = DocumentRulerDragKind.None;
        if (_horizontal && HorizontalMetrics(pages.FirstOrDefault()) is { } horizontal)
            kind = DocumentRulerInteractionPlanner.HitTestHorizontal(
                new DocumentRulerPoint(point.X, point.Y), 16, horizontal, _editor.ViewportRulerFormatting, out _);
        else if (!_horizontal)
        {
            var page = pages.FirstOrDefault(rect => point.Y >= rect.Top && point.Y <= rect.Bottom);
            if (page.Height > 0 && DocumentRulerInteractionPlanner.TryBuildVerticalMetrics(
                    _editor.ViewportRulerPage, Zoom(page), page.Top) is { } verticalMetrics)
                kind = DocumentRulerInteractionPlanner.HitTestVertical(point.Y, verticalMetrics);
        }
        Cursor = kind switch
        {
            DocumentRulerDragKind.LeftIndent or DocumentRulerDragKind.FirstLineIndent
                or DocumentRulerDragKind.RightIndent or DocumentRulerDragKind.TabStop =>
                new Cursor(StandardCursorType.SizeWestEast),
            DocumentRulerDragKind.TopMargin or DocumentRulerDragKind.BottomMargin =>
                new Cursor(StandardCursorType.SizeNorthSouth),
            _ => Cursor.Default
        };
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag is not { } drag)
            return;
        var point = e.GetPosition(this);
        _drag = null;
        _previewMargin = null;
        e.Pointer.Capture(null);
        if (drag.Vertical is { } vertical)
        {
            var margin = DocumentRulerInteractionPlanner.ResolveVerticalMargin(
                drag.Kind, drag.StartMargin, point.Y - drag.Start.Y,
                drag.Kind == DocumentRulerDragKind.TopMargin
                    ? _editor.ViewportRulerPage.MarginBottomPt : _editor.ViewportRulerPage.MarginTopPt, vertical);
            _editor.ApplyViewportRulerMargin(drag.Kind, margin);
        }
        else if (drag.Horizontal is { } horizontal)
        {
            var points = horizontal.XToContentPoint(point.X);
            if (drag.Kind is DocumentRulerDragKind.TabStop or DocumentRulerDragKind.NewTabStop)
            {
                var remove = DocumentRulerInteractionPlanner.IsTabStopRemovalDrop(point.Y, 16);
                if (!remove || drag.Kind == DocumentRulerDragKind.TabStop)
                    _editor.SetParagraphTabStops(remove
                        ? DocumentRulerInteractionPlanner.RemoveTabStop(drag.Formatting.TabStops, drag.TabIndex)
                        : DocumentRulerInteractionPlanner.MoveOrAddTabStop(
                            drag.Formatting.TabStops, drag.TabIndex, points, _tabAlignment));
            }
            else
            {
                if (drag.Kind == DocumentRulerDragKind.RightIndent)
                    points = horizontal.XToContentPoint(horizontal.ContentEnd) - points;
                _editor.ApplyViewportRulerIndent(drag.Formatting, drag.Kind, points);
            }
        }
        Cursor = Cursor.Default;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = null;
        _previewMargin = null;
        Cursor = Cursor.Default;
        InvalidateVisual();
    }
}
