using FreeP.App.Compositor;

namespace FreeP.App.Compositor.Tests;

public sealed class SlideShowAnimationRendererSessionTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(0.5, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    public void InstantPlaybackIgnoresRepeatCount(double count, bool reversed)
    {
        var presentation = new Presentation();
        var session = new SlideShowAnimationRendererSession(presentation);
        var plan = SlideShowPlaybackPlanner.PlanShapeAnimation(new ShapeAnimation
        {
            Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade,
            DurationMs = 0, RepeatCount = count, AutoReverse = true
        }, 12);
        var instant = session.ResolveInstantPlayback(plan);
        instant.DurationMs.Should().Be(0);
        instant.DelayMs.Should().Be(12);
        instant.RepeatIndefinitely.Should().BeFalse();
        instant.RepeatCount.Should().BeNull();
        instant.ToOpacity.Should().Be(reversed ? plan.FromOpacity : plan.ToOpacity);
    }

    [Fact]
    public void MixedGroupRoutesMaskedFontVariantsAndFillToIndependentTargets()
    {
        var presentation = new Presentation();
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42, Fill = new ShapeFill.Solid(SrgbColor.Black),
            Outline = new ShapeOutline.Visible(SrgbColor.Black),
            TextBody = new TextBody
            {
                Paragraphs =
                {
                    new Paragraph { Runs = { new Run { Text = "First", FontSizePt = 20 } } },
                    new Paragraph { Runs = { new Run { Text = "Second", FontSizePt = 20 } } }
                }
            }
        });
        const string ns = "http://schemas.openxmlformats.org/presentationml/2006/main";
        var bold = new ShapeAnimation
        {
            ShapeId = 42, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Bold
        };
        var size = new ShapeAnimation
        {
            ShapeId = 42, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Grow,
            PreservedNumericBehaviorXml = $"<p:anim xmlns:p=\"{ns}\" to=\"1.5\"><p:attrName>style.fontSize</p:attrName></p:anim>"
        };
        var fill = new ShapeAnimation { ShapeId = 42, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.ChangeFillColor };
        var range = new ShapeAnimation { ShapeId = 42, Kind = AnimationKind.Entrance, ParagraphRangeStart = 1, ParagraphRangeEnd = 1 };
        var line = LineColorAnimation(42, "FF0000");
        slide.Animations.AddRange([bold, size, fill, line, range]);
        var plan = SlideShowAnimationOverlayPlanner.Build(presentation, slide);
        var targets = new SlideShowAnimationTargetRegistry<AuxNode>();
        var roots = new List<AuxNode>();
        SlideShowAnimationOverlayMaterializer.Materialize<AuxNode, SlideShape>(
            plan, shape => shape, (shape, layer) => new AuxNode(shape, layer.TargetKind, layer.InitialOpacity),
            roots.Add, targets, new HashSet<uint>(),
            (_, opacity) => new AuxNode(null, SlideShowAnimationPlaybackTargetKind.Primary, opacity),
            (group, child) => group.Children.Add(child));

        var operations = SlideShowAnimationStepRendererPlanner.BuildOperations(
            new AnimationStep([new(bold, 0), new(size, 0), new(fill, 0), new(line, 0), new(range, 0)]),
            presentation, targets.BuildAvailability());
        var styles = operations.Where(op => op.TargetKind == SlideShowAnimationPlaybackTargetKind.FontStyle).ToArray();
        var sizes = operations.Where(op => op.TargetKind == SlideShowAnimationPlaybackTargetKind.FontSize).ToArray();
        styles.Should().HaveCount(2);
        sizes.Should().HaveCount(2);
        var styleNodes = styles.Select(op => targets.Resolve(op)!).ToArray();
        styleNodes.Should().OnlyHaveUniqueItems();
        styleNodes.Should().OnlyContain(node => node.Opacity == 0);
        styleNodes[0].Shape!.TextBody!.Paragraphs[1].Runs[0].Color!.Alpha.Should().Be(0);
        styleNodes[1].Shape!.TextBody!.Paragraphs[0].Runs[0].Color!.Alpha.Should().Be(0);
        styleNodes[1].Shape!.TextBody!.Paragraphs[1].Runs[0].Bold.Should().BeTrue();
        targets.Resolve(sizes[1])!.Shape!.TextBody!.Paragraphs[1].Runs[0].FontSizePt.Should().Be(30);
        var fillOp = operations.Should().ContainSingle(op => op.TargetKind == SlideShowAnimationPlaybackTargetKind.Fill).Which;
        targets.Resolve(fillOp)!.Shape!.TextBody.Should().BeNull();
        var lineOp = operations.Should().ContainSingle(op => op.TargetKind == SlideShowAnimationPlaybackTargetKind.Line).Which;
        targets.Resolve(lineOp)!.Shape!.TextBody.Should().BeNull();
        targets.Resolve(lineOp)!.Shape!.Fill.Should().BeNull();
        targets.Resolve(lineOp)!.Shape!.Outline.Should().BeOfType<ShapeOutline.Visible>();
        var rangeOp = operations.Should().ContainSingle(op => op.TargetKind == SlideShowAnimationPlaybackTargetKind.ParagraphRange).Which;
        var rangeGroup = targets.Resolve(rangeOp)!;
        rangeGroup.Opacity.Should().Be(0);
        rangeGroup.Children.Should().Contain(styleNodes[1]);
        var root = roots.Should().ContainSingle().Which;
        var fillIndex = root.Children.IndexOf(targets.Resolve(fillOp)!);
        var lineIndex = root.Children.IndexOf(targets.Resolve(lineOp)!);
        var textIndex = root.Children.FindIndex(node => node.Kind is null && node.Shape?.TextBody is not null);
        fillIndex.Should().BeGreaterThan(0);
        lineIndex.Should().BeGreaterThan(0);
        textIndex.Should().BeGreaterThan(Math.Max(fillIndex, lineIndex));
        root.Children.IndexOf(rangeGroup).Should().BeGreaterThan(textIndex);
        root.Children[0].Shape!.TextBody.Should().BeNull();
        root.Children[textIndex].Shape!.Fill.Should().BeNull();
        root.Children[textIndex].Shape!.Outline.Should().BeNull();
    }

    [Theory]
    [InlineData(AnimationKind.Emphasis, AnimationPreset.Pulse, 1)]
    [InlineData(AnimationKind.Emphasis, AnimationPreset.Bold, 1)]
    [InlineData(AnimationKind.Emphasis, AnimationPreset.ColorWave, 1)]
    [InlineData(AnimationKind.Entrance, AnimationPreset.Wipe, 0)]
    public void MixedWholeEffectsKeepParagraphEntrancesAddressable(
        AnimationKind kind, AnimationPreset preset, double parentOpacity)
    {
        var presentation = new Presentation();
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            TextBody = new TextBody
            {
                Paragraphs =
                {
                    new Paragraph { Runs = { new Run { Text = "First" } } },
                    new Paragraph { Runs = { new Run { Text = "Second" } } }
                }
            }
        });
        var whole = new ShapeAnimation { ShapeId = 42, Kind = kind, Preset = preset };
        var range = new ShapeAnimation
        {
            ShapeId = 42, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade,
            ParagraphRangeStart = 1, ParagraphRangeEnd = 1
        };
        slide.Animations.Add(whole);
        slide.Animations.Add(range);
        var plan = SlideShowAnimationOverlayPlanner.Build(presentation, slide);
        var shapePlan = plan.Shapes.Should().ContainSingle().Which;
        shapePlan.GroupWholeShape.Should().BeTrue();
        shapePlan.InitialOpacity.Should().Be(parentOpacity);
        shapePlan.ParagraphRangeShapes.Should().ContainSingle().Which.InitialOpacity.Should().Be(0);
        shapePlan.ParagraphBackgroundShape!.TextBody!.Paragraphs[1].Runs[0].Color!.Alpha.Should().Be(0);

        var roots = new List<LayerNode>();
        var targets = new SlideShowAnimationTargetRegistry<LayerNode>();
        SlideShowAnimationOverlayMaterializer.Materialize<LayerNode, RenderedBitmap>(
            plan, shape => new RenderedBitmap(shape.Id),
            (_, layer) => new LayerNode(layer.TargetKind), roots.Add, targets, new HashSet<uint>(),
            (_, _) => new LayerNode(SlideShowAnimationPlaybackTargetKind.Primary),
            (group, child) => group.Children.Add(child));
        var root = roots.Should().ContainSingle().Which;
        var operations = SlideShowAnimationStepRendererPlanner.BuildOperations(
            new AnimationStep([new AnimationEntry(whole, 0), new AnimationEntry(range, 0)]),
            presentation, targets.BuildAvailability());
        var wholeOperations = operations.Where(op => ReferenceEquals(op.Playback.Animation, whole)).ToArray();
        if (preset == AnimationPreset.Bold)
            wholeOperations.Select(op => op.TargetKind).Should().Equal(
                SlideShowAnimationPlaybackTargetKind.FontStyle, SlideShowAnimationPlaybackTargetKind.FontStyle);
        else
            targets.Resolve(wholeOperations.Should().ContainSingle().Which).Should().BeSameAs(root);
        var rangeOperation = operations.Should().ContainSingle(op => op.TargetKind == SlideShowAnimationPlaybackTargetKind.ParagraphRange).Which;
        root.Children.Should().Contain(targets.Resolve(rangeOperation)!);
    }

    [Theory]
    [InlineData(2u, 3u)]
    [InlineData(uint.MaxValue, uint.MaxValue)]
    [InlineData(1u, 0u)]
    public void InvalidParagraphTargetsNeverSuppressOrAnimateTheWholeShape(uint start, uint end)
    {
        var presentation = new Presentation();
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            TextBody = new TextBody { Paragraphs = { new Paragraph(), new Paragraph() } }
        });
        var invalid = new ShapeAnimation
        {
            ShapeId = 42, Kind = AnimationKind.Entrance,
            ParagraphRangeStart = start, ParagraphRangeEnd = end
        };
        slide.Animations.Add(invalid);
        SlideShowAnimationOverlayPlanner.Build(presentation, slide).Shapes.Should().BeEmpty();

        var valid = new ShapeAnimation
        {
            ShapeId = 42, Kind = AnimationKind.Entrance,
            ParagraphRangeStart = 0, ParagraphRangeEnd = 0
        };
        slide.Animations.Add(valid);
        var plan = SlideShowAnimationOverlayPlanner.Build(presentation, slide).Shapes.Should().ContainSingle().Which;
        plan.ParagraphRangeShapes.Should().ContainSingle().Which.Animation.Should().BeSameAs(valid);
        var targets = new SlideShowAnimationTargetRegistry<LayerNode>();
        SlideShowAnimationOverlayMaterializer.Materialize<LayerNode, RenderedBitmap>(
            new SlideShowAnimationOverlayPlan([plan]), shape => new RenderedBitmap(shape.Id),
            (_, layer) => new LayerNode(layer.TargetKind), _ => { }, targets, new HashSet<uint>(),
            (_, _) => new LayerNode(SlideShowAnimationPlaybackTargetKind.Primary),
            (group, child) => group.Children.Add(child));
        var operations = SlideShowController.BuildSteps(slide)
            .SelectMany(step => SlideShowAnimationStepRendererPlanner.BuildOperations(step, presentation, targets.BuildAvailability()))
            .ToArray();
        operations.Should().ContainSingle().Which.TargetKind.Should().Be(SlideShowAnimationPlaybackTargetKind.ParagraphRange);
    }

    [Theory]
    [InlineData(AnimationKind.Entrance, AnimationPreset.Fade)]
    [InlineData(AnimationKind.Motion, AnimationPreset.Appear)]
    [InlineData(AnimationKind.Exit, AnimationPreset.Fade)]
    public void MixedWholeAndParagraphTargetsMaterializeAsNestedLayers(
        AnimationKind wholeKind, AnimationPreset preset)
    {
        var presentation = new Presentation();
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            TextBody = new TextBody
            {
                Paragraphs =
                {
                    new Paragraph { Runs = { new Run { Text = "First" } } },
                    new Paragraph { Runs = { new Run { Text = "Second" } } }
                }
            }
        });
        var whole = new ShapeAnimation
        {
            ShapeId = 42, Kind = wholeKind, Preset = preset,
            Trigger = AnimationTrigger.OnClick, DurationMs = 500
        };
        var range = new ShapeAnimation
        {
            ShapeId = 42, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade,
            Trigger = AnimationTrigger.AfterPrevious, DurationMs = 200, DelayMs = 30,
            ParagraphRangeStart = 1, ParagraphRangeEnd = 1
        };
        slide.Animations.Add(whole);
        slide.Animations.Add(range);
        var plan = SlideShowAnimationOverlayPlanner.Build(presentation, slide);
        var shapePlan = plan.Shapes.Should().ContainSingle().Which;
        shapePlan.GroupWholeShape.Should().BeTrue();
        shapePlan.InitialOpacity.Should().Be(wholeKind == AnimationKind.Exit ? 1 : 0);

        var roots = new List<LayerNode>();
        var targets = new SlideShowAnimationTargetRegistry<LayerNode>();
        var suppressed = new HashSet<uint>();
        SlideShowAnimationOverlayMaterializer.Materialize<LayerNode, RenderedBitmap>(
            plan, shape => new RenderedBitmap(shape.Id),
            (_, layer) => new LayerNode(layer.TargetKind),
            roots.Add, targets, suppressed,
            (_, _) => new LayerNode(SlideShowAnimationPlaybackTargetKind.Primary),
            (group, child) => group.Children.Add(child));

        var root = roots.Should().ContainSingle().Which;
        root.Children.Select(child => child.Kind).Should().Equal(null, SlideShowAnimationPlaybackTargetKind.ParagraphRange);
        suppressed.Should().Contain(42u);
        targets.CanRevealBase(42).Should().BeFalse();
        var step = SlideShowController.BuildSteps(slide).Should().ContainSingle().Which;
        step.Entries[1].StartDelayMs.Should().Be(530);
        var operations = SlideShowAnimationStepRendererPlanner.BuildOperations(step, presentation, targets.BuildAvailability());
        operations.Select(op => op.TargetKind).Should().Equal(
            SlideShowAnimationPlaybackTargetKind.Primary, SlideShowAnimationPlaybackTargetKind.ParagraphRange);
        targets.Resolve(operations[0]).Should().BeSameAs(root);
        targets.Resolve(operations[1]).Should().BeSameAs(root.Children[1]);
    }

    [Fact]
    public void PartialParagraphTargetKeepsLayoutAndRoutesOnlyItsRange()
    {
        var presentation = new Presentation();
        var slide = new Slide();
        var shape = new SlideShape
        {
            Id = 42,
            TextBody = new TextBody
            {
                Paragraphs =
                {
                    new Paragraph { Runs = { new Run { Text = "First" } } },
                    new Paragraph { Runs = { new Run { Text = "Second" } } },
                    new Paragraph { Runs = { new Run { Text = "Third" } } }
                }
            }
        };
        slide.Shapes.Add(shape);
        var animation = new ShapeAnimation
        {
            ShapeId = 42, Kind = AnimationKind.Entrance,
            ParagraphRangeStart = 1, ParagraphRangeEnd = 1
        };
        slide.Animations.Add(animation);
        var plan = SlideShowAnimationOverlayPlanner.Build(presentation, slide).Shapes.Single();
        var range = plan.ParagraphRangeShapes.Should().ContainSingle().Which.Shape;
        var background = plan.ParagraphBackgroundShape!;
        range.TextBody!.Paragraphs.Should().HaveCount(3);
        background.TextBody!.Paragraphs.Should().HaveCount(3);
        range.TextBody.Paragraphs[0].Runs[0].Color!.Alpha.Should().Be(0);
        range.TextBody.Paragraphs[0].Runs[0].TextFill.Should().BeOfType<ShapeFill.Solid>()
            .Which.Color.Alpha.Should().Be(0);
        range.TextBody.Paragraphs[1].Runs[0].Color.Should().BeNull();
        background.TextBody.Paragraphs[0].Runs[0].Color.Should().BeNull();
        background.TextBody.Paragraphs[1].Runs[0].Color!.Alpha.Should().Be(0);
        shape.TextBody!.Paragraphs[1].Runs[0].Color.Should().BeNull();
    }

    [Fact]
    public void OverlayPlanOwnsInitialVisibilityAndBaseSuppression()
    {
        var presentation = new Presentation();
        var slide = new Slide();
        slide.Shapes.AddRange([
            new SlideShape { Id = 1 },
            new SlideShape { Id = 2 },
            new SlideShape { Id = 3 },
            new SlideShape
            {
                Id = 4,
                Fill = new ShapeFill.Solid(SrgbColor.FromRgb(0x4472C4))
            }
        ]);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1,
            Kind = AnimationKind.Entrance,
            Preset = AnimationPreset.Fade
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 2,
            Kind = AnimationKind.Entrance,
            Preset = AnimationPreset.Appear,
            TriggerShapeId = 99
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 3,
            Kind = AnimationKind.Emphasis,
            Preset = AnimationPreset.Pulse
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 4,
            Kind = AnimationKind.Emphasis,
            Preset = AnimationPreset.ChangeFillColor
        });
        presentation.Slides.Add(slide);

        var plan = new SlideShowAnimationRendererSession(presentation).PlanOverlay(slide);

        plan.Shapes.Select(shape => shape.ShapeId).Should().Equal(1u, 2u, 3u, 4u);
        plan.Shapes.Select(shape => shape.InitialOpacity).Should().Equal(0, 1, 1, 1);
        plan.Shapes.Select(shape => shape.SuppressBaseShape).Should().Equal(true, true, false, false);
        var fillLayer = plan.Shapes.Single(shape => shape.ShapeId == 4).AuxiliaryLayers
            .Should().ContainSingle().Which;
        fillLayer.TargetKind.Should().Be(SlideShowAnimationPlaybackTargetKind.Fill);
        fillLayer.UsesOpacityMask.Should().BeTrue();
    }

    [Fact]
    public void OverlayPlan_ResolvesDenseReverseOrderedLineAnimationsByShapeId()
    {
        const int shapeCount = 256;
        var presentation = new Presentation();
        var slide = new Slide();
        for (var index = 0; index < shapeCount; index++)
        {
            slide.Shapes.Add(new SlideShape
            {
                Id = (uint)(1000 + index),
                Kind = SlideShapeKind.AutoShape,
                Outline = new ShapeOutline.Visible(SrgbColor.Black),
            });
        }
        for (var index = shapeCount - 1; index >= 0; index--)
        {
            var shapeId = (uint)(1000 + index);
            slide.Animations.Add(LineColorAnimation(
                shapeId,
                $"{index:X2}{255 - index:X2}{index ^ 0xA5:X2}"));
            slide.Animations.Add(LineColorAnimation(shapeId, "FFFFFF"));
        }
        presentation.Slides.Add(slide);

        var plan = SlideShowAnimationOverlayPlanner.Build(presentation, slide);

        plan.Shapes.Should().HaveCount(shapeCount);
        for (var planIndex = 0; planIndex < shapeCount; planIndex++)
        {
            var shapeIndex = shapeCount - 1 - planIndex;
            var shapePlan = plan.Shapes[planIndex];
            shapePlan.ShapeId.Should().Be((uint)(1000 + shapeIndex));
            var lineLayer = shapePlan.AuxiliaryLayers.Should().ContainSingle().Which;
            lineLayer.TargetKind.Should().Be(SlideShowAnimationPlaybackTargetKind.Line);
            lineLayer.Shape.Outline.Should().BeOfType<ShapeOutline.Visible>()
                .Which.Color.Resolved.ToString().Should().Be(
                    $"#{shapeIndex:X2}{255 - shapeIndex:X2}{shapeIndex ^ 0xA5:X2}",
                    "the first matching animation for each shape must remain authoritative");
        }
    }

    [Fact]
    public void ParagraphBuildCatalog_PreservesFilteringDeduplicationAndMalformedFallback()
    {
        var slide = new Slide
        {
            AnimationBuildListXml = """
                <p:bldLst xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main">
                  <p:bldP spid="7" build="p"/>
                  <p:bldP spid="7" build="P"/>
                  <p:bldP spid="8" build="allAtOnce"/>
                  <p:bldP spid="bad" build="p"/>
                </p:bldLst>
                """,
        };

        SlideShowAnimationBuildPlanner.ReadParagraphBuildShapeIds(slide)
            .Should().Equal(7u);
        SlideShowAnimationBuildPlanner.IsParagraphBuild(slide, 7).Should().BeTrue();
        SlideShowAnimationBuildPlanner.IsParagraphBuild(slide, 8).Should().BeFalse();

        slide.AnimationBuildListXml = "<p:bldLst";
        SlideShowAnimationBuildPlanner.ReadParagraphBuildShapeIds(slide).Should().BeEmpty();
        SlideShowAnimationBuildPlanner.IsParagraphBuild(slide, 7).Should().BeFalse();
    }

    [Fact]
    public void StepPlanOwnsParagraphStaggerSpecialTargetsAndFallbackDecisions()
    {
        var presentation = new Presentation();
        var session = new SlideShowAnimationRendererSession(presentation);
        var paragraph = Animation(
            shapeId: 10,
            AnimationKind.Entrance,
            AnimationPreset.Fade,
            durationMs: 120);
        var fill = Animation(
            shapeId: 20,
            AnimationKind.Emphasis,
            AnimationPreset.ChangeFillColor,
            durationMs: 300);
        var exitFallback = Animation(
            shapeId: 30,
            AnimationKind.Exit,
            AnimationPreset.Fade,
            durationMs: 200);
        var emphasisFallback = Animation(
            shapeId: 40,
            AnimationKind.Emphasis,
            AnimationPreset.Pulse,
            durationMs: 250);
        var step = new AnimationStep([
            new AnimationEntry(paragraph, 25),
            new AnimationEntry(fill, 50),
            new AnimationEntry(exitFallback, 75),
            new AnimationEntry(emphasisFallback, 90)
        ]);
        var targets = new SlideShowAnimationPlaybackTargetAvailability(
            PrimaryShapeIds: new HashSet<uint> { 10, 20 },
            ParagraphCounts: new Dictionary<uint, int> { [10] = 2 },
            FillShapeIds: new HashSet<uint> { 20 },
            LineShapeIds: new HashSet<uint>(),
            FontStyleShapeIds: new HashSet<uint>(),
            FontSizeShapeIds: new HashSet<uint>());

        var plan = session.PlanStep(step, 4, 960, 540, targets);

        plan.Operations.Select(operation => operation.TargetKind).Should().Equal(
            SlideShowAnimationPlaybackTargetKind.Paragraph,
            SlideShowAnimationPlaybackTargetKind.Paragraph,
            SlideShowAnimationPlaybackTargetKind.Fill,
            SlideShowAnimationPlaybackTargetKind.Fallback,
            SlideShowAnimationPlaybackTargetKind.Fallback);
        plan.Operations.Take(2).Select(operation => operation.Playback.DelayMs)
            .Should().Equal(25, 145);
        plan.Operations[3].FallbackVisibility.Should().Be(new SlideShowAnimationFallbackVisibilityPlan(
            SuppressAtStart: false,
            SuppressAtCompletion: true));
        plan.Operations[3].FallbackAnimation.Should().BeNull();
        plan.Operations[4].FallbackVisibility.Should().Be(new SlideShowAnimationFallbackVisibilityPlan(
            SuppressAtStart: false,
            SuppressAtCompletion: false));
        plan.Operations[4].FallbackAnimation.Should().Be(new SlideShowFallbackAnimationPlaybackPlan(
            DurationMs: 250,
            DelayMs: 90,
            FromOpacity: 1,
            FlashOpacity: 0.5));
        plan.Checkpoints.Should().NotBeEmpty();
        plan.Readiness.SlideIndex.Should().Be(4);
        session.LastStep.Should().BeSameAs(plan);
    }

    [Fact]
    public void ExecuteStepOwnsFallbackResolutionSuppressionAndPlaybackOrdering()
    {
        var presentation = new Presentation();
        var session = new SlideShowAnimationRendererSession(presentation);
        var entrance = Animation(1, AnimationKind.Entrance, AnimationPreset.Fade, 120);
        var missing = Animation(2, AnimationKind.Emphasis, AnimationPreset.Pulse, 160);
        var fallback = Animation(3, AnimationKind.Exit, AnimationPreset.Fade, 200);
        var step = new AnimationStep([
            new AnimationEntry(entrance, 0),
            new AnimationEntry(missing, 20),
            new AnimationEntry(fallback, 40)
        ]);
        var plan = session.PlanStep(
            step,
            slideIndex: 0,
            slideWidthDip: 960,
            slideHeightDip: 540,
            targets: new SlideShowAnimationPlaybackTargetAvailability(
                PrimaryShapeIds: new HashSet<uint> { 1, 2 },
                ParagraphCounts: new Dictionary<uint, int>(),
                FillShapeIds: new HashSet<uint>(),
                LineShapeIds: new HashSet<uint>(),
                FontStyleShapeIds: new HashSet<uint>(),
                FontSizeShapeIds: new HashSet<uint>()));
        var target = new object();
        var events = new List<string>();

        var executed = session.ExecuteStep(
            plan,
            operation =>
            {
                events.Add($"resolve:{operation.ShapeId}");
                return operation.ShapeId == 1 ? target : null;
            },
            operation => events.Add($"fallback:{operation.ShapeId}"),
            (element, operation) =>
            {
                element.Should().BeSameAs(target);
                events.Add($"prepare:{operation.ShapeId}");
            },
            (element, operation) =>
            {
                element.Should().BeSameAs(target);
                events.Add($"play:{operation.ShapeId}");
            });

        executed.Should().Be(2);
        events.Should().Equal(
            "resolve:1",
            "prepare:1",
            "play:1",
            "resolve:2",
            "fallback:3");
    }

    [Fact]
    public void TargetRegistryOwnsClassificationResolutionAndRevealEligibility()
    {
        var primary = new object();
        var paragraph0 = new object();
        var paragraph1 = new object();
        var paragraphRange = new object();
        var fill = new object();
        var line = new object();
        var fontStyle = new object();
        var fontSize = new object();
        var rangeAnimation = Animation(3, AnimationKind.Entrance, AnimationPreset.Fade, 200);
        var playback = SlideShowPlaybackPlanner.PlanShapeAnimation(
            rangeAnimation,
            0,
            new Presentation());
        var registry = new SlideShowAnimationTargetRegistry<object>();

        registry.Register(1, SlideShowAnimationPlaybackTargetKind.Primary, primary);
        registry.RegisterParagraphs(2, [paragraph0, paragraph1]);
        registry.RegisterParagraphRange(rangeAnimation, paragraphRange);
        registry.Register(4, SlideShowAnimationPlaybackTargetKind.Fill, fill);
        registry.Register(5, SlideShowAnimationPlaybackTargetKind.Line, line);
        registry.Register(6, SlideShowAnimationPlaybackTargetKind.FontStyle, fontStyle);
        registry.Register(7, SlideShowAnimationPlaybackTargetKind.FontSize, fontSize);

        var availability = registry.BuildAvailability();
        availability.PrimaryShapeIds.Should().ContainSingle().Which.Should().Be(1);
        availability.ParagraphCounts.Should().ContainKey(2);
        availability.ParagraphCounts[2].Should().Be(2);
        availability.ParagraphRangeAnimations.Should().NotBeNull();
        availability.ParagraphRangeAnimations!.Should().Contain(rangeAnimation);
        registry.CanRevealBase(1).Should().BeTrue();
        registry.CanRevealBase(2).Should().BeFalse();
        registry.CanRevealBase(3).Should().BeFalse();

        registry.Resolve(Operation(SlideShowAnimationPlaybackTargetKind.Primary, 1, 0, playback))
            .Should().BeSameAs(primary);
        registry.Resolve(Operation(SlideShowAnimationPlaybackTargetKind.Paragraph, 2, 1, playback))
            .Should().BeSameAs(paragraph1);
        registry.Resolve(Operation(SlideShowAnimationPlaybackTargetKind.Paragraph, 2, 3, playback))
            .Should().BeNull();
        registry.Resolve(Operation(SlideShowAnimationPlaybackTargetKind.ParagraphRange, 3, 0, playback))
            .Should().BeSameAs(paragraphRange);
        registry.Resolve(Operation(SlideShowAnimationPlaybackTargetKind.Fill, 4, 0, playback))
            .Should().BeSameAs(fill);
        registry.Resolve(Operation(SlideShowAnimationPlaybackTargetKind.Line, 5, 0, playback))
            .Should().BeSameAs(line);
        registry.Resolve(Operation(SlideShowAnimationPlaybackTargetKind.FontStyle, 6, 0, playback))
            .Should().BeSameAs(fontStyle);
        registry.Resolve(Operation(SlideShowAnimationPlaybackTargetKind.FontSize, 7, 0, playback))
            .Should().BeSameAs(fontSize);

        registry.Clear();

        registry.BuildAvailability().PrimaryShapeIds.Should().BeEmpty();
        registry.CanRevealBase(2).Should().BeTrue();
        registry.Resolve(Operation(SlideShowAnimationPlaybackTargetKind.Primary, 1, 0, playback))
            .Should().BeNull();
    }

    [Fact]
    public void OverlayMaterializer_OwnsParagraphFallbackRegistrationAndSuppression()
    {
        var rangeAnimation = Animation(1, AnimationKind.Entrance, AnimationPreset.Fade, 200);
        var plan = new SlideShowAnimationOverlayPlan(
        [
            new SlideShowAnimationOverlayShapePlan(
                1,
                new SlideShape { Id = 11 },
                0,
                true,
                new SlideShape { Id = 12 },
                [],
                [new SlideShowAnimationParagraphRangeOverlayPlan(
                    rangeAnimation,
                    new SlideShape { Id = 13 },
                    0.25)],
                []),
            new SlideShowAnimationOverlayShapePlan(
                2,
                new SlideShape { Id = 21 },
                0,
                true,
                new SlideShape { Id = 22 },
                [new SlideShape { Id = 23 }, new SlideShape { Id = 24 }],
                [],
                []),
            new SlideShowAnimationOverlayShapePlan(
                3,
                new SlideShape { Id = 31 },
                0.5,
                true,
                null,
                [],
                [],
                [new SlideShowAnimationAuxiliaryOverlayPlan(
                    SlideShowAnimationPlaybackTargetKind.Fill,
                    new SlideShape { Id = 32 })]),
            new SlideShowAnimationOverlayShapePlan(
                4,
                new SlideShape { Id = 99 },
                0,
                true,
                null,
                [],
                [],
                []),
            new SlideShowAnimationOverlayShapePlan(
                5,
                new SlideShape { Id = 50 },
                0.75,
                true,
                new SlideShape { Id = 51 },
                [new SlideShape { Id = 52 }],
                [],
                []),
            new SlideShowAnimationOverlayShapePlan(
                6,
                new SlideShape { Id = 60 },
                0.8,
                true,
                new SlideShape { Id = 61 },
                [],
                [new SlideShowAnimationParagraphRangeOverlayPlan(
                    Animation(6, AnimationKind.Entrance, AnimationPreset.Fade, 200),
                    new SlideShape { Id = 62 },
                    0.1)],
                []),
        ]);
        var elements = new List<MaterializedElement>();
        var targets = new SlideShowAnimationTargetRegistry<MaterializedElement>();
        var suppressed = new HashSet<uint>();

        var count = SlideShowAnimationOverlayMaterializer.Materialize<MaterializedElement, RenderedBitmap>(
            plan,
            shape => shape.Id is 52 or 62 or 99 ? null : new RenderedBitmap(shape.Id),
            (bitmap, elementPlan) => new MaterializedElement(bitmap.ShapeId, elementPlan),
            elements.Add,
            targets,
            suppressed);

        count.Should().Be(10);
        elements.Select(element => element.Plan.TargetKind).Should().Equal(
            new SlideShowAnimationPlaybackTargetKind?[]
            {
                null,
                SlideShowAnimationPlaybackTargetKind.ParagraphRange,
                null,
                SlideShowAnimationPlaybackTargetKind.Paragraph,
                SlideShowAnimationPlaybackTargetKind.Paragraph,
                SlideShowAnimationPlaybackTargetKind.Primary,
                SlideShowAnimationPlaybackTargetKind.Fill,
                null,
                SlideShowAnimationPlaybackTargetKind.Primary,
                SlideShowAnimationPlaybackTargetKind.Primary
            });
        elements.Select(element => element.Plan.InitialOpacity).Should().Equal(
            1, 0.25, 1, 0, 0, 0.5, 0, 1, 0.75, 0.8);
        elements.TakeLast(3).Select(element => element.BitmapShapeId).Should().Equal(51, 50, 60);
        elements[6].Plan.UsesOpacityMask.Should().BeTrue();
        suppressed.Should().BeEquivalentTo([1u, 2u, 3u, 5u, 6u]);

        var availability = targets.BuildAvailability();
        availability.ParagraphRangeAnimations.Should().NotBeNull();
        availability.ParagraphRangeAnimations!.Should().Contain(rangeAnimation);
        availability.ParagraphCounts[2].Should().Be(2);
        availability.PrimaryShapeIds.Should().BeEquivalentTo([3u, 5u, 6u]);
        availability.FillShapeIds.Should().ContainSingle().Which.Should().Be(3);
        availability.PrimaryShapeIds.Should().NotContain(4);
    }

    [Fact]
    public void RepeatPassOwnsAutoReverseTimingGeometryAndStateReset()
    {
        var presentation = new Presentation();
        var session = new SlideShowAnimationRendererSession(presentation);
        var animation = Animation(
            shapeId: 7,
            AnimationKind.Entrance,
            AnimationPreset.FlyIn,
            durationMs: 400);
        animation.Direction = AnimationDirection.FromTopRight;
        animation.RepeatCount = 3;
        animation.AutoReverse = true;
        var playback = SlideShowPlaybackPlanner.PlanShapeAnimation(animation, 80, presentation);

        var first = session.PlanRepeatPass(playback, 0);
        var reverse = session.PlanRepeatPass(playback, 1);
        var third = session.PlanRepeatPass(playback, 2);

        first.DelayMs.Should().Be(80);
        first.RepeatCount.Should().BeNull();
        reverse.DelayMs.Should().Be(0);
        reverse.Animation.Kind.Should().Be(AnimationKind.Exit);
        reverse.FromOpacity.Should().Be(playback.ToOpacity);
        reverse.ToOpacity.Should().Be(playback.FromOpacity);
        reverse.OffsetXFactor.Should().Be(-playback.OffsetXFactor);
        reverse.OffsetYFactor.Should().Be(-playback.OffsetYFactor);
        reverse.AutoReverse.Should().BeFalse();
        third.DelayMs.Should().Be(0);
        third.Animation.Kind.Should().Be(AnimationKind.Entrance);
    }

    [Fact]
    public void RepeatPass_PreservesPartialDurationAndDirectionForHostAdapters()
    {
        var presentation = new Presentation();
        var session = new SlideShowAnimationRendererSession(presentation);
        var animation = Animation(7, AnimationKind.Entrance, AnimationPreset.FlyIn, 400);
        animation.RepeatCount = 1.5;
        animation.AutoReverse = true;
        var playback = SlideShowPlaybackPlanner.PlanShapeAnimation(animation, 80, presentation);
        var partial = session.PlanRepeatPass(playback, 1, progressLimit: 0.5);
        partial.DurationMs.Should().Be(200);
        partial.DelayMs.Should().Be(0);
        partial.PassProgressLimit.Should().Be(0.5);
        partial.Animation.Kind.Should().Be(AnimationKind.Exit);
        SlideShowRepeatTiming.EndProgress(1.5, true).Should().Be(0.5);
    }

    [Fact]
    public void MixedBehaviorReverse_UsesSeparateClocksForScaleAndColorOnPartialPass()
    {
        var presentation = new Presentation();
        var session = new SlideShowAnimationRendererSession(presentation);
        var animation = Animation(7, AnimationKind.Emphasis, AnimationPreset.GrowWithColor, 400);
        animation.RepeatCount = 1.5;
        animation.BehaviorAutoReverse = [
            new("animScale", 0, true),
            new("animClr", 0, false)
        ];
        var plan = SlideShowPlaybackPlanner.PlanShapeAnimation(animation, 80, presentation);
        var first = session.PlanRepeatPass(plan, 0);
        var partial = session.PlanRepeatPass(plan, 1, progressLimit: 0.5);
        var third = session.PlanRepeatPass(plan, 2);


        first.DelayMs.Should().Be(80);
        partial.DelayMs.Should().Be(0);
        partial.DurationMs.Should().Be(200);
        SlideShowRepeatTiming.BehaviorProgress(first, 0.25, "animScale").Should().Be(0.25);
        SlideShowRepeatTiming.BehaviorProgress(partial, 0.5, "animScale").Should().Be(0.75);
        SlideShowRepeatTiming.BehaviorProgress(partial, 0.5, "animClr").Should().Be(0.25);
        SlideShowRepeatTiming.BehaviorProgress(third, 0.25, "animScale").Should().Be(0.25);
        var scale = session.PlanEffectTracks(partial).FindTrack(SlideShowAnimationScalarPropertyKind.ScaleX)!;
        SlideShowRepeatTiming.ScalarBehavior(scale.PropertyKind).Should().Be("animScale");
        SlideShowAnimationEffectTrackPlanner.Sample(scale, SlideShowRepeatTiming.BehaviorProgress(partial, 0.5, "animScale"))
            .Should().Be(SlideShowAnimationEffectTrackPlanner.Sample(scale, 0.75));

        SlideShowRepeatTiming.AllBehaviorsReachEnd(plan with { RepeatCount = 2 }).Should().BeFalse();
        SlideShowRepeatTiming.AllBehaviorsReachEnd(plan with { RepeatCount = 3 }).Should().BeTrue();
        animation.BehaviorAutoReverse = [new("animScale", 0, false), new("animClr", 0, true)];
        SlideShowRepeatTiming.BehaviorProgress(partial, 0.5, "animScale").Should().Be(0.25);
        SlideShowRepeatTiming.BehaviorProgress(partial, 0.5, "animClr").Should().Be(0.75);
    }

    [Fact]
    public void MixedOccurrences_DoNotReverseAnAmbiguousPortableTrack()
    {
        var presentation = new Presentation();
        var animation = Animation(7, AnimationKind.Emphasis, AnimationPreset.GrowWithColor, 400);
        animation.BehaviorAutoReverse = [new("animScale", 0, true), new("animScale", 1, false), new("animClr", 0, true)];
        var plan = SlideShowPlaybackPlanner.PlanShapeAnimation(animation, 0, presentation);
        SlideShowRepeatTiming.BehaviorAutoReverses(plan, "animScale").Should().BeFalse();
        SlideShowRepeatTiming.BehaviorAutoReverses(plan, "animClr").Should().BeTrue();
        SlideShowRepeatTiming.BehaviorAutoReverses(plan, "animRot").Should().BeFalse();
    }

    [Fact]
    public void ReversePass_AsymmetricEasingSamplesTheOriginalClockAtFractionalEndpoint()
    {
        var presentation = new Presentation();
        var session = new SlideShowAnimationRendererSession(presentation);
        var animation = Animation(7, AnimationKind.Entrance, AnimationPreset.FlyIn, 400);
        animation.AutoReverse = true;
        animation.Acceleration = 30000;
        animation.Deceleration = 10000;
        var plan = SlideShowPlaybackPlanner.PlanShapeAnimation(animation, 0, presentation);
        var reverse = session.PlanRepeatPass(plan, 1, progressLimit: 0.5);
        reverse.Acceleration.Should().Be(plan.Deceleration);
        reverse.Deceleration.Should().Be(plan.Acceleration);
        var expected = SlideShowPlaybackPlanner.ApplyTimingEasing(0.75, plan.Acceleration, plan.Deceleration);
        var reversed = 1 - SlideShowPlaybackPlanner.ApplyTimingEasing(0.25, reverse.Acceleration, reverse.Deceleration);
        reversed.Should().BeApproximately(expected, 0.000001);
    }

    [Fact]
    public void ReverseScalarPass_SamplesOriginalTrackBackwardsIncludingPartialPass()
    {
        var presentation = new Presentation();
        var session = new SlideShowAnimationRendererSession(presentation);
        var animation = Animation(7, AnimationKind.Emphasis, AnimationPreset.Spin, 400);
        animation.RepeatCount = 1.5;
        animation.AutoReverse = true;
        var plan = SlideShowPlaybackPlanner.PlanShapeAnimation(animation, 0, presentation);
        var reverse = session.PlanRepeatPass(plan, 1, progressLimit: 0.5);
        reverse.ReverseScalarPass.Should().BeTrue();
        var track = session.PlanEffectTracks(reverse).Tracks.Single();
        var start = SlideShowRepeatTiming.ScalarProgress(reverse, 0);
        var end = SlideShowRepeatTiming.ScalarProgress(reverse, 1);
        start.Should().Be(1);
        end.Should().Be(0.5);
        SlideShowAnimationEffectTrackPlanner.Sample(track, start)
            .Should().NotBe(SlideShowAnimationEffectTrackPlanner.Sample(track, end));
    }

    [Fact]
    public void ColorTracksOwnAuthoredWavePersistentAndFillKeyframes()
    {
        var presentation = new Presentation();
        var playback = SlideShowPlaybackPlanner.PlanShapeAnimation(
            Animation(5, AnimationKind.Emphasis, AnimationPreset.ColorWave, 500),
            0,
            presentation) with
        {
            ColorFromHex = "112233",
            ColorToHex = "AABBCC"
        };

        var wave = SlideShowAnimationColorTrackPlanner.BuildAuthoredColorOverlay(playback)!;
        wave.Colors.Select(frame => frame.Progress).Should().Equal(0, 0.25, 0.5, 0.75, 1);
        wave.Colors.Select(frame => frame.Value).Should().Equal(
            new SrgbColor(0x11, 0x22, 0x33),
            new SrgbColor(0xAA, 0xBB, 0xCC),
            new SrgbColor(0x11, 0x22, 0x33),
            new SrgbColor(0xAA, 0xBB, 0xCC),
            new SrgbColor(0x11, 0x22, 0x33));
        wave.Opacities.Select(frame => frame.Value).Should().Equal(0, 0.65, 0, 0.65, 0);

        var persistent = SlideShowAnimationColorTrackPlanner.BuildAuthoredColorOverlay(
            playback with { EffectKind = SlideShowShapeAnimationEffectKind.ChangeColor })!;
        persistent.Colors.Select(frame => frame.Progress).Should().Equal(0, 1);
        persistent.Colors.Select(frame => frame.Value).Should().Equal(
            new SrgbColor(0x11, 0x22, 0x33), new SrgbColor(0xAA, 0xBB, 0xCC));
        persistent.Opacities.Select(frame => frame.Value).Should().Equal(0, 1);
        persistent.Opacities.Select(frame => frame.Progress).Should().Equal(0, 1);

        var pulse = SlideShowAnimationColorTrackPlanner.BuildAuthoredColorOverlay(
            playback with { EffectKind = SlideShowShapeAnimationEffectKind.ColorPulse })!;
        pulse.Opacities.Select(frame => frame.Value).Should().Equal(0, 0.65, 0);
        pulse.Colors[^1].Value.Should().Be(new SrgbColor(0x11, 0x22, 0x33));

        var fill = SlideShowAnimationColorTrackPlanner.BuildFillColor(playback)!;
        fill.Colors.Select(frame => frame.Progress).Should().Equal(0, 1);
        fill.Opacities.Select(frame => frame.Value).Should().Equal(0, 1);
    }

    [Fact]
    public void EffectTracksFlowThroughRendererSession()
    {
        var presentation = new Presentation();
        var playback = SlideShowPlaybackPlanner.PlanShapeAnimation(
            Animation(8, AnimationKind.Emphasis, AnimationPreset.Teeter, 400),
            25,
            presentation);

        var plan = new SlideShowAnimationRendererSession(presentation)
            .PlanEffectTracks(playback);

        plan.EffectKind.Should().Be(SlideShowShapeAnimationEffectKind.Teeter);
        plan.DelayMs.Should().Be(25);
        plan.FindTrack(SlideShowAnimationScalarPropertyKind.RotationDegrees)
            .Should().NotBeNull();
    }

    private static ShapeAnimation Animation(
        uint shapeId,
        AnimationKind kind,
        AnimationPreset preset,
        int durationMs) =>
        new()
        {
            ShapeId = shapeId,
            Kind = kind,
            Preset = preset,
            DurationMs = durationMs
        };

    private static ShapeAnimation LineColorAnimation(uint shapeId, string targetHex) =>
        new()
        {
            ShapeId = shapeId,
            Kind = AnimationKind.Emphasis,
            Preset = AnimationPreset.ChangeLineColor,
            PreservedLineBehaviorXml = $$"""
                <p:childTnLst xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
                              xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                  <p:animClr><p:to><a:srgbClr val="{{targetHex}}"/></p:to></p:animClr>
                </p:childTnLst>
                """,
        };

    private static SlideShowAnimationPlaybackOperation Operation(
        SlideShowAnimationPlaybackTargetKind targetKind,
        uint shapeId,
        int targetIndex,
        SlideShowShapeAnimationPlaybackPlan playback) =>
        new(
            targetKind,
            shapeId,
            targetIndex,
            playback,
            SuppressBaseBeforePlayback: false,
            RevealBaseUsingPlaybackTiming: false);

    private sealed record RenderedBitmap(uint ShapeId);

    private sealed class AuxNode(SlideShape? shape, SlideShowAnimationPlaybackTargetKind? kind, double opacity)
    {
        public SlideShape? Shape { get; } = shape;
        public SlideShowAnimationPlaybackTargetKind? Kind { get; } = kind;
        public double Opacity { get; } = opacity;
        public List<AuxNode> Children { get; } = [];
    }

    private sealed class LayerNode(SlideShowAnimationPlaybackTargetKind? kind)
    {
        public SlideShowAnimationPlaybackTargetKind? Kind { get; } = kind;
        public List<LayerNode> Children { get; } = [];
    }

    private sealed record MaterializedElement(
        uint BitmapShapeId,
        SlideShowAnimationOverlayElementPlan Plan);
}
