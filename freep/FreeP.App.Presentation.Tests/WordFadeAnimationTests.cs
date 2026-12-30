using System.IO.Compression;
using System.Xml.Linq;
using Free.Shared.Drawing;
using FreeP.Core.IO;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class WordFadeAnimationTests
{
    [Theory]
    [InlineData(AnimationKind.Entrance)]
    [InlineData(AnimationKind.Exit)]
    public void CharacterTargetWordFadeUsesOnlyCompleteSelectedWords(AnimationKind kind)
    {
        var shape = Deck().Slides[0].Shapes.Single(s => s.Id == 7);
        shape.TextBody!.Paragraphs[0].Runs[0].Text = "First two";
        shape.TextBody.Paragraphs.Add(new Paragraph { Runs = { new Run { Text = "three last" } } });
        var animation = new ShapeAnimation { ShapeId = 7, Kind = kind, Preset = AnimationPreset.Fade,
            DurationMs = 400, PreservedIterationXml = Iterator, CharacterRangeStart = 6, CharacterRangeEnd = 14 };
        var timing = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        Assert.Equal(new[] { new SlideShowWordFadeWord(6, 8, 0), new(10, 14, 200) }, timing.Words);
        Assert.Equal(600, timing.DurationMs);
        animation.CharacterRangeStart = 7;
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
        animation.CharacterRangeStart = 6;
        animation.CharacterRangeEnd = 13;
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
        animation.CharacterRangeEnd = 500;
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
    }
    [Fact]
    public void PrecomposedLatinWordsKeepUtf16OffsetsAndTiming()
    {
        var shape = Deck().Slides[0].Shapes.Single(s => s.Id == 7);
        shape.TextBody!.Paragraphs[0].Runs[0].Text = "Caf\u00e9 d\u00e9j\u00e0 vu";
        var animation = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance,
            Preset = AnimationPreset.Fade, DurationMs = 400, PreservedIterationXml = Iterator };
        var timing = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        Assert.Equal(new[] { new SlideShowWordFadeWord(0, 3, 0), new(5, 8, 200), new(10, 11, 400) }, timing.Words);
        Assert.Equal(800, timing.DurationMs);
    }
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string Iterator = """
        <p:iterate xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" type="wd">
          <p:tmPct val="50000"/>
        </p:iterate>
        """;

    [Theory]
    [InlineData(false, AnimationKind.Entrance)]
    [InlineData(true, AnimationKind.Exit)]
    public void AccentedLetterFadePreservesSelectedUtf16Offsets(bool backwards, AnimationKind kind)
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var shape = slide.Shapes.Single(s => s.Id == 7);
        var runs = shape.TextBody!.Paragraphs[0].Runs;
        runs[0].Text = "XCaf";
        runs.Add(new Run { Text = "\u00e9\u010dY", Italic = true });
        var animation = new ShapeAnimation { ShapeId = 7, Kind = kind, Preset = AnimationPreset.Fade,
            DurationMs = 400, CharacterRangeStart = 1, CharacterRangeEnd = 5,
            PreservedIterationXml = Iterator.Replace("wd", "lt").Replace("type=\"lt\"",
                backwards ? "type=\"lt\" backwards=\"1\"" : "type=\"lt\"") };
        slide.Animations.Add(animation);
        var timing = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        var offsets = new[] { 1u, 2u, 3u, 4u, 5u };
        if (backwards) Array.Reverse(offsets);
        Assert.Equal(offsets, timing.Words.Select(w => w.Start));
        Assert.All(timing.Words, w => Assert.Equal(w.Start, w.End));
        Assert.Equal(new[] { 0, 200, 400, 600, 800 }, timing.Words.Select(w => w.OffsetMs));
        var measured = new List<uint>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
            _ => new object(), (_, _) => new object(), _ => { }, new SlideShowAnimationTargetRegistry<object>(),
            new HashSet<uint>(), measureCharacters: (_, start, end) =>
            { measured.Add(start); return [new LayoutRect(start * 10, 0, 10, 20)]; });
        Assert.Equal(offsets, measured);

        runs[1].Text = "e\u0301Y";
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
        runs[1].Text = "\U0001F600Y";
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LetterFadeAcrossFormattedRunsPreservesTargetOffsets(bool backwards)
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var shape = slide.Shapes.Single(s => s.Id == 7);
        var runs = shape.TextBody!.Paragraphs[0].Runs;
        runs[0].Text = "FI";
        runs[0].Bold = true;
        runs.Add(new Run { Text = "RST", Italic = true });
        var animation = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade,
            DurationMs = 400, CharacterRangeStart = 1, CharacterRangeEnd = 3,
            PreservedIterationXml = Iterator.Replace("wd", "lt").Replace("type=\"lt\"",
                backwards ? "type=\"lt\" backwards=\"1\"" : "type=\"lt\"") };
        slide.Animations.Add(animation);
        var timing = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        Assert.Equal(backwards ? new[] { 3u, 2u, 1u } : new[] { 1u, 2u, 3u }, timing.Words.Select(w => w.Start));
        Assert.Equal(new[] { 0, 200, 400 }, timing.Words.Select(w => w.OffsetMs));
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var measured = new List<uint>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
            _ => new object(), (_, _) => new object(), _ => { }, targets, new HashSet<uint>(),
            measureCharacters: (_, start, end) => { measured.Add(start); return [new LayoutRect(start * 10, 0, 10, 20)]; });
        Assert.Equal(timing.Words.Select(w => w.Start), measured);
        runs[1].RightToLeft = true;
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
        runs[1].RightToLeft = false;
        runs[1].BaselineOffset = 10000;
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
    }

    [Theory]
    [InlineData(false, AnimationKind.Entrance)]
    [InlineData(true, AnimationKind.Exit)]
    public void ParagraphLetterFadeKeepsAbsoluteGlyphOffsets(bool backwards, AnimationKind kind)
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var shape = slide.Shapes.Single(s => s.Id == 7);
        var body = shape.TextBody!;
        body.Paragraphs[0].Runs[0].Text = "One two";
        body.Paragraphs.Add(new Paragraph { Runs = { new Run { Text = "FIRST" } } });
        body.Paragraphs.Add(new Paragraph { Runs = { new Run { Text = "Last" } } });
        var animation = new ShapeAnimation { ShapeId = 7, Kind = kind, Preset = AnimationPreset.Fade,
            DurationMs = 400, ParagraphRangeStart = 1, ParagraphRangeEnd = 1,
            PreservedIterationXml = Iterator.Replace("wd", "lt").Replace("type=\"lt\"",
                backwards ? "type=\"lt\" backwards=\"1\"" : "type=\"lt\"") };
        slide.Animations.Add(animation);
        var timing = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        var expected = new[] { 8u, 9u, 10u, 11u, 12u };
        if (backwards) Array.Reverse(expected);
        Assert.Equal(expected, timing.Words.Select(w => w.Start));
        Assert.All(timing.Words, w => Assert.Equal(w.Start, w.End));
        Assert.Equal(new[] { 0, 200, 400, 600, 800 }, timing.Words.Select(w => w.OffsetMs));
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var measured = new List<uint>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
            _ => new object(), (_, _) => new object(), _ => { }, targets, new HashSet<uint>(),
            measureCharacters: (_, start, end) => { measured.Add(start); return [new LayoutRect(start * 10, 0, 10, 20)]; });
        Assert.Equal(expected, measured);
        var ops = SlideShowAnimationStepRendererPlanner.BuildOperations(Assert.Single(SlideShowController.BuildSteps(slide)),
            deck, targets.BuildAvailability()).Where(o => o.TargetKind == SlideShowAnimationPlaybackTargetKind.WordFade).ToArray();
        Assert.Equal(new[] { 0, 200, 400, 600, 800 }, ops.Select(o => o.Playback.DelayMs));
        animation.ParagraphRangeEnd = 2;
        var multi = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        var multiOffsets = new[] { 8u, 9u, 10u, 11u, 12u, 14u, 15u, 16u, 17u };
        if (backwards) Array.Reverse(multiOffsets);
        Assert.Equal(multiOffsets, multi.Words.Select(w => w.Start));
        Assert.Equal(2000, multi.DurationMs);
        Assert.All(multi.Words, w => Assert.Equal(w.Start, w.End));
        animation.ParagraphRangeEnd = 1;
        body.Paragraphs[1].Runs[0].Text = "FI RST";
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
    }

    [Fact]
    public void WholeShapeLetterFadeSkipsParagraphSeparatorsAndSupportsFormattedRuns()
    {
        var shape = Deck().Slides[0].Shapes.Single(s => s.Id == 7);
        var body = shape.TextBody!;
        body.Paragraphs[0].Runs[0].Text = "AB";
        body.Paragraphs.Add(new Paragraph { Runs = { new Run { Text = "CD" } } });
        var animation = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade,
            DurationMs = 400, PreservedIterationXml = Iterator.Replace("wd", "lt") };
        var timing = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        Assert.Equal(new[] { 0u, 1u, 3u, 4u }, timing.Words.Select(w => w.Start));
        Assert.Equal(new[] { 0, 200, 400, 600 }, timing.Words.Select(w => w.OffsetMs));
        body.Paragraphs[1].Runs[0].Text = "C D";
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
        body.Paragraphs[1].Runs[0].Text = "C";
        body.Paragraphs[1].Runs.Add(new Run { Text = "D" });
        var formatted = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        Assert.Equal(timing.Words, formatted.Words);
    }

    [Theory]
    [InlineData("0", 0, 400)]
    [InlineData("75", 150, 550)]
    [InlineData("600", 1200, 1600)]
    public void AbsoluteWordIntervalsUseMilliseconds(string interval, int lastOffset, int duration)
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var shape = slide.Shapes.Single(s => s.Id == 7);
        var animation = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade,
            DurationMs = 400, PreservedIterationXml = Iterator.Replace("tmPct val=\"50000\"", $"tmAbs val=\"{interval}\"") };
        slide.Animations.Add(animation);
        slide.Animations.Add(new ShapeAnimation { ShapeId = 8, Trigger = AnimationTrigger.AfterPrevious });
        var timing = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        Assert.Equal(new[] { 0, lastOffset / 2, lastOffset }, timing.Words.Select(w => w.OffsetMs));
        Assert.Equal(duration, timing.DurationMs);
        Assert.Equal(duration, Assert.Single(SlideShowController.BuildSteps(slide)).Entries[1].StartDelayMs);
    }

    [Theory]
    [InlineData("indefinite")]
    [InlineData("-1")]
    [InlineData("4294967295")]
    [InlineData("4294967296")]
    public void InvalidOrUnrepresentableAbsoluteIntervalsFallBack(string interval)
    {
        var shape = Deck().Slides[0].Shapes.Single(s => s.Id == 7);
        var animation = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Exit, Preset = AnimationPreset.Fade,
            DurationMs = 400, PreservedIterationXml = Iterator.Replace("tmPct val=\"50000\"", $"tmAbs val=\"{interval}\"") };
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ParagraphRangeWordFadeKeepsAbsoluteOffsetsAndAuthoredOrder(bool backwards)
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var shape = slide.Shapes.Single(s => s.Id == 7);
        var body = shape.TextBody!;
        body.Paragraphs[0].Runs[0].Text = "One two";
        body.Paragraphs.Add(new Paragraph { Runs = { new Run { Text = "Three four" } } });
        body.Paragraphs.Add(new Paragraph { Runs = { new Run { Text = "Five six" } } });
        var animation = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Exit, Preset = AnimationPreset.Fade,
            DurationMs = 400, ParagraphRangeStart = 1, ParagraphRangeEnd = 2,
            PreservedIterationXml = backwards ? Iterator.Replace("type=\"wd\"", "type=\"wd\" backwards=\"1\"") : Iterator };
        slide.Animations.Add(animation);
        var timing = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        var expected = new[] { (8u, 12u), (14u, 17u), (19u, 22u), (24u, 26u) };
        if (backwards) Array.Reverse(expected);
        Assert.Equal(expected, timing.Words.Select(w => (w.Start, w.End)));
        Assert.Equal(new[] { 0, 200, 400, 600 }, timing.Words.Select(w => w.OffsetMs));
        Assert.Equal(1000, timing.DurationMs);
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var measured = new List<(uint, uint)>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
            _ => new object(), (_, _) => new object(), _ => { }, targets, new HashSet<uint>(),
            measureCharacters: (_, start, end) => { measured.Add((start, end)); return [new LayoutRect(start * 10, 0, (end - start + 1) * 10, 20)]; });
        Assert.Equal(expected, measured);
        var ops = SlideShowAnimationStepRendererPlanner.BuildOperations(Assert.Single(SlideShowController.BuildSteps(slide)),
            deck, targets.BuildAvailability()).Where(o => o.TargetKind == SlideShowAnimationPlaybackTargetKind.WordFade).ToArray();
        Assert.Equal(new[] { 0, 200, 400, 600 }, ops.Select(o => o.Playback.DelayMs));
        animation.CharacterRangeStart = 0;
        animation.CharacterRangeEnd = 2;
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
        animation.CharacterRangeStart = animation.CharacterRangeEnd = null;
        animation.ParagraphRangeEnd = 3;
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
    }

    [Theory]
    [InlineData(false, AnimationKind.Entrance)]
    [InlineData(true, AnimationKind.Exit)]
    public void LetterFadeUsesSelectedAsciiLettersAndOrderedClocks(bool backwards, AnimationKind kind)
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var shape = slide.Shapes.Single(s => s.Id == 7);
        shape.TextBody!.Paragraphs[0].Runs[0].Text = "FIRST";
        var animation = new ShapeAnimation { ShapeId = 7, Kind = kind, Preset = AnimationPreset.Fade,
            DurationMs = 400, CharacterRangeStart = 1, CharacterRangeEnd = 3,
            PreservedIterationXml = Iterator.Replace("wd", "lt").Replace("type=\"lt\"",
                backwards ? "type=\"lt\" backwards=\"1\"" : "type=\"lt\"") };
        slide.Animations.Add(animation);
        var timing = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        Assert.Equal(backwards ? new[] { 3u, 2u, 1u } : new[] { 1u, 2u, 3u }, timing.Words.Select(w => w.Start));
        Assert.All(timing.Words, w => Assert.Equal(w.Start, w.End));
        Assert.Equal(new[] { 0, 200, 400 }, timing.Words.Select(w => w.OffsetMs));
        Assert.Equal(800, timing.DurationMs);
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var measured = new List<uint>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
            _ => new object(), (_, _) => new object(), _ => { }, targets, new HashSet<uint>(),
            measureCharacters: (_, start, end) => { measured.Add(start); return [new LayoutRect(start * 10, 0, 10, 20)]; });
        Assert.Equal(timing.Words.Select(w => w.Start), measured);
        var ops = SlideShowAnimationStepRendererPlanner.BuildOperations(Assert.Single(SlideShowController.BuildSteps(slide)),
            deck, targets.BuildAvailability()).Where(o => o.TargetKind == SlideShowAnimationPlaybackTargetKind.WordFade).ToArray();
        Assert.Equal(new[] { 0, 200, 400 }, ops.Select(o => o.Playback.DelayMs));
        Assert.All(ops, o => Assert.NotNull(targets.Resolve(o)));
        shape.TextBody.Paragraphs[0].Runs[0].Text = "F\u0301RST";
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("true")]
    public void BackwardsWordFadeReversesSelectedWordsAndPlaybackOffsets(string backwards)
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var shape = slide.Shapes.Single(s => s.Id == 7);
        var animation = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Exit, Preset = AnimationPreset.Fade,
            DurationMs = 400, CharacterRangeStart = 6, CharacterRangeEnd = 14,
            PreservedIterationXml = Iterator.Replace("type=\"wd\"", $"type=\"wd\" backwards=\"{backwards}\"") };
        slide.Animations.Add(animation);
        var timing = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        Assert.Equal(new[] { new SlideShowWordFadeWord(10, 14, 0), new(6, 8, 200) }, timing.Words);
        Assert.Equal(600, timing.DurationMs);
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var measured = new List<(uint, uint)>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
            _ => new object(), (_, _) => new object(), _ => { }, targets, new HashSet<uint>(),
            measureCharacters: (_, start, end) => { measured.Add((start, end)); return [new LayoutRect(start * 10, 0, (end - start + 1) * 10, 20)]; });
        Assert.Equal(new[] { (10u, 14u), (6u, 8u) }, measured);
        var operations = SlideShowAnimationStepRendererPlanner.BuildOperations(Assert.Single(SlideShowController.BuildSteps(slide)),
            deck, targets.BuildAvailability()).Where(o => o.TargetKind == SlideShowAnimationPlaybackTargetKind.WordFade).ToArray();
        Assert.Equal(new[] { 0, 200 }, operations.Select(o => o.Playback.DelayMs));
        Assert.All(operations, o => Assert.NotNull(targets.Resolve(o)));
    }

    private static Presentation Deck()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 7, Kind = SlideShapeKind.AutoShape, ExtentCxEmu = 500 * 9525, ExtentCyEmu = 100 * 9525,
            TextBody = new TextBody { Paragraphs = { new Paragraph { Runs = { new Run { Text = "First two words" } } } } }
        });
        return deck;
    }

    [Fact]
    public void WordFadeContinuesAcrossPlainParagraphsWithoutAnimatingSeparators()
    {
        var shape = Deck().Slides[0].Shapes.Single(s => s.Id == 7);
        shape.TextBody!.Paragraphs[0].Runs[0].Text = "One two";
        shape.TextBody.Paragraphs.Add(new Paragraph { Runs = { new Run { Text = "Three four" } } });
        var animation = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance,
            Preset = AnimationPreset.Fade, DurationMs = 400, PreservedIterationXml = Iterator };
        var timing = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(shape, animation));
        Assert.Equal(new[] { new SlideShowWordFadeWord(0, 2, 0), new(4, 6, 200),
            new(8, 12, 400), new(14, 17, 600) }, timing.Words);
        Assert.Equal(1000, timing.DurationMs);
    }

    [Theory]
    [InlineData(AnimationKind.Entrance, 0)]
    [InlineData(AnimationKind.Exit, 1)]
    public void WordFadeUsesMeasuredClipsAndStaggersTheSequence(AnimationKind kind, int initial)
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var animation = new ShapeAnimation { ShapeId = 7, Kind = kind, Preset = AnimationPreset.Fade,
            DurationMs = 400, PreservedIterationXml = Iterator };
        slide.Animations.Add(animation);
        slide.Animations.Add(new ShapeAnimation { ShapeId = 8, Trigger = AnimationTrigger.AfterPrevious });
        var timing = Assert.IsType<SlideShowWordFadeTiming>(SlideShowWordFadePlanner.Plan(slide.Shapes.Single(s => s.Id == 7), animation));
        Assert.Equal(new[] { (0u, 4u, 0), (6u, 8u, 200), (10u, 14u, 400) },
            timing.Words.Select(w => (w.Start, w.End, w.OffsetMs)));
        Assert.Equal(800, timing.DurationMs);
        var step = Assert.Single(SlideShowController.BuildSteps(slide));
        Assert.Equal(800, step.Entries[1].StartDelayMs);

        var plan = SlideShowAnimationOverlayPlanner.Build(deck, slide);
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var elements = new List<SlideShowAnimationOverlayElementPlan>();
        var suppressed = new HashSet<uint>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(plan, _ => new object(),
            (_, element) => { elements.Add(element); return new object(); }, _ => { }, targets, suppressed,
            measureCharacters: (_, start, end) => [new LayoutRect(start * 10, 0, (end - start + 1) * 10, 20)]);
        Assert.Contains(7u, suppressed);
        var words = elements.Where(e => e.TargetKind == SlideShowAnimationPlaybackTargetKind.WordFade).ToArray();
        Assert.Equal(3, words.Length);
        Assert.All(words, word => { Assert.Equal(initial, word.InitialOpacity); Assert.True(word.KeepClip); });
        var operations = SlideShowAnimationStepRendererPlanner.BuildOperations(step, deck, targets.BuildAvailability())
            .Where(op => op.TargetKind == SlideShowAnimationPlaybackTargetKind.WordFade).ToArray();
        Assert.Equal(new[] { 0, 200, 400 }, operations.Select(op => op.Playback.DelayMs));
        Assert.All(operations, op => Assert.NotNull(targets.Resolve(op)));
    }

    [Fact]
    public void AuthoredWordIteratorSurvivesReadWriteAndRejectsUnsupportedOptions()
    {
        var deck = Deck();
        deck.Slides[0].Animations.Add(new ShapeAnimation { ShapeId = 7, Preset = AnimationPreset.Fade, DurationMs = 400 });
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(deck, stream);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var entry = zip.GetEntry("ppt/slides/slide1.xml")!;
            XDocument doc;
            using (var input = entry.Open()) doc = XDocument.Load(input);
            var timing = doc.Descendants(P + "cTn").Single(t =>
                t.Element(P + "childTnLst")?.Elements(P + "set").Any() == true);
            timing.Element(P + "childTnLst")!.AddFirst(XElement.Parse("""
                <p:animEffect xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" filter="fade" transition="in">
                  <p:cBhvr><p:cTn id="9000" dur="400"/><p:tgtEl><p:spTgt spid="7"/></p:tgtEl></p:cBhvr>
                </p:animEffect>
                """));
            timing.Element(P + "childTnLst")!.AddBeforeSelf(XElement.Parse(Iterator));
            entry.Delete();
            using var output = zip.CreateEntry("ppt/slides/slide1.xml").Open();
            doc.Save(output);
        }
        var imported = PptxPackageReader.Read(new MemoryStream(stream.ToArray()));
        var animation = Assert.Single(imported.Slides[0].Animations);
        var shape = imported.Slides[0].Shapes.Single(s => s.Id == 7);
        Assert.NotNull(SlideShowWordFadePlanner.Plan(shape, animation));
        using var saved = new MemoryStream();
        PptxPackageWriter.Write(imported, saved);
        using (var zip = new ZipArchive(new MemoryStream(saved.ToArray()), ZipArchiveMode.Read))
        using (var reader = new StreamReader(zip.GetEntry("ppt/slides/slide1.xml")!.Open()))
            Assert.Contains(XDocument.Parse(reader.ReadToEnd()).Descendants(P + "animEffect"),
                e => (string?)e.Attribute("filter") == "fade");
        var again = PptxPackageReader.Read(new MemoryStream(saved.ToArray()));
        Assert.Equal("wd", (string?)XElement.Parse(again.Slides[0].Animations.Single().PreservedIterationXml!).Attribute("type"));
        animation.PreservedIterationXml = Iterator.Replace("wd", "lt");
        Assert.Null(SlideShowWordFadePlanner.Plan(shape, animation));
        Assert.Null(Assert.Single(SlideShowAnimationOverlayPlanner.Build(imported, imported.Slides[0]).Shapes).WordFade);
    }

    [Theory]
    [InlineData("letters")]
    [InlineData("backwards")]
    [InlineData("malformed")]
    [InlineData("unicode")]
    [InlineData("paragraphs")]
    [InlineData("measurement")]
    public void UnsupportedOrUnmeasurableWordFadeUsesWholeShapeFallback(string caseName)
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var shape = slide.Shapes.Single(s => s.Id == 7);
        var animation = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance,
            Preset = AnimationPreset.Fade, DurationMs = 400, PreservedIterationXml = Iterator };
        switch (caseName)
        {
            case "letters": animation.PreservedIterationXml = Iterator.Replace("wd", "lt"); break;
            case "backwards": animation.PreservedIterationXml = Iterator.Replace("type=\"wd\"", "type=\"wd\" backwards=\"invalid\""); break;
            case "malformed": animation.PreservedIterationXml = "<broken"; break;
            case "unicode": shape.TextBody!.Paragraphs[0].Runs[0].Text = "Cafe\u0301 words"; break;
            case "paragraphs": shape.TextBody!.Paragraphs.Add(new Paragraph { BulletKind = BulletKind.Char, Runs = { new Run { Text = "Next" } } }); break;
        }
        slide.Animations.Add(animation);
        var plan = SlideShowAnimationOverlayPlanner.Build(deck, slide);
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var suppressed = new HashSet<uint>();
        var elements = new List<SlideShowAnimationOverlayElementPlan>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(plan, _ => new object(),
            (_, element) => { elements.Add(element); return new object(); }, _ => { }, targets, suppressed,
            measureCharacters: (_, _, _) => null);
        Assert.Contains(7u, suppressed);
        Assert.Contains(elements, e => e.TargetKind == SlideShowAnimationPlaybackTargetKind.Primary && e.InitialOpacity == 0);
        var step = Assert.Single(SlideShowController.BuildSteps(slide));
        var operation = Assert.Single(SlideShowAnimationStepRendererPlanner.BuildOperations(step, deck, targets.BuildAvailability()));
        Assert.Equal(SlideShowAnimationPlaybackTargetKind.Primary, operation.TargetKind);
        Assert.Equal(SlideShowShapeAnimationEffectKind.Fade, operation.Playback.EffectKind);
        Assert.NotNull(targets.Resolve(operation));

        var noTargets = new SlideShowAnimationTargetRegistry<object>();
        var fallback = Assert.Single(SlideShowAnimationStepRendererPlanner.BuildOperations(step, deck, noTargets.BuildAvailability()));
        Assert.Equal(SlideShowAnimationPlaybackTargetKind.Fallback, fallback.TargetKind);
        Assert.True(fallback.FallbackVisibility!.SuppressAtStart);
        Assert.False(fallback.FallbackVisibility.SuppressAtCompletion);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterPreviousUsesActualWordOverlayAvailabilityAcrossRedraws(bool autoPlay)
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var fade = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance,
            Trigger = autoPlay ? AnimationTrigger.WithPrevious : AnimationTrigger.OnClick,
            Preset = AnimationPreset.Fade, DurationMs = 400, PreservedIterationXml = Iterator };
        slide.Animations.Add(fade);
        slide.Animations.Add(new ShapeAnimation { ShapeId = 8, Trigger = AnimationTrigger.AfterPrevious, DurationMs = 100 });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 9, Trigger = AnimationTrigger.AfterPrevious, DurationMs = 100 });
        var controller = new SlideShowController(deck.Slides, 0);

        SlideShowAnimationPlaybackTargetAvailability Materialize(bool measurable)
        {
            var targets = new SlideShowAnimationTargetRegistry<object>();
            SlideShowAnimationOverlayMaterializer.Materialize<object, object>(
                SlideShowAnimationOverlayPlanner.Build(deck, slide), _ => new object(), (_, _) => new object(),
                _ => { }, targets, new HashSet<uint>(),
                measureCharacters: (_, start, end) => measurable
                    ? [new LayoutRect(start * 10, 0, (end - start + 1) * 10, 20)] : null);
            return targets.BuildAvailability();
        }

        void Check(int second, int third)
        {
            var entries = Assert.Single(controller.CurrentSteps).Entries;
            Assert.Equal(second, entries[1].StartDelayMs);
            Assert.Equal(third, entries[2].StartDelayMs);
        }

        // A controller has no measured targets until the display host prepares them.
        Check(400, 500);
        controller.ReconcileWordFadeTiming(Materialize(false));
        Check(400, 500);
        controller.ReconcileWordFadeTiming(Materialize(true));
        Check(800, 900);
        controller.ReconcileWordFadeTiming(Materialize(false));
        Check(400, 500);
        var played = autoPlay ? controller.ConsumeEntryAutoPlayStep()
            : Assert.IsType<AdvanceResult.PlayStep>(controller.Advance()).Step;
        Assert.NotNull(played);
        Assert.Equal(400, played.Entries[1].StartDelayMs);
        Assert.Equal(500, played.Entries[2].StartDelayMs);
        Assert.Equal(1, controller.PendingStepIndex);
        controller.ReconcileWordFadeTiming(Materialize(true));
        Assert.Equal(1, controller.PendingStepIndex);
        Check(800, 900);
    }

    [Fact]
    public void PreviewAfterFallbackRetainsAuthoredTimingForLaterMaterialization()
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var fade = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance,
            Preset = AnimationPreset.Fade, DurationMs = 400, PreservedIterationXml = Iterator };
        slide.Animations.Add(fade);
        slide.Animations.Add(new ShapeAnimation { ShapeId = 8, Trigger = AnimationTrigger.AfterPrevious, DurationMs = 100 });
        var controller = new SlideShowController(deck.Slides, 0);
        Assert.True(controller.StartAtAnimationIndex(0));
        Assert.Equal(400, Assert.Single(controller.CurrentSteps).Entries[1].StartDelayMs);
        var targets = new SlideShowAnimationTargetRegistry<object>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(
            SlideShowAnimationOverlayPlanner.Build(deck, slide), _ => new object(), (_, _) => new object(),
            _ => { }, targets, new HashSet<uint>(),
            measureCharacters: (_, start, end) => [new LayoutRect(start * 10, 0, (end - start + 1) * 10, 20)]);
        controller.ReconcileWordFadeTiming(targets.BuildAvailability());
        var step = Assert.IsType<AdvanceResult.PlayStep>(controller.Advance()).Step;
        Assert.Equal(800, step.Entries[1].StartDelayMs);
    }

    [Fact]
    public void PreviewAcrossClickStepsDoesNotShortenReconciledTimingTwice()
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        slide.Shapes.Add(new SlideShape { Id = 9, Kind = SlideShapeKind.AutoShape,
            ExtentCxEmu = 500 * 9525, ExtentCyEmu = 100 * 9525,
            TextBody = new TextBody { Paragraphs = { new Paragraph { Runs = { new Run { Text = "First two words" } } } } } });
        foreach (uint id in new uint[] { 7, 9 })
        {
            slide.Animations.Add(new ShapeAnimation { ShapeId = id, Kind = AnimationKind.Entrance,
                Preset = AnimationPreset.Fade, Trigger = AnimationTrigger.OnClick,
                DurationMs = 400, PreservedIterationXml = Iterator });
            slide.Animations.Add(new ShapeAnimation { ShapeId = id + 1, Trigger = AnimationTrigger.AfterPrevious, DurationMs = 100 });
        }

        SlideShowAnimationPlaybackTargetAvailability Materialize(bool measurable)
        {
            var targets = new SlideShowAnimationTargetRegistry<object>();
            SlideShowAnimationOverlayMaterializer.Materialize<object, object>(
                SlideShowAnimationOverlayPlanner.Build(deck, slide), _ => new object(), (_, _) => new object(),
                _ => { }, targets, new HashSet<uint>(),
                measureCharacters: (_, start, end) => measurable
                    ? [new LayoutRect(start * 10, 0, (end - start + 1) * 10, 20)] : null);
            return targets.BuildAvailability();
        }

        var controller = new SlideShowController(deck.Slides, 0);
        controller.ReconcileWordFadeTiming(Materialize(false));
        Assert.True(controller.StartAtAnimationIndex(0));
        var first = Assert.IsType<AdvanceResult.PlayStep>(controller.Advance()).Step;
        Assert.Equal(400, first.Entries[1].StartDelayMs);

        foreach (bool measurable in new[] { true, false, false, true, false, true })
        {
            controller.ReconcileWordFadeTiming(Materialize(measurable));
            Assert.Equal(1, controller.PendingStepIndex);
            Assert.Equal(measurable ? 800 : 400, controller.CurrentSteps[1].Entries[1].StartDelayMs);
        }
        var second = Assert.IsType<AdvanceResult.PlayStep>(controller.Advance()).Step;
        Assert.Equal(800, second.Entries[1].StartDelayMs);
    }
}
