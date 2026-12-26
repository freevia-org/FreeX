using FreeP.App.Compositor;
using FreeP.App.Host;
using FreeP.App.Rendering.Wpf;
using FreeP.Core.Model;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Xunit;

namespace FreeP.App.Host.Tests;

public sealed class BrushUnderlineWpfTests
{
    [StaFact]
    public void RenderedBrushChangesOnlyMeasuredTextAtFrameEndpoints()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        var shape = new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape, OffsetXEmu = 40 * 9525,
            OffsetYEmu = 40 * 9525, ExtentCxEmu = 420 * 9525, ExtentCyEmu = 160 * 9525,
            TextBody = new TextBody { Paragraphs = { new Paragraph { Runs = { new Run { Text = "Brush on underline for a normal sentence", FontFamily = "Arial", FontSizePt = 24, Strikethrough = true } } } } } };
        slide.Shapes.Add(shape);
        var animation = PresentationAnimationCommandPlanner.BuildUnderlineAnimation(7);
        slide.Animations.Add(animation);
        var window = new SlideShowWindow(deck, startIndex: 0);
        try
        {
            using var measure = SlideCanvas.CreateCharacterRangeMeasure(deck, slide);
            var letters = Assert.IsAssignableFrom<IReadOnlyList<SlideShowBrushUnderlineLetter>>(SlideShowBrushUnderlinePlanner.Plan(shape, animation, measure.Measure));
            Assert.True(letters.Select(l => l.Bounds.Y).Distinct().Count() > 1);
            var render = typeof(SlideShowWindow).GetMethod("RenderShapeToOverlayBitmap", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var create = typeof(SlideShowWindow).GetMethod("CreateAnimationOverlayElement", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var canvas = new Canvas { Width = 960, Height = 540 };
            var targets = new SlideShowAnimationTargetRegistry<FrameworkElement>();
            SlideShowAnimationOverlayMaterializer.Materialize<FrameworkElement, BitmapSource>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
                s => (BitmapSource?)render.Invoke(window, [slide, s, 960d, 540d]),
                (bitmap, plan) => (FrameworkElement)create.Invoke(window, [bitmap, 960d, 540d, plan])!,
                e => canvas.Children.Add(e), targets, new HashSet<uint>(), measureCharacters: measure.Measure);
            var operations = SlideShowAnimationStepRendererPlanner.BuildOperations(Assert.Single(SlideShowController.BuildSteps(slide)), deck, targets.BuildAvailability());
            static byte[] Pixels(BitmapSource target)
            {
                var pixels = new byte[960 * 540 * 4];
                target.CopyPixels(pixels, 960 * 4, 0);
                return pixels;
            }
            byte[] Frame()
            {
                canvas.Measure(new Size(960, 540));
                canvas.Arrange(new Rect(0, 0, 960, 540));
                var target = new RenderTargetBitmap(960, 540, 96, 96, PixelFormats.Pbgra32);
                target.Render(canvas);
                return Pixels(target);
            }
            var reference = SlideCloner.CloneShape(shape);
            reference.Fill = null;
            reference.Outline = null;
            reference.Effects = null;
            var underlined = SlideCloner.CloneShape(reference);
            underlined.TextBody!.Paragraphs[0].Runs[0].Underline = true;
            var undecorated = SlideCloner.CloneShape(reference);
            undecorated.TextBody!.Paragraphs[0].Runs[0].Strikethrough = false;
            var plainPixels = Pixels((BitmapSource)render.Invoke(window, [slide, reference, 960d, 540d])!);
            var underlinePixels = Pixels((BitmapSource)render.Invoke(window, [slide, underlined, 960d, 540d])!);
            var undecoratedPixels = Pixels((BitmapSource)render.Invoke(window, [slide, undecorated, 960d, 540d])!);
            var before = Frame();
            Assert.NotEmpty(operations);
            foreach (var op in operations) targets.Resolve(op)!.Opacity = op.Playback.BrushUnderlineHideOriginal ? 0 : 1;
            var after = Frame();
            double sx = 960d / (deck.SlideSizeCxEmu / 9525d), sy = 540d / (deck.SlideSizeCyEmu / 9525d);
            int underlineCount = 0, strikeCount = 0, outside = 0, mismatched = 0;
            for (int y = 0; y < 540; y++)
            for (int x = 0; x < 960; x++)
            {
                int i = (y * 960 + x) * 4;
                bool inText = letters.Any(l => x >= l.Bounds.X * sx - 2 && x <= (l.Bounds.X + l.Bounds.Width) * sx + 2 &&
                                               y >= l.Bounds.Y * sy - 2 && y <= (l.Bounds.Y + l.Bounds.Height) * sy + 2);
                bool interior = letters.Any(l => x >= l.Bounds.X * sx + 2 && x < (l.Bounds.X + l.Bounds.Width) * sx - 2 &&
                                                 y >= l.Bounds.Y * sy + 2 && y < (l.Bounds.Y + l.Bounds.Height) * sy - 2);
                if (interior && plainPixels[i + 3] == 0 && underlinePixels[i + 3] >= 128)
                {
                    underlineCount++;
                    for (int channel = 0; channel < 4; channel++)
                        if (Math.Abs(after[i + channel] - underlinePixels[i + channel]) > 3) { mismatched++; break; }
                }
                if (interior && undecoratedPixels[i + 3] == 0 && plainPixels[i + 3] >= 128 &&
                    plainPixels.AsSpan(i, 4).SequenceEqual(underlinePixels.AsSpan(i, 4)))
                {
                    strikeCount++;
                    for (int channel = 0; channel < 4; channel++)
                        if (Math.Abs(after[i + channel] - plainPixels[i + channel]) > 3) { mismatched++; break; }
                }
                if (!before.AsSpan(i, 4).SequenceEqual(after.AsSpan(i, 4)) && !inText) outside++;
            }
            Assert.True(underlineCount > 10, $"Only {underlineCount} underline reference pixels.");
            Assert.True(strikeCount > 10, $"Only {strikeCount} strikethrough reference pixels.");
            Assert.Equal(0, mismatched);
            Assert.Equal(0, outside);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void NativeOverlayClipsBothUnderlineEndpoints()
    {
        var deck = Presentation.CreateEmpty();
        var window = new SlideShowWindow(deck, startIndex: 0);
        try
        {
            var source = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Pbgra32, null,
                Enumerable.Repeat((byte)255, 8 * 8 * 4).ToArray(), 8 * 4);
            var overlay = new SlideShowAnimationOverlayElementPlan(7, null, 0)
            {
                ClipRects = [new(0, 0, deck.SlideSizeCxEmu / 9525d / 2, deck.SlideSizeCyEmu / 9525d)], KeepClip = true
            };
            var create = typeof(SlideShowWindow).GetMethod("CreateAnimationOverlayElement", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var effect = typeof(SlideShowWindow).GetMethod("FontStyleEffect", BindingFlags.Static | BindingFlags.NonPublic)!;
            var animation = PresentationAnimationCommandPlanner.BuildUnderlineAnimation(7);
            foreach (bool hide in new[] { false, true })
            {
                var image = (Image)create.Invoke(window, [source, 8d, 8d, overlay])!;
                Assert.NotNull(image.Clip);
                var storyboard = new Storyboard();
                effect.Invoke(null, [storyboard, image, SlideShowPlaybackPlanner.PlanShapeAnimation(animation, 25) with { BrushUnderlineHideOriginal = hide }]);
                var opacity = Assert.IsType<DoubleAnimation>(Assert.Single(storyboard.Children));
                Assert.Equal(TimeSpan.FromMilliseconds(25), opacity.BeginTime);
                Assert.Equal(hide ? 1d : 0d, opacity.From);
                Assert.Equal(hide ? 0d : 1d, opacity.To);
                foreach (double endpoint in new[] { opacity.From!.Value, opacity.To!.Value })
                {
                    image.Opacity = endpoint;
                    image.Measure(new Size(8, 8));
                    image.Arrange(new Rect(0, 0, 8, 8));
                    var target = new RenderTargetBitmap(8, 8, 96, 96, PixelFormats.Pbgra32);
                    target.Render(image);
                    var pixels = new byte[8 * 8 * 4];
                    target.CopyPixels(pixels, 8 * 4, 0);
                    Assert.Equal(endpoint > 0, pixels[(2 * 8 + 1) * 4 + 3] > 0);
                    Assert.Equal(0, pixels[(2 * 8 + 6) * 4 + 3]);
                }
            }
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void NativeMeasurementProducesOrderedLetterClips()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        var shape = new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape,
            ExtentCxEmu = 500 * 9525, ExtentCyEmu = 150 * 9525,
            TextBody = new TextBody { Paragraphs = { new Paragraph { Runs = { new Run { Text = "Brush" } } } } } };
        slide.Shapes.Add(shape);
        using var measure = SlideCanvas.CreateCharacterRangeMeasure(deck, slide);
        var letters = SlideShowBrushUnderlinePlanner.Plan(shape, PresentationAnimationCommandPlanner.BuildUnderlineAnimation(7), measure.Measure);
        Assert.NotNull(letters);
        Assert.Equal(5, letters.Count);
        Assert.True(letters[4].Bounds.X > letters[0].Bounds.X);
    }
}
