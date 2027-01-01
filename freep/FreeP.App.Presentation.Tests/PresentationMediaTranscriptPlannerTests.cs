using System.Globalization;
using System.Text;
using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationMediaTranscriptPlannerTests
{
    [Fact]
    public void SelectPlaybackTrack_PrefersSelectedLanguageAndFallsBackToFirstPlayable()
    {
        var english = new PresentationMediaTranscriptTrackDescriptor(
            0, 42, "Video", 0, "English", "en-US", "english.vtt", "text/vtt",
            PresentationMediaTranscriptTrackStatus.Available, string.Empty,
            [new(TimeSpan.Zero, TimeSpan.FromSeconds(1), "English")]);
        var spanish = english with
        {
            TrackIndex = 1,
            Label = "Spanish",
            Language = "es-ES",
            Source = "spanish.vtt",
            Cues = [new(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Espanol")]
        };

        PresentationMediaTranscriptPlanner.SelectPlaybackTrack([english, spanish], 42, 1)
            .Should().Be(spanish);
        PresentationMediaTranscriptPlanner.SelectPlaybackTrack([english, spanish], 42, 8)
            .Should().Be(english);
        PresentationMediaTranscriptPlanner.SelectPlaybackTrack([english, spanish], 99, 1)
            .Should().BeNull();
    }

    [Fact]
    public void SelectPlaybackTrack_DuplicateShapeIdsRemainBoundToSourceSlide()
    {
        var slideZeroEnglish = new PresentationMediaTranscriptTrackDescriptor(
            0, 42, "Video", 0, "English", "en-US", "slide0-en.vtt", "text/vtt",
            PresentationMediaTranscriptTrackStatus.Available, string.Empty,
            [new(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Slide zero English")]);
        var slideZeroSpanish = slideZeroEnglish with
        {
            TrackIndex = 1,
            Label = "Spanish",
            Language = "es-ES",
            Source = "slide0-es.vtt",
            Cues = [new(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Slide zero Spanish")]
        };
        var slideOneEnglish = slideZeroEnglish with
        {
            SlideIndex = 1,
            Source = "slide1-en.vtt",
            Cues = [new(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Slide one English")]
        };

        var tracks = new[] { slideZeroEnglish, slideZeroSpanish, slideOneEnglish };
        PresentationMediaTranscriptPlanner.SelectPlaybackTrack(tracks, 0, 42, 0, 1)
            .Should().Be(slideZeroSpanish);
        PresentationMediaTranscriptPlanner.SelectPlaybackTrack(tracks, 1, 42, 0, 1)
            .Should().Be(slideOneEnglish);
    }

    [Fact]
    public void FindActiveCue_UsesHalfOpenTimeIntervals()
    {
        var track = new PresentationMediaTranscriptTrackDescriptor(
            SlideIndex: 0,
            ShapeId: 42,
            ShapeName: "Video",
            TrackIndex: 0,
            Label: "English",
            Language: "en-US",
            Source: "captions.vtt",
            ContentType: "text/vtt",
            Status: PresentationMediaTranscriptTrackStatus.Available,
            StatusMessage: string.Empty,
            Cues:
            [
                new(TimeSpan.Zero, TimeSpan.FromSeconds(1), "First"),
                new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Second")
            ]);

        PresentationMediaTranscriptPlanner.FindActiveCue(track, TimeSpan.Zero)!.Text.Should().Be("First");
        PresentationMediaTranscriptPlanner.FindActiveCue(track, TimeSpan.FromSeconds(1))!.Text.Should().Be("Second");
        PresentationMediaTranscriptPlanner.FindActiveCue(track, TimeSpan.FromSeconds(2)).Should().BeNull();
        PresentationMediaTranscriptPlanner.FindActiveCue(track, TimeSpan.FromMilliseconds(-1)).Should().BeNull();
    }

    [Fact]
    public void BuildTranscriptPlan_ParsesWebVttAndSrtCaptionBytes()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 42,
            Name = "Training video",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                IsVideo = true,
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/training.vtt",
                        ContentType = "text/vtt",
                        Language = "en-US",
                        Label = "English captions",
                        Bytes = Encoding.UTF8.GetBytes("""
                            WEBVTT

                            NOTE Imported authoring metadata

                            STYLE
                            ::cue(.speaker) { color: #ffcc00; background-color: rgb(0, 0, 0); font-family: "Aptos"; font-size: 18pt; font-weight: bold; text-decoration: underline; }

                            cue-1
                            00:00.000 --> 00:01.500 align:start position:0%
                            <v Speaker><lang en-GB><c.speaker>Revenue &amp; margin grew</c></lang></v>

                            00:02.000 --> 00:03.250
                            <v.Speaker><lang.en-GB><c.speaker><i>Next quarter</i></c></lang></v> stays on plan.
                            """)
                    },
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/training.srt",
                        ContentType = "application/x-subrip",
                        Language = "es-ES",
                        Label = "Spanish subtitles",
                        Bytes = Encoding.UTF8.GetBytes("""
                            1
                            00:00:04,000 --> 00:00:05,250
                            Hola <b>equipo</b>.

                            2
                            00:00:05,500 --> 00:00:07,000
                            Linea uno
                            linea dos
                            """)
                    }
                }
            }
        });

        var plan = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation);

        plan.SlideCount.Should().Be(1);
        plan.MediaShapeCount.Should().Be(1);
        plan.TrackCount.Should().Be(2);
        plan.CueCount.Should().Be(4);

        var webVtt = plan.Tracks[0];
        webVtt.Should().Match<PresentationMediaTranscriptTrackDescriptor>(track =>
            track.SlideIndex == 0 &&
            track.ShapeId == 42 &&
            track.ShapeName == "Training video" &&
            track.TrackIndex == 0 &&
            track.Label == "English captions" &&
            track.Language == "en-US" &&
            track.Source == "ppt/media/training.vtt" &&
            track.ContentType == "text/vtt" &&
            track.Status == PresentationMediaTranscriptTrackStatus.Available &&
            track.HasTranscript);
        webVtt.WebVttStyleSheet.Should().Contain("::cue(.speaker)");
        webVtt.Cues.Select(cue => cue.Text).Should().Equal(
            "Revenue & margin grew",
            "Next quarter stays on plan.");
        webVtt.Cues[0].StartTime.Should().Be(TimeSpan.Zero);
        webVtt.Cues[0].EndTime.Should().Be(TimeSpan.FromMilliseconds(1500));
        webVtt.Cues[0].Spans.Should().ContainSingle(span => span.Text == "Revenue & margin grew" && span.Bold && span.Underline && !span.Italic);
        webVtt.Cues[0].Spans[0].Voice.Should().Be("Speaker");
        webVtt.Cues[0].Spans[0].Language.Should().Be("en-GB");
        webVtt.Cues[0].Spans[0].Classes.Should().Equal("speaker");
        webVtt.Cues[0].Spans[0].ForegroundColorHex.Should().Be("FFCC00");
        webVtt.Cues[0].Spans[0].BackgroundColorHex.Should().Be("000000");
        webVtt.Cues[0].Spans[0].FontFamily.Should().Be("Aptos");
        webVtt.Cues[0].Spans[0].FontSizePx.Should().BeApproximately(24, 0.001);
        webVtt.Cues[0].Spans[0].Bold.Should().BeTrue();
        webVtt.Cues[0].Spans[0].Underline.Should().BeTrue();
        webVtt.Cues[1].Spans.Should().Contain(span => span.Text == "Next quarter" && span.Italic);
        webVtt.Cues[1].Spans.First(span => span.Text == "Next quarter").Voice.Should().Be("Speaker");
        webVtt.Cues[1].Spans.First(span => span.Text == "Next quarter").Language.Should().Be("en-GB");
        webVtt.Cues[1].TimeRangeText.Should().Be("0:02.000 - 0:03.250");

        var srt = plan.Tracks[1];
        srt.Status.Should().Be(PresentationMediaTranscriptTrackStatus.Available);
        srt.Cues.Select(cue => cue.Text).Should().Equal(
            "Hola equipo.",
            "Linea uno linea dos");
        srt.Cues[0].StartTime.Should().Be(TimeSpan.FromSeconds(4));
        srt.Cues[0].EndTime.Should().Be(TimeSpan.FromMilliseconds(5250));
        srt.Cues[0].Spans.Should().BeEmpty("SRT remains plain-text until its own styling contract is added");
    }

    [Fact]
    public void WebVttMultilineCue_IsPreservedWhenAuthoringAndReplacing()
    {
        var media = new MediaInfo { IsVideo = true };
        var descriptor = new PresentationMediaCaptionTrackAuthoringDescriptor(
            "English", "en-US", "captions.vtt",
            "WEBVTT\n\n00:00.000 --> 00:01.000\n<v Speaker>First line\nSecond line</v>");

        PresentationMediaTranscriptPlanner.CreateInternalCaptionTrack(media, descriptor).Succeeded.Should().BeTrue();
        PresentationMediaTranscriptPlanner.ReplaceInternalCaptionTrack(media, 0, descriptor).Succeeded.Should().BeTrue();

        Encoding.UTF8.GetString(media.CaptionTracks.Single().Bytes)
            .Should().Contain("<v Speaker>First line\r\nSecond line</v>");
    }

    [Fact]
    public void WebVttStyleSheet_IsPreservedWhenReplacingAnInternalTrack()
    {
        var media = new MediaInfo { IsVideo = true };
        media.CaptionTracks.Add(new MediaCaptionTrackInfo
        {
            Source = "ppt/media/styled.vtt",
            ContentType = "text/vtt",
            Bytes = Encoding.UTF8.GetBytes("""
                WEBVTT

                STYLE
                ::cue(.warning) { color: #ff0000; }

                00:00.000 --> 00:01.000
                <c.warning>Warning</c>
                """)
        });

        var result = PresentationMediaTranscriptPlanner.ReplaceInternalCaptionTrack(
            media,
            0,
            new PresentationMediaCaptionTrackAuthoringDescriptor(
                "Styled captions",
                "en-US",
                null,
                "WEBVTT\n\n00:00.000 --> 00:01.000\n<c.warning>Updated</c>"));

        result.Succeeded.Should().BeTrue();
        Encoding.UTF8.GetString(media.CaptionTracks.Single().Bytes)
            .Should().Contain("::cue(.warning) { color: #ff0000; }");
        Encoding.UTF8.GetString(media.CaptionTracks.Single().Bytes)
            .Should().Contain("<c.warning>Updated</c>");
    }

    [Fact]
    public void WebVttCueSettings_AreParsedAndPlacedWithoutAffectingDefaultCues()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 46,
            Name = "Positioned video",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/positioned.vtt",
                        ContentType = "text/vtt",
                        Bytes = Encoding.UTF8.GetBytes("""
                            WEBVTT

                            00:00.000 --> 00:02.000 position:25% line:30% size:50% align:start
                            Positioned

                            00:02.000 --> 00:04.000
                            Default
                            """)
                    }
                }
            }
        });

        var cues = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject.Cues;

        cues[0].PositionPercent.Should().Be(25);
        cues[0].LinePercent.Should().Be(30);
        cues[0].SizePercent.Should().Be(50);
        cues[0].Alignment.Should().Be(PresentationMediaTranscriptCueAlignment.Start);
        cues[1].PositionPercent.Should().BeNull();
        cues[1].SizePercent.Should().BeNull();

        var placement = PresentationMediaTranscriptPlanner.ComputeCaptionPlacement(
            cues[0], 800, 400, 80);
        placement.Should().Be(new PresentationMediaCaptionPlacement(200, 120, 400, 80));
    }

    [Fact]
    public void PlanOverlayPlacement_CentralizesDefaultCaptionHeightAndAbsoluteCoordinates()
    {
        var placement = PresentationMediaTranscriptPlanner.PlanOverlayPlacement(
            new PresentationMediaOverlayPlacementRequest(
                new LayoutRect(100, 50, 500, 200),
                OverlayWidth: 1280,
                OverlayHeight: 720,
                UseFullScreen: false));

        placement.MediaBounds.Should().Be(new LayoutRect(100, 50, 500, 200));
        placement.CaptionBounds.Should().Be(new LayoutRect(100, 210, 500, 40));
        placement.CaptionTextWidth.Should().BeNull();
        placement.CaptionTextHeight.Should().BeNull();
        placement.IsCaptionVertical.Should().BeFalse();
    }

    [Fact]
    public void PlanOverlayPlacement_NormalizesFullscreenAndVerticalCaptionGeometry()
    {
        var cue = new PresentationMediaTranscriptCueDescriptor(
            TimeSpan.Zero,
            TimeSpan.FromSeconds(1),
            "Vertical caption")
        {
            SizePercent = 50,
            WritingMode = PresentationMediaTranscriptCueWritingMode.VerticalRightToLeft
        };

        var placement = PresentationMediaTranscriptPlanner.PlanOverlayPlacement(
            new PresentationMediaOverlayPlacementRequest(
                new LayoutRect(100, 50, 500, 200),
                OverlayWidth: 1280,
                OverlayHeight: 720,
                UseFullScreen: true,
                Cue: cue));

        placement.MediaBounds.Should().Be(new LayoutRect(0, 0, 1280, 720));
        placement.CaptionBounds.Should().Be(new LayoutRect(1194, 180, 86, 360));
        placement.CaptionTextWidth.Should().Be(360);
        placement.CaptionTextHeight.Should().Be(86);
        placement.CaptionRotationDegrees.Should().Be(90);
        placement.IsCaptionVertical.Should().BeTrue();
    }

    [Fact]
    public void PlanOverlayPlacement_NormalizesInvalidOverlayExtents()
    {
        var placement = PresentationMediaTranscriptPlanner.PlanOverlayPlacement(
            new PresentationMediaOverlayPlacementRequest(
                new LayoutRect(double.NaN, double.PositiveInfinity, 0, -20),
                OverlayWidth: double.NaN,
                OverlayHeight: 0,
                UseFullScreen: false));

        placement.MediaBounds.Should().Be(new LayoutRect(0, 0, 1, 1));
        placement.CaptionBounds.Should().Be(new LayoutRect(0, 0, 1, 36));
    }

    [Fact]
    public void WebVttRegions_AreParsedOwnedByCuesAndUsedForPlacement()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 49,
            Name = "Regional captions",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/regions.vtt",
                        ContentType = "text/vtt",
                        Bytes = Encoding.UTF8.GetBytes("""
                            WEBVTT

                            REGION
                            id:lower
                            width:40%
                            lines:3
                            regionanchor:0%,100%
                            viewportanchor:10%,90%
                            scroll:up

                            00:00.000 --> 00:02.000 region:lower
                            Lower third
                            """)
                    }
                }
            }
        });

        var track = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject;

        track.Regions.Should().ContainSingle(region =>
            region.Id == "lower"
            && region.WidthPercent == 40
            && region.Lines == 3
            && region.RegionAnchorYPercent == 100
            && region.ViewportAnchorXPercent == 10
            && region.ViewportAnchorYPercent == 90
            && region.Scroll == "up");
        var cue = track.Cues.Should().ContainSingle().Subject;
        cue.RegionId.Should().Be("lower");

        PresentationMediaTranscriptPlanner.ComputeCaptionPlacement(
                cue,
                1000,
                600,
                24,
                track.Regions)
            .Should().Be(new PresentationMediaCaptionPlacement(100, 468, 400, 72));
    }

    [Fact]
    public void WebVttRegions_SurviveTypedCueReplacement()
    {
        var media = new MediaInfo
        {
            IsVideo = true,
            CaptionTracks =
            {
                new MediaCaptionTrackInfo
                {
                    Source = "ppt/media/regions.vtt",
                    ContentType = "text/vtt",
                    Bytes = Encoding.UTF8.GetBytes("""
                        WEBVTT

                        REGION
                        id:lower
                        width:40%
                        lines:3
                        regionanchor:0%,100%
                        viewportanchor:10%,90%

                        00:00.000 --> 00:02.000 region:lower
                        Original
                        """)
                }
            }
        };

        var result = PresentationMediaTranscriptPlanner.ReplaceInternalCaptionTrack(
            media,
            0,
            new PresentationMediaCaptionTrackAuthoringDescriptor(
                "Regional captions",
                "en-US",
                null,
                null,
                [new PresentationMediaTranscriptCueDescriptor(
                    TimeSpan.Zero,
                    TimeSpan.FromSeconds(2),
                    "Updated")
                {
                    RegionId = "lower"
                }]));

        result.Succeeded.Should().BeTrue();
        var bytes = Encoding.UTF8.GetString(media.CaptionTracks.Single().Bytes);
        bytes.Should().Contain("REGION");
        bytes.Should().Contain("id:lower");
        bytes.Should().Contain("region:lower");
        bytes.Should().Contain("Updated");
    }

    [Fact]
    public void WebVttVerticalCueSettings_ArePreservedAuthoredAndPlacedInWritingDirection()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 47,
            Name = "Vertical video",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/vertical.vtt",
                        ContentType = "text/vtt",
                        Bytes = Encoding.UTF8.GetBytes("""
                            WEBVTT

                            00:00.000 --> 00:02.000 position:75% line:10% size:40% align:end vertical:rl
                            Vertical cue
                            """)
                    }
                }
            }
        });

        var cue = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject.Cues.Should().ContainSingle().Subject;

        cue.WritingMode.Should().Be(PresentationMediaTranscriptCueWritingMode.VerticalRightToLeft);
        var placement = PresentationMediaTranscriptPlanner.ComputeCaptionPlacement(cue, 800, 400, 80);
        placement.Should().Be(new PresentationMediaCaptionPlacement(0, 140, 80, 160, 90));

        var media = new MediaInfo { IsVideo = true };
        var result = PresentationMediaTranscriptPlanner.CreateInternalCaptionTrack(
            media,
            new PresentationMediaCaptionTrackAuthoringDescriptor(
                "Vertical captions",
                "ja-JP",
                "ppt/media/vertical-authored.vtt",
                null,
                [new PresentationMediaTranscriptCueDescriptor(
                    TimeSpan.Zero,
                    TimeSpan.FromSeconds(2),
                    "Vertical text")
                {
                    WritingMode = PresentationMediaTranscriptCueWritingMode.VerticalLeftToRight
                }]));

        result.Succeeded.Should().BeTrue();
        Encoding.UTF8.GetString(media.CaptionTracks.Single().Bytes)
            .Should().Contain("vertical:lr");
    }

    [Theory]
    [InlineData("2", 160)]
    [InlineData("-1", 320)]
    public void WebVttIntegerLineSettings_PreserveSnapToLinePlacement(string line, double expectedY)
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 48,
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/snapped.vtt",
                        ContentType = "text/vtt",
                        Bytes = Encoding.UTF8.GetBytes($"""
                            WEBVTT

                            00:00.000 --> 00:02.000 line:{line}
                            Snapped cue
                            """)
                    }
                }
            }
        });

        var cue = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject.Cues.Should().ContainSingle().Subject;

        cue.LineNumber.Should().Be(int.Parse(line, CultureInfo.InvariantCulture));
        cue.LinePercent.Should().BeNull();
        PresentationMediaTranscriptPlanner.ComputeCaptionPlacement(cue, 800, 400, 80).Y
            .Should().Be(expectedY);

        var media = new MediaInfo { IsVideo = true };
        var result = PresentationMediaTranscriptPlanner.CreateInternalCaptionTrack(
            media,
            new PresentationMediaCaptionTrackAuthoringDescriptor(
                "Snapped captions",
                "en-US",
                "ppt/media/snapped-authored.vtt",
                null,
                [new PresentationMediaTranscriptCueDescriptor(TimeSpan.Zero, TimeSpan.FromSeconds(2), "Snapped cue")
                {
                    LineNumber = int.Parse(line, CultureInfo.InvariantCulture)
                }]));

        result.Succeeded.Should().BeTrue();
        Encoding.UTF8.GetString(media.CaptionTracks.Single().Bytes)
            .Should().Contain($"line:{line}");
    }

    [Fact]
    public void BuildTranscriptPlan_ParsesTtmlClockAndUnitTiming()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 43,
            Name = "TTML video",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                IsVideo = true,
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/training.ttml",
                        ContentType = "application/ttml+xml",
                        Language = "en-US",
                        Label = "English TTML",
                        Bytes = Encoding.UTF8.GetBytes("""
                            <?xml version="1.0" encoding="utf-8"?>
                            <tt xmlns="http://www.w3.org/ns/ttml">
                              <body><div>
                                <p begin="00:00:00.500" end="00:00:01.500">Hello <span>world</span>.</p>
                                <p begin="2s" dur="750ms">Second
                            cue.</p>
                              </div></body>
                            </tt>
                            """)
                    }
                }
            }
        });

        var track = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject;

        track.Status.Should().Be(PresentationMediaTranscriptTrackStatus.Available);
        track.Cues.Select(cue => cue.Text).Should().Equal("Hello world.", "Second cue.");
        track.Cues[0].StartTime.Should().Be(TimeSpan.FromMilliseconds(500));
        track.Cues[0].EndTime.Should().Be(TimeSpan.FromMilliseconds(1500));
        track.Cues[1].StartTime.Should().Be(TimeSpan.FromSeconds(2));
        track.Cues[1].EndTime.Should().Be(TimeSpan.FromMilliseconds(2750));
    }

    [Theory]
    [InlineData("<tt xmlns=\"http://www.w3.org/ns/ttml\"><body><div><p begin=\"1e300s\" dur=\"1s\">Huge unit time</p></div></body></tt>")]
    [InlineData("<tt xmlns=\"http://www.w3.org/ns/ttml\"><body><div><p begin=\"2147483647:00:00:00\" dur=\"1s\">Huge frame time</p></div></body></tt>")]
    [InlineData("<tt xmlns=\"http://www.w3.org/ns/ttml\"><body begin=\"900000000000s\"><div begin=\"900000000000s\"><p dur=\"1s\">Nested overflow</p></div></body></tt>")]
    public void BuildTranscriptPlan_IgnoresOverflowingTtmlTimesInsteadOfThrowing(string captionText)
    {
        var track = BuildTranscriptTrack("captions.ttml", "application/ttml+xml", captionText);

        track.Status.Should().Be(PresentationMediaTranscriptTrackStatus.Available);
        track.Cues.Should().BeEmpty();
    }

    [Theory]
    [InlineData("WEBVTT\n\n2147483647:00:00.000 --> 2147483647:00:01.000\nHuge cue")]
    [InlineData("1\n2147483647:00:00,000 --> 2147483647:00:01,000\nHuge cue")]
    public void BuildTranscriptPlan_IgnoresOverflowingWebVttAndSrtTimesInsteadOfThrowing(
        string captionText)
    {
        var source = captionText.StartsWith("WEBVTT", StringComparison.Ordinal)
            ? "captions.vtt"
            : "captions.srt";
        var contentType = source.EndsWith(".vtt", StringComparison.Ordinal)
            ? "text/vtt"
            : "application/x-subrip";

        var track = BuildTranscriptTrack(source, contentType, captionText);

        track.Status.Should().Be(PresentationMediaTranscriptTrackStatus.Available);
        track.Cues.Should().BeEmpty();
    }

    [Fact]
    public void BuildTranscriptPlan_ParsesDfxpInheritedOffsetsAndFrameClock()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 44,
            Name = "DFXP video",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                IsVideo = true,
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/captions.dfxp",
                        ContentType = "application/ttaf+xml",
                        Bytes = Encoding.UTF8.GetBytes("""
                            <?xml version="1.0" encoding="utf-8"?>
                            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:ttp="http://www.w3.org/ns/ttml#parameter"
                                ttp:frameRate="25">
                              <body begin="00:00:00.500"><div begin="00:00:01:00">
                                <p begin="00:00:00:10" dur="00:00:00:15">Frame based <span>DFXP</span> cue.</p>
                              </div></body>
                            </tt>
                            """)
                    }
                }
            }
        });

        var track = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject;

        track.Status.Should().Be(PresentationMediaTranscriptTrackStatus.Available);
        track.Cues.Should().ContainSingle();
        track.Cues[0].Text.Should().Be("Frame based DFXP cue.");
        track.Cues[0].StartTime.Should().Be(TimeSpan.FromMilliseconds(1900));
        track.Cues[0].EndTime.Should().Be(TimeSpan.FromMilliseconds(2500));
    }

    [Fact]
    public void BuildTranscriptPlan_ClampsTtmlCueToInheritedAncestorEnd()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 45,
            Name = "Bounded TTML video",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                IsVideo = true,
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/bounded.ttml",
                        ContentType = "application/ttml+xml",
                        Bytes = Encoding.UTF8.GetBytes("""
                            <tt xmlns="http://www.w3.org/ns/ttml">
                              <body begin="500ms" dur="1000ms"><div begin="250ms" end="400ms">
                                <p begin="100ms" dur="1000ms">Bounded cue.</p>
                              </div></body>
                            </tt>
                            """)
                    }
                }
            }
        });

        var cue = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject.Cues.Should().ContainSingle().Subject;

        cue.StartTime.Should().Be(TimeSpan.FromMilliseconds(850));
        cue.EndTime.Should().Be(TimeSpan.FromMilliseconds(900));
    }

    [Fact]
    public void BuildTranscriptPlan_ResolvesSequentialTtmlChildrenFromPreviousCueEnd()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 46,
            Name = "Sequential TTML video",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                IsVideo = true,
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/sequential.ttml",
                        ContentType = "application/ttml+xml",
                        Bytes = Encoding.UTF8.GetBytes("""
                            <tt xmlns="http://www.w3.org/ns/ttml">
                              <body timeContainer="seq">
                                <p dur="1s">First sequential cue.</p>
                                <p begin="250ms" dur="500ms">Second sequential cue.</p>
                              </body>
                            </tt>
                            """)
                    }
                }
            }
        });

        var cues = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject.Cues;

        cues.Select(cue => cue.Text).Should().Equal("First sequential cue.", "Second sequential cue.");
        cues[0].StartTime.Should().Be(TimeSpan.Zero);
        cues[0].EndTime.Should().Be(TimeSpan.FromSeconds(1));
        cues[1].StartTime.Should().Be(TimeSpan.FromMilliseconds(1250));
        cues[1].EndTime.Should().Be(TimeSpan.FromMilliseconds(1750));
    }

    [Fact]
    public void BuildTranscriptPlan_ParsesInheritedTtmlCueStylesAndOverrides()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 47,
            Name = "Styled TTML video",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                IsVideo = true,
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/styled.ttml",
                        ContentType = "application/ttml+xml",
                        Bytes = Encoding.UTF8.GetBytes("""
                            <tt xmlns="http://www.w3.org/ns/ttml"
                                xmlns:tts="http://www.w3.org/ns/ttml#styling"
                                xmlns:ttm="http://www.w3.org/ns/ttml#metadata">
                              <body tts:fontFamily="Aptos" tts:fontSize="18px" tts:opacity="60%"
                                    tts:color="#112233" ttm:agent="Narrator" xml:lang="en-GB">
                                <div><p begin="0s" dur="2s">
                                  <span tts:fontWeight="bold">Hello </span>
                                  <span tts:fontStyle="italic" tts:textDecoration="underline"
                                        tts:backgroundColor="yellow" tts:opacity="0.25">styled</span>
                                  <span tts:fontWeight="normal"> end</span>
                                </p></div>
                              </body>
                            </tt>
                            """)
                    }
                }
            }
        });

        var cue = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject.Cues.Should().ContainSingle().Subject;

        cue.Text.Should().Be("Hello styled end");
        cue.Spans.Select(span => span.Text).Should().Equal("Hello ", "styled", " end");
        cue.Spans.Should().HaveCount(3);
        cue.Spans[0].Should().Match<PresentationMediaTranscriptCueSpan>(span =>
            span.Bold
            && span.ForegroundColorHex == "112233"
            && span.FontFamily == "Aptos"
            && span.FontSizePx == 18
            && span.Opacity == 0.6
            && span.Voice == "Narrator"
            && span.Language == "en-GB");
        cue.Spans[1].Should().Match<PresentationMediaTranscriptCueSpan>(span =>
            !span.Bold
            && span.Italic
            && span.Underline
            && span.BackgroundColorHex == "FFFF00"
            && span.Opacity == 0.25);
        cue.Spans[2].Bold.Should().BeFalse();
    }

    [Fact]
    public void BuildTranscriptPlan_ResolvesTtmlStyleReferencesAndInheritedChainsWithInlineOverrides()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 50,
            Name = "Referenced-style TTML video",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                IsVideo = true,
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/referenced-styles.ttml",
                        ContentType = "application/ttml+xml",
                        Bytes = Encoding.UTF8.GetBytes("""
                            <tt xmlns="http://www.w3.org/ns/ttml"
                                xmlns:tts="http://www.w3.org/ns/ttml#styling">
                              <head><styling>
                                <style xml:id="base" tts:fontFamily="Aptos" tts:fontSize="18px"
                                       tts:color="#112233" tts:backgroundColor="black"
                                       tts:fontWeight="bold" tts:opacity="60%" />
                                <style xml:id="emphasis" style="base"
                                       tts:fontStyle="italic" tts:textDecoration="underline" />
                                <style xml:id="cycle-a" style="cycle-b" tts:color="#445566" />
                                <style xml:id="cycle-b" style="cycle-a" tts:fontWeight="bold" />
                              </styling></head>
                              <body><div><p begin="0s" dur="2s" style="base">
                                <span style="emphasis">Inherited chain</span>
                                <span style="cycle-a" tts:fontWeight="normal" tts:color="yellow"> inline override</span>
                              </p></div></body>
                            </tt>
                            """)
                    }
                }
            }
        });

        var cue = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject.Cues.Should().ContainSingle().Subject;

        cue.Spans.Select(span => span.Text).Should().Equal("Inherited chain", " inline override");
        cue.Spans[0].Should().Match<PresentationMediaTranscriptCueSpan>(span =>
            span.Bold
            && span.Italic
            && span.Underline
            && span.ForegroundColorHex == "112233"
            && span.BackgroundColorHex == "000000"
            && span.FontFamily == "Aptos"
            && span.FontSizePx == 18
            && span.Opacity == 0.6);
        cue.Spans[1].Should().Match<PresentationMediaTranscriptCueSpan>(span =>
            !span.Bold
            && !span.Italic
            && !span.Underline
            && span.ForegroundColorHex == "FFFF00"
            && span.BackgroundColorHex == "000000"
            && span.FontFamily == "Aptos"
            && span.FontSizePx == 18
            && span.Opacity == 0.6);
    }

    [Fact]
    public void BuildTranscriptPlan_ParsesTtmlRegionLayoutAndWritingMode()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 49,
            Name = "Region TTML video",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                IsVideo = true,
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/region.ttml",
                        ContentType = "application/ttml+xml",
                        Bytes = Encoding.UTF8.GetBytes("""
                            <tt xmlns="http://www.w3.org/ns/ttml"
                                xmlns:tts="http://www.w3.org/ns/ttml#styling">
                              <head><layout>
                                <region xml:id="side" tts:origin="10% 72%"
                                        tts:extent="80% 20%" tts:displayAlign="after"
                                        tts:textAlign="end" tts:writingMode="tbrl" />
                              </layout></head>
                              <body><div><p begin="1s" dur="2s" region="side">Side cue.</p></div></body>
                            </tt>
                            """)
                    }
                }
            }
        });

        var cue = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject.Cues.Should().ContainSingle().Subject;

        cue.PositionPercent.Should().Be(72);
        cue.LinePercent.Should().Be(10);
        cue.SizePercent.Should().Be(20);
        cue.Alignment.Should().Be(PresentationMediaTranscriptCueAlignment.End);
        cue.WritingMode.Should().Be(PresentationMediaTranscriptCueWritingMode.VerticalRightToLeft);

        var placement = PresentationMediaTranscriptPlanner.ComputeCaptionPlacement(cue, 800, 400, 80);
        placement.Should().Be(new PresentationMediaCaptionPlacement(0, 208, 80, 80, 90));
    }

    [Fact]
    public void ReplaceInternalCaptionTrack_FromStyledCues_PreservesTtmlSpanStyles()
    {
        var media = new MediaInfo
        {
            IsVideo = true,
            CaptionTracks =
            {
                new MediaCaptionTrackInfo
                {
                    Source = "ppt/media/styled.ttml",
                    ContentType = "application/ttml+xml",
                    Bytes = Encoding.UTF8.GetBytes("<tt xmlns=\"http://www.w3.org/ns/ttml\" />")
                }
            }
        };

        var result = PresentationMediaTranscriptPlanner.ReplaceInternalCaptionTrack(
            media,
            0,
            new PresentationMediaCaptionTrackAuthoringDescriptor(
                Label: null,
                Language: null,
                Source: null,
                TranscriptText: null,
                Cues:
                [
                    new PresentationMediaTranscriptCueDescriptor(
                        TimeSpan.Zero,
                        TimeSpan.FromSeconds(2),
                        "Hello styled")
                    {
                        PositionPercent = 10,
                        LinePercent = 70,
                        SizePercent = 80,
                        Alignment = PresentationMediaTranscriptCueAlignment.End,
                        WritingMode = PresentationMediaTranscriptCueWritingMode.VerticalRightToLeft,
                        Spans =
                        [
                            new PresentationMediaTranscriptCueSpan(
                                "Hello ",
                                Bold: true)
                            {
                                ForegroundColorHex = "112233",
                                FontFamily = "Aptos",
                                FontSizePx = 18,
                                Opacity = 0.4,
                                Voice = "Narrator",
                                Language = "en-GB"
                            },
                            new PresentationMediaTranscriptCueSpan(
                                "styled",
                                Italic: true,
                                Underline: true)
                        ]
                    }
                ]));

        result.Succeeded.Should().BeTrue();
        var track = media.CaptionTracks.Should().ContainSingle().Subject;
        var text = Encoding.UTF8.GetString(track.Bytes);
        text.Should().Contain("fontWeight=\"bold\"");
        text.Should().Contain("fontStyle=\"italic\"");
        text.Should().Contain("textDecoration=\"underline\"");
        text.Should().Contain("color=\"#112233\"");
        text.Should().Contain("fontFamily=\"Aptos\"");
        text.Should().Contain("fontSize=\"18px\"");
        text.Should().Contain("opacity=\"0.4\"");
        text.Should().Contain("agent=\"Narrator\"");
        text.Should().Contain("xml:lang=\"en-GB\"");
        text.Should().Contain("textAlign=\"end\"");
        text.Should().Contain("writingMode=\"tbrl\"");
        text.Should().Contain("origin=\"70% 10%\"");
        text.Should().Contain("extent=\"auto 80%\"");

        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 48,
            Name = "Styled caption video",
            Kind = SlideShapeKind.Media,
            Media = media
        });

        var cue = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject.Cues.Should().ContainSingle().Subject;
        cue.Spans.Select(span => span.Text).Should().Equal("Hello ", "styled");
        cue.Spans[0].Bold.Should().BeTrue();
        cue.Spans[0].Opacity.Should().Be(0.4);
        cue.Spans[1].Italic.Should().BeTrue();
        cue.PositionPercent.Should().Be(10);
        cue.LinePercent.Should().Be(70);
        cue.SizePercent.Should().Be(80);
        cue.Alignment.Should().Be(PresentationMediaTranscriptCueAlignment.End);
        cue.WritingMode.Should().Be(PresentationMediaTranscriptCueWritingMode.VerticalRightToLeft);
    }

    [Fact]
    public void BuildTranscriptPlan_ClassifiesExternalNoBytesAndUnsupportedTracks()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 77,
            Name = "Linked briefing",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                IsVideo = true,
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = "https://example.com/captions.vtt",
                        Label = "External English",
                        IsExternal = true
                    },
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/empty.vtt",
                        Label = "Empty bytes",
                        ContentType = "text/vtt"
                    },
                    new MediaCaptionTrackInfo
                    {
                        Source = "ppt/media/captions.ass",
                        ContentType = "text/x-ass",
                        Label = "ASS",
                        Bytes = Encoding.UTF8.GetBytes("[Events]\nDialogue: 0,0:00:00.00,0:00:01.00,Default,,0,0,0,,Unsupported")
                    }
                }
            }
        });

        var plan = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation);

        plan.TrackCount.Should().Be(3);
        plan.CueCount.Should().Be(0);
        plan.Tracks.Select(track => track.Status).Should().Equal(
            PresentationMediaTranscriptTrackStatus.External,
            PresentationMediaTranscriptTrackStatus.NoBytes,
            PresentationMediaTranscriptTrackStatus.UnsupportedFormat);
        plan.Tracks[0].StatusMessage.Should().Be("External caption track is not used for transcript planning.");
        plan.Tracks[1].StatusMessage.Should().Be("Caption track has no authored bytes.");
        plan.Tracks[2].StatusMessage.Should().Be("Caption track format is not supported for transcript planning.");
        plan.Tracks.Should().OnlyContain(track => !track.HasTranscript);
    }

    [Fact]
    public void CreateInternalCaptionTrack_FromTypedCues_AppendsWebVttBytesAndPreservesExternalTracks()
    {
        var media = new MediaInfo
        {
            IsVideo = true,
            CaptionTracks =
            {
                new MediaCaptionTrackInfo
                {
                    Source = "https://cdn.example.com/demo.vtt",
                    Label = "External captions",
                    Language = "en-US",
                    IsExternal = true
                }
            }
        };

        var result = PresentationMediaTranscriptPlanner.CreateInternalCaptionTrack(
            media,
            new PresentationMediaCaptionTrackAuthoringDescriptor(
                Label: " Product demo captions ",
                Language: " en-US ",
                Source: "ppt/media/product-demo.vtt",
                TranscriptText: null,
                Cues:
                [
                    new PresentationMediaTranscriptCueDescriptor(
                        TimeSpan.Zero,
                        TimeSpan.FromMilliseconds(1500),
                        "Revenue & margin <grew>")
                ]));

        result.Succeeded.Should().BeTrue();
        result.TrackIndex.Should().Be(1);
        media.CaptionTracks.Should().HaveCount(2);
        media.CaptionTracks[0].Should().Match<MediaCaptionTrackInfo>(track =>
            track.IsExternal &&
            track.Source == "https://cdn.example.com/demo.vtt" &&
            track.Label == "External captions");

        var track = media.CaptionTracks[1];
        track.Should().Match<MediaCaptionTrackInfo>(caption =>
            !caption.IsExternal &&
            caption.Source == "ppt/media/product-demo.vtt" &&
            caption.ContentType == "text/vtt" &&
            caption.Language == "en-US" &&
            caption.Label == "Product demo captions");

        var text = Encoding.UTF8.GetString(track.Bytes);
        text.Should().StartWith("WEBVTT\r\n\r\n");
        text.Should().Contain("00:00:00.000 --> 00:00:01.500");
        text.Should().Contain("Revenue &amp; margin &lt;grew&gt;");

        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 91,
            Name = "Product demo",
            Kind = SlideShapeKind.Media,
            Media = media
        });

        var plan = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation);

        plan.TrackCount.Should().Be(2);
        plan.CueCount.Should().Be(1);
        plan.Tracks[0].Status.Should().Be(PresentationMediaTranscriptTrackStatus.External);
        plan.Tracks[1].Should().Match<PresentationMediaTranscriptTrackDescriptor>(descriptor =>
            descriptor.Status == PresentationMediaTranscriptTrackStatus.Available &&
            descriptor.Label == "Product demo captions" &&
            descriptor.Cues[0].Text == "Revenue & margin <grew>");
    }

    [Fact]
    public void ReplaceInternalCaptionTrack_FromTranscriptText_PreservesExistingSrtFormat()
    {
        var media = new MediaInfo
        {
            IsVideo = true,
            CaptionTracks =
            {
                new MediaCaptionTrackInfo
                {
                    Source = "ppt/media/legacy.srt",
                    ContentType = "application/x-subrip",
                    RelationshipId = "rIdLegacyCaption",
                    Label = "Legacy captions",
                    Language = "es-ES",
                    Bytes = Encoding.UTF8.GetBytes("""
                        1
                        00:00:00,000 --> 00:00:01,000
                        Legacy cue
                        """)
                }
            }
        };

        var result = PresentationMediaTranscriptPlanner.ReplaceInternalCaptionTrack(
            media,
            0,
            new PresentationMediaCaptionTrackAuthoringDescriptor(
                Label: null,
                Language: "fr-FR",
                Source: null,
                TranscriptText: """
                    1
                    00:00:02,000 --> 00:00:03,250
                    Bonjour <b>equipe</b>.
                    """));

        result.Succeeded.Should().BeTrue();
        result.TrackIndex.Should().Be(0);

        var track = media.CaptionTracks.Should().ContainSingle().Subject;
        track.Source.Should().Be("ppt/media/legacy.srt");
        track.ContentType.Should().Be("application/x-subrip");
        track.RelationshipId.Should().Be("rIdLegacyCaption");
        track.Language.Should().Be("fr-FR");
        track.Label.Should().Be("Legacy captions");
        track.IsExternal.Should().BeFalse();

        var text = Encoding.UTF8.GetString(track.Bytes);
        text.Should().Contain("00:00:02,000 --> 00:00:03,250");
        text.Should().Contain("Bonjour equipe.");
    }

    [Fact]
    public void ReplaceInternalCaptionTrack_FromTypedCues_PreservesNativeTtmlFormatAndPackageIdentity()
    {
        var media = new MediaInfo
        {
            IsVideo = true,
            CaptionTracks =
            {
                new MediaCaptionTrackInfo
                {
                    RelationshipId = "rIdNativeTtml",
                    Source = "ppt/media/native-caption.ttml",
                    ContentType = "application/ttml+xml",
                    Label = "Native captions",
                    Language = "en-US",
                    Bytes = Encoding.UTF8.GetBytes("""
                        <tt xmlns="http://www.w3.org/ns/ttml"><body><div>
                          <p begin="00:00:00.000" end="00:00:01.000">Old cue.</p>
                        </div></body></tt>
                        """)
                }
            }
        };

        var result = PresentationMediaTranscriptPlanner.ReplaceInternalCaptionTrack(
            media,
            0,
            new PresentationMediaCaptionTrackAuthoringDescriptor(
                Label: null,
                Language: null,
                Source: null,
                TranscriptText: null,
                Cues:
                [
                    new PresentationMediaTranscriptCueDescriptor(
                        TimeSpan.FromMilliseconds(500),
                        TimeSpan.FromMilliseconds(1750),
                        "New <caption> cue")
                ]));

        result.Succeeded.Should().BeTrue();

        var track = media.CaptionTracks.Should().ContainSingle().Subject;
        track.Source.Should().Be("ppt/media/native-caption.ttml");
        track.ContentType.Should().Be("application/ttml+xml");
        track.RelationshipId.Should().Be("rIdNativeTtml");
        var text = Encoding.UTF8.GetString(track.Bytes);
        text.Should().Contain("<tt xmlns=\"http://www.w3.org/ns/ttml\">");
        text.Should().Contain("begin=\"00:00:00.500\"");
        text.Should().Contain("New &lt;caption&gt; cue");
        text.Should().NotContain("WEBVTT");

        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 92,
            Name = "Native caption video",
            Kind = SlideShapeKind.Media,
            Media = media
        });

        var cue = PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject.Cues.Should().ContainSingle().Subject;
        cue.StartTime.Should().Be(TimeSpan.FromMilliseconds(500));
        cue.EndTime.Should().Be(TimeSpan.FromMilliseconds(1750));
        cue.Text.Should().Be("New <caption> cue");
    }

    [Fact]
    public void CaptionAuthoringPanePlan_ExposesSharedCreateReplaceDeleteState()
    {
        var presentation = Presentation.CreateEmpty();
        var media = new MediaInfo
        {
            IsVideo = true,
            CaptionTracks =
            {
                new MediaCaptionTrackInfo
                {
                    Source = "https://cdn.example.com/external.vtt",
                    Label = "External captions",
                    IsExternal = true
                },
                new MediaCaptionTrackInfo
                {
                    Source = "ppt/media/internal.vtt",
                    ContentType = "text/vtt",
                    Label = "Internal captions",
                    Language = "en-US",
                    Bytes = Encoding.UTF8.GetBytes("WEBVTT\r\n\r\n00:00:00.000 --> 00:00:01.000\r\nExisting cue\r\n")
                }
            }
        };
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 401,
            Name = "Captioned media",
            Kind = SlideShapeKind.Media,
            Media = media
        });

        var externalPlan = PresentationMediaTranscriptPlanner.BuildCaptionAuthoringPanePlan(
            presentation.Slides[0],
            0,
            [401],
            selectedTrackIndex: 0,
            proposedLabel: null,
            proposedLanguage: null,
            proposedSource: null,
            proposedTranscriptText: null);

        externalPlan.ShapeId.Should().Be(401);
        externalPlan.Tracks.Should().HaveCount(2);
        externalPlan.SelectedTrackIndex.Should().Be(0);
        externalPlan.SelectedTrackListIndex.Should().Be(0);
        externalPlan.Tracks.Select(track => track.DisplayText).Should().Equal(
            "1. External captions (unavailable)",
            "2. Internal captions (available)");
        externalPlan.Tracks.Select(track => track.IsSelected).Should().Equal(true, false);
        externalPlan.Message.Should().Be(PresentationMediaTranscriptPlanner.CaptionAuthoringExternalTrackMessage);
        externalPlan.Actions.Single(action =>
                action.CommandId == PresentationMediaTranscriptPlanner.CaptionAuthoringPaneReplaceCommandId)
            .DisabledReason.Should().Be(PresentationMediaTranscriptPlanner.MissingCaptionContentMessage);
        externalPlan.Actions.Single(action =>
                action.CommandId == PresentationMediaTranscriptPlanner.CaptionAuthoringPaneDeleteCommandId)
            .IsEnabled.Should().BeTrue();

        var internalPlan = PresentationMediaTranscriptPlanner.BuildCaptionAuthoringPanePlan(
            presentation.Slides[0],
            0,
            [401],
            selectedTrackIndex: 1,
            proposedLabel: null,
            proposedLanguage: null,
            proposedSource: null,
            proposedTranscriptText: null);

        internalPlan.Label.Value.Should().Be("Internal captions");
        internalPlan.SelectedTrackListIndex.Should().Be(1);
        internalPlan.Tracks.Select(track => track.IsSelected).Should().Equal(false, true);
        internalPlan.Language.Value.Should().Be("en-US");
        internalPlan.Source.Value.Should().Be("ppt/media/internal.vtt");
        internalPlan.TranscriptText.Value.Should().Contain("Existing cue");
        internalPlan.Actions.Single(action =>
                action.CommandId == PresentationMediaTranscriptPlanner.CaptionAuthoringPaneReplaceCommandId)
            .IsEnabled.Should().BeTrue();
        internalPlan.Actions.Single(action =>
                action.CommandId == PresentationMediaTranscriptPlanner.CaptionAuthoringPaneDeleteCommandId)
            .IsEnabled.Should().BeTrue();

        var missingSelection = PresentationMediaTranscriptPlanner.BuildCaptionAuthoringPanePlan(
            presentation.Slides[0],
            0,
            [],
            selectedTrackIndex: null,
            proposedLabel: null,
            proposedLanguage: null,
            proposedSource: null,
            proposedTranscriptText: null);

        missingSelection.HasSelectedMedia.Should().BeFalse();
        missingSelection.SelectedTrackListIndex.Should().Be(-1);
        missingSelection.Actions.Should().Contain(action =>
            action.CommandId == PresentationMediaTranscriptPlanner.CaptionAuthoringPaneCreateCommandId &&
            action.DisabledReason == PresentationMediaTranscriptPlanner.MissingSelectedMediaMessage);
    }

    [Fact]
    public void CaptionAuthoringPanePlan_ResolvesInvalidSelectionToFirstAvailableTrack()
    {
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 17,
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Label = "Remote",
                        Source = "https://example.com/captions.vtt",
                        IsExternal = true
                    },
                    new MediaCaptionTrackInfo
                    {
                        Label = "Embedded",
                        Source = "ppt/media/captions.vtt",
                        Bytes = Encoding.UTF8.GetBytes("WEBVTT\r\n\r\n")
                    }
                }
            }
        });

        var plan = PresentationMediaTranscriptPlanner.BuildCaptionAuthoringPanePlan(
            slide,
            0,
            [17],
            selectedTrackIndex: 42,
            proposedLabel: null,
            proposedLanguage: null,
            proposedSource: null,
            proposedTranscriptText: null);

        plan.SelectedTrackIndex.Should().Be(1);
        plan.SelectedTrackListIndex.Should().Be(1);
        plan.SelectedTrack.Should().BeSameAs(plan.Tracks[1]);
        plan.Tracks[1].IsSelected.Should().BeTrue();
    }

    [Fact]
    public void ReplaceCaptionTrack_FromExternalLinkCreatesAnEmbeddedTrackInTheSameSlot()
    {
        var media = new MediaInfo
        {
            IsVideo = true,
            CaptionTracks =
            {
                new MediaCaptionTrackInfo
                {
                    RelationshipId = "rIdExternalCaption",
                    Source = "https://cdn.example.com/captions.vtt",
                    Label = "Remote captions",
                    Language = "en-US",
                    IsExternal = true
                }
            }
        };

        var result = PresentationMediaTranscriptPlanner.ReplaceInternalCaptionTrack(
            media,
            0,
            new PresentationMediaCaptionTrackAuthoringDescriptor(
                Label: "Local captions",
                Language: null,
                Source: null,
                TranscriptText: "WEBVTT\n\n00:00:00.000 --> 00:00:01.000\nLocal cue"));

        result.Succeeded.Should().BeTrue();
        var replacement = media.CaptionTracks.Should().ContainSingle().Subject;
        replacement.RelationshipId.Should().Be("rIdExternalCaption");
        replacement.Source.Should().Be("ppt/media/authored-captions1.vtt");
        replacement.IsExternal.Should().BeFalse();
        replacement.Label.Should().Be("Local captions");
        replacement.Language.Should().Be("en-US");
        Encoding.UTF8.GetString(replacement.Bytes).Should().Contain("Local cue");
    }

    [Fact]
    public void CaptionTrackAuthoring_RejectsInvalidCuesAndDeletesExternalLinksWithoutTouchingTheResource()
    {
        var media = new MediaInfo
        {
            IsVideo = true,
            CaptionTracks =
            {
                new MediaCaptionTrackInfo
                {
                    Source = "https://cdn.example.com/captions.vtt",
                    Label = "External captions",
                    IsExternal = true
                },
                new MediaCaptionTrackInfo
                {
                    Source = "ppt/media/internal.vtt",
                    ContentType = "text/vtt",
                    Label = "Internal captions",
                    Bytes = Encoding.UTF8.GetBytes("WEBVTT\r\n\r\n00:00:00.000 --> 00:00:01.000\r\nInternal cue\r\n")
                }
            }
        };

        var invalidCreate = PresentationMediaTranscriptPlanner.CreateInternalCaptionTrack(
            media,
            new PresentationMediaCaptionTrackAuthoringDescriptor(
                Label: "Broken",
                Language: "en-US",
                Source: "ppt/media/broken.vtt",
                TranscriptText: null,
                Cues:
                [
                    new PresentationMediaTranscriptCueDescriptor(
                        TimeSpan.FromSeconds(2),
                        TimeSpan.FromSeconds(1),
                        "Backwards cue")
                ]));

        invalidCreate.Succeeded.Should().BeFalse();
        invalidCreate.ErrorMessage.Should().Be(PresentationMediaTranscriptPlanner.InvalidCaptionCueTimingMessage);
        media.CaptionTracks.Should().HaveCount(2);

        var externalDelete = PresentationMediaTranscriptPlanner.DeleteInternalCaptionTrack(media, 0);

        externalDelete.Succeeded.Should().BeTrue();
        externalDelete.TrackIndex.Should().Be(0);
        externalDelete.Track.Should().NotBeNull();
        externalDelete.Track!.IsExternal.Should().BeTrue();
        externalDelete.Track.Source.Should().Be("https://cdn.example.com/captions.vtt");
        media.CaptionTracks.Should().ContainSingle()
            .Which.IsExternal.Should().BeFalse();

        var internalDelete = PresentationMediaTranscriptPlanner.DeleteInternalCaptionTrack(media, 0);

        internalDelete.Succeeded.Should().BeTrue();
        internalDelete.TrackIndex.Should().Be(0);
        media.CaptionTracks.Should().BeEmpty();
    }

    [Fact]
    public void EditingSessionCaptionAuthoring_DeletesExternalTrackThroughUndoBus()
    {
        var presentation = Presentation.CreateEmpty();
        var mediaShape = new SlideShape
        {
            Id = 902,
            Name = "Recorded video",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                IsVideo = true,
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        RelationshipId = "rIdCaption1",
                        Source = "https://cdn.example.com/captions.vtt",
                        Label = "Remote captions",
                        IsExternal = true,
                    }
                }
            }
        };
        presentation.Slides[0].Shapes.Add(mediaShape);

        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        editor.Select(mediaShape.Id);
        var plan = PresentationMediaTranscriptPlanner.BuildCaptionAuthoringMutationPlan(
            mediaShape.Media,
            PresentationMediaCaptionAuthoringIntentKind.Delete,
            trackIndex: 0,
            descriptor: null);

        var result = editor.ApplyMediaCaptionAuthoring(plan);

        result.Succeeded.Should().BeTrue();
        result.Track.Should().Match<MediaCaptionTrackInfo>(track =>
            track.IsExternal &&
            track.RelationshipId == "rIdCaption1" &&
            track.Source == "https://cdn.example.com/captions.vtt");
        mediaShape.Media.CaptionTracks.Should().BeEmpty();
        editor.CanUndo.Should().BeTrue();

        editor.Undo();
        mediaShape.Media.CaptionTracks.Should().ContainSingle()
            .Which.Should().Match<MediaCaptionTrackInfo>(track =>
                track.IsExternal &&
                track.RelationshipId == "rIdCaption1" &&
                track.Source == "https://cdn.example.com/captions.vtt");

        editor.Redo();
        mediaShape.Media.CaptionTracks.Should().BeEmpty();
    }

    private static PresentationMediaTranscriptTrackDescriptor BuildTranscriptTrack(
        string source,
        string contentType,
        string captionText)
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 999,
            Name = "Captioned video",
            Kind = SlideShapeKind.Media,
            Media = new MediaInfo
            {
                IsVideo = true,
                CaptionTracks =
                {
                    new MediaCaptionTrackInfo
                    {
                        Source = source,
                        ContentType = contentType,
                        Bytes = Encoding.UTF8.GetBytes(captionText),
                    }
                }
            }
        });

        return PresentationMediaTranscriptPlanner.BuildTranscriptPlan(presentation)
            .Tracks.Should().ContainSingle().Subject;
    }
}
