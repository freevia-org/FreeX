using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    /// <summary>Creates another copy of a shape's geometry with the given paint, sized w x h.</summary>
    private delegate Control ShapeGeometryCopyFactory(IBrush fill, IBrush? stroke, double strokeThickness, double w, double h);

    // Draws a shape's effects the way the WPF grid does: bitmap effects (shadow, glow, soft edges)
    // on the body, and reflection / 3-D rotation / bevel as extra geometry around it, all sized from
    // ShapeEffectGeometryPlanner. Authored spPr effects and the referenced theme effect style both
    // apply, as in Excel.
    private static Control ComposeDrawingShapeEffects(
        Control body,
        ShapeGeometryCopyFactory createCopy,
        DrawingObjectEffect? effect,
        CellColor? fillColor,
        CellColor? outlineColor,
        bool isLineLike,
        double w,
        double h,
        bool blackAndWhite = false)
    {
        if (effect is null)
            return body;

        ApplyDrawingObjectEffect(body, effect, blackAndWhite);

        var (reflection, bevel, threeD) = ShapeEffectGeometryPlanner.ResolveGeometryEffects(effect.Preset, effect.ThemeEffect);
        if (!reflection && !bevel && !threeD)
            return body;

        var canvas = new Canvas
        {
            Width = w,
            Height = h,
            ClipToBounds = false,
            IsHitTestVisible = false,
        };
        var black = new CellColor(0, 0, 0);
        var fill = blackAndWhite ? black : fillColor ?? DrawingShapeModel.DefaultFillColor;
        var outline = blackAndWhite ? black : outlineColor ?? DrawingShapeModel.DefaultOutlineColor;

        if (threeD)
            AddThreeDRotationVisuals(canvas, createCopy, fill, outline, isLineLike, w, h);

        if (reflection)
        {
            var plan = effect.Preset == DrawingShapeEffectPreset.Reflection
                ? ShapeEffectGeometryPlanner.PlanAuthoredReflection(0, h)
                : ShapeEffectGeometryPlanner.PlanThemeReflection(0, h, effect.ThemeEffect);
            if (plan is { } reflectionPlan)
                AddReflectionVisual(canvas, createCopy, blackAndWhite ? null : fillColor, outline, isLineLike, reflectionPlan, w, h);
        }

        canvas.Children.Add(body);

        if (bevel && !isLineLike)
            AddBevelVisuals(canvas, createCopy, w, h);

        return canvas;
    }

    private static void AddReflectionVisual(
        Canvas canvas,
        ShapeGeometryCopyFactory createCopy,
        CellColor? fillColor,
        CellColor outline,
        bool isLineLike,
        ShapeReflectionGeometry plan,
        double w,
        double h)
    {
        if (plan.VisibleHeight <= 0 || plan.StartOpacity <= 0 || h <= 0)
            return;

        var fill = isLineLike || fillColor is not { } fc ? (IBrush)Brushes.Transparent : Brush(fc);
        var copy = createCopy(fill, Brush(outline), 1, w, h);
        copy.VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top;
        // Local (unflipped) coordinates: the mirror line is the copy's bottom edge, so the fade runs
        // upward from y = h. The render transform then flips the copy (mask included).
        copy.OpacityMask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.5, 1 - Math.Max(plan.FadeEndFraction, 0.001), RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(ToAlpha(plan.StartOpacity), 0, 0, 0), 0),
                new GradientStop(Color.FromArgb(ToAlpha(plan.EndOpacity), 0, 0, 0), 1),
            },
        };
        copy.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        copy.RenderTransform = new ScaleTransform(1, -1);

        var clip = new Border
        {
            Width = w + 4,
            Height = plan.VisibleHeight,
            ClipToBounds = true,
            IsHitTestVisible = false,
            Padding = new Thickness(2, 0, 2, 0),
            Child = copy,
        };
        Canvas.SetLeft(clip, -2);
        Canvas.SetTop(clip, plan.MirrorTop);
        canvas.Children.Add(clip);
    }

    private static void AddBevelVisuals(Canvas canvas, ShapeGeometryCopyFactory createCopy, double w, double h)
    {
        var bevel = ShapeEffectGeometryPlanner.PlanBevel(w, h);
        var innerW = Math.Max(1, w - bevel.Thickness);
        var innerH = Math.Max(1, h - bevel.Thickness);
        AddPositioned(
            canvas,
            createCopy(Brushes.Transparent, new SolidColorBrush(Color.FromArgb(bevel.HighlightAlpha, 255, 255, 255)), bevel.Thickness, innerW, innerH),
            bevel.Inset - bevel.HighlightOffset,
            bevel.Inset - bevel.HighlightOffset);
        AddPositioned(
            canvas,
            createCopy(Brushes.Transparent, new SolidColorBrush(Color.FromArgb(bevel.ShadowAlpha, 0, 0, 0)), bevel.Thickness, innerW, innerH),
            bevel.Inset + bevel.HighlightOffset,
            bevel.Inset + bevel.HighlightOffset);
    }

    private static void AddThreeDRotationVisuals(
        Canvas canvas,
        ShapeGeometryCopyFactory createCopy,
        CellColor fill,
        CellColor outline,
        bool isLineLike,
        double w,
        double h)
    {
        var plan = ShapeEffectGeometryPlanner.PlanThreeD(w, h);
        var faceBrush = new SolidColorBrush(Color.FromArgb(plan.FaceAlpha, fill.R, fill.G, fill.B));
        var edgeBrush = new SolidColorBrush(Color.FromArgb(plan.EdgeAlpha, outline.R, outline.G, outline.B));
        var dx = plan.OffsetX;
        var dy = plan.OffsetY;

        if (!isLineLike)
        {
            AddFace(canvas, faceBrush, edgeBrush, plan.EdgeThickness, new Point(0, 0), new Point(w, 0), new Point(w + dx, dy), new Point(dx, dy));
            AddFace(canvas, faceBrush, edgeBrush, plan.EdgeThickness, new Point(w, 0), new Point(w, h), new Point(w + dx, h + dy), new Point(w + dx, dy));
        }

        AddPositioned(canvas, createCopy(isLineLike ? Brushes.Transparent : faceBrush, edgeBrush, plan.EdgeThickness, w, h), dx, dy);
        AddEdge(canvas, edgeBrush, plan.EdgeThickness, new Point(0, 0), new Point(dx, dy));
        AddEdge(canvas, edgeBrush, plan.EdgeThickness, new Point(w, h), new Point(w + dx, h + dy));
    }

    private static void AddFace(Canvas canvas, IBrush fill, IBrush stroke, double thickness, params Point[] points)
    {
        canvas.Children.Add(new Polygon
        {
            Points = [.. points],
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = thickness,
            IsHitTestVisible = false,
        });
    }

    private static void AddEdge(Canvas canvas, IBrush stroke, double thickness, Point start, Point end)
    {
        canvas.Children.Add(new Line
        {
            StartPoint = start,
            EndPoint = end,
            Stroke = stroke,
            StrokeThickness = thickness,
            IsHitTestVisible = false,
        });
    }

    private static void AddPositioned(Canvas canvas, Control control, double left, double top)
    {
        Canvas.SetLeft(control, left);
        Canvas.SetTop(control, top);
        canvas.Children.Add(control);
    }

    private static byte ToAlpha(double opacity) =>
        (byte)Math.Clamp(Math.Round(opacity * 255), 0, 255);

    // Bitmap effects Avalonia can draw natively. The authored preset wins the single Effect slot;
    // otherwise the referenced theme style's shadow, glow or soft edge is used.
    private static void ApplyDrawingObjectEffect(Control visual, DrawingObjectEffect? effect, bool blackAndWhite)
    {
        if (effect is null)
            return;

        if (effect.HasSoftEdges)
        {
            visual.Effect = new BlurEffect { Radius = effect.BlurRadius };
            return;
        }

        if (effect.HasShadow || effect.HasGlow)
        {
            var color = blackAndWhite ? new CellColor(0, 0, 0) : effect.Color ?? new CellColor(0, 0, 0);
            visual.Effect = new DropShadowEffect
            {
                Color = Color.FromRgb(color.R, color.G, color.B),
                BlurRadius = effect.BlurRadius,
                OffsetX = effect.OffsetX,
                OffsetY = effect.OffsetY,
                Opacity = effect.Opacity,
            };
            return;
        }

        if (effect.ThemeEffect is not { } theme)
            return;

        if (theme.HasShadow)
        {
            visual.Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 4,
                OffsetX = theme.ShadowOffsetX,
                OffsetY = theme.ShadowOffsetY,
                Opacity = theme.ShadowOpacity,
            };
        }
        else if (theme.HasGlow)
        {
            var glow = blackAndWhite ? new CellColor(0, 0, 0) : theme.GlowColor ?? new CellColor(91, 155, 213);
            visual.Effect = new DropShadowEffect
            {
                Color = Color.FromRgb(glow.R, glow.G, glow.B),
                BlurRadius = theme.GlowRadius,
                Opacity = theme.GlowOpacity,
            };
        }
        else if (theme.HasSoftEdge)
        {
            visual.Effect = new BlurEffect { Radius = theme.SoftEdgeRadius };
        }
    }
}
