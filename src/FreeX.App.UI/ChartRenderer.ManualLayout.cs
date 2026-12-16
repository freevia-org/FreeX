using Free.Shared.Drawing;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Legends;

namespace FreeX.App.UI;

/// <summary>
/// Honors manual (dragged) chart layouts in the OxyPlot-backed WPF renderer: the plot area is pinned by
/// fixed plot margins, the legend by a <see cref="PlacedLegend"/>, and the chart / axis titles are drawn
/// by <see cref="ScreenTextAnnotation"/> at their dragged position. The fractions come from
/// <see cref="ChartModel"/>'s manual layouts via the shared <see cref="ChartManualLayoutGeometry"/> so
/// this renderer, the Avalonia renderer and the file round-trip agree.
/// </summary>
public static partial class ChartRenderer
{
    private sealed record DataLabelManualLayoutContext(
        ChartManualLayoutModel? Layout,
        double ChartWidth,
        double ChartHeight,
        string Text,
        string? Font,
        double FontSize,
        double FontWeight,
        bool ShowLegendKey,
        ScreenVector TextOffset,
        IReadOnlyList<ChartDataLabelRichRun>? RichTextRuns = null,
        OxyPlot.HorizontalAlignment? TextAlignment = null,
        OxyThickness TextPadding = default);

    private sealed record RichTextFragment(ChartDataLabelRichRun Run, string Text, OxySize Size);

    private sealed record RichTextLine(IReadOnlyList<RichTextFragment> Fragments, double Width, double Height);

    private static IReadOnlyList<RichTextLine> MeasureRichTextLines(
        IReadOnlyList<ChartDataLabelRichRun> runs,
        IRenderContext renderContext,
        string? defaultFont,
        double defaultFontSize,
        double defaultFontWeight)
    {
        var lines = new List<List<RichTextFragment>> { new() };
        foreach (var run in runs)
        {
            var parts = run.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
            for (var index = 0; index < parts.Length; index++)
            {
                if (parts[index].Length > 0)
                {
                    var fontSize = run.FontSize ?? defaultFontSize;
                    if (run.Baseline is > 0 or < 0)
                        fontSize *= 0.67;
                    var fontFamily = run.FontName ?? defaultFont;
                    var fontWeight = run.Bold == true ? 700 : run.Bold == false ? 400 : defaultFontWeight;
                    var size = renderContext is WpfChartRenderContext wpfContext
                        ? wpfContext.MeasureStyledText(parts[index], fontFamily, fontSize, fontWeight, run.Italic == true)
                        : renderContext.MeasureText(parts[index], fontFamily, fontSize, fontWeight);
                    lines[^1].Add(new RichTextFragment(run, parts[index], size));
                }

                if (index < parts.Length - 1)
                    lines.Add([]);
            }
        }

        var fallbackHeight = renderContext.MeasureText("M", defaultFont, defaultFontSize, defaultFontWeight).Height;
        return lines.Select(line => new RichTextLine(
            line,
            line.Sum(fragment => fragment.Size.Width),
            line.Count == 0 ? fallbackHeight : line.Max(fragment => fragment.Size.Height))).ToArray();
    }

    private static ScreenVector ResolveDataLabelManualLayoutOffset(
        DataLabelManualLayoutContext? context,
        IRenderContext renderContext,
        ScreenPoint anchor)
    {
        if (context?.Layout is null || !(context.ChartWidth > 0) || !(context.ChartHeight > 0))
            return default;

        var measured = context.RichTextRuns is { Count: > 0 } runs
            ? MeasureRichTextLines(runs, renderContext, context.Font, context.FontSize, context.FontWeight)
                .Aggregate(new OxySize(0, 0), (size, line) => new OxySize(Math.Max(size.Width, line.Width), size.Height + line.Height))
            : context.Text.Length == 0
                ? new OxySize(0, 0)
                : renderContext.MeasureText(context.Text, context.Font, context.FontSize, context.FontWeight);
        var width = measured.Width + (context.ShowLegendKey ? 12 : 0) + context.TextPadding.Left + context.TextPadding.Right;
        var height = Math.Max(measured.Height, context.ShowLegendKey ? 8 : 0) + context.TextPadding.Top + context.TextPadding.Bottom;
        var alignmentCenterOffset = context.TextAlignment switch
        {
            OxyPlot.HorizontalAlignment.Left => width / 2,
            OxyPlot.HorizontalAlignment.Right => -width / 2,
            _ => 0,
        };
        var centerX = anchor.X + context.TextOffset.X + alignmentCenterOffset;
        var centerY = anchor.Y + context.TextOffset.Y;
        var automatic = new LayoutRect(centerX - width / 2, centerY - height / 2, width, height);
        if (!ChartManualLayoutGeometry.TryResolveRect(
                context.Layout,
                context.ChartWidth,
                context.ChartHeight,
                automatic,
                out var target))
        {
            return default;
        }

        target = ChartManualLayoutGeometry.ClampInside(target, context.ChartWidth, context.ChartHeight);
        return new ScreenVector(target.Left - automatic.Left, target.Top - automatic.Top);
    }

    private sealed class ManualLayoutTextAnnotation : TextAnnotation
    {
        public DataLabelManualLayoutContext? ManualLayout { get; init; }
        public IReadOnlyList<ChartDataLabelRichRun>? RichTextRuns { get; init; }
        public WorkbookTheme? WorkbookTheme { get; init; }
        public Func<PlotModel, ScreenPoint>? ScreenAnchor { get; init; }
        public Func<PlotModel, IRenderContext, bool>? RenderPredicate { get; init; }
        public bool RenderPlainTextAtScreenAnchor { get; init; }
        public bool EnforceAxisClipForRichText { get; init; }

        public override void Render(IRenderContext rc)
        {
            if (RenderPredicate is not null && PlotModel is { } predicateModel &&
                !RenderPredicate(predicateModel, rc))
            {
                return;
            }

            if (RichTextRuns is { Count: > 0 } runs)
            {
                if (EnforceAxisClipForRichText && !IsWithinClippedAxisRanges())
                    return;

                RenderRichText(rc, runs);
                return;
            }

            if (RenderPlainTextAtScreenAnchor && ScreenAnchor is not null)
            {
                RenderScreenAnchoredPlainText(rc);
                return;
            }

            var originalOffset = Offset;
            if (ManualLayout is not null)
            {
                var anchor = ResolveAnchor();
                var delta = ResolveDataLabelManualLayoutOffset(ManualLayout, rc, anchor);
                Offset = new ScreenVector(originalOffset.X + delta.X, originalOffset.Y + delta.Y);
            }

            try
            {
                base.Render(rc);
            }
            finally
            {
                Offset = originalOffset;
            }
        }

        private void RenderScreenAnchoredPlainText(IRenderContext rc)
        {
            if (string.IsNullOrEmpty(Text))
                return;

            var measured = rc.MeasureText(Text, Font, FontSize, FontWeight);
            if (!(measured.Width > 0) || !(measured.Height > 0))
                return;

            var anchor = ResolveAnchor();
            var originalOffset = Offset;
            var layoutOffset = ResolveDataLabelManualLayoutOffset(ManualLayout, rc, anchor);
            var centerX = anchor.X + originalOffset.X + layoutOffset.X;
            var centerY = anchor.Y + originalOffset.Y + layoutOffset.Y;
            var outerWidth = measured.Width + Padding.Left + Padding.Right;
            var outerHeight = measured.Height + Padding.Top + Padding.Bottom;
            var horizontalOffset = TextHorizontalAlignment switch
            {
                OxyPlot.HorizontalAlignment.Center => outerWidth / 2,
                OxyPlot.HorizontalAlignment.Right => outerWidth,
                _ => 0,
            };
            var verticalOffset = TextVerticalAlignment switch
            {
                OxyPlot.VerticalAlignment.Middle => outerHeight / 2,
                OxyPlot.VerticalAlignment.Bottom => outerHeight,
                _ => 0,
            };
            var left = centerX - horizontalOffset;
            var top = centerY - verticalOffset;
            var bounds = new OxyRect(left, top, outerWidth, outerHeight);
            if ((!Background.IsUndefined() && Background.A > 0) ||
                (!Stroke.IsUndefined() && StrokeThickness > 0))
            {
                rc.DrawRectangle(bounds, Background, Stroke, StrokeThickness, EdgeRenderingMode.Automatic);
            }

            rc.DrawText(
                new ScreenPoint(centerX, centerY),
                Text,
                TextColor,
                Font,
                FontSize,
                FontWeight,
                TextRotation,
                TextHorizontalAlignment,
                TextVerticalAlignment);
        }

        private void RenderRichText(IRenderContext rc, IReadOnlyList<ChartDataLabelRichRun> runs)
        {
            var lines = MeasureRichTextLines(runs, rc, Font, FontSize, FontWeight);
            var textWidth = lines.Max(line => line.Width);
            var textHeight = lines.Sum(line => line.Height);
            if (!(textWidth > 0) || !(textHeight > 0))
                return;

            var anchor = ResolveAnchor();
            var originalOffset = Offset;
            var layoutOffset = ResolveDataLabelManualLayoutOffset(ManualLayout, rc, anchor);
            var outerWidth = textWidth + Padding.Left + Padding.Right;
            var outerHeight = textHeight + Padding.Top + Padding.Bottom;
            var horizontalOffset = TextHorizontalAlignment switch
            {
                OxyPlot.HorizontalAlignment.Center => outerWidth / 2,
                OxyPlot.HorizontalAlignment.Right => outerWidth,
                _ => 0,
            };
            var verticalOffset = TextVerticalAlignment switch
            {
                OxyPlot.VerticalAlignment.Middle => outerHeight / 2,
                OxyPlot.VerticalAlignment.Bottom => outerHeight,
                _ => 0,
            };
            var outerLeft = anchor.X + originalOffset.X + layoutOffset.X - horizontalOffset;
            var outerTop = anchor.Y + originalOffset.Y + layoutOffset.Y - verticalOffset;
            var textLeft = outerLeft + Padding.Left;
            var textTop = outerTop + Padding.Top;
            var bounds = new OxyRect(outerLeft, outerTop, outerWidth, outerHeight);
            if ((!Background.IsUndefined() && Background.A > 0) ||
                (!Stroke.IsUndefined() && StrokeThickness > 0))
            {
                rc.DrawRectangle(
                    bounds,
                    Background,
                    Stroke,
                    StrokeThickness,
                    EdgeRenderingMode.Automatic);
            }

            var angle = TextRotation * Math.PI / 180.0;
            var directionX = Math.Cos(angle);
            var directionY = Math.Sin(angle);
            var lineOffset = 0d;
            foreach (var line in lines)
            {
                var horizontalLineOffset = TextHorizontalAlignment switch
                {
                    OxyPlot.HorizontalAlignment.Center => (textWidth - line.Width) / 2,
                    OxyPlot.HorizontalAlignment.Right => textWidth - line.Width,
                    _ => 0,
                };
                var advance = horizontalLineOffset;
                foreach (var fragment in line.Fragments)
                {
                    var run = fragment.Run;
                    var fontSize = run.FontSize ?? FontSize;
                    var renderedSize = run.Baseline is > 0 or < 0 ? fontSize * 0.67 : fontSize;
                    var baselineOffset = run.Baseline switch
                    {
                        > 0 => -fontSize * 0.25,
                        < 0 => fontSize * 0.14,
                        _ => 0,
                    };
                    var color = run.Color ?? run.ThemeColor?.Resolve(WorkbookTheme ?? FreeX.Core.Model.WorkbookTheme.Office);
                    var oxyColor = color is { } resolvedColor
                    ? OxyColor.FromAColor(
                        (byte)Math.Clamp(Math.Round((run.ColorOpacity ?? 1) * 255), 0, 255),
                        OxyColor.FromRgb(resolvedColor.R, resolvedColor.G, resolvedColor.B))
                        : TextColor;
                    var runPoint = new ScreenPoint(
                        textLeft + directionX * advance - directionY * lineOffset,
                        textTop + directionY * advance + directionX * lineOffset + baselineOffset);
                    var fontFamily = run.FontName ?? Font;
                    var fontWeight = run.Bold == true ? 700 : run.Bold == false ? 400 : FontWeight;
                    if (rc is WpfChartRenderContext wpfContext)
                    {
                        wpfContext.DrawStyledText(
                            runPoint,
                            fragment.Text,
                            oxyColor,
                            fontFamily,
                            renderedSize,
                            fontWeight,
                            TextRotation,
                            OxyPlot.HorizontalAlignment.Left,
                            OxyPlot.VerticalAlignment.Top,
                            null,
                            run.Italic == true);
                    }
                    else
                    {
                        rc.DrawText(
                            runPoint,
                            fragment.Text,
                            oxyColor,
                            fontFamily,
                            renderedSize,
                            fontWeight,
                            TextRotation,
                            OxyPlot.HorizontalAlignment.Left,
                            OxyPlot.VerticalAlignment.Top);
                    }

                    if (run.Underline == true)
                    {
                        var lineY = fragment.Size.Height * 0.9;
                        var start = new ScreenPoint(runPoint.X - directionY * lineY, runPoint.Y + directionX * lineY);
                        var end = new ScreenPoint(
                            start.X + directionX * fragment.Size.Width,
                            start.Y + directionY * fragment.Size.Width);
                        rc.DrawLine([start, end], oxyColor, Math.Max(0.7, renderedSize / 14), EdgeRenderingMode.Automatic);
                    }

                    if (run.Strikethrough == true)
                    {
                        var lineY = fragment.Size.Height * 0.55;
                        var start = new ScreenPoint(runPoint.X - directionY * lineY, runPoint.Y + directionX * lineY);
                        var end = new ScreenPoint(
                            start.X + directionX * fragment.Size.Width,
                            start.Y + directionY * fragment.Size.Width);
                        rc.DrawLine([start, end], oxyColor, Math.Max(0.7, renderedSize / 14), EdgeRenderingMode.Automatic);
                    }

                    advance += fragment.Size.Width;
                }

                lineOffset += line.Height;
            }
        }

        private bool IsWithinClippedAxisRanges()
        {
            if (PlotModel is null)
                return true;

            if (ClipByXAxis && !AxisContains(XAxisKey, TextPosition.X))
                return false;
            if (ClipByYAxis && !AxisContains(YAxisKey, TextPosition.Y))
                return false;
            return true;
        }

        private bool AxisContains(string? axisKey, double value)
        {
            if (!double.IsFinite(value))
                return false;

            var axis = PlotModel!.Axes.FirstOrDefault(candidate =>
                string.Equals(candidate.Key, axisKey, StringComparison.Ordinal));
            if (axis is null)
                return true;

            var minimum = Math.Min(axis.ActualMinimum, axis.ActualMaximum);
            var maximum = Math.Max(axis.ActualMinimum, axis.ActualMaximum);
            return value >= minimum && value <= maximum;
        }

        private ScreenPoint ResolveAnchor() =>
            ScreenAnchor is not null && PlotModel is { } plotModel
                ? ScreenAnchor(plotModel)
                : Transform(TextPosition);
    }

    /// <summary>Applies the chart's manual layouts to <paramref name="model"/> rendered at <paramref name="scale"/> pixels per chart pixel.</summary>
    internal static void ApplyManualLayouts(PlotModel model, ChartModel chart, double scale)
    {
        var width = Math.Max(1, chart.Width);
        var height = Math.Max(1, chart.Height);

        if (chart.PlotAreaLayout is { } plotLayout &&
            string.Equals(plotLayout.LayoutTarget, ChartManualLayoutGeometry.InnerTarget, StringComparison.OrdinalIgnoreCase) &&
            ChartManualLayoutGeometry.TryResolveRect(plotLayout, width, height, new LayoutRect(0, 0, width, height), out var plot) &&
            plot.Width > 1 && plot.Height > 1)
        {
            model.Padding = new OxyThickness(0);
            model.PlotMargins = new OxyThickness(
                plot.Left * scale,
                plot.Top * scale,
                Math.Max(0, (width - plot.Right) * scale),
                Math.Max(0, (height - plot.Bottom) * scale));
        }

        if (model.Legends.OfType<Legend>().FirstOrDefault() is { } legend &&
            ChartManualLayoutGeometry.HasPosition(chart.LegendLayout))
        {
            var placed = PlacedLegend.From(legend, chart.LegendLayout!, width, height, scale);
            var index = model.Legends.IndexOf(legend);
            model.Legends[index] = placed;
        }

        if (ChartManualLayoutGeometry.HasPosition(chart.TitleLayout) && !string.IsNullOrWhiteSpace(model.Title))
        {
            model.Annotations.Add(new ScreenTextAnnotation(
                model.Title!, model.TitleFont, model.TitleFontSize * scale, model.TitleFontWeight, model.TitleColor,
                chart.TitleLayout!, width, height, scale, rotated: false));
            model.Title = null;
        }

        ApplyAxisTitleLayout(model, chart.XAxisTitleLayout, AxisPosition.Bottom, width, height, scale);
        ApplyAxisTitleLayout(model, chart.YAxisTitleLayout, AxisPosition.Left, width, height, scale);
    }

    private static void ApplyAxisTitleLayout(
        PlotModel model,
        ChartManualLayoutModel? layout,
        AxisPosition position,
        double width,
        double height,
        double scale)
    {
        if (!ChartManualLayoutGeometry.HasPosition(layout))
            return;

        var axis = model.Axes.FirstOrDefault(a => a.Position == position && string.IsNullOrEmpty(a.Key) && !string.IsNullOrWhiteSpace(a.Title));
        if (axis is null)
            return;

        model.Annotations.Add(new ScreenTextAnnotation(
            axis.Title!, axis.TitleFont, axis.TitleFontSize * scale, axis.TitleFontWeight, axis.TitleColor,
            layout!, width, height, scale, rotated: position is AxisPosition.Left or AxisPosition.Right));
        axis.Title = null;
    }

    /// <summary>An OxyPlot legend pinned to a manual layout position (OxyPlot only offers corner placement).</summary>
    internal sealed class PlacedLegend : Legend
    {
        private ChartManualLayoutModel _layout = new();
        private double _width;
        private double _height;
        private double _scale = 1;

        public static PlacedLegend From(Legend source, ChartManualLayoutModel layout, double width, double height, double scale) =>
            new()
            {
                _layout = layout,
                _width = width,
                _height = height,
                _scale = scale,
                // Inside placement so the plot area does not reserve a gutter for a legend the user moved.
                LegendPlacement = LegendPlacement.Inside,
                LegendTextColor = source.LegendTextColor,
                LegendFontSize = source.LegendFontSize,
                LegendBackground = source.LegendBackground,
                LegendBorder = source.LegendBorder,
                LegendBorderThickness = source.LegendBorderThickness,
                LegendPosition = LegendPosition.TopLeft,
            };

        public override OxyRect GetLegendRectangle(OxySize legendSize)
        {
            ChartManualLayoutGeometry.TryResolveOrigin(_layout, _width, _height, new LayoutPoint(0, 0), out var origin);
            var x = Math.Clamp(origin.X * _scale, 0, Math.Max(0, (_width * _scale) - legendSize.Width));
            var y = Math.Clamp(origin.Y * _scale, 0, Math.Max(0, (_height * _scale) - legendSize.Height));
            return new OxyRect(x, y, legendSize.Width, legendSize.Height);
        }
    }

    /// <summary>Text drawn at a fixed position of the chart (a dragged title), in render pixels.</summary>
    internal sealed class ScreenTextAnnotation : Annotation
    {
        private readonly string _text;
        private readonly string? _font;
        private readonly double _fontSize;
        private readonly double _fontWeight;
        private readonly OxyColor _color;
        private readonly ChartManualLayoutModel _layout;
        private readonly double _width;
        private readonly double _height;
        private readonly double _scale;
        private readonly bool _rotated;

        public ScreenTextAnnotation(
            string text,
            string? font,
            double fontSize,
            double fontWeight,
            OxyColor color,
            ChartManualLayoutModel layout,
            double width,
            double height,
            double scale,
            bool rotated)
        {
            _text = text;
            _font = font;
            _fontSize = fontSize > 0 ? fontSize : 12 * scale;
            _fontWeight = fontWeight;
            _color = color.IsUndefined() || color.IsAutomatic() ? OxyColors.Black : color;
            _layout = layout;
            _width = width;
            _height = height;
            _scale = scale;
            _rotated = rotated;
            Layer = AnnotationLayer.AboveSeries;
        }

        public override void Render(IRenderContext rc)
        {
            ChartManualLayoutGeometry.TryResolveOrigin(_layout, _width, _height, new LayoutPoint(0, 0), out var origin);
            var size = rc.MeasureText(_text, _font, _fontSize, _fontWeight);
            var x = origin.X * _scale;
            var y = origin.Y * _scale;
            if (_rotated)
            {
                // Rotated -90 degrees the text runs upward from its anchor, so anchor at the bottom of its box.
                rc.DrawText(new ScreenPoint(x, y + size.Width), _text, _color, _font, _fontSize, _fontWeight, -90,
                    OxyPlot.HorizontalAlignment.Left, OxyPlot.VerticalAlignment.Top);
                return;
            }

            rc.DrawText(new ScreenPoint(x, y), _text, _color, _font, _fontSize, _fontWeight, 0,
                OxyPlot.HorizontalAlignment.Left, OxyPlot.VerticalAlignment.Top);
        }
    }
}
