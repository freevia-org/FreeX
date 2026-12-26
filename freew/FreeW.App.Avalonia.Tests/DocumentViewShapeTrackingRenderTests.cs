using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewShapeTrackingRenderTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task MixedTrackingReachesTheDrawnNativeGlyphRuns() => Session.Dispatch(() =>
    {
        static IEnumerable<GlyphRun> GlyphRuns(DrawingGroup group) => group.Children.SelectMany(d => d switch
        {
            DrawingGroup nested => GlyphRuns(nested),
            GlyphRunDrawing { GlyphRun: { } run } => new[] { run },
            _ => Array.Empty<GlyphRun>()
        });

        static (double[] Latin, double[] Hebrew) Draw(double spacing)
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var shape = new Shape(ShapeKind.TextBox, 200, 80, "#FFFFFF")
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            var text = new Paragraph();
            text.Runs.Add(new Run("\u05d0\u05d1 ", RunFormatting.Default with { FontSizePt = 12 }));
            text.Runs.Add(new Run("ab", RunFormatting.Default with { FontSizePt = 12, CharacterSpacingPt = spacing }));
            shape.TextParagraphs.Add(text);
            var anchor = new Paragraph();
            anchor.Runs.Add(Run.FromShape(shape));
            doc.Blocks.Add(anchor);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 1200));
            view.Arrange(new Rect(0, 0, 800, 1200));
            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
                view.Render(context);
            var runs = GlyphRuns(drawing).ToArray();
            double[] Advances(string value) => runs.Where(r => r.Characters.Span.SequenceEqual(value.AsSpan()))
                .SelectMany(r => r.GlyphInfos.Select(g => g.GlyphAdvance)).ToArray();
            return (Advances("ab"), Advances("\u05d0\u05d1 "));
        }

        var plain = Draw(0);
        var tracked = Draw(2);
        plain.Latin.Should().NotBeEmpty();
        plain.Hebrew.Should().NotBeEmpty();
        tracked.Latin.Should().HaveCount(plain.Latin.Length);
        tracked.Hebrew.Should().HaveCount(plain.Hebrew.Length);
        for (var i = 0; i < plain.Latin.Length; i++)
            tracked.Latin[i].Should().BeApproximately(plain.Latin[i] + 2 * 96d / 72, 0.01);
        tracked.Hebrew.Should().Equal(plain.Hebrew);
    }, CancellationToken.None);
}
