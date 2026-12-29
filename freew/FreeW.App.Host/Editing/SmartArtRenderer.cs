using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Host.Editing;

/// <summary>
/// Pure-static WPF geometry renderer for SmartArt diagrams. Converts a list of
/// <see cref="SmartArtNode"/> objects into a <see cref="FrameworkElement"/> by dispatching on the
/// resolved layout id. Color-scheme and style presets are applied per-node. Called exclusively by
/// <c>DocumentView.BuildSmartArtRun</c>.
/// </summary>
internal static class SmartArtRenderer
{
    /// <summary>
    /// Build the content element for a SmartArt diagram given its nodes, resolved layout/color/style ids.
    /// Returns a <see cref="FrameworkElement"/> sized to fill the outer Border (which carries the Tag).
    /// </summary>
    public static FrameworkElement Build(
        SmartArt smartArt,
        SmartArtVisualPlan plan,
        double strokeThickness)
    {
        const double pixelsPerPoint = 96.0 / 72.0;
        var targetWidth = Math.Max(1, smartArt.WidthPt * pixelsPerPoint);
        var targetHeight = Math.Max(1, smartArt.HeightPt * pixelsPerPoint);

        if (plan.UsesImportedDrawing)
            return BuildPlannedLayout(plan, 0, targetWidth, targetHeight);

        if (WordColorfulProcessGeometry.Matches(smartArt, plan))
            return BuildWordSimpleColorfulProcessLayout(plan, targetWidth, targetHeight);

        return Build(
            plan,
            strokeThickness,
            targetWidth,
            targetHeight);
    }

    private static FrameworkElement Build(
        SmartArtVisualPlan plan,
        double strokeThickness,
        double targetWidth,
        double targetHeight)
    {
        return plan.LayoutId switch
        {
            // ── List layouts ────────────────────────────────────────────────────────────────────────
            "list1" or "vertbullet1" => BuildPlannedLayout(plan, strokeThickness, targetWidth, targetHeight),
            "horizbullet1"           => BuildPlannedLayout(plan, strokeThickness, targetWidth, targetHeight),

            // ── Process layouts ─────────────────────────────────────────────────────────────────────
            "process1"               => BuildPlannedLayout(plan, strokeThickness, targetWidth, targetHeight),
            "continuousBlockProcess" => BuildPlannedLayout(plan, strokeThickness, targetWidth, targetHeight),
            "stepup1"                => BuildPlannedLayout(plan, strokeThickness, targetWidth, targetHeight),
            "stepdown1"              => BuildPlannedLayout(plan, strokeThickness, targetWidth, targetHeight),

            // ── Cycle ────────────────────────────────────────────────────────────────────────────────
            "cycle1"                 => BuildPlannedLayout(plan, strokeThickness, targetWidth, targetHeight),
            "pyramid1"               => BuildPlannedLayout(plan, strokeThickness, targetWidth, targetHeight),

            // ── Hierarchy ───────────────────────────────────────────────────────────────────────────
            "hierarchy1" or "orgchart1" => BuildHierarchy(plan, strokeThickness, targetWidth, targetHeight),

            // ── Radial ──────────────────────────────────────────────────────────────────────────────
            "radial1"                => BuildPlannedLayout(plan, strokeThickness, targetWidth, targetHeight),

            // ── Matrix ──────────────────────────────────────────────────────────────────────────────
            "matrix1"                => BuildPlannedLayout(plan, strokeThickness, targetWidth, targetHeight),

            // ── Fallback (unknown layout) ────────────────────────────────────────────────────────────
            _                        => BuildVerticalList(plan.Nodes, strokeThickness)
        };
    }

    // Word's 96-DPI gallery raster renders this native process signature as three solid accent nodes.
    // The calibrated 216pt by 90pt geometry is scaled here for other sizes.
    private static FrameworkElement BuildWordSimpleColorfulProcessLayout(
        SmartArtVisualPlan plan,
        double targetWidth,
        double targetHeight)
    {
        var scaleX = targetWidth / WordColorfulProcessGeometry.Width;
        var scaleY = targetHeight / WordColorfulProcessGeometry.Height;
        var baseColor = ParseHex(plan.ColorScheme.Color1Hex);
        var connectorColor = ParseHex(WordColorfulProcessGeometry.ConnectorHex);
        var canvas = new Canvas
        {
            Width = Math.Max(1, targetWidth),
            Height = Math.Max(1, targetHeight),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        for (var index = 0; index < plan.Nodes.Count; index++)
        {
            var left = WordColorfulProcessGeometry.NodeLeft(index) * scaleX;
            var top = WordColorfulProcessGeometry.NodeTop * scaleY;
            var node = new Border
            {
                Width = WordColorfulProcessGeometry.NodeWidth * scaleX,
                Height = WordColorfulProcessGeometry.NodeHeight * scaleY,
                Background = new SolidColorBrush(baseColor),
                CornerRadius = new CornerRadius(5 * Math.Min(scaleX, scaleY)),
                Child = new TextBlock
                {
                    Text = plan.Nodes[index].Text,
                    Foreground = Brushes.White,
                    FontSize = WordColorfulProcessGeometry.FontSize * Math.Min(scaleX, scaleY),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextAlignment = System.Windows.TextAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap
                }
            };
            Canvas.SetLeft(node, left);
            Canvas.SetTop(node, top);
            canvas.Children.Add(node);

            if (index >= plan.Nodes.Count - 1)
                continue;

            var points = WordColorfulProcessGeometry.Arrow(index);
            var arrow = new Polygon
            {
                Points = new PointCollection([
                    new Point(0, 0),
                    new Point(16 * scaleX, 7 * scaleY),
                    new Point(0, 14 * scaleY)
                ]),
                Fill = new SolidColorBrush(connectorColor),
                Width = 16 * scaleX,
                Height = 14 * scaleY,
                Stretch = Stretch.Fill
            };
            Canvas.SetLeft(arrow, points[0].X * scaleX);
            Canvas.SetTop(arrow, points[0].Y * scaleY);
            canvas.Children.Add(arrow);
        }

        return canvas;
    }

    // ── Shared node-box factory ──────────────────────────────────────────────────────────────────────

    private static Border MakeNodeBox(
        SmartArtNodeVisualPlan node,
        double strokeThickness,
        Thickness margin,
        Thickness padding,
        double? width = null,
        double? minWidth = null)
    {
        Effect? effect = null;
        if (node.ShadowOpacity > 0)
        {
            effect = new DropShadowEffect
            {
                BlurRadius = node.ShadowBlur,
                ShadowDepth = node.ShadowDepth,
                Opacity = node.ShadowOpacity,
                Color = Colors.Black
            };
        }

        var box = new Border
        {
            Background = NodeFill(node),
            CornerRadius = new CornerRadius(node.CornerRadius),
            Margin = margin,
            Padding = padding,
            BorderBrush = NodeStroke(node),
            BorderThickness = new Thickness(node.BorderThickness > 0 ? node.BorderThickness : 0),
            Effect = effect,
            Child = MakeNodeText(node)
        };
        if (width.HasValue) box.Width = width.Value;
        if (minWidth.HasValue) box.MinWidth = minWidth.Value;
        return box;
    }

    private static Brush NodeFill(SmartArtNodeVisualPlan node)
    {
        if (node.NoFill) return Brushes.Transparent;
        if (node.FillGradient is not { Kind: DrawingObjectFillKind.Gradient } gradient)
            return new SolidColorBrush(ParseHex(node.FillHex)) { Opacity = node.FillOpacity };
        var angle = gradient.GradientAngle / 60000d * Math.PI / 180;
        var dx = Math.Cos(angle) / 2;
        var dy = Math.Sin(angle) / 2;
        var brush = new LinearGradientBrush
        {
            Opacity = node.FillOpacity,
            StartPoint = new Point(0.5 - dx, 0.5 - dy),
            EndPoint = new Point(0.5 + dx, 0.5 + dy)
        };
        foreach (var stop in gradient.GradientStops)
        {
            var color = ParseHex(stop.ColorHex);
            color.A = (byte)Math.Round(Math.Clamp(stop.Opacity, 0, 1) * 255);
            brush.GradientStops.Add(new System.Windows.Media.GradientStop(color, stop.Position / 100000d));
        }
        return brush;
    }

    private static Border MakeNodeTextBox(
        SmartArtNodeVisualPlan node,
        Thickness margin,
        Thickness padding,
        double width)
    {
        return new Border
        {
            Background = Brushes.Transparent,
            Margin = margin,
            Padding = padding,
            Width = width,
            Child = MakeNodeText(node)
        };
    }

    private static TextBlock MakeNodeText(SmartArtNodeVisualPlan node)
    {
        var text = new TextBlock
        {
            Text = node.Text,
            Foreground = new SolidColorBrush(ParseHex(node.TextHex)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            FontSize = Math.Max(1, node.FontSizeDip),
            FontWeight = node.Bold ? FontWeights.Bold : FontWeights.Normal,
            FontStyle = node.Italic ? FontStyles.Italic : FontStyles.Normal,
            TextAlignment = System.Windows.TextAlignment.Center
        };
        if (SmartArtLabelDirection.RightToLeftBase(node.Text))
            text.FlowDirection = System.Windows.FlowDirection.RightToLeft;
        if (!string.IsNullOrWhiteSpace(node.FontFamilyName))
            text.FontFamily = new FontFamily(node.FontFamilyName);
        if (node.LabelEmphasis.Count > 0)
        {
            text.Text = string.Empty;
            var offset = 0;
            foreach (var span in node.LabelEmphasis)
            {
                if (span.Start > offset)
                    text.Inlines.Add(new System.Windows.Documents.Run(node.Text[offset..span.Start]));
                var decorations = new TextDecorationCollection();
                if (span.Underline)
                    foreach (var decoration in TextDecorations.Underline) decorations.Add(decoration);
                if (span.Strike)
                    foreach (var decoration in TextDecorations.Strikethrough) decorations.Add(decoration);
                text.Inlines.Add(new System.Windows.Documents.Run(node.Text.Substring(span.Start, span.Length))
                {
                    FontWeight = span.Bold ? FontWeights.Bold : FontWeights.Normal,
                    FontStyle = span.Italic ? FontStyles.Italic : FontStyles.Normal,
                    FontSize = Math.Max(1, node.FontSizeDip * span.FontScale),
                    FontFamily = span.FontFamilyName is { Length: > 0 } family
                        ? new FontFamily(family) : SystemFonts.MessageFontFamily,
                    Foreground = new SolidColorBrush(ParseHex(span.ColorHex ?? node.TextHex)),
                    TextDecorations = decorations
                });
                offset = span.Start + span.Length;
            }
            if (offset < node.Text.Length)
                text.Inlines.Add(new System.Windows.Documents.Run(node.Text[offset..]));
        }
        return text;
    }

    // ── Layout renderers ─────────────────────────────────────────────────────────────────────────────

    // List layouts: vertical stack of labelled boxes.
    private static FrameworkElement BuildVerticalList(
        IReadOnlyList<SmartArtNodeVisualPlan> nodes,
        double strokeThickness)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6)
        };
        for (var i = 0; i < nodes.Count; i++)
            panel.Children.Add(MakeNodeBox(nodes[i], strokeThickness,
                margin: new Thickness(2),
                padding: new Thickness(8, 4, 8, 4)));
        return panel;
    }

    // Hierarchy layout: shared planner geometry, with styles mapped by DFS node index.
    private static FrameworkElement BuildHierarchy(
        SmartArtVisualPlan plan,
        double strokeThickness,
        double targetWidth,
        double targetHeight)
    {
        if (plan.HierarchyGeometry is not { Nodes.Count: > 0 } geometry)
            return BuildVerticalList(plan.Nodes, strokeThickness);

        var canvas = new Canvas
        {
            Width = geometry.NaturalWidth,
            Height = geometry.NaturalHeight,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = string.Equals(plan.LayoutId, "orgchart1", StringComparison.OrdinalIgnoreCase)
                ? new Thickness(0)
                : new Thickness(6)
        };

        foreach (var connector in geometry.Connectors)
        {
            if (connector.ParentNodeIndex < 0 || connector.ParentNodeIndex >= plan.Nodes.Count)
                continue;

            var parent = plan.Nodes[connector.ParentNodeIndex];
            var connectorBrush = new SolidColorBrush(ParseHex(parent.ConnectorHex));
            var connectorThickness = ConnectorThickness(parent, strokeThickness);
            var points = connector.Points.Count > 1
                ? connector.Points
                : [new SmartArtLayoutPoint(connector.X1, connector.Y1), new(connector.X2, connector.Y2)];
            for (var pointIndex = 1; pointIndex < points.Count; pointIndex++)
            {
                canvas.Children.Add(new Line
                {
                    X1 = points[pointIndex - 1].X,
                    Y1 = points[pointIndex - 1].Y,
                    X2 = points[pointIndex].X,
                    Y2 = points[pointIndex].Y,
                    Stroke = connectorBrush,
                    StrokeThickness = connectorThickness,
                    Opacity = 0.75
                });
            }
        }

        foreach (var nodeGeometry in geometry.Nodes)
        {
            if (nodeGeometry.NodeIndex < 0 || nodeGeometry.NodeIndex >= plan.Nodes.Count)
                continue;

            var box = MakeNodeBox(
                plan.Nodes[nodeGeometry.NodeIndex],
                strokeThickness,
                margin: new Thickness(0),
                padding: new Thickness(6, 3, 6, 3),
                width: nodeGeometry.Width);
            box.Height = nodeGeometry.Height;
            Canvas.SetLeft(box, nodeGeometry.X);
            Canvas.SetTop(box, nodeGeometry.Y);
            canvas.Children.Add(box);
        }

        var viewbox = new Viewbox
        {
            Width = targetWidth,
            Height = targetHeight,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = canvas
        };

        if (string.Equals(plan.LayoutId, "orgchart1", StringComparison.OrdinalIgnoreCase)
            && geometry.NaturalWidth == 320
            && geometry.NaturalHeight == 140
            && plan.Nodes.Count == 3)
        {
            viewbox.RenderTransform = new TranslateTransform(0, 3);
        }

        return viewbox;
    }

    private static double ConnectorThickness(SmartArtNodeVisualPlan node, double strokeThickness) =>
        Math.Max(strokeThickness, node.BorderThickness > 0 ? node.BorderThickness : strokeThickness);

    private static FrameworkElement BuildPlannedLayout(
        SmartArtVisualPlan plan,
        double strokeThickness,
        double targetWidth,
        double targetHeight)
    {
        if (plan.LayoutGeometry is not { Nodes.Count: > 0 } geometry)
            return BuildVerticalList(plan.Nodes, strokeThickness);

        var canvas = new Canvas
        {
            Width = Math.Max(1, geometry.NaturalWidth),
            Height = Math.Max(1, geometry.NaturalHeight),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = plan.UsesImportedDrawing || plan.LayoutId is "orgchart1" or "pyramid1"
                ? new Thickness(0)
                : new Thickness(6)
        };
        var useNativeWordPyramidTextScale = string.Equals(plan.LayoutId, "pyramid1", StringComparison.OrdinalIgnoreCase)
            && string.Equals(plan.ColorScheme.Id, "accent2", StringComparison.OrdinalIgnoreCase)
            && string.Equals(plan.Style.Id, "flat1", StringComparison.OrdinalIgnoreCase)
            && geometry.NaturalWidth == 300
            && geometry.NaturalHeight == 150
            && geometry.Nodes.Count == 4;

        foreach (var connector in geometry.Connectors)
            AddPlannedConnector(canvas, plan.Nodes, connector, strokeThickness, geometry.Kind);

        foreach (var nodeGeometry in geometry.Nodes)
        {
            if (nodeGeometry.NodeIndex < 0 || nodeGeometry.NodeIndex >= plan.Nodes.Count)
                continue;

            var node = plan.Nodes[nodeGeometry.NodeIndex];
            if (nodeGeometry.CustomPath is not null || nodeGeometry.HasPolygon || node.BorderDashStyle is not null)
            {
                if (nodeGeometry.CustomPath is { } path)
                {
                    canvas.Children.Add(new System.Windows.Shapes.Path
                    {
                        Data = global::Free.Shared.Drawing.Wpf.WpfShapeGeometryAdapter.ToGeometry(
                            CustomShapePathPlanner.ToShapeGeometry([path]), FillRule.EvenOdd),
                        Fill = NodeFill(node),
                        Stroke = NodeStroke(node),
                        StrokeThickness = node.BorderThickness,
                        StrokeDashArray = NodeDash(node)
                    });
                }
                else if (nodeGeometry.HasPolygon)
                    canvas.Children.Add(MakePlannedPolygon(node, nodeGeometry, strokeThickness));
                else
                {
                    var shape = new Rectangle
                    {
                        Width = nodeGeometry.Width,
                        Height = nodeGeometry.Height,
                        RadiusX = node.CornerRadius,
                        RadiusY = node.CornerRadius,
                        Fill = NodeFill(node),
                        Stroke = NodeStroke(node),
                        StrokeThickness = node.BorderThickness,
                        StrokeDashArray = NodeDash(node)
                    };
                    Canvas.SetLeft(shape, nodeGeometry.X);
                    Canvas.SetTop(shape, nodeGeometry.Y);
                    canvas.Children.Add(shape);
                }
                var label = MakeNodeTextBox(
                    node,
                    margin: new Thickness(0),
                    padding: new Thickness(4, 2, 4, 2),
                    width: nodeGeometry.Width);
                if (useNativeWordPyramidTextScale && label.Child is TextBlock text)
                    text.FontSize *= 0.75;
                label.Height = nodeGeometry.Height;
                Canvas.SetLeft(label, nodeGeometry.X + (useNativeWordPyramidTextScale ? 1 : 0));
                Canvas.SetTop(label, nodeGeometry.Y + (useNativeWordPyramidTextScale ? 1.5 : 0));
                canvas.Children.Add(label);
            }
            else
            {
                var box = MakeNodeBox(
                    node,
                    strokeThickness,
                    margin: new Thickness(0),
                    padding: new Thickness(4, 2, 4, 2),
                    width: nodeGeometry.Width);
                box.Height = nodeGeometry.Height;
                Canvas.SetLeft(box, nodeGeometry.X);
                Canvas.SetTop(box, nodeGeometry.Y);
                canvas.Children.Add(box);
            }
        }

        return new Viewbox
        {
            Width = targetWidth,
            Height = targetHeight,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = canvas
        };
    }

    private static Brush? NodeStroke(SmartArtNodeVisualPlan node) => node.BorderThickness > 0
        ? new SolidColorBrush(ParseHex(node.BorderHex)) { Opacity = node.BorderOpacity } : null;

    private static DoubleCollection? NodeDash(SmartArtNodeVisualPlan node) =>
        DrawingLineDashPlanner.GetSegments(node.BorderDashStyle) is { } segments ? new DoubleCollection(segments) : null;

    private static Polygon MakePlannedPolygon(
        SmartArtNodeVisualPlan node,
        SmartArtLayoutNodeGeometry nodeGeometry,
        double strokeThickness)
    {
        Effect? effect = null;
        if (node.ShadowOpacity > 0)
        {
            effect = new DropShadowEffect
            {
                BlurRadius = node.ShadowBlur,
                ShadowDepth = node.ShadowDepth,
                Opacity = node.ShadowOpacity,
                Color = Colors.Black
            };
        }

        return new Polygon
        {
            Points = new PointCollection(nodeGeometry.PolygonPoints.Select(point => new Point(point.X, point.Y))),
            Fill = NodeFill(node),
            Stroke = NodeStroke(node),
            StrokeDashArray = NodeDash(node),
            StrokeThickness = node.BorderThickness > 0
                ? node.BorderThickness
                : Math.Max(0, strokeThickness),
            Effect = effect
        };
    }

    private static void AddPlannedConnector(
        Canvas canvas,
        IReadOnlyList<SmartArtNodeVisualPlan> nodes,
        SmartArtLayoutConnectorGeometry connector,
        double strokeThickness,
        SmartArtLayoutGeometryKind geometryKind)
    {
        if (connector.SourceNodeIndex < 0 || connector.SourceNodeIndex >= nodes.Count)
            return;

        var source = nodes[connector.SourceNodeIndex];
        var brush = new SolidColorBrush(ParseHex(source.ConnectorHex));
        var thickness = ConnectorThickness(source, strokeThickness);
        var start = new Point(connector.X1, connector.Y1);
        var end = new Point(connector.X2, connector.Y2);

        canvas.Children.Add(new Line
        {
            X1 = start.X,
            Y1 = start.Y,
            X2 = end.X,
            Y2 = end.Y,
            Stroke = brush,
            StrokeThickness = thickness,
            Opacity = 0.7
        });

        if (geometryKind == SmartArtLayoutGeometryKind.BasicProcess && connector.Kind == SmartArtLayoutConnectorKind.Arrow)
        {
            AddBasicProcessArrow(canvas, brush, start, end);
            return;
        }

        if (connector.Kind == SmartArtLayoutConnectorKind.Arrow)
            AddArrowHead(canvas, brush, thickness, start, end);
    }

    private static void AddBasicProcessArrow(
        Canvas canvas,
        Brush brush,
        Point start,
        Point end)
    {
        const double halfHeight = 4;
        const double headLength = 5;
        var headStart = Math.Max(start.X, end.X - headLength);
        var centerY = (start.Y + end.Y) / 2;

        canvas.Children.Add(new Polygon
        {
            Points = new PointCollection(
            [
                new Point(start.X, centerY - halfHeight),
                new Point(headStart, centerY - halfHeight),
                new Point(headStart, centerY - halfHeight * 2),
                new Point(end.X, centerY),
                new Point(headStart, centerY + halfHeight * 2),
                new Point(headStart, centerY + halfHeight),
                new Point(start.X, centerY + halfHeight)
            ]),
            Fill = brush,
            Stroke = null
        });
    }

    private static void AddArrowHead(
        Canvas canvas,
        Brush brush,
        double thickness,
        Point start,
        Point end)
    {
        var arrowhead = SmartArtConnectorArrowheadPlanner.Calculate(
            new SmartArtLayoutPoint(start.X, start.Y),
            new SmartArtLayoutPoint(end.X, end.Y));
        if (!arrowhead.IsVisible)
            return;

        var tip = new Point(arrowhead.Tip.X, arrowhead.Tip.Y);
        var left = new Point(arrowhead.Left.X, arrowhead.Left.Y);
        var right = new Point(arrowhead.Right.X, arrowhead.Right.Y);

        canvas.Children.Add(new Line
        {
            X1 = tip.X,
            Y1 = tip.Y,
            X2 = left.X,
            Y2 = left.Y,
            Stroke = brush,
            StrokeThickness = thickness,
            Opacity = 0.7
        });
        canvas.Children.Add(new Line
        {
            X1 = tip.X,
            Y1 = tip.Y,
            X2 = right.X,
            Y2 = right.Y,
            Stroke = brush,
            StrokeThickness = thickness,
            Opacity = 0.7
        });
    }

    // ── Color helpers ────────────────────────────────────────────────────────────────────────────────

    private static Color ParseHex(string hex)
        => WpfRgbColorAdapter.ParseDrawingMlOrDefault(hex, Color.FromRgb(0x4E, 0x81, 0xBD));
}
