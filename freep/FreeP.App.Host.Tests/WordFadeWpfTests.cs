using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FreeP.App.Compositor;
using FreeP.App.Host;
using FreeP.App.Rendering.Wpf;
using FreeP.Core.Model;

namespace FreeP.App.Host.Tests;

public sealed class WordFadeWpfTests
{
    [StaFact]
    public void PreparedOverlayControlsAfterPreviousTiming()
    {
        foreach (bool measurable in new[] { false, true })
        {
            var deck = Presentation.CreateEmpty();
            var slide = deck.Slides[0];
            slide.Shapes.Add(new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape, OffsetXEmu = 40 * 9525,
                OffsetYEmu = 40 * 9525, ExtentCxEmu = 500 * 9525, ExtentCyEmu = 100 * 9525,
                TextBody = new TextBody { Paragraphs = { new Paragraph {
                    BulletKind = measurable ? BulletKind.None : BulletKind.Char, BulletChar = "*",
                    Runs = { new Run { Text = "First two words", FontSizePt = 24, FontFamily = "Arial" } } } } } });
            slide.Shapes.Add(new SlideShape { Id = 8, Kind = SlideShapeKind.AutoShape,
                ExtentCxEmu = 100 * 9525, ExtentCyEmu = 50 * 9525 });
            slide.Animations.Add(new ShapeAnimation { ShapeId = 7, Preset = AnimationPreset.Fade,
                Kind = AnimationKind.Entrance, Trigger = AnimationTrigger.WithPrevious, DurationMs = 400,
                PreservedIterationXml = """<p:iterate xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" type="wd"><p:tmPct val="50000"/></p:iterate>""" });
            slide.Animations.Add(new ShapeAnimation { ShapeId = 8, Trigger = AnimationTrigger.AfterPrevious, DurationMs = 100 });
            var window = new SlideShowWindow(deck, startIndex: 0);
            try
            {
                var runtime = (SlideShowRuntimeApplication)typeof(SlideShowWindow)
                    .GetField("_runtime", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                Assert.Equal(400, Assert.Single(runtime.Controller.CurrentSteps).Entries[1].StartDelayMs);
                typeof(SlideShowWindow).GetMethod("PrepareAnimationOverlay", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [slide]);
                var played = runtime.Controller.ConsumeEntryAutoPlayStep();
                Assert.NotNull(played);
                Assert.Equal(measurable ? 800 : 400, played.Entries[1].StartDelayMs);
            }
            finally { window.Close(); }
        }
    }

    [StaFact]
    public void FirstWordClipRevealsWithoutRevealingTheNextWord() => VerifyWordClip(ranged: false);

    [StaFact]
    public void CharacterTargetWordClipLeavesUnselectedTextUnchanged() => VerifyWordClip(ranged: true);

    [StaFact]
    public void BackwardsWordClipRevealsLastWordFirst() => VerifyWordClip(ranged: false, backwards: true);

    [StaFact]
    public void LetterFadeRevealsOnlyTheFirstGlyph() => VerifyWordClip(ranged: false, letters: true);

    [StaFact]
    public void ParagraphTargetWordFadeLeavesOtherParagraphsVisible() => VerifyWordClip(ranged: false, paragraph: true);

    [StaFact]
    public void AbsoluteWordIntervalUsesMillisecondOffsets() => VerifyWordClip(ranged: false, absolute: true);

    [StaFact]
    public void ParagraphTargetLetterFadeLeavesOtherParagraphsVisible() => VerifyWordClip(ranged: false, paragraphLetters: true);

    [StaFact]
    public void MultiParagraphLetterFadeUsesSeparateGlyphClips() => VerifyWordClip(ranged: false, multiline: true);

    [StaFact]
    public void FormattedRunLetterFadePreservesGlyphClips() => VerifyWordClip(ranged: false, richRuns: true);

    private static void VerifyWordClip(bool ranged, bool backwards = false, bool letters = false, bool paragraph = false, bool absolute = false, bool paragraphLetters = false, bool multiline = false, bool richRuns = false)
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        var shape = new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape, OffsetXEmu = 40 * 9525,
            OffsetYEmu = 40 * 9525, ExtentCxEmu = 500 * 9525, ExtentCyEmu = 100 * 9525,
            TextBody = new TextBody { Paragraphs = {
                new Paragraph { Runs = { new Run { Text = "F\u00efrst two", FontSizePt = 24, FontFamily = "Arial" } } },
                new Paragraph { Runs = { new Run { Text = "words", FontSizePt = 24, FontFamily = "Arial" } } } } } };
        slide.Shapes.Add(shape);
        if (paragraph) shape.TextBody!.Paragraphs[1].Runs[0].Text = "words here";
        if (paragraphLetters) shape.TextBody!.Paragraphs[1].Runs[0].Text = "FIRST";
        if (multiline)
        {
            shape.TextBody!.Paragraphs[0].Runs[0].Text = "FIRST";
            shape.TextBody.Paragraphs[1].Runs[0].Text = "SECOND";
        }
        if (letters)
        {
            shape.TextBody!.Paragraphs.RemoveAt(1);
            shape.TextBody.Paragraphs[0].Runs[0].Text = "FIRST";
        }
        if (richRuns)
        {
            var paragraphs = shape.TextBody!.Paragraphs;
            paragraphs.RemoveAt(1);
            var runs = paragraphs[0].Runs;
            runs[0].Text = "FI";
            runs.Add(new Run { Text = "RST", Bold = true, FontSizePt = 24, FontFamily = "Arial" });
        }
        slide.Animations.Add(new ShapeAnimation { ShapeId = 7, Preset = AnimationPreset.Fade,
            CharacterRangeStart = ranged ? 6u : null, CharacterRangeEnd = ranged ? 14u : null,
            Kind = AnimationKind.Entrance, PreservedIterationXml = """<p:iterate xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" type="wd"><p:tmPct val="50000"/></p:iterate>""" });
        if (backwards) slide.Animations[0].PreservedIterationXml = slide.Animations[0].PreservedIterationXml!
            .Replace("type=\"wd\"", "type=\"wd\" backwards=\"1\"");
        if (letters) slide.Animations[0].PreservedIterationXml = slide.Animations[0].PreservedIterationXml!.Replace("wd", "lt");
        if (multiline) slide.Animations[0].PreservedIterationXml = slide.Animations[0].PreservedIterationXml!.Replace("wd", "lt");
        if (richRuns) slide.Animations[0].PreservedIterationXml = slide.Animations[0].PreservedIterationXml!
            .Replace("type=\"wd\"", "type=\"lt\" backwards=\"1\"");
        if (paragraph) slide.Animations[0].ParagraphRangeStart = slide.Animations[0].ParagraphRangeEnd = 1;
        if (paragraphLetters)
        {
            slide.Animations[0].ParagraphRangeStart = slide.Animations[0].ParagraphRangeEnd = 1;
            slide.Animations[0].PreservedIterationXml = slide.Animations[0].PreservedIterationXml!.Replace("wd", "lt");
        }
        if (absolute) slide.Animations[0].PreservedIterationXml = slide.Animations[0].PreservedIterationXml!
            .Replace("tmPct val=\"50000\"", "tmAbs val=\"75\"");
        var window = new SlideShowWindow(deck, startIndex: 0);
        try
        {
            using var measure = SlideCanvas.CreateCharacterRangeMeasure(deck, slide);
            var render = typeof(SlideShowWindow).GetMethod("RenderShapeToOverlayBitmap", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var create = typeof(SlideShowWindow).GetMethod("CreateAnimationOverlayElement", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var canvas = new Canvas { Width = 960, Height = 540 };
            var targets = new SlideShowAnimationTargetRegistry<FrameworkElement>();
            SlideShowAnimationOverlayMaterializer.Materialize<FrameworkElement, BitmapSource>(
                SlideShowAnimationOverlayPlanner.Build(deck, slide),
                s => (BitmapSource?)render.Invoke(window, [slide, s, 960d, 540d]),
                (bitmap, plan) => (FrameworkElement)create.Invoke(window, [bitmap, 960d, 540d, plan])!,
                e => canvas.Children.Add(e), targets, new HashSet<uint>(), measureCharacters: measure.Measure);
            var step = Assert.Single(SlideShowController.BuildSteps(slide));
            var ops = SlideShowAnimationStepRendererPlanner.BuildOperations(step, deck, targets.BuildAvailability());
            var words = ops.Where(op => op.TargetKind == SlideShowAnimationPlaybackTargetKind.WordFade).ToArray();
            Assert.Equal(multiline ? 11 : richRuns ? 5 : paragraphLetters ? 5 : paragraph ? 2 : letters ? 5 : ranged ? 2 : 3, words.Length);
            if (absolute) Assert.Equal(new[] { 0, 75, 150 }, words.Select(w => w.Playback.DelayMs));
            byte[] Frame()
            {
                canvas.Measure(new Size(960, 540));
                canvas.Arrange(new Rect(0, 0, 960, 540));
                var target = new RenderTargetBitmap(960, 540, 96, 96, PixelFormats.Pbgra32);
                target.Render(canvas);
                var pixels = new byte[960 * 540 * 4];
                target.CopyPixels(pixels, 960 * 4, 0);
                return pixels;
            }
            var before = Frame();
            targets.Resolve(words[0])!.Opacity = 1;
            var after = Frame();
            var first = measure.Measure(shape, richRuns ? 4u : paragraphLetters || paragraph || backwards ? 10u : ranged ? 6u : 0u,
                richRuns ? 4u : paragraphLetters ? 10u : paragraph || backwards ? 14u : letters || multiline ? 0u : ranged ? 8u : 4u)!.Single();
            double sx = 960d / (deck.SlideSizeCxEmu / 9525d), sy = 540d / (deck.SlideSizeCyEmu / 9525d);
            int changed = 0, outside = 0;
            for (int y = 0; y < 540; y++)
            for (int x = 0; x < 960; x++)
            {
                int i = (y * 960 + x) * 4;
                if (before.AsSpan(i, 4).SequenceEqual(after.AsSpan(i, 4))) continue;
                changed++;
                if (x < first.X * sx - 2 || x > (first.X + first.Width) * sx + 2 ||
                    y < first.Y * sy - 2 || y > (first.Y + first.Height) * sy + 2) outside++;
            }
            Assert.True(changed > 10);
            Assert.Equal(0, outside);
        }
        finally { window.Close(); }
    }
}
