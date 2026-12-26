using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record TrackedShapeRun(
        GlyphTypeface Typeface, double Size, ReadOnlyMemory<char> Text, GlyphInfo[] Glyphs,
        int BidiLevel, IBrush Brush, double X, double Y);

    private sealed record TrackedShapeCluster(
        int Start, int End, double NaturalLeft, double NaturalWidth, double Left, double Width);

    private sealed record TrackedShapeLine(
        IReadOnlyList<TrackedShapeRun> Runs, IReadOnlyList<TrackedShapeCluster> Clusters, double Width)
    {
        public Rect MapBounds(Rect bounds, int sourceOffset)
        {
            var cluster = Clusters.FirstOrDefault(c => sourceOffset >= c.Start && sourceOffset < c.End);
            if (cluster is null || cluster.NaturalWidth <= 0)
                return bounds;
            double Map(double x) => cluster.Left + (x - cluster.NaturalLeft) * cluster.Width / cluster.NaturalWidth;
            var left = Map(bounds.Left);
            var right = Map(bounds.Right);
            return new Rect(left, bounds.Y, Math.Max(0, right - left), bounds.Height);
        }

        public void Draw(DrawingContext context, Point origin)
        {
            foreach (var run in Runs)
            {
                using var glyphRun = new GlyphRun(run.Typeface, run.Size, run.Text, run.Glyphs,
                    biDiLevel: run.BidiLevel);
                using var transform = context.PushTransform(Matrix.CreateTranslation(origin.X + run.X, origin.Y + run.Y));
                context.DrawGlyphRun(run.Brush, glyphRun);
            }
        }
    }

    private static TrackedShapeLine BuildTrackedShapeLine(
        TextLine line, int sourceStart, IReadOnlyList<(int Start, int Length, RunFormatting Formatting)> formats,
        double justifyWidth = 0, int justificationEnd = int.MaxValue, bool applyCharacterSpacing = true)
    {
        RunFormatting FormatAt(int offset)
        {
            foreach (var f in formats)
                if (offset >= f.Start && offset < f.Start + f.Length)
                    return f.Formatting;
            return RunFormatting.Default;
        }

        var runs = new List<TrackedShapeRun>();
        var clusters = new List<TrackedShapeCluster>();
        var naturalX = 0d;
        var x = 0d;
        var spaces = 0;
        if (justifyWidth > 0)
            foreach (var run in line.TextRuns.OfType<ShapedTextRun>())
            {
                if (!MemoryMarshal.TryGetString(run.Text, out _, out var offset, out _)) continue;
                for (var i = 0; i < run.Length && sourceStart + offset + i < justificationEnd; i++)
                    if (run.Text.Span[i] == ' ') spaces++;
            }

        // Justification is applied after measuring the same shaped line, so it does not break joining.
        var extra = 0d;
        if (spaces > 0)
        {
            var measured = BuildTrackedShapeLine(line, sourceStart, formats, applyCharacterSpacing: applyCharacterSpacing);
            var trailing = measured.Clusters.Where(c => c.Start >= justificationEnd).Sum(c => c.Width);
            extra = Math.Max(0, justifyWidth - (measured.Width - trailing)) / spaces;
        }
        foreach (var shaped in line.TextRuns.OfType<ShapedTextRun>())
        {
            if (!MemoryMarshal.TryGetString(shaped.Text, out _, out var memoryStart, out _))
                throw new InvalidOperationException("Shape text must be backed by a string.");
            var start = sourceStart + memoryStart;
            var buffer = shaped.ShapedBuffer;
            var infos = new GlyphInfo[buffer.Length];
            var boundaries = Enumerable.Range(0, buffer.Length).Select(i => buffer[i].GlyphCluster)
                .Append(shaped.Length).Distinct().Order().ToArray();
            var ends = boundaries.Zip(boundaries.Skip(1)).ToDictionary(p => p.First, p => p.Second);
            var runX = x;
            for (var i = 0; i < buffer.Length;)
            {
                var cluster = buffer[i].GlyphCluster;
                var end = i + 1;
                while (end < buffer.Length && buffer[end].GlyphCluster == cluster) end++;
                var naturalLeft = naturalX;
                var left = x;
                for (var j = i; j < end; j++)
                {
                    var g = buffer[j];
                    var spacing = applyCharacterSpacing ? RunCharacterSpacingPlanner.ResolveAdvanceDip(FormatAt(start + cluster)) : 0;
                    var space = start + cluster < justificationEnd && cluster < shaped.Length
                        && shaped.Text.Span[cluster] == ' ' && j == end - 1 ? extra : 0;
                    var advance = Math.Max(0, g.GlyphAdvance + spacing + space);
                    infos[j] = new GlyphInfo(g.GlyphIndex, g.GlyphCluster, advance, g.GlyphOffset);
                    naturalX += g.GlyphAdvance;
                    x += advance;
                }
                clusters.Add(new(start + cluster, start + ends.GetValueOrDefault(cluster, shaped.Length),
                    naturalLeft, naturalX - naturalLeft, left, x - left));
                i = end;
            }
            if (shaped.Properties.ForegroundBrush is { } brush)
                runs.Add(new(buffer.GlyphTypeface, buffer.FontRenderingEmSize, shaped.Text, infos, buffer.BidiLevel,
                    brush, runX, line.Baseline - shaped.Baseline));
        }
        return new(runs, clusters, x);
    }

    private static (TextLayout Layout, TrackedShapeLine Line) FitTrackedShapeLine(
        Func<double, TextLayout> create, double width, int sourceStart,
        IReadOnlyList<(int Start, int Length, RunFormatting Formatting)> formats, int remainingLength, bool justify)
    {
        var negative = formats.Where(f => f.Start + f.Length > sourceStart)
            .Select(f => Math.Max(0, -RunCharacterSpacingPlanner.ResolveAdvanceDip(f.Formatting)))
            .DefaultIfEmpty().Max();
        var low = 1d;
        var high = Math.Max(width, width + negative * remainingLength);
        TextLayout? best = null;
        TrackedShapeLine? bestLine = null;
        var bestLength = -1;
        var bestFits = false;
        for (var attempt = 0; attempt < 15; attempt++)
        {
            var constraint = attempt == 0 ? high : (low + high) / 2;
            var layout = create(constraint);
            var line = layout.TextLines[0];
            var tracked = BuildTrackedShapeLine(line, sourceStart, formats);
            var fits = tracked.Width <= width + 0.01;
            if (best is null || fits && (!bestFits || line.Length >= bestLength)
                || !fits && !bestFits && line.Length < bestLength)
            {
                best?.Dispose();
                best = layout;
                bestLine = tracked;
                bestLength = line.Length;
                bestFits = fits;
            }
            else
                layout.Dispose();
            if (attempt == 0 && fits) break;
            if (fits) low = constraint;
            else high = constraint;
            if (high - low < 0.01) break;
        }
        var selected = best!;
        var result = bestLine!;
        if (justify && selected.TextLines[0].Length < remainingLength)
            result = BuildTrackedShapeLine(selected.TextLines[0], sourceStart, formats, width);
        return (selected, result);
    }
}
