using FreeP.App.Rendering.Wpf;
using FreeP.App.Compositor;
using FreeP.App.Host;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FreeP.App.Host.Tests;

public sealed class CharacterRangeWpfTests
{
    [StaFact]
    public void MixedFadeTargetsRenderIndependently() => VerifyMixedFades(equivalent: false);

    [StaFact]
    public void EquivalentClickGatedFadesReuseTheSameClip() => VerifyMixedFades(equivalent: true);

    [StaFact]
    public void RepeatedParagraphFadesReuseTheSameClip() => VerifyMixedFades(equivalent: true, paragraphPair: true);

    [StaFact]
    public void CrossingEntrancesRevealOnlyNewText() => VerifyMixedFades(equivalent: false, crossing: true);

    [StaFact]
    public void ContainedExitHidesOnlyInnerText() => VerifyMixedFades(equivalent: false, contained: true);

    private static void VerifyMixedFades(bool equivalent, bool crossing = false, bool contained = false, bool paragraphPair = false)
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        var shape = new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape, OffsetXEmu = 40 * 9525,
            OffsetYEmu = 40 * 9525, ExtentCxEmu = 500 * 9525, ExtentCyEmu = 150 * 9525,
            TextBody = new TextBody { Paragraphs = {
                new Paragraph { Runs = { new Run { Text = "First line", FontSizePt = 24 } } },
                new Paragraph { Runs = { new Run { Text = "Second line", FontSizePt = 24 } } } } } };
        slide.Shapes.Add(shape);
        slide.Animations.Add(new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance,
            Preset = AnimationPreset.Fade, ParagraphRangeStart = 0, ParagraphRangeEnd = 0 });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 7, Kind = crossing ? AnimationKind.Entrance : AnimationKind.Exit,
            Preset = AnimationPreset.Fade, Trigger = equivalent || crossing || contained ? AnimationTrigger.OnClick : AnimationTrigger.WithPrevious,
            CharacterRangeStart = paragraphPair ? null : contained ? 3u : crossing ? 6u : equivalent ? 0u : 11u,
            CharacterRangeEnd = paragraphPair ? null : contained ? 6u : equivalent ? 9u : 16u,
            ParagraphRangeStart = paragraphPair ? 0u : null, ParagraphRangeEnd = paragraphPair ? 0u : null });
        var window = new SlideShowWindow(deck, startIndex: 0);
        try
        {
            using var measure = SlideCanvas.CreateCharacterRangeMeasure(deck, slide);
            var render = typeof(SlideShowWindow).GetMethod("RenderShapeToOverlayBitmap", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var create = typeof(SlideShowWindow).GetMethod("CreateAnimationOverlayElement", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var canvas = new Canvas { Width = 960, Height = 540 };
            var targets = new SlideShowAnimationTargetRegistry<System.Windows.FrameworkElement>();
            SlideShowAnimationOverlayMaterializer.Materialize<System.Windows.FrameworkElement, BitmapSource>(
                SlideShowAnimationOverlayPlanner.Build(deck, slide), s => (BitmapSource?)render.Invoke(window, [slide, s, 960d, 540d]),
                (b, p) => (System.Windows.FrameworkElement)create.Invoke(window, [b, 960d, 540d, p])!,
                e => canvas.Children.Add(e), targets, new HashSet<uint>(),
                (id, opacity) => new Canvas { Width = 960, Height = 540, Opacity = opacity },
                (group, child) => ((Canvas)group).Children.Add(child), measureCharacters: measure.Measure);
            var ops = SlideShowController.BuildSteps(slide).SelectMany(step =>
                SlideShowAnimationStepRendererPlanner.BuildOperations(step, deck, targets.BuildAvailability())).ToArray();
            Assert.Equal(2, ops.Length);
            var first = targets.Resolve(ops[0])!;
            var second = targets.Resolve(ops[1])!;
            Assert.Equal(equivalent, ReferenceEquals(first, second));
            Assert.Equal(0, first.Opacity);
            Assert.Equal(equivalent || crossing ? 0 : 1, second.Opacity);
            byte[] Frame()
            {
                canvas.Measure(new System.Windows.Size(960, 540));
                canvas.Arrange(new System.Windows.Rect(0, 0, 960, 540));
                var bitmap = new RenderTargetBitmap(960, 540, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(canvas);
                var pixels = new byte[960 * 540 * 4];
                bitmap.CopyPixels(pixels, 960 * 4, 0);
                return pixels;
            }
            void AssertChangesWithin(byte[] before, byte[] after, uint start, uint end)
            {
                var rects = measure.Measure(shape, start, end)!;
                double sx = 960d / (deck.SlideSizeCxEmu / 9525d), sy = 540d / (deck.SlideSizeCyEmu / 9525d);
                int changes = 0;
                for (int y = 0; y < 540; y++) for (int x = 0; x < 960; x++)
                {
                    int i = (y * 960 + x) * 4;
                    if (before.AsSpan(i, 4).SequenceEqual(after.AsSpan(i, 4))) continue;
                    changes++;
                    Assert.Contains(rects, r => x >= r.X * sx - 2 && x <= (r.X + r.Width) * sx + 2 &&
                        y >= r.Y * sy - 2 && y <= (r.Y + r.Height) * sy + 2);
                }
                Assert.True(changes > 0);
            }
            var before = Frame();
            first.Opacity = 1;
            var revealed = Frame();
            AssertChangesWithin(before, revealed, 0, 9);
            Assert.Equal(crossing ? 0 : 1, second.Opacity);
            second.Opacity = crossing ? 1 : 0;
            AssertChangesWithin(revealed, Frame(), contained ? 3u : equivalent ? 0u : 11u, contained ? 6u : equivalent ? 9u : 16u);
            Assert.Equal(equivalent ? 0 : 1, first.Opacity);
        }
        finally { window.Close(); }
    }
    [StaFact]
    public void InitiallyHiddenCharacterClipBakesOpaquePixels()
    {
        var presentation = Presentation.CreateEmpty();
        var window = new SlideShowWindow(presentation, startIndex: 0);
        try
        {
            var source = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Pbgra32, null,
                Enumerable.Repeat((byte)255, 8 * 8 * 4).ToArray(), 8 * 4);
            var plan = new SlideShowAnimationOverlayElementPlan(7, null, 0)
            {
                ClipRects = [new(0, 0, presentation.SlideSizeCxEmu / 9525d / 2, presentation.SlideSizeCyEmu / 9525d)]
            };
            var method = typeof(SlideShowWindow).GetMethod("CreateAnimationOverlayElement", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var image = (Image)method.Invoke(window, [source, 8d, 8d, plan])!;
            image.Opacity.Should().Be(0);
            image.Opacity = 1;
            var pixels = new byte[8 * 8 * 4];
            ((BitmapSource)image.Source).CopyPixels(pixels, 8 * 4, 0);
            pixels[(2 * 8 + 1) * 4 + 3].Should().BeGreaterThan(0);
            pixels[(2 * 8 + 6) * 4 + 3].Should().Be(0);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void NativeMeasurementReturnsWrappedBidiRectangles()
    {
        var presentation = Presentation.CreateEmpty();
        var slide = presentation.Slides[0];
        var shape = new SlideShape
        {
            Id = 7, ExtentCxEmu = 80 * DrawingMlCoordinateUnits.EmuPerPixel,
            ExtentCyEmu = 180 * DrawingMlCoordinateUnits.EmuPerPixel,
            TextBody = new TextBody { Paragraphs = { new Paragraph
            {
                RightToLeft = true,
                Runs = { new Run { Text = "אבגדה abc אבגדה abc אבגדה", FontSizePt = 16 } }
            } } }
        };
        slide.Shapes.Add(shape);
        using var measure = SlideCanvas.CreateCharacterRangeMeasure(presentation, slide);
        var rects = measure.Measure(shape, 0, (uint)shape.PlainText.Length - 1);
        rects.Should().NotBeNull();
        rects!.Select(r => r.Y).Distinct().Count().Should().BeGreaterThan(1);
    }
}
