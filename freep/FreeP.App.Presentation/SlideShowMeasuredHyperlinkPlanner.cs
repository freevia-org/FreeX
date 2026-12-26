using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>Maps measured text fragments back to their source run links.</summary>
public static class SlideShowMeasuredHyperlinkPlanner
{
    public readonly record struct LinkBounds(Hyperlink Link, double X, double Y, double Width, double Height,
        ShapeAffineTransform? Transform = null)
    {
        public bool Contains(SlideShowPoint point)
        {
            if (Transform is { } transform &&
                !SlideShowNativeHyperlinkLayoutPlanner.TryInversePoint(transform, point, out point))
                return false;
            return point.X >= X && point.X < X + Width && point.Y >= Y && point.Y < Y + Height;
        }
    }

    public static Hyperlink? HitTest(
        TextBody source, ResolvedTextLayout text, LayoutRect bounds, SlideShowPoint point,
        Func<ResolvedRun, string, bool, TextBaselineFragmentMeasure> measure)
    {
        ArgumentNullException.ThrowIfNull(point);
        return Plan(source, text, bounds, measure).FirstOrDefault(b => b.Contains(point)).Link;
    }

    public static IReadOnlyList<LinkBounds> Plan(
        TextBody source, ResolvedTextLayout text, LayoutRect bounds,
        Func<ResolvedRun, string, bool, TextBaselineFragmentMeasure> measure)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(measure);
        var area = TextLayoutPlanner.GetTextArea(text, bounds);
        if (area.Width <= 0 || area.Height <= 0)
            return Array.Empty<LinkBounds>();

        var result = new List<LinkBounds>();

        var paragraphs = new List<(IReadOnlyList<TextBaselineLinePlan> Lines, double Before, double After, double Scale)>();
        double height = 0;
        foreach (var paragraph in text.Paragraphs)
        {
            double indent = Math.Clamp(paragraph.IndentDip, 0, area.Width);
            var lines = TextLayoutPlanner.PlanBaselineLines(
                paragraph, area.X + indent, 0, Math.Max(0, area.Width - indent), measure, text.Wrap);
            double before = TextLayoutPlanner.ResolveSpaceBeforePoints(paragraph) * 96 / 72;
            double after = TextLayoutPlanner.ResolveSpaceAfterPoints(paragraph) * 96 / 72;
            double naturalHeight = lines.Select(l => l.HeightDip).FirstOrDefault(h => h > 0);
            double scale = TextLayoutPlanner.ResolveParagraphLineSpacingScale(paragraph, naturalHeight)
                * TextLayoutPlanner.GetLineSpacingScale(text);
            paragraphs.Add((lines, before, after, scale));
            height += before + after + lines.Sum(l => l.HeightDip * scale);
        }

        double y = area.Y + (text.Anchor switch
        {
            VerticalAnchor.Middle => Math.Max(0, (area.Height - height) / 2),
            VerticalAnchor.Bottom => Math.Max(0, area.Height - height),
            _ => 0
        });
        for (int p = 0; p < paragraphs.Count && p < source.Paragraphs.Count; p++)
        {
            var (lines, before, after, scale) = paragraphs[p];
            y += before;
            for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
            {
                var line = lines[lineIndex];
                var paragraph = text.Paragraphs[p];
                bool justify = paragraph.Align is TextAlign.Justify or TextAlign.Distributed
                    && lineIndex < lines.Count - 1;
                var fragments = line.Fragments;
                int gapCount = justify
                    ? fragments.Count(f => string.IsNullOrWhiteSpace(f.Text))
                    : 0;
                double available = Math.Max(0, area.Width - paragraph.IndentDip);
                double gapExtra = gapCount > 0 ? Math.Max(0, available - line.WidthDip) / gapCount : 0;
                double shift = 0;
                for (int fragmentIndex = 0; fragmentIndex < fragments.Count; fragmentIndex++)
                {
                    var fragment = fragments[fragmentIndex];
                    double x = fragment.X + shift;
                    bool whitespace = string.IsNullOrWhiteSpace(fragment.Text);
                    if (whitespace)
                        shift += gapExtra;
                    if (fragment.RunIndex >= source.Paragraphs[p].Runs.Count)
                        continue;
                    var link = source.Paragraphs[p].Runs[fragment.RunIndex].Hyperlink;
                    bool internalSpace = whitespace && fragmentIndex > 0 && fragmentIndex + 1 < fragments.Count
                        && fragments[fragmentIndex - 1].RunIndex == fragment.RunIndex
                        && fragments[fragmentIndex + 1].RunIndex == fragment.RunIndex;
                    if (link is null || (whitespace && !internalSpace))
                        continue;
                    double top = y + fragment.Y - line.TopY;
                    double left = Math.Max(area.X, x);
                    double right = Math.Min(area.X + area.Width, x + fragment.WidthDip + (internalSpace ? gapExtra : 0));
                    double bottom = Math.Min(area.Y + area.Height, top + fragment.HeightDip);
                    if (right > left && bottom > Math.Max(area.Y, top))
                        result.Add(new LinkBounds(link, left, Math.Max(area.Y, top),
                            right - left, bottom - Math.Max(area.Y, top)));
                }
                y += line.HeightDip * scale;
            }
            y += after;
        }
        return result;
    }
}
