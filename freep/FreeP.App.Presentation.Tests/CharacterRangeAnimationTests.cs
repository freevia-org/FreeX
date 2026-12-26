using System.IO.Compression;
using System.Xml.Linq;
using FreeP.App.Compositor;
using FreeP.Core.IO;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class CharacterRangeAnimationTests
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";

    private static Presentation CreatePresentation(bool motion = false)
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape { Id = 7 });
        var path = new MotionPath();
        path.Segments.Add(MotionPathSegment.MoveTo(0, 0));
        path.Segments.Add(MotionPathSegment.LineTo(1, 0));
        presentation.Slides[0].Animations.Add(new ShapeAnimation
        {
            ShapeId = 7, Kind = motion ? AnimationKind.Motion : AnimationKind.Entrance,
            Preset = AnimationPreset.Fade, Motion = motion ? path : null,
            CharacterRangeStart = 2, CharacterRangeEnd = 8
        });
        return presentation;
    }

    [Fact]
    public void CharacterRangeSurvivesCloneAndPackageRoundTrip()
    {
        var presentation = CreatePresentation();
        var clone = SlideCloner.CloneSlide(presentation.Slides[0]).Animations.Single();
        clone.CharacterRangeStart.Should().Be(2u);
        clone.CharacterRangeEnd.Should().Be(8u);
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        using (var zip = new ZipArchive(new MemoryStream(stream.ToArray()), ZipArchiveMode.Read))
        using (var reader = new StreamReader(zip.GetEntry("ppt/slides/slide1.xml")!.Open()))
        {
            var xml = XDocument.Parse(reader.ReadToEnd());
            // Native Fade writes a visibility set and an animEffect, each targeting the range.
            var ranges = xml.Descendants(P + "charRg").ToArray();
            ranges.Should().NotBeEmpty();
            ranges.Should().OnlyContain(range => range.Attribute("st")!.Value == "2" && range.Attribute("end")!.Value == "8");
        }
        var loaded = PptxPackageReader.Read(new MemoryStream(stream.ToArray()));
        var animation = loaded.Slides[0].Animations.Single();
        animation.CharacterRangeStart.Should().Be(2u);
        animation.CharacterRangeEnd.Should().Be(8u);
        animation.ParagraphRangeStart.Should().BeNull();
        using var second = new MemoryStream();
        PptxPackageWriter.Write(loaded, second);
        PptxPackageReader.Read(new MemoryStream(second.ToArray())).Slides[0].Animations.Single()
            .CharacterRangeEnd.Should().Be(8u);
    }

    private static Presentation ReadTarget(string element, string start, string end, bool motion = false)
    {
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(CreatePresentation(motion), stream);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("ppt/slides/slide1.xml")!;
            XDocument xml;
            using (var input = entry.Open()) xml = XDocument.Load(input);
            foreach (var range in xml.Descendants(P + "charRg"))
            {
                range.Name = P + element;
                range.SetAttributeValue("st", start);
                range.SetAttributeValue("end", end);
            }
            entry.Delete();
            using var output = zip.CreateEntry("ppt/slides/slide1.xml").Open();
            xml.Save(output);
        }
        return PptxPackageReader.Read(new MemoryStream(stream.ToArray()));
    }

    [Theory]
    [InlineData("charRg", "2", "8", true)]
    [InlineData("pRg", "1", "2", true)]
    [InlineData("charRg", "bad", "8", false)]
    [InlineData("charRg", "9", "2", false)]
    public void MotionTextTargetsRoundTripWithoutBroadening(string element, string start, string end, bool valid)
    {
        var loaded = ReadTarget(element, start, end, motion: true);
        var animation = loaded.Slides[0].Animations.Single();
        animation.Kind.Should().Be(AnimationKind.Motion);
        if (!valid)
            animation.PreservedTextTargetXml.Should().NotBeNull();
        else if (element == "charRg")
            animation.CharacterRangeStart.Should().Be(2u);
        else
            animation.ParagraphRangeStart.Should().Be(1u);

        using var output = new MemoryStream();
        PptxPackageWriter.Write(loaded, output);
        var again = PptxPackageReader.Read(new MemoryStream(output.ToArray()));
        var copy = again.Slides[0].Animations.Single();
        (copy.ParagraphRangeStart, copy.ParagraphRangeEnd, copy.CharacterRangeStart, copy.CharacterRangeEnd)
            .Should().Be((animation.ParagraphRangeStart, animation.ParagraphRangeEnd, animation.CharacterRangeStart, animation.CharacterRangeEnd));
        if (!valid)
            XElement.Parse(copy.PreservedTextTargetXml!).Elements().Single().Attribute("st")!.Value.Should().Be(start);
        if (!valid || element == "charRg")
        {
            SlideShowAnimationOverlayPlanner.Build(again, again.Slides[0]).Shapes.Should().BeEmpty();
            if (!valid)
                SlideShowController.BuildSteps(again.Slides[0]).Should().BeEmpty();
            else
                SlideShowController.BuildSteps(again.Slides[0]).Should().ContainSingle();
            var targets = new SlideShowAnimationTargetRegistry<object>();
            targets.Register(7, SlideShowAnimationPlaybackTargetKind.Primary, new object());
            SlideShowAnimationStepRendererPlanner.BuildOperations(
                new AnimationStep([new AnimationEntry(copy, 0)]), again, targets.BuildAvailability()).Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData("pRg", " +1 ", "\t+2\n", 1u, 2u)]
    [InlineData("charRg", " +1 ", "\t+2\n", 1u, 2u)]
    [InlineData("pRg", "2147483648", "4294967295", 2147483648u, 4294967295u)]
    [InlineData("charRg", "2147483648", "4294967295", 2147483648u, 4294967295u)]
    public void XmlUnsignedIndicesAcceptLexicalFormsAndFullRange(string element, string start, string end, uint expectedStart, uint expectedEnd)
    {
        var loaded = ReadTarget(element, start, end);
        var animation = loaded.Slides[0].Animations.Single();
        animation.PreservedTextTargetXml.Should().BeNull();
        if (element == "pRg")
        {
            animation.ParagraphRangeStart.Should().Be(expectedStart);
            animation.ParagraphRangeEnd.Should().Be(expectedEnd);
        }
        else
        {
            animation.CharacterRangeStart.Should().Be(expectedStart);
            animation.CharacterRangeEnd.Should().Be(expectedEnd);
        }
        using var output = new MemoryStream();
        PptxPackageWriter.Write(loaded, output);
        var again = PptxPackageReader.Read(new MemoryStream(output.ToArray())).Slides[0].Animations.Single();
        (again.ParagraphRangeStart, again.ParagraphRangeEnd, again.CharacterRangeStart, again.CharacterRangeEnd)
            .Should().Be((animation.ParagraphRangeStart, animation.ParagraphRangeEnd, animation.CharacterRangeStart, animation.CharacterRangeEnd));
    }

    [Theory]
    [InlineData("charRg", "bad", "3")]
    [InlineData("charRg", "5", "2")]
    [InlineData("charRg", "-1", "3")]
    [InlineData("charRg", "0", "4294967296")]
    [InlineData("pRg", "0", "bad")]
    [InlineData("pRg", "-1", "3")]
    [InlineData("pRg", "0", "4294967296")]
    [InlineData("other", "0", "1")]
    public void MalformedTargetsRemainScopedAndAreNotPlayedAsWholeShapes(string element, string start, string end)
    {
        var loaded = ReadTarget(element, start, end);
        var animation = loaded.Slides[0].Animations.Single();
        animation.PreservedTextTargetXml.Should().NotBeNull();
        animation.ParagraphRangeStart.Should().BeNull();
        animation.CharacterRangeStart.Should().BeNull();
        var clone = SlideCloner.CloneSlide(loaded.Slides[0]).Animations.Single();
        clone.PreservedTextTargetXml.Should().Be(animation.PreservedTextTargetXml);
        using var second = new MemoryStream();
        PptxPackageWriter.Write(loaded, second);
        var again = PptxPackageReader.Read(new MemoryStream(second.ToArray())).Slides[0].Animations.Single();
        again.PreservedTextTargetXml.Should().NotBeNull();
        XElement.Parse(again.PreservedTextTargetXml!).Elements().Single().Name.Should().Be(P + element);
        SlideShowAnimationOverlayPlanner.Build(loaded, loaded.Slides[0]).Shapes.Should().BeEmpty();
    }

    [Fact]
    public void CharacterTargetsDoNotSuppressOrAnimateWholeShape()
    {
        var presentation = CreatePresentation();
        var slide = presentation.Slides[0];
        SlideShowAnimationOverlayPlanner.Build(presentation, slide).Shapes.Should().BeEmpty();
        var targets = new SlideShowAnimationTargetRegistry<object>();
        targets.Register(7, SlideShowAnimationPlaybackTargetKind.Primary, new object());
        var step = new AnimationStep([new AnimationEntry(slide.Animations[0], 0)]);
        SlideShowAnimationStepRendererPlanner.BuildOperations(step, presentation, targets.BuildAvailability())
            .Should().BeEmpty();

        var whole = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Pulse };
        slide.Animations.Add(whole);
        var plan = SlideShowAnimationOverlayPlanner.Build(presentation, slide).Shapes.Single();
        plan.InitialOpacity.Should().Be(1);
        plan.SuppressBaseShape.Should().BeFalse();
        var mixed = new AnimationStep([new AnimationEntry(slide.Animations[0], 0), new AnimationEntry(whole, 0)]);
        SlideShowAnimationStepRendererPlanner.BuildOperations(mixed, presentation, targets.BuildAvailability())
            .Should().ContainSingle().Which.Playback.Animation.Should().BeSameAs(whole);
    }

    [Fact]
    public void UnsupportedTargetsAreNotRenderedButPreserveMainAndInteractiveTiming()
    {
        static ShapeAnimation Anim(AnimationTrigger trigger, int duration, int delay = 0, bool unsupported = false, uint? triggerId = null) =>
            new()
            {
                ShapeId = 7, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Pulse,
                Trigger = trigger, DurationMs = duration, DelayMs = delay, TriggerShapeId = triggerId,
                CharacterRangeStart = unsupported ? 0u : null,
                CharacterRangeEnd = null,
                RepeatIndefinitely = unsupported
            };

        static ShapeAnimation[] Chain(uint? triggerId) =>
        [
            Anim(AnimationTrigger.OnClick, 500, unsupported: true, triggerId: triggerId),
            Anim(AnimationTrigger.OnClick, 100, 10, triggerId: triggerId),
            Anim(AnimationTrigger.WithPrevious, 900, unsupported: true, triggerId: triggerId),
            Anim(AnimationTrigger.AfterPrevious, 200, 20, triggerId: triggerId),
            Anim(AnimationTrigger.OnClick, 800, unsupported: true, triggerId: triggerId),
            Anim(AnimationTrigger.WithPrevious, 700, unsupported: true, triggerId: triggerId),
            Anim(AnimationTrigger.AfterPrevious, 100, 30, triggerId: triggerId),
            Anim(AnimationTrigger.OnClick, 100, triggerId: triggerId)
        ];

        static void AssertSteps(IReadOnlyList<AnimationStep> steps, ShapeAnimation[] chain)
        {
            steps.Should().HaveCount(3);
            steps[0].Entries.Select(e => e.Animation).Should().Equal(chain[1], chain[3]);
            steps[0].Entries.Select(e => e.StartDelayMs).Should().Equal(10, 130);
            steps[1].Entries.Should().ContainSingle().Which.Animation.Should().BeSameAs(chain[6]);
            steps[1].Entries[0].StartDelayMs.Should().Be(int.MaxValue,
                "the skipped click repeats indefinitely and freezes its AfterPrevious successor");
            steps[2].Entries.Should().ContainSingle().Which.Animation.Should().BeSameAs(chain[7]);
        }

        var main = Chain(null);
        var interactive = Chain(99);
        var slide = new Slide();
        foreach (var animation in main.Concat(interactive))
            slide.Animations.Add(animation);
        var controller = new SlideShowController([slide], 0);
        AssertSteps(controller.CurrentSteps, main);
        AssertSteps(controller.FireTrigger(99), interactive);
        AssertSteps(SlideShowController.BuildTriggerSteps(interactive), interactive);
        controller.StartAtAnimationIndex(0).Should().BeFalse();
        controller.StartAtAnimationIndex(main.Length).Should().BeFalse();
        SlideShowController.BuildTriggerSteps([main[0], interactive[0]]).Should().BeEmpty();
    }

    [Fact]
    public void DroppedInitialClickDoesNotPromoteAfterPreviousToEntryAutoplay()
    {
        static Slide MakeSlide(uint? triggerId)
        {
            var slide = new Slide();
            slide.Animations.Add(new ShapeAnimation
            {
                ShapeId = 7, TriggerShapeId = triggerId, Trigger = AnimationTrigger.OnClick,
                CharacterRangeStart = 0
            });
            slide.Animations.Add(new ShapeAnimation
            {
                ShapeId = 8, TriggerShapeId = triggerId, Trigger = AnimationTrigger.AfterPrevious
            });
            return slide;
        }

        var main = new SlideShowController([MakeSlide(null)], 0);
        main.CurrentSteps.Should().ContainSingle().Which.RequiresClick.Should().BeTrue();
        main.ConsumeEntryAutoPlayStep().Should().BeNull();
        main.Advance().Should().BeOfType<AdvanceResult.PlayStep>();

        var interactive = new SlideShowController([MakeSlide(99)], 0);
        interactive.FireTrigger(99).Should().ContainSingle().Which.RequiresClick.Should().BeTrue();
        interactive.AdvanceTrigger(99).Should().NotBeNull();
    }

    [Fact]
    public void PlayFromSelectedAutoPlaysNonClickEntryWithinClickGroup()
    {
        var slide = new Slide();
        slide.Animations.Add(new ShapeAnimation { ShapeId = 1, Trigger = AnimationTrigger.OnClick });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 2, Trigger = AnimationTrigger.WithPrevious });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 3, Trigger = AnimationTrigger.AfterPrevious });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 4, TriggerShapeId = 99, Trigger = AnimationTrigger.OnClick });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 5, TriggerShapeId = 99, Trigger = AnimationTrigger.AfterPrevious });

        foreach (var index in new[] { 1, 2, 4 })
        {
            var controller = new SlideShowController([slide], 0);
            controller.StartAtAnimationIndex(index).Should().BeTrue();
            var preview = controller.ConsumeEntryAutoPlayStep();
            preview.Should().NotBeNull();
            preview!.Entries[0].Animation.Should().BeSameAs(slide.Animations[index]);
        }
        foreach (var index in new[] { 0, 3 })
        {
            var controller = new SlideShowController([slide], 0);
            controller.StartAtAnimationIndex(index).Should().BeTrue();
            controller.ConsumeEntryAutoPlayStep().Should().BeNull();
        }
    }

    [Fact]
    public void PlayFromSelectedRebasesOnlyThePreviewGroup()
    {
        foreach (uint? triggerId in new uint?[] { null, 99 })
        {
            var slide = new Slide();
            void Add(AnimationTrigger trigger, int duration, int delay) =>
                slide.Animations.Add(new ShapeAnimation
                {
                    ShapeId = (uint)(slide.Animations.Count + 1), TriggerShapeId = triggerId,
                    Trigger = trigger, DurationMs = duration, DelayMs = delay
                });
            Add(AnimationTrigger.OnClick, 100, 40);
            Add(AnimationTrigger.AfterPrevious, 200, 25);
            Add(AnimationTrigger.AfterPrevious, 100, 30);
            Add(AnimationTrigger.WithPrevious, 100, 500);
            Add(AnimationTrigger.OnClick, 100, 60);

            var controller = new SlideShowController([slide], 0);
            var original = triggerId is { } id ? controller.FireTrigger(id) : controller.CurrentSteps;
            original[0].Entries.Select(e => e.StartDelayMs).Should().Equal(40, 165, 395, 500);
            controller.StartAtAnimationIndex(1).Should().BeTrue();
            var preview = controller.ConsumeEntryAutoPlayStep();
            preview.Should().NotBeNull();
            preview!.Entries.Select(e => e.StartDelayMs).Should().Equal(0, 230, 335);
            controller.CurrentSteps[1].Entries[0].StartDelayMs.Should().Be(60);
            original[0].Entries.Select(e => e.StartDelayMs).Should().Equal(40, 165, 395, 500);

            var clickPreview = new SlideShowController([slide], 0);
            clickPreview.StartAtAnimationIndex(0).Should().BeTrue();
            clickPreview.CurrentSteps[0].Entries[0].StartDelayMs.Should().Be(0);
            clickPreview.ConsumeEntryAutoPlayStep().Should().BeNull();
        }
    }

    [Fact]
    public void PlayFromSelectedRebasesConcurrentOffsetsAgainstSelectedStart()
    {
        foreach (uint? triggerId in new uint?[] { null, 99 })
        {
            var slide = new Slide();
            void Add(AnimationTrigger trigger, int duration, int delay) =>
                slide.Animations.Add(new ShapeAnimation
                {
                    ShapeId = (uint)(slide.Animations.Count + 1), TriggerShapeId = triggerId,
                    Trigger = trigger, DurationMs = duration, DelayMs = delay
                });
            Add(AnimationTrigger.OnClick, 400, 40);
            Add(AnimationTrigger.AfterPrevious, 200, 60);
            Add(AnimationTrigger.WithPrevious, 100, 600);
            Add(AnimationTrigger.AfterPrevious, 100, 30);
            var controller = new SlideShowController([slide], 0);
            controller.StartAtAnimationIndex(1).Should().BeTrue();
            var preview = controller.ConsumeEntryAutoPlayStep();
            preview.Should().NotBeNull();
            preview!.Entries.Select(e => e.StartDelayMs).Should().Equal(0, 100, 230);
        }
    }

    [Fact]
    public void PlayFromSelectedRecomputesTimingAfterIndefinitePredecessor()
    {
        foreach (uint? triggerId in new uint?[] { null, 99 })
        foreach (var selectedRepeats in new[] { false, true })
        {
            var slide = new Slide();
            slide.Animations.Add(new ShapeAnimation
            {
                ShapeId = 1, TriggerShapeId = triggerId, Trigger = AnimationTrigger.OnClick,
                RepeatIndefinitely = true
            });
            slide.Animations.Add(new ShapeAnimation
            {
                ShapeId = 2, TriggerShapeId = triggerId, Trigger = AnimationTrigger.AfterPrevious,
                DurationMs = 200, DelayMs = 25, RepeatIndefinitely = selectedRepeats
            });
            slide.Animations.Add(new ShapeAnimation
            {
                ShapeId = 3, TriggerShapeId = triggerId, Trigger = AnimationTrigger.AfterPrevious, DelayMs = 30
            });
            var controller = new SlideShowController([slide], 0);
            var original = triggerId is { } id ? controller.FireTrigger(id) : controller.CurrentSteps;
            original[0].Entries.Select(e => e.StartDelayMs).Should().Equal(0, int.MaxValue, int.MaxValue);
            controller.StartAtAnimationIndex(1).Should().BeTrue();
            var preview = controller.ConsumeEntryAutoPlayStep();
            preview.Should().NotBeNull();
            preview!.Entries.Select(e => e.StartDelayMs).Should().Equal(0, selectedRepeats ? int.MaxValue : 230);
        }
    }

    [Fact]
    public void UnsupportedTriggerDoesNotInterceptSlideClicks()
    {
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 99, OffsetXEmu = 0, OffsetYEmu = 0,
            ExtentCxEmu = 914400, ExtentCyEmu = 914400
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 7, TriggerShapeId = 99, CharacterRangeStart = 0
        });
        SlideShowHostPlanner.HitTestTriggerShape(slide, new SlideShowPoint(48, 48)).Should().BeNull();
        slide.Animations.Add(new ShapeAnimation { ShapeId = 7, TriggerShapeId = 99 });
        SlideShowHostPlanner.HitTestTriggerShape(slide, new SlideShowPoint(48, 48)).Should().Be(99u);
    }
}
