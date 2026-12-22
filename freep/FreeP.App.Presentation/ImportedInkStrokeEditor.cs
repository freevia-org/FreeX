using System.Xml;
using System.Xml.Linq;
using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>Edits only independently addressable traces; the original InkML remains authoritative.</summary>
public static class ImportedInkStrokeEditor
{
    private static readonly XNamespace InkMl = "http://www.w3.org/2003/InkML";

    public static (SlideShape Shape, SlideShowInkRenderStrokePlan Stroke)? HitTestSlide(
        Slide slide, Presentation presentation, double x, double y, double toleranceDip)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(toleranceDip) || toleranceDip < 0)
            return null;

        for (var i = slide.Shapes.Count - 1; i >= 0; i--)
        {
            var shape = slide.Shapes[i];
            if (ShapeHitTester.IsHiddenForHitTest(shape))
                continue;

            if (shape.Kind == SlideShapeKind.Ink)
            {
                var strokes = SlideShowInkRenderPlanner.Build(shape, presentation);
                var stroke = FindStroke(strokes, x, y, toleranceDip);
                if (stroke is not null)
                    return IsEditableShape(shape) && TryReadEditableDocument(shape, out _, out _, out _)
                        ? (shape, stroke) : null;
                // A rendered ink shape does not paint its entire content-part frame.
                if (strokes.Count > 0)
                    continue;
            }

            // Other shapes and ink rendered through a fallback occlude lower strokes.
            if (DrawingBoundsHitTester.Contains(
                ShapeHitTester.GetShapeBoundsDip(shape, slide, presentation).ToLayoutRect(),
                new LayoutPoint(x, y), shape.RotationDeg))
                return null;
        }
        return null;
    }

    public static SlideShowInkRenderStrokePlan? HitTest(
        SlideShape shape, Presentation presentation, double x, double y, double toleranceDip)
    {
        if (!IsEditableShape(shape) || !double.IsFinite(x) || !double.IsFinite(y)
            || !double.IsFinite(toleranceDip) || toleranceDip < 0
            || !TryReadEditableDocument(shape, out _, out _, out _))
            return null;

        return FindStroke(SlideShowInkRenderPlanner.Build(shape, presentation), x, y, toleranceDip);
    }

    private static SlideShowInkRenderStrokePlan? FindStroke(
        IReadOnlyList<SlideShowInkRenderStrokePlan> strokes, double x, double y, double toleranceDip)
    {
        for (var i = strokes.Count - 1; i >= 0; i--)
        {
            var stroke = strokes[i];
            if (stroke.Alpha == 0)
                continue;
            var distance = DistanceToPath(stroke.Points, x, y);
            if (distance <= toleranceDip + stroke.ThicknessDip / 2)
                return stroke;
        }
        return null;
    }

    public static bool TryCreateErase(
        int slideIndex, SlideShape shape, int traceIndex, out IPresentationCommand? command)
    {
        command = null;
        if (!IsEditableShape(shape)
            || !TryReadEditableDocument(shape, out var document, out var partPath, out var traces)
            || traceIndex < 0 || traceIndex >= traces.Length)
            return false;

        if (traces.Length == 1)
        {
            command = new DeleteShapeCommand(slideIndex, shape.Id);
            return true;
        }

        traces[traceIndex].Remove();
        using var buffer = new MemoryStream();
        using (var writer = XmlWriter.Create(buffer, new XmlWriterSettings
        {
            Encoding = new System.Text.UTF8Encoding(false),
            OmitXmlDeclaration = document!.Declaration is null,
            CloseOutput = false
        }))
            document!.Save(writer);

        var updated = SlideCloner.CloneShape(shape).PreservedObject!;
        updated.Parts[partPath!] = buffer.ToArray();
        // The old alternate preview no longer represents the edited ink.
        updated.WasAlternateContent = false;
        updated.AlternateContentFallbackXml = null;
        command = new ReplaceInkPayloadCommand(slideIndex, shape.Id, updated);
        return true;
    }

    private static bool IsEditableShape(SlideShape shape) =>
        shape.Kind == SlideShapeKind.Ink && shape.PreservedObject?.ObjectKind == PreservedObjectKind.Ink
        && InkFrame.FromShape(shape).IsValid && double.IsFinite(shape.RotationDeg);

    private static bool TryReadEditableDocument(
        SlideShape shape, out XDocument? document, out string? partPath, out XElement[] traces)
    {
        document = null;
        partPath = null;
        traces = [];
        var info = shape.PreservedObject!;
        var bytes = SlideShowInkRenderPlanner.FindInkPart(info);
        if (bytes is null)
            return false;
        var paths = info.Parts.Where(pair => ReferenceEquals(pair.Value, bytes)).Select(pair => pair.Key).ToArray();
        if (paths.Length != 1
            || info.PartContentTypes.Count(pair => pair.Value.Contains("inkml", StringComparison.OrdinalIgnoreCase)) > 1
            || !info.SlideRels.Values.Any(rel => string.Equals(rel.TargetPath, paths[0], StringComparison.OrdinalIgnoreCase)))
            return false;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            return false;
        }

        var root = document.Root;
        if (root?.Name != InkMl + "ink")
            return false;
        var elements = root.Descendants().ToArray();
        // Trace views and shared trace references cannot safely be removed independently.
        if (elements.Any(e => e.Name.LocalName is "traceView" or "traceRef"
            || e.Attributes().Any(a => a.Name.LocalName is "traceDataRef" or "traceRef")))
            return false;
        // Never interpret extension elements or traces inside metadata as editable strokes.
        if (elements.Any(e => e.Name.LocalName == "trace" && e.Name != InkMl + "trace"))
            return false;
        traces = elements.Where(e => e.Name == InkMl + "trace").ToArray();
        if (traces.Length == 0 || traces.Any(t => t.HasElements
            || t.Ancestors().TakeWhile(a => a != root).Any(a => a.Name != InkMl + "traceGroup")
            || t.Attributes().Any(a => a.Name.LocalName == "continuation")
            || t.Value.Any(c => !char.IsAsciiDigit(c) && !char.IsWhiteSpace(c) && !".,+-eE".Contains(c))))
            return false;
        var ids = traces.SelectMany(t => t.Attributes()
            .Where(a => a.Name.LocalName == "id").Select(a => a.Value)).ToHashSet(StringComparer.Ordinal);
        if (elements.SelectMany(e => e.Attributes()).Any(a =>
            a.Name.LocalName != "id" && (a.Value.StartsWith('#')
                || a.Name.LocalName.EndsWith("Ref", StringComparison.OrdinalIgnoreCase))
            && ids.Contains(a.Value.TrimStart('#'))))
            return false;
        partPath = paths[0];
        return true;
    }

    private static double DistanceToPath(IReadOnlyList<LayoutPoint> points, double x, double y)
    {
        var best = double.PositiveInfinity;
        for (var i = 0; i < points.Count; i++)
        {
            var end = points[i];
            var start = points[Math.Max(0, i - 1)];
            var dx = end.X - start.X;
            var dy = end.Y - start.Y;
            var lengthSquared = dx * dx + dy * dy;
            var t = lengthSquared == 0 ? 0 : Math.Clamp(((x - start.X) * dx + (y - start.Y) * dy) / lengthSquared, 0, 1);
            best = Math.Min(best, Math.Sqrt(Math.Pow(x - start.X - t * dx, 2) + Math.Pow(y - start.Y - t * dy, 2)));
        }
        return best;
    }

    private sealed class ReplaceInkPayloadCommand(int slideIndex, uint shapeId, PreservedObjectInfo updated)
        : IPresentationCommand
    {
        private PreservedObjectInfo? _before;
        private ImagePart? _picture;
        public string Label => "Erase ink stroke";
        public int EstimatedBytes => (int)Math.Min(int.MaxValue, updated.Parts.Values.Sum(bytes => (long)bytes.Length));

        private SlideShape? Find(Presentation presentation) =>
            slideIndex >= 0 && slideIndex < presentation.Slides.Count
                ? presentation.Slides[slideIndex].Shapes.FirstOrDefault(s => s.Id == shapeId)
                : null;

        public bool HasEffect(Presentation presentation) => Find(presentation)?.Kind == SlideShapeKind.Ink;

        public void Apply(Presentation presentation)
        {
            if (Find(presentation) is not { } shape) return;
            _before = shape.PreservedObject;
            _picture = shape.Picture;
            shape.PreservedObject = updated;
            shape.Picture = null;
        }

        public void Revert(Presentation presentation)
        {
            if (Find(presentation) is not { } shape) return;
            shape.PreservedObject = _before;
            shape.Picture = _picture;
        }
    }
}
