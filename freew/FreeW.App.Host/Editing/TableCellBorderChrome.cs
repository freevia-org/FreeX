using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Host.Editing;

/// <summary>
/// Draws the renderer-neutral per-edge table border plan. The public parameterless constructor and
/// serialized plan token allow WPF's print paginator to clone the element through XAML.
/// </summary>
public sealed class TableCellBorderChrome : FrameworkElement
{
    private TableCellBorderVisualPlan _plan = new([]);
    private string _planToken = "[]";

    public TableCellBorderChrome()
    {
    }

    internal TableCellBorderChrome(TableCellBorderVisualPlan plan)
    {
        SetPlan(plan);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public string PlanToken
    {
        get => _planToken;
        set
        {
            _plan = DeserializePlanToken(value);
            _planToken = JsonSerializer.Serialize(_plan);
            InvalidateVisual();
        }
    }

    private static TableCellBorderVisualPlan DeserializePlanToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("A table border plan token is required.", nameof(token));

        TableCellBorderVisualPlan plan;
        try
        {
            using var json = JsonDocument.Parse(token);
            plan = json.RootElement.ValueKind == JsonValueKind.Array
                ? new TableCellBorderVisualPlan(JsonSerializer.Deserialize<TableCellBorderEdgeVisualPlan[]>(token) ?? [])
                : JsonSerializer.Deserialize<TableCellBorderVisualPlan>(token)
                    ?? throw new JsonException("Missing border plan.");
        }
        catch (JsonException ex)
        {
            throw new ArgumentException("The table border plan token is not valid JSON.", nameof(token), ex);
        }

        var expectedEdges = Enum.GetValues<TableCellBorderVisualEdge>();
        var parsedEdges = plan.Edges;
        if (parsedEdges is null || parsedEdges.Count != expectedEdges.Length || parsedEdges.Any(edge => edge is null))
            throw new ArgumentException("The table border plan token must define one valid plan per edge.", nameof(token));

        var edges = parsedEdges.ToArray();
        if (edges.Select(edge => edge.Edge).Distinct().Count() != expectedEdges.Length
            || expectedEdges.Any(expected => edges.All(edge => edge.Edge != expected))
            || edges.Any(edge => !Enum.IsDefined(edge.Edge)
                || !Enum.IsDefined(edge.Style)
                || !double.IsFinite(edge.WidthDip)
                || edge.WidthDip < 0
                || string.IsNullOrWhiteSpace(edge.ColorHex))
            || plan.Diagonals is null
            || plan.Diagonals.Any(d => d is null || !Enum.IsDefined(d.Direction) || !Enum.IsDefined(d.Style)
                || !double.IsFinite(d.WidthDip) || d.WidthDip < 0 || string.IsNullOrWhiteSpace(d.ColorHex))
            || plan.Diagonals.Select(d => d.Direction).Distinct().Count() != plan.Diagonals.Count)
        {
            throw new ArgumentException("The table border plan token must define one valid plan per edge.", nameof(token));
        }

        return plan;
    }

    private void SetPlan(TableCellBorderVisualPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        _plan = plan;
        _planToken = JsonSerializer.Serialize(plan);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        // Word draws a cell border inside the cell box; centring the strokes on the edge would push
        // half of each rule (and the outer line of a double rule) outside the cell, where the host
        // clips it away when the cell has no padding around this chrome.
        double HalfExtent(TableCellBorderVisualEdge edge) =>
            TableCellBorderVisualPlanner.StrokeExtentDip(_plan.Edge(edge)) / 2;
        var left = HalfExtent(TableCellBorderVisualEdge.Left);
        var top = HalfExtent(TableCellBorderVisualEdge.Top);
        var width = ActualWidth - left - HalfExtent(TableCellBorderVisualEdge.Right);
        var height = ActualHeight - top - HalfExtent(TableCellBorderVisualEdge.Bottom);
        if (width <= 0 || height <= 0)
            return;
        var rect = new Rect(left, top, width, height);

        foreach (var edge in _plan.Edges)
            DrawEdge(drawingContext, rect, edge);
        foreach (var diagonal in _plan.Diagonals)
        {
            var pen = CreatePen(diagonal.Style, diagonal.ColorHex, diagonal.WidthDip, diagonal.StrokeOpacity);
            foreach (var segment in TableCellBorderVisualPlanner.BuildDiagonalStrokeSegments(
                         diagonal, 0, 0, ActualWidth, ActualHeight))
                drawingContext.DrawLine(pen, new Point(segment.X1Dip, segment.Y1Dip),
                    new Point(segment.X2Dip, segment.Y2Dip));
        }
    }

    private static void DrawEdge(DrawingContext drawingContext, Rect rect, TableCellBorderEdgeVisualPlan edge)
    {
        if (!edge.IsVisible)
            return;

        var pen = CreatePen(edge);
        foreach (var segment in TableCellBorderVisualPlanner.BuildStrokeSegments(
                     edge,
                     rect.Left,
                     rect.Top,
                     rect.Right,
                     rect.Bottom,
                     waveRegistrationDip: 2.0))
        {
            drawingContext.DrawLine(
                pen,
                new Point(segment.X1Dip, segment.Y1Dip),
                new Point(segment.X2Dip, segment.Y2Dip));
        }
    }

    private static Pen CreatePen(TableCellBorderEdgeVisualPlan edge)
    {
        return CreatePen(edge.Style, edge.ColorHex, edge.WidthDip, edge.StrokeOpacity);
    }

    // A native FlowDocument cell can remain editable when it only has diagonals. Its background
    // spans the complete cell (including RowSpan), and is also retained by the print XAML clone.
    internal static Brush CreateDiagonalBackground(
        TableCellBorderVisualPlan plan, Brush? fill, double width, double height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        var bounds = new Rect(0, 0, width, height);
        var drawing = new System.Windows.Media.DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRectangle(fill ?? Brushes.Transparent, null, bounds);
            foreach (var diagonal in plan.Diagonals)
            {
                var pen = CreatePen(diagonal.Style, diagonal.ColorHex, diagonal.WidthDip, diagonal.StrokeOpacity);
                foreach (var segment in TableCellBorderVisualPlanner.BuildDiagonalStrokeSegments(
                             diagonal, 0, 0, width, height))
                    context.DrawLine(pen, new Point(segment.X1Dip, segment.Y1Dip),
                        new Point(segment.X2Dip, segment.Y2Dip));
            }
        }
        return new DrawingBrush(drawing)
        {
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = bounds,
            ViewportUnits = BrushMappingMode.RelativeToBoundingBox,
            Viewport = new Rect(0, 0, 1, 1),
            Stretch = Stretch.Fill
        };
    }

    private static Pen CreatePen(BorderLineStyle style, string colorHex, double width, double opacity)
    {
        var color = ParseColor(colorHex, Colors.Black);
        if (style == BorderLineStyle.Wave)
            color = Color.FromArgb((byte)Math.Round(255 * opacity), color.R, color.G, color.B);

        var pen = new Pen(new SolidColorBrush(color), width)
        {
            DashStyle = style switch
            {
                BorderLineStyle.Dashed => DashStyles.Dash,
                BorderLineStyle.Dotted => DashStyles.Dot,
                _ => null
            }
        };
        return pen;
    }

    private static Color ParseColor(string token, Color fallback)
        => WpfRgbColorAdapter.ParseDrawingMlOrDefault(token, fallback);

}
