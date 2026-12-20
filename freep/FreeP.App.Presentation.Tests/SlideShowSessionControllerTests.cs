using FreeP.App.Compositor;

namespace FreeP.App.Compositor.Tests;

public sealed class SlideShowSessionControllerTests
{
    [Fact]
    public void MediaEntries_DistinguishForwardNavigationAndHiddenReveal()
    {
        var presentation = MakePresentation(3);
        presentation.Slides[1].IsHidden = true;
        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);
        var started = DateTimeOffset.UtcNow;
        var session = new SlideShowSessionController(
            presentation, route, started,
            new SlideShowDeterministicRecordingCaptureBackend("focused test"));

        var initial = session.MediaEntry;
        initial.RouteIndex.Should().Be(0);
        initial.IsForwardAdvance.Should().BeFalse();
        session.RevealNextHiddenSlide();
        session.MediaEntry.RouteIndex.Should().Be(-1);
        session.MediaEntry.Should().NotBeSameAs(initial);
        session.MoveToSlide(1, started, isForwardAdvance: true);
        session.MediaEntry.RouteIndex.Should().Be(1);
        session.MediaEntry.IsForwardAdvance.Should().BeTrue();
        var forward = session.MediaEntry;
        session.MoveToSlide(0, started);
        session.MediaEntry.IsForwardAdvance.Should().BeFalse();
        session.MediaEntry.Should().NotBeSameAs(forward);
    }

    [Fact]
    public void SessionController_CoordinatesTimingRecordingInkAndCloseState()
    {
        var presentation = MakePresentation(2);
        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);
        var started = new DateTimeOffset(2026, 7, 15, 10, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("focused test"));

        session.ApplyPresenterToolIntent(
            SlideShowTimingIntent.RecordTimings,
            SlideShowRecordingMediaIntent.NarrationAndMedia,
            SlideShowPresenterPointerMode.Pen,
            "#112233",
            6,
            SlideShowInkRetentionDecision.KeepInk,
            currentRouteSlideIndex: 0,
            nowUtc: started);
        session.BeginInkStroke(new SlideShowInkPoint(10, 20));
        session.EndInkStroke(new SlideShowInkPoint(30, 40));
        session.MoveToSlide(1, started.AddMilliseconds(1500));
        session.Close(started.AddMilliseconds(2500));

        session.IsClosed.Should().BeTrue();
        session.CurrentPresentationSlideIndex.Should().Be(1);
        session.TimingRecorderState.RecordedTimings.Should().HaveCount(2);
        session.TimingRecorderState.RecordedTimings[0].AdvanceAfterMs.Should().Be(1500);
        session.TimingRecorderState.RecordedTimings[1].AdvanceAfterMs.Should().Be(1000);
        presentation.Slides[0].Transition!.AdvanceAfterMs.Should().Be(1500);
        session.RecordingExecutionState.Segments.Should().HaveCount(2);
        session.InkExecutionState.CommittedStrokes.Should().ContainSingle();
        session.InkExecutionState.CommittedStrokes[0].SlideIndex.Should().Be(0);
    }

    [Fact]
    public void SessionController_UsesCurrentRouteIndexWhenApplyingToolIntent()
    {
        var presentation = MakePresentation(3);
        var route = SlideShowCustomShowPlanner.BuildCustomShowRoute(
            presentation,
            new SlideShowCustomSlideSequence(
                "Review",
                new[] { presentation.Slides[2].Id, presentation.Slides[0].Id }),
            startIndex: 0);
        var started = new DateTimeOffset(2026, 7, 15, 11, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            SlideShowHostCapabilityRecordingCaptureBackend.Deferred("focused test"));

        session.ApplyPresenterToolIntent(
            currentRouteSlideIndex: 0,
            nowUtc: started,
            pointerMode: SlideShowPresenterPointerMode.Highlighter,
            inkColorHex: "#FFEE00",
            inkThicknessDip: 8,
            inkRetentionDecision: SlideShowInkRetentionDecision.KeepInk,
            timingIntent: SlideShowTimingIntent.None,
            mediaIntent: SlideShowRecordingMediaIntent.None);

        session.CurrentPresentationSlideIndex.Should().Be(2);
        session.InkExecutionState.SlideIndex.Should().Be(0);
        session.ToolPlan.PointerInk.InkState.ColorHex.Should().Be("#FFEE00");
    }

    [Fact]
    public void RevealHiddenSlide_InkDrawnOnRevealedSlide_PersistsToThatSlideNotTheUnderlyingRouteSlide()
    {
        var presentation = MakePresentation(3);
        presentation.Slides[1].IsHidden = true;
        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);
        route.SourceSlideIndices.Should().Equal(new[] { 0, 2 });

        var started = new DateTimeOffset(2026, 8, 17, 9, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("focused test"));

        session.ApplyPresenterToolIntent(
            SlideShowTimingIntent.None,
            SlideShowRecordingMediaIntent.None,
            SlideShowPresenterPointerMode.Pen,
            "#112233",
            6,
            SlideShowInkRetentionDecision.KeepInk,
            currentRouteSlideIndex: 0,
            nowUtc: started);

        // Presenter is on route slide 0 (source slide 0, presentation.Slides[0]) and reveals the
        // hidden slide (source slide 1, presentation.Slides[1]) via the 'H' key / a hyperlink.
        var revealed = session.RevealNextHiddenSlide();
        revealed.Should().BeSameAs(presentation.Slides[1]);
        session.DisplaySourceSlideIndex.Should().Be(1);

        // Draws a pen annotation on the revealed hidden slide, then advances back into the
        // normal route and closes the show with ink retained.
        session.BeginInkStroke(new SlideShowInkPoint(10, 20));
        session.EndInkStroke(new SlideShowInkPoint(30, 40));
        session.InkExecutionState.CommittedStrokes.Should().ContainSingle();
        session.InkExecutionState.CommittedStrokes[0].SlideIndex.Should().Be(
            SlideShowInkExecutionPlanner.EncodeHiddenSlideInkIndex(1));

        session.Close(started.AddMilliseconds(500));

        presentation.Slides[1].Shapes.Should().ContainSingle(
            shape => shape.Kind == SlideShapeKind.Ink,
            "the ink was drawn while the hidden slide was on screen, so it must land on that slide");
        presentation.Slides[0].Shapes.Should().NotContain(
            shape => shape.Kind == SlideShapeKind.Ink,
            "the presenter never drew on the underlying route slide directly");
        presentation.Slides[2].Shapes.Should().NotContain(shape => shape.Kind == SlideShapeKind.Ink);
    }

    [Fact]
    public void RevealHiddenSlide_ThenAdvanceAndDraw_PersistsSecondStrokeToTheNewRouteSlide()
    {
        // Sibling coverage: ordinary (non-reveal) navigation and ink attribution must keep
        // working after the hidden-slide reveal encoding is introduced.
        var presentation = MakePresentation(3);
        presentation.Slides[1].IsHidden = true;
        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);

        var started = new DateTimeOffset(2026, 8, 17, 9, 30, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("focused test"));

        session.ApplyPresenterToolIntent(
            SlideShowTimingIntent.None,
            SlideShowRecordingMediaIntent.None,
            SlideShowPresenterPointerMode.Pen,
            "#112233",
            6,
            SlideShowInkRetentionDecision.KeepInk,
            currentRouteSlideIndex: 0,
            nowUtc: started);

        session.RevealNextHiddenSlide();
        session.BeginInkStroke(new SlideShowInkPoint(10, 20));
        session.EndInkStroke(new SlideShowInkPoint(30, 40));

        // Advancing to the next route slide (source slide 2, route index 1) leaves the
        // hidden-slide reveal and returns to ordinary route-indexed ink attribution.
        session.MoveToSlide(1, started.AddMilliseconds(200));
        session.BeginInkStroke(new SlideShowInkPoint(50, 60));
        session.EndInkStroke(new SlideShowInkPoint(70, 80));
        session.Close(started.AddMilliseconds(500));

        presentation.Slides[1].Shapes.Should().ContainSingle(shape => shape.Kind == SlideShapeKind.Ink);
        presentation.Slides[2].Shapes.Should().ContainSingle(shape => shape.Kind == SlideShapeKind.Ink);
        presentation.Slides[0].Shapes.Should().NotContain(shape => shape.Kind == SlideShapeKind.Ink);
    }

    [Fact]
    public void SetPointerModeAndInkColor_DuringActiveNarrationRecording_DoNotRestartTheRecordingSegment()
    {
        var presentation = MakePresentation(2);
        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);
        var started = new DateTimeOffset(2026, 8, 17, 9, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("focused test"));

        // Presenter starts narrating slide 0.
        session.ApplyPresenterToolIntent(
            SlideShowTimingIntent.RecordTimings,
            SlideShowRecordingMediaIntent.Narration,
            SlideShowPresenterPointerMode.Arrow,
            "#000000",
            4,
            SlideShowInkRetentionDecision.KeepInk,
            currentRouteSlideIndex: 0,
            nowUtc: started);

        session.RecordingExecutionState.IsSessionActive.Should().BeTrue();
        session.RecordingExecutionState.CurrentSlideStartedAtUtc.Should().Be(started);

        // Presenter annotates mid-narration: switches to the pen tool 900ms in.
        session.SetPointerMode(SlideShowPresenterPointerMode.Pen, started.AddMilliseconds(900));

        session.RecordingExecutionState.IsSessionActive.Should().BeTrue();
        session.RecordingExecutionState.CurrentSlideStartedAtUtc.Should().Be(started);
        session.RecordingExecutionState.Segments.Should().BeEmpty();

        // Presenter then changes ink colour 1200ms in, still narrating the same slide.
        session.ApplyPresenterToolIntent(
            SlideShowTimingIntent.RecordTimings,
            SlideShowRecordingMediaIntent.Narration,
            SlideShowPresenterPointerMode.Pen,
            "#FF0000",
            4,
            SlideShowInkRetentionDecision.KeepInk,
            currentRouteSlideIndex: 0,
            nowUtc: started.AddMilliseconds(1200));

        session.RecordingExecutionState.IsSessionActive.Should().BeTrue();
        session.RecordingExecutionState.CurrentSlideStartedAtUtc.Should().Be(started);
        session.RecordingExecutionState.Segments.Should().BeEmpty();

        // Presenter finally advances off slide 0 at the 2000ms mark.
        session.MoveToSlide(1, started.AddMilliseconds(2000));

        session.RecordingExecutionState.Segments.Should().ContainSingle(
            "the tool changes must not split slide 0's narration into truncated fragments");
        var segment = session.RecordingExecutionState.Segments[0];
        segment.SlideIndex.Should().Be(0);
        segment.DurationMs.Should().Be(2000);
        segment.MediaArtifacts.Should().ContainSingle(
            artifact => artifact.Kind == SlideShowRecordingMediaArtifactKind.NarrationAudio,
            "the tool changes must not produce duplicate narration artifacts for the same slide");
    }

    // r143 F2 (freep-slideshow-presenter): "Browsed at a kiosk" must force
    // loop-until-stopped at the point the show actually runs, not only when the
    // Set Up Slide Show dialog resaves the presentation -- otherwise a document
    // that already (or still) carries ShowType=BrowsedAtKiosk with a stale/false
    // LoopUntilStopped flag would let an unattended kiosk show reach the last
    // slide, close, and expose the editor.
    [Fact]
    public void SessionController_KioskShowType_LoopsPastLastSlideEvenWhenPersistedLoopFlagIsFalse()
    {
        var presentation = MakePresentation(2);
        presentation.ShowType = PresentationShowType.BrowsedAtKiosk;
        presentation.LoopUntilStopped = false;
        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 1);
        var started = new DateTimeOffset(2026, 8, 18, 9, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("kiosk loop test"));

        // On the last slide with no pending steps: a real (non-kiosk) show would be
        // "at end" here and close back to the editor. Kiosk must never do that.
        session.Controller.IsAtEnd.Should().BeFalse(
            "PowerPoint loops a kiosk show until 'Esc' regardless of the persisted loop flag");
    }

    // Sibling test: a non-kiosk show with the loop flag off must still end normally
    // at the last slide -- the kiosk enforcement must not leak into ordinary shows.
    [Fact]
    public void SessionController_NonKioskShowType_EndsNormallyWhenLoopFlagIsFalse()
    {
        var presentation = MakePresentation(2);
        presentation.ShowType = PresentationShowType.PresentedBySpeaker;
        presentation.LoopUntilStopped = false;
        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 1);
        var started = new DateTimeOffset(2026, 8, 18, 9, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("non-kiosk end test"));

        session.Controller.IsAtEnd.Should().BeTrue();
    }

    // r151 F1 (freep-slideshow): CreatePresenterState must follow DisplaySlide, not just
    // the underlying route slide, once the presenter reveals a hidden slide mid-show --
    // otherwise Presenter View's thumbnail/notes/next-slide facet disagree with what the
    // audience screen (BuildDisplayPlan) is actually showing.
    [Fact]
    public void CreatePresenterState_AfterRevealingHiddenSlide_ShowsTheRevealedSlideNotTheRouteSlide()
    {
        var presentation = MakePresentation(3);
        presentation.Slides[1].IsHidden = true;
        presentation.Slides[1].Title = "HIDDEN-Slide";
        presentation.Slides[1].Notes = MakeNotes("Notes for hidden slide");
        presentation.Slides[0].Notes = MakeNotes("Notes for VisSlide1");
        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);
        route.SourceSlideIndices.Should().Equal(new[] { 0, 2 });

        var started = new DateTimeOffset(2026, 8, 19, 9, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("presenter reveal test"));

        // Before the reveal, Presenter View must show the underlying route slide.
        var beforeState = session.CreatePresenterState(started);
        beforeState.CurrentSlide!.Slide.Title.Should().Be("Slide 1");
        beforeState.NotesText.Should().Be("Notes for VisSlide1");

        var revealed = session.RevealNextHiddenSlide();
        revealed.Should().BeSameAs(presentation.Slides[1]);

        var afterState = session.CreatePresenterState(started.AddSeconds(1));

        afterState.CurrentSlide.Should().NotBeNull();
        afterState.CurrentSlide!.Slide.Should().BeSameAs(presentation.Slides[1]);
        afterState.CurrentSlide.Title.Should().Be("HIDDEN-Slide");
        afterState.CurrentSlide.PresentationSlideIndex.Should().Be(1);
        afterState.CurrentSlide.SlideId.Should().Be(presentation.Slides[1].Id);
        afterState.NotesText.Should().Be(
            "Notes for hidden slide",
            "the presenter must see the hidden slide's own notes, not the route slide's");
    }

    // Sibling coverage: an ordinary presenter-state build (no hidden slide revealed) must
    // keep reporting the route-local current slide, unaffected by the reveal override.
    [Fact]
    public void CreatePresenterState_WithoutRevealingHiddenSlide_StillReportsTheRouteSlide()
    {
        var presentation = MakePresentation(3);
        presentation.Slides[1].IsHidden = true;
        presentation.Slides[0].Notes = MakeNotes("Notes for VisSlide1");
        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);

        var started = new DateTimeOffset(2026, 8, 19, 9, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("presenter no-reveal test"));

        var state = session.CreatePresenterState(started);

        state.CurrentSlide!.Slide.Should().BeSameAs(presentation.Slides[0]);
        state.CurrentSlide.PresentationSlideIndex.Should().Be(0);
        state.NotesText.Should().Be("Notes for VisSlide1");
    }

    // r151 F2 (freep-slideshow): ZoomNavigationService resolves a Zoom target to an
    // absolute presentation.Slides index, but Controller/_playbackRoute.Slides is the
    // hidden-slide-filtered route list, so PlanZoomNavigation must remap the absolute
    // index to its route-local position before handing it to GoToSlide.
    [Fact]
    public void PlanZoomNavigation_WithAnEarlierHiddenSlide_LandsOnTheIntendedAbsoluteTarget()
    {
        var presentation = MakePresentation(4);
        presentation.Slides[1].IsHidden = true; // S1 hidden, sits before the zoom target
        presentation.Slides[2].Title = "S2-INTENDED-ZOOM-TARGET";
        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);
        route.SourceSlideIndices.Should().Equal(new[] { 0, 2, 3 });

        var started = new DateTimeOffset(2026, 8, 19, 9, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("zoom remap test"));

        // A Zoom click resolves its target via ZoomNavigationService against the full,
        // unfiltered presentation.Slides list -- absolute index 2 is S2.
        var command = session.PlanZoomNavigation(targetSlideIndex: 2);

        command.Kind.Should().Be(SlideShowHostCommandKind.NavigateToSlide);
        command.Slide!.Title.Should().Be(
            "S2-INTENDED-ZOOM-TARGET",
            "the zoom click must land on the slide the presenter actually clicked, not the slide after it");
        command.SlideIndex.Should().Be(1, "route-local index 1 is where S2 lives after S1 was filtered out");
    }

    // Sibling coverage: with no hidden slides ahead of the target, the absolute and
    // route-local indices coincide, so the ordinary (already-working) case must be
    // unaffected by the new remap.
    [Fact]
    public void PlanZoomNavigation_WithNoHiddenSlides_StillLandsOnTheTargetSlide()
    {
        var presentation = MakePresentation(3);
        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);
        var started = new DateTimeOffset(2026, 8, 19, 9, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("zoom no-hidden test"));

        var command = session.PlanZoomNavigation(targetSlideIndex: 2);

        command.Kind.Should().Be(SlideShowHostCommandKind.NavigateToSlide);
        command.Slide.Should().BeSameAs(presentation.Slides[2]);
        command.SlideIndex.Should().Be(2);
    }

    // round-161 remediation (U1): SlideShowController.ConsumeEntryAutoPlayStep existed but
    // nothing in production called it. The auditor reproduced the gap by driving the
    // controller the way the real host does -- PlanAdvance() then ExecuteHostCommand() --
    // landing on a slide whose main sequence starts with a WithPrevious head, and found that
    // single round trip navigated but never played the head (a second Advance() was needed
    // to see it). This test goes through that exact production path -- the same
    // PlanAdvance()/ExecuteHostCommand() pair SlideShowRuntimeApplication.ExecuteAdvance uses,
    // which both the WPF and Avalonia SlideShowWindow shells call via the shared
    // RendererShared/SlideShowWindow.RuntimeSession.cs partial -- and asserts the head plays
    // within that ONE round trip, unlike SlideShowControllerEntryAutoPlayTests' five tests,
    // which call ConsumeEntryAutoPlayStep directly and so cannot see whether anything upstream
    // actually invokes it.
    [Fact]
    public void PlanAdvance_ThenExecuteHostCommand_PlaysWithPreviousHead_WithoutASecondAdvance()
    {
        var presentation = MakePresentation(2);
        AddEntranceAnimation(presentation.Slides[1], shapeId: 1, AnimationTrigger.WithPrevious);

        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);
        var started = new DateTimeOffset(2026, 8, 20, 9, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("entry auto-play production test"));

        var navigatedSlideIndices = new List<int>();
        var playedSteps = new List<AnimationStep>();
        var callbacks = new SlideShowHostExecutionCallbacks(
            () => { },
            _ => { },
            step => playedSteps.Add(step),
            request => navigatedSlideIndices.Add(request.SlideIndex));

        // Slide 0 has no animations, so this first PlanAdvance()/ExecuteHostCommand round trip
        // navigates straight to slide 1 -- the "plain sequential Advance() from the previous
        // slide" the auditor drove.
        var command = session.PlanAdvance();
        command.Kind.Should().Be(SlideShowHostCommandKind.NavigateToSlide);
        session.ExecuteHostCommand(command, started, callbacks);

        navigatedSlideIndices.Should().Equal(new[] { 1 });
        playedSteps.Should().ContainSingle(
            "the WithPrevious head must auto-play in the SAME round trip that navigated onto its slide, with no extra Advance()");
        playedSteps[0].Entries.Should().ContainSingle(
            e => e.Animation.Trigger == AnimationTrigger.WithPrevious);

        // The head must not be re-delivered by a later Advance(): slide 1's only main-sequence
        // entry was the already-consumed head, so the next PlanAdvance() should report the show
        // is over rather than replaying it.
        playedSteps.Clear();
        var second = session.PlanAdvance();
        second.Kind.Should().Be(
            SlideShowHostCommandKind.Close,
            "slide 1's only animation was the auto-played head, so nothing is left to click through");
        playedSteps.Should().BeEmpty();
    }

    // Sibling / no-regression: the far more common case -- a slide whose first main-sequence
    // animation is legitimately OnClick -- must keep requiring its own Advance() through this
    // exact production path, unaffected by the entry-auto-play wiring above.
    [Fact]
    public void PlanAdvance_ThenExecuteHostCommand_DoesNotAutoPlayAnOrdinaryOnClickHead()
    {
        var presentation = MakePresentation(2);
        AddEntranceAnimation(presentation.Slides[1], shapeId: 1, AnimationTrigger.OnClick);

        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);
        var started = new DateTimeOffset(2026, 8, 20, 9, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("entry auto-play sibling test"));

        var playedSteps = new List<AnimationStep>();
        var callbacks = new SlideShowHostExecutionCallbacks(
            () => { },
            _ => { },
            step => playedSteps.Add(step),
            _ => { });

        var command = session.PlanAdvance();
        session.ExecuteHostCommand(command, started, callbacks);

        playedSteps.Should().BeEmpty(
            "an ordinary OnClick head must keep requiring its own click, matching PowerPoint");

        var second = session.PlanAdvance();
        second.Kind.Should().Be(SlideShowHostCommandKind.PlayAnimationStep);
        session.ExecuteHostCommand(second, started, callbacks);

        playedSteps.Should().ContainSingle();
        playedSteps[0].Entries.Should().ContainSingle(e => e.Animation.Trigger == AnimationTrigger.OnClick);
    }

    // Round-173 F1: RevealHiddenSlide (the 'H' key) deliberately leaves Controller parked on
    // the underlying route slide, so PlanAdvance() keeps consuming THAT slide's own click-steps
    // while the hidden slide is the thing actually on screen. ExecuteHostCommand's
    // PlayAnimationStep case must redisplay the underlying slide (via the same NavigateToSlide
    // callback the real NavigateToSlide case uses) before asking the step to play, or the step
    // targets a shape on a tree that was never redrawn.
    [Fact]
    public void RevealHiddenSlide_ThenExecuteHostCommand_PlaysAStep_RedisplaysTheUnderlyingSlideFirst()
    {
        var presentation = MakePresentation(3);
        presentation.Slides[1].IsHidden = true;
        AddEntranceAnimation(presentation.Slides[0], shapeId: 1, AnimationTrigger.OnClick);
        AddEntranceAnimation(presentation.Slides[0], shapeId: 2, AnimationTrigger.OnClick);

        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);
        route.SourceSlideIndices.Should().Equal(new[] { 0, 2 });
        var started = new DateTimeOffset(2026, 8, 30, 9, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("hidden reveal redisplay test"));

        var navigatedSlideIndices = new List<int>();
        var playedSteps = new List<AnimationStep>();
        var callbacks = new SlideShowHostExecutionCallbacks(
            () => { },
            _ => { },
            step => playedSteps.Add(step),
            request => navigatedSlideIndices.Add(request.SlideIndex));

        // Presenter is on route slide 0 (2 pending OnClick steps) and reveals the hidden
        // slide via 'H'. Controller stays parked on slide 0 by design.
        var revealed = session.RevealNextHiddenSlide();
        revealed.Should().BeSameAs(presentation.Slides[1]);
        session.DisplaySlide.Should().BeSameAs(presentation.Slides[1]);

        // A click now consumes slide 0's own click-step while the hidden slide is still on
        // screen.
        var command = session.PlanAdvance();
        command.Kind.Should().Be(SlideShowHostCommandKind.PlayAnimationStep);
        session.ExecuteHostCommand(command, started, callbacks);

        navigatedSlideIndices.Should().Equal(
            new[] { 0 },
            "returning from a revealed hidden slide must redraw the underlying route slide " +
            "before playing its step, or the audience stays frozen on the hidden slide's tree");
        playedSteps.Should().ContainSingle();
        session.RevealedHiddenSlide.Should().BeNull("the reveal ends the moment any host command executes");
    }

    // Sibling / no-regression for F1: an ordinary click-step with no hidden-slide reveal in
    // play is already the thing on screen and must not trigger a spurious redisplay.
    [Fact]
    public void PlanAdvance_ThenExecuteHostCommand_PlaysAStep_WithoutAPriorReveal_DoesNotRedisplay()
    {
        var presentation = MakePresentation(2);
        AddEntranceAnimation(presentation.Slides[0], shapeId: 1, AnimationTrigger.OnClick);
        AddEntranceAnimation(presentation.Slides[0], shapeId: 2, AnimationTrigger.OnClick);

        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, startIndex: 0);
        var started = new DateTimeOffset(2026, 8, 30, 9, 0, 0, TimeSpan.Zero);
        var session = new SlideShowSessionController(
            presentation,
            route,
            started,
            new SlideShowDeterministicRecordingCaptureBackend("ordinary click-step sibling test"));

        var navigatedSlideIndices = new List<int>();
        var playedSteps = new List<AnimationStep>();
        var callbacks = new SlideShowHostExecutionCallbacks(
            () => { },
            _ => { },
            step => playedSteps.Add(step),
            request => navigatedSlideIndices.Add(request.SlideIndex));

        var command = session.PlanAdvance();
        command.Kind.Should().Be(SlideShowHostCommandKind.PlayAnimationStep);
        session.ExecuteHostCommand(command, started, callbacks);

        navigatedSlideIndices.Should().BeEmpty(
            "with no hidden slide ever revealed there is nothing stale on screen to redisplay");
        playedSteps.Should().ContainSingle();
    }

    private static void AddEntranceAnimation(Slide slide, uint shapeId, AnimationTrigger trigger)
    {
        slide.Shapes.Add(new SlideShape
        {
            Id = shapeId,
            Name = $"Shape{shapeId}",
            Kind = SlideShapeKind.AutoShape,
            AutoShapeKind = DrawingShapeKind.Rectangle,
            ExtentCxEmu = 914400,
            ExtentCyEmu = 914400,
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = shapeId,
            Kind = AnimationKind.Entrance,
            Preset = AnimationPreset.Appear,
            Trigger = trigger,
            DurationMs = trigger == AnimationTrigger.OnClick ? 300 : 400,
            DelayMs = 0,
        });
    }

    private static TextBody MakeNotes(string text)
    {
        var body = new TextBody();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run { Text = text });
        body.Paragraphs.Add(paragraph);
        return body;
    }

    private static Presentation MakePresentation(int slideCount)
    {
        var presentation = Presentation.CreateEmpty();
        while (presentation.Slides.Count < slideCount)
        {
            presentation.Slides.Add(new Slide { Title = $"Slide {presentation.Slides.Count + 1}" });
        }

        return presentation;
    }
}
