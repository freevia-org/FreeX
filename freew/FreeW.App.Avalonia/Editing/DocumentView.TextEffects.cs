using Avalonia;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using GradientStop = global::Avalonia.Media.GradientStop;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    /// <summary>
    /// Applies a shared text-effect edit through the undoable character-formatting path.
    /// </summary>
    public void ApplyTextEffectFormatting(Func<RunFormatting, RunFormatting> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        ApplyRunFormatting(edit);
    }

    private RunTextEffectVisualPlan? ResolveTextEffectPlan(RunFormatting formatting) =>
        RunTextEffectVisualPlanner.Build(formatting.TextEffects, _doc.Theme.ColorScheme);

    private void DrawTextWithEffects(DrawingContext context, FormattedText text, RunFormatting formatting, Point origin)
    {
        if (ResolveTextEffectPlan(formatting) is not { } plan)
        {
            context.DrawText(text, origin);
            return;
        }

        var run = new TextEffectGlyphRun(plan, BrushFor(formatting.ColorHex), formatting, null, origin.Y, null);
        run.Glyphs.Add((text, origin));
        PaintTextEffectRun(context, run);
    }

    private void AddPdfTextEffects(List<PdfDrawOp> ops, PdfText text, RunFormatting formatting,
        double widthPt, double heightPt)
    {
        var plan = ResolveTextEffectPlan(formatting);
        if (plan is null)
        {
            ops.Add(text);
            return;
        }

        static PdfColor Color(TextEffectArgb color) => new(color.R, color.G, color.B);
        static double Opacity(TextEffectArgb color) => color.A / 255.0;
        var bottom = text.Y + text.FontSize - heightPt;
        var width = Math.Max(1, widthPt);
        var height = Math.Max(1, heightPt);
        (PdfLinearGradient? Linear, PdfRadialGradient? Radial) Gradient(TextEffectFillPlan fill)
        {
            var stops = fill.Stops.Select(stop => new PdfGradientStop(stop.Offset, Color(stop.Color))).ToArray();
            var cx = text.X + width / 2;
            var cy = bottom + height / 2;
            if (fill.IsRadial)
                return (null, new PdfRadialGradient(cx, cy, width / 2, height / 2, stops));
            var radians = fill.AngleDegrees * Math.PI / 180;
            var dx = Math.Cos(radians) * width / 2;
            var dy = -Math.Sin(radians) * height / 2;
            return (new PdfLinearGradient(cx - dx, cy - dy, cx + dx, cy + dy, stops), null);
        }
        var fill = plan.Fill;
        var painted = text with { FillText = fill?.IsNone != true };
        if (fill?.Solid is { } solid)
            painted = painted with { Color = Color(solid) };
        else if (fill is { Stops.Count: >= 2 })
        {
            var gradient = Gradient(fill);
            painted = painted with
            {
                Color = Color(fill.Stops[0].Color),
                FillGradient = gradient.Linear,
                FillRadialGradient = gradient.Radial
            };
        }

        var silhouette = text with { FillText = true, StrokeColor = null, FillGradient = null, FillRadialGradient = null };
        if (plan.Shadow is { } shadow)
            ops.Add(new PdfEffectGroup(PdfEffectKind.Shadow, text.X, bottom, width, height,
                new PdfEffectParameters(Color(shadow.Color), Opacity(shadow.Color), shadow.BlurDip / PxPerPoint,
                    shadow.OffsetXDip / PxPerPoint, -shadow.OffsetYDip / PxPerPoint,
                    ShadowTransform: new PdfShadowTransform(shadow.ScaleX, shadow.ScaleY, shadow.SkewXDegrees,
                        shadow.SkewYDegrees, shadow.AnchorX, shadow.AnchorY)), [silhouette]));
        if (plan.Glow is { } glow)
            ops.Add(new PdfEffectGroup(PdfEffectKind.Glow, text.X, bottom, width, height,
                new PdfEffectParameters(Color(glow.Color), Opacity(glow.Color), glow.RadiusDip / PxPerPoint),
                [silhouette]));
        if (plan.Reflection is { } reflection)
            ops.Add(new PdfEffectGroup(PdfEffectKind.Reflection, text.X, bottom, width, height,
                new PdfEffectParameters(null, reflection.StartOpacity, reflection.BlurDip / PxPerPoint,
                    ReflectionGap: reflection.DistanceDip / PxPerPoint,
                    ReflectionEndOpacity: reflection.EndOpacity,
                    ReflectionStartPosition: reflection.StartOffset,
                    ReflectionEndPosition: reflection.EndOffset,
                    ReflectionFadeDirectionDegrees: reflection.FadeDirectionDegrees,
                    ReflectionPlacement: new PdfReflectionPlacement(new PdfShadowTransform(reflection.ScaleX, reflection.ScaleY,
                        reflection.SkewXDegrees, reflection.SkewYDegrees, reflection.AnchorX, reflection.AnchorY),
                        reflection.OffsetXDip / PxPerPoint, -reflection.OffsetYDip / PxPerPoint)), [painted]));
        if (plan.Outline is { Fill.IsNone: false } outline)
        {
            var outlineColor = outline.Fill.Solid ?? outline.Fill.Stops.FirstOrDefault()?.Color;
            if (outlineColor is { } color)
            {
                var strokeWidth = Math.Max(0.25, outline.WidthDip) / PxPerPoint;
                painted = painted with
                {
                    StrokeColor = Color(color), StrokeWidth = strokeWidth,
                    StrokeDash = outline.DashPattern.Count > 0
                        ? new PdfDashPattern(outline.DashPattern.Select(segment => segment * strokeWidth).ToArray()) : null,
                    StrokeCap = outline.RoundCap ? PdfStrokeCap.Round : outline.SquareCap ? PdfStrokeCap.Square : PdfStrokeCap.Flat,
                    StrokeJoin = outline.Join switch
                    {
                        TextOutlineJoin.Miter => PdfStrokeJoin.Miter,
                        TextOutlineJoin.Bevel => PdfStrokeJoin.Bevel,
                        _ => PdfStrokeJoin.Round
                    }
                };
            }
            if (outline.Fill.Stops.Count >= 2)
            {
                var gradient = Gradient(outline.Fill);
                painted = painted with { StrokeGradient = gradient.Linear, StrokeRadialGradient = gradient.Radial };
            }
        }
        if (fill?.Solid is { A: < 255 } translucent)
            ops.Add(new PdfOpacityGroup(Opacity(translucent), [painted]));
        else
            ops.Add(painted);
    }

    private sealed class TextEffectGlyphRun(RunTextEffectVisualPlan plan, IBrush fallback,
        RunFormatting formatting, Run? source, double y, (double Top, double Bottom)? clip,
        CellTextDirection direction = CellTextDirection.Horizontal, Point? rotationCenter = null, Rect? cellClip = null)
    {
        public RunTextEffectVisualPlan Plan { get; } = plan;
        public IBrush Fallback { get; } = fallback;
        public RunFormatting Formatting { get; } = formatting;
        public Run? Source { get; } = source;
        public double Y { get; } = y;
        public (double Top, double Bottom)? Clip { get; } = clip;
        public CellTextDirection Direction { get; } = direction;
        public Point? RotationCenter { get; } = rotationCenter;
        public Rect? CellClip { get; } = cellClip;
        public double Right { get; set; }
        public List<(FormattedText Text, Point Origin)> Glyphs { get; } = [];
    }

    private static void PaintTextEffectRun(DrawingContext context, TextEffectGlyphRun run)
    {
        var geometry = new GeometryGroup { FillRule = FillRule.NonZero };
        foreach (var (text, origin) in run.Glyphs)
            if (text.BuildGeometry(origin) is { } glyph)
                geometry.Children.Add(glyph);
        if (geometry.Children.Count == 0)
            return;

        using var clip = run.CellClip is { } bounds ? context.PushClip(bounds) : (IDisposable?)null;
        using var transform = PushCellTextTransform(context, run.Direction, run.RotationCenter);
        PaintTextEffectGeometry(context, run, geometry);
    }

    private void DrawBidiWithEffects(DrawingContext context, BidiLine line, Point origin)
    {
        if (line.ScaleSlices is { } slices)
        {
            // Draw the shaped glyph runs directly. Clipping a replayed layout at advance
            // boundaries cuts off italic overhangs and other ink outside the advance box.
            var shaped = line.Tracking ?? BuildTrackedShapeLine(line.Layout.TextLines[0], 0, [],
                applyCharacterSpacing: false);
            foreach (var run in shaped.Runs)
            {
                var scale = line.Formats.TryGetValue(run.Brush, out var format)
                    ? BodyCharacterScale(format) : 1;
                var slice = slices.Where(s => s.Scale == scale)
                    .OrderBy(s => Math.Max(s.NaturalLeft - run.X, run.X - s.NaturalRight))
                    .First();
                var x = slice.Left + (run.X - slice.NaturalLeft) * scale;
                using var glyph = new GlyphRun(run.Typeface, run.Size, run.Text, run.Glyphs, biDiLevel: run.BidiLevel);
                using var transform = context.PushTransform(Matrix.CreateScale(scale, 1)
                    * Matrix.CreateTranslation(origin.X + x, origin.Y + run.Y));
                context.DrawGlyphRun(run.Brush, glyph);
            }
            return;
        }
        if (line.HorizontalScale != 1)
        {
            using var transform = context.PushTransform(Matrix.CreateTranslation(-origin.X, 0)
                * Matrix.CreateScale(line.HorizontalScale, 1) * Matrix.CreateTranslation(origin.X, 0));
            DrawBidiWithEffects(context, line with { HorizontalScale = 1 }, origin);
            return;
        }
        if (line.Tracking is { } tracking)
        {
            foreach (var run in tracking.Runs)
            {
                using var glyph = new GlyphRun(run.Typeface, run.Size, run.Text, run.Glyphs, biDiLevel: run.BidiLevel);
                using var transform = context.PushTransform(Matrix.CreateTranslation(origin.X + run.X, origin.Y + run.Y));
                if (line.Formats.TryGetValue(run.Brush, out var formatting)
                    && ResolveTextEffectPlan(formatting) is { } plan && glyph.BuildGeometry() is { } shape)
                {
                    var geometry = new GeometryGroup { FillRule = FillRule.NonZero };
                    geometry.Children.Add(shape);
                    PaintTextEffectGeometry(context, new TextEffectGlyphRun(plan, run.Brush, formatting, null, 0, null), geometry);
                }
                else
                    context.DrawGlyphRun(run.Brush, glyph);
            }
            return;
        }

        if (!line.Formats.Values.Any(f => f.TextEffects is not null))
        {
            line.Layout.Draw(context, origin);
            return;
        }

        // Record the shaped runs, keeping their visual positions and original glyphs.
        var recording = new global::Avalonia.Media.DrawingGroup();
        using (var recorder = recording.Open())
            line.Layout.Draw(recorder, origin);
        static bool CanReplay(global::Avalonia.Media.Drawing drawing) => drawing switch
        {
            GlyphRunDrawing { GlyphRun: not null } => true,
            global::Avalonia.Media.DrawingGroup group when group.OpacityMask is null && group.Effect is null =>
                group.Children.All(CanReplay),
            _ => false
        };
        if (!CanReplay(recording))
        {
            line.Layout.Draw(context, origin);
            return;
        }

        void Replay(global::Avalonia.Media.DrawingGroup group)
        {
            using var transform = group.Transform is { } t ? (IDisposable)context.PushTransform(t.Value) : null;
            using var clip = group.ClipGeometry is { } c ? (IDisposable)context.PushGeometryClip(c) : null;
            using var opacity = group.Opacity != 1 ? (IDisposable)context.PushOpacity(group.Opacity) : null;
            for (var i = 0; i < group.Children.Count;)
            {
                if (group.Children[i] is global::Avalonia.Media.DrawingGroup nested)
                {
                    Replay(nested);
                    i++;
                    continue;
                }
                var glyph = (GlyphRunDrawing)group.Children[i];
                if (glyph.Foreground is not { } brush || !line.Formats.TryGetValue(brush, out var formatting)
                    || ResolveTextEffectPlan(formatting) is not { } plan)
                {
                    context.DrawGlyphRun(glyph.Foreground, glyph.GlyphRun!);
                    i++;
                    continue;
                }

                var geometry = new GeometryGroup { FillRule = FillRule.NonZero };
                do
                {
                    glyph = (GlyphRunDrawing)group.Children[i++];
                    if (glyph.GlyphRun!.BuildGeometry() is { } shape)
                        geometry.Children.Add(shape);
                }
                while (i < group.Children.Count && group.Children[i] is GlyphRunDrawing next
                    && ReferenceEquals(next.Foreground, brush));
                if (geometry.Children.Count > 0)
                    PaintTextEffectGeometry(context, new TextEffectGlyphRun(plan, brush, formatting, null, origin.Y, null), geometry);
            }
        }
        Replay(recording);
    }

    private static void PaintTextEffectGeometry(DrawingContext context, TextEffectGlyphRun run, GeometryGroup geometry)
    {

        var bounds = geometry.Bounds;
        var plan = run.Plan;
        var fill = plan.Fill is { } fillPlan ? EffectBrush(fillPlan) : run.Fallback;
        using var clip = run.Clip is { } c
            ? (IDisposable)context.PushClip(new Rect(bounds.Left - 200, run.Y + c.Top,
                bounds.Width + 400, Math.Max(0, c.Bottom - c.Top))) : null;

        // Concentric translucent strokes approximate the Gaussian layers without rasterizing glyphs.
        void Halo(IBrush brush, double radius)
        {
            if (radius <= 0.5)
            {
                context.DrawGeometry(brush, null, geometry);
                return;
            }
            for (var layer = 5; layer >= 1; layer--)
            {
                using var opacity = context.PushOpacity(0.13 + (5 - layer) * 0.035);
                context.DrawGeometry(brush, new Pen(brush, radius * 2 * layer / 5,
                    lineJoin: PenLineJoin.Round), geometry);
            }
            context.DrawGeometry(brush, null, geometry);
        }

        if (plan.Shadow is { } shadow)
        {
            var m = shadow.Transform(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            var transform = new Matrix(m.A, m.B, m.C, m.D, m.E, m.F);
            using (context.PushTransform(transform))
                Halo(new SolidColorBrush(EffectColor(shadow.Color)), shadow.BlurDip);
        }
        if (plan.Glow is { } glow)
            Halo(new SolidColorBrush(EffectColor(glow.Color)), glow.RadiusDip);
        if (plan.Reflection is { } reflection && !((plan.Fill?.IsNone) ?? false))
        {
            var m = reflection.Transform(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            var b = TextEffectAffine.Bounds(m, bounds.X, bounds.Y, bounds.Width, bounds.Height);
            var reflectedBounds = new Rect(b.X, b.Y, Math.Max(0.01, b.Width), Math.Max(0.01, b.Height));
            var angle = reflection.FadeDirectionDegrees * Math.PI / 180;
            var dx = Math.Cos(angle);
            var dy = Math.Sin(angle);
            var extent = Math.Max(0.5, (Math.Abs(dx) * reflectedBounds.Width + Math.Abs(dy) * reflectedBounds.Height) / 2);
            RelativePoint Relative(double x, double y) => new(
                (x - reflectedBounds.X) / reflectedBounds.Width, (y - reflectedBounds.Y) / reflectedBounds.Height, RelativeUnit.Relative);
            var mask = new LinearGradientBrush
            {
                StartPoint = Relative(reflectedBounds.Center.X - dx * extent, reflectedBounds.Center.Y - dy * extent),
                EndPoint = Relative(reflectedBounds.Center.X + dx * extent, reflectedBounds.Center.Y + dy * extent)
            };
            static byte Alpha(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
            mask.GradientStops.Add(new GradientStop(global::Avalonia.Media.Color.FromArgb(Alpha(reflection.StartOpacity), 0, 0, 0), 0));
            mask.GradientStops.Add(new GradientStop(global::Avalonia.Media.Color.FromArgb(Alpha(reflection.StartOpacity), 0, 0, 0), Math.Clamp(reflection.StartOffset, 0, 1)));
            mask.GradientStops.Add(new GradientStop(global::Avalonia.Media.Color.FromArgb(Alpha(reflection.EndOpacity), 0, 0, 0), Math.Clamp(reflection.EndOffset, 0, 1)));
            mask.GradientStops.Add(new GradientStop(global::Avalonia.Media.Color.FromArgb(0, 0, 0, 0), 1));
            var blurBounds = new Rect(reflectedBounds.X - reflection.BlurDip * 2, reflectedBounds.Y - reflection.BlurDip * 2,
                reflectedBounds.Width + reflection.BlurDip * 4, reflectedBounds.Height + reflection.BlurDip * 4);
            using (reflection.BlurDip > 0.5 ? (IDisposable)context.PushEffect(new BlurEffect { Radius = reflection.BlurDip }, blurBounds) : null)
            using (context.PushOpacityMask(mask, reflectedBounds))
            using (context.PushTransform(new Matrix(m.A, m.B, m.C, m.D, m.E, m.F)))
                context.DrawGeometry(fill, null, geometry);
        }
        context.DrawGeometry(fill, null, geometry);
        if (plan.Outline is { Fill.IsNone: false } outline)
        {
            var pen = new Pen(EffectBrush(outline.Fill), Math.Max(0.25, outline.WidthDip),
                outline.DashPattern.Count > 0 ? new DashStyle(outline.DashPattern, 0) : null,
                outline.RoundCap ? PenLineCap.Round : outline.SquareCap ? PenLineCap.Square : PenLineCap.Flat,
                outline.Join switch
                {
                    TextOutlineJoin.Miter => PenLineJoin.Miter,
                    TextOutlineJoin.Bevel => PenLineJoin.Bevel,
                    _ => PenLineJoin.Round
                });
            context.DrawGeometry(null, pen, geometry);
        }
    }

    private static global::Avalonia.Media.Color EffectColor(TextEffectArgb color) =>
        global::Avalonia.Media.Color.FromArgb(color.A, color.R, color.G, color.B);

    private static IBrush EffectBrush(TextEffectFillPlan fill)
    {
        if (fill.IsNone)
            return Brushes.Transparent;
        if (fill.Solid is { } solid || fill.Stops.Count < 2)
            return new SolidColorBrush(EffectColor(fill.Solid ?? fill.Stops.FirstOrDefault()?.Color ?? new TextEffectArgb(255, 0, 0, 0)));
        GradientBrush brush;
        if (fill.IsRadial)
            brush = new RadialGradientBrush();
        else
        {
            var radians = fill.AngleDegrees * Math.PI / 180;
            var dx = Math.Cos(radians) / 2;
            var dy = Math.Sin(radians) / 2;
            brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5 - dx, 0.5 - dy, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5 + dx, 0.5 + dy, RelativeUnit.Relative)
            };
        }
        foreach (var stop in fill.Stops)
            brush.GradientStops.Add(new GradientStop(EffectColor(stop.Color), stop.Offset));
        return brush;
    }
}
