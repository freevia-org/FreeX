using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Free.Shared.Drawing;
using FreeP.App.Avalonia;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Avalonia;
using FreeP.Core.Model;

namespace FreeP.App.Avalonia.Tests;

public sealed class MixedTextFadeAvaloniaTests
{
    [Fact]
    public Task MixedFadeTargetsRenderIndependently() => VerifyMixedFades(equivalent: false);

    [Fact]
    public Task EquivalentClickGatedFadesReuseTheSameClip() => VerifyMixedFades(equivalent: true);

    [Fact]
    public Task RepeatedParagraphFadesReuseTheSameClip() => VerifyMixedFades(equivalent: true, paragraphPair: true);

    [Fact]
    public Task CrossingEntrancesRevealOnlyNewText() => VerifyMixedFades(equivalent: false, crossing: true);

    [Fact]
    public Task ContainedExitHidesOnlyInnerText() => VerifyMixedFades(equivalent: false, contained: true);

    private static async Task VerifyMixedFades(bool equivalent, bool crossing = false, bool contained = false, bool paragraphPair = false)
    {
        var ran = await HeadlessUiThread.Run(() =>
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
                var targets = new SlideShowAnimationTargetRegistry<Control>();
                SlideShowAnimationOverlayMaterializer.Materialize<Control, RenderTargetBitmap>(
                    SlideShowAnimationOverlayPlanner.Build(deck, slide), s => (RenderTargetBitmap?)render.Invoke(window, [slide, s, 960d, 540d]),
                    (b, p) => (Control)create.Invoke(window, [b, 960d, 540d, p])!,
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
                    canvas.Measure(new Size(960, 540));
                    canvas.Arrange(new Rect(0, 0, 960, 540));
                    using var bitmap = new RenderTargetBitmap(new PixelSize(960, 540));
                    bitmap.Render(canvas);
                    var pixels = new byte[960 * 540 * 4];
                    var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
                    try { bitmap.CopyPixels(new PixelRect(0, 0, 960, 540), handle.AddrOfPinnedObject(), pixels.Length, 960 * 4); }
                    finally { handle.Free(); }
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
                second.Opacity = crossing ? 1 : 0;
                AssertChangesWithin(revealed, Frame(), contained ? 3u : equivalent ? 0u : 11u, contained ? 6u : equivalent ? 9u : 16u);
            }
            finally { window.Close(); }
        });
        Assert.True(ran);
    }
}
