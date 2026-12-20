using FreeP.App.Compositor;
using FreeP.Core.Model;
using FreeP.Core.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationVideoFrameTimelineTests
{
    [Fact]
    public void BudgetIsSharedAndReportsReducedTransitions()
    {
        Assert.Equal(new[] { 2, 1, 0, 1 }, PresentationVideoFrameTimeline.AllocateBudget([12, 12, 0, 2], 4));
        Assert.Equal(new[] { 1, 1, 0 }, PresentationVideoFrameTimeline.AllocateBudget([12, 12, 12], 2));
    }

    [Fact]
    public void FadeThroughBlackSurvivesRoundTripAndClone()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides[0].Transition = new SlideTransition { Kind = TransitionKind.Fade, FadeThroughBlack = true };
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(deck, stream);
        var reopened = PptxPackageReader.Read(new MemoryStream(stream.ToArray()));
        Assert.True(reopened.Slides[0].Transition!.FadeThroughBlack);
        Assert.True(SlideCloner.CloneSlide(reopened.Slides[0]).Transition!.FadeThroughBlack);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData("0", false)]
    [InlineData("false", false)]
    [InlineData("TRUE", false)]
    [InlineData(null, false)]
    public void FadeThroughBlackReadsOoxmlBooleanLexicalValues(string? value, bool expected)
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides[0].Transition = new SlideTransition { Kind = TransitionKind.Fade, FadeThroughBlack = true };
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(deck, stream);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("ppt/slides/slide1.xml")!;
            XDocument xml;
            using (var input = entry.Open()) xml = XDocument.Load(input);
            var fades = xml.Descendants().Where(element =>
                element.Name.LocalName == "fade" && element.Parent?.Name.LocalName == "transition").ToArray();
            Assert.NotEmpty(fades);
            foreach (var fade in fades)
                fade.SetAttributeValue("thruBlk", value);
            entry.Delete();
            using var output = zip.CreateEntry("ppt/slides/slide1.xml").Open();
            xml.Save(output);
        }
        var reopened = PptxPackageReader.Read(new MemoryStream(stream.ToArray()));
        Assert.Equal(expected, reopened.Slides[0].Transition!.FadeThroughBlack);
    }

    [Fact]
    public void FadeSamplesPreserveDurationAndEndWithHold()
    {
        var samples = PresentationVideoFrameTimeline.Plan(
            new SlideTransition { Kind = TransitionKind.Fade, DurationMs = 500 },
            TimeSpan.FromSeconds(3), 20);
        Assert.Equal(5, samples.Count);
        Assert.Equal(TimeSpan.FromSeconds(3).Ticks, samples.Sum(sample => sample.Duration.Ticks));
        Assert.Equal(TimeSpan.FromMilliseconds(500), samples[^1].Offset);
        Assert.Null(samples[^1].TransitionProgress);
        Assert.True(samples[0].TransitionProgress < samples[3].TransitionProgress);
    }

    [Fact]
    public void BudgetAndSegmentDurationBoundSampling()
    {
        var transition = new SlideTransition { Kind = TransitionKind.Fade, DurationMs = int.MaxValue };
        var samples = PresentationVideoFrameTimeline.Plan(transition, TimeSpan.FromMilliseconds(400), 2);
        Assert.Equal(3, samples.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(400).Ticks, samples.Sum(sample => sample.Duration.Ticks));
        Assert.All(samples.Take(2), sample => Assert.NotNull(sample.TransitionProgress));
        Assert.Null(samples[^1].TransitionProgress);
        Assert.True(samples[^1].Duration > TimeSpan.Zero);
        Assert.Null(Assert.Single(PresentationVideoFrameTimeline.Plan(transition, TimeSpan.FromSeconds(1), 0)).TransitionProgress);
    }

    [Theory]
    [InlineData(TransitionKind.PageCurlSingle, 0)]
    [InlineData(TransitionKind.PageCurlSingle, 1)]
    [InlineData(TransitionKind.PageCurlSingle, 2)]
    [InlineData(TransitionKind.PageCurlDouble, 0)]
    [InlineData(TransitionKind.PageCurlDouble, 1)]
    [InlineData(TransitionKind.PageCurlDouble, 2)]
    public void FullSegmentBudgetRetainsFinalStill(TransitionKind kind, int budget)
    {
        var duration = TimeSpan.FromMilliseconds(250);
        var samples = PresentationVideoFrameTimeline.Plan(new SlideTransition { Kind = kind, DurationMs = 250 }, duration, budget);
        Assert.Equal(budget + 1, samples.Count);
        Assert.Null(samples[^1].TransitionProgress);
        Assert.True(samples[^1].Duration > TimeSpan.Zero);
        Assert.Equal(duration.Ticks, samples.Sum(sample => sample.Duration.Ticks));
    }

    [Theory]
    [InlineData(TransitionKind.Fade)]
    [InlineData(TransitionKind.Wipe)]
    [InlineData(TransitionKind.Push)]
    [InlineData(TransitionKind.Fly)]
    public void PackageHandsTimedClipsToEncoderInOrder(TransitionKind kind)
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        deck.Slides.Add(new Slide { Title = "First" });
        deck.Slides.Add(new Slide
        {
            Title = "Second",
            Transition = new SlideTransition { Kind = kind, DurationMs = 250 }
        });
        var blends = 0;
        var package = PresentationVideoFramePackageExecutor.BuildPackage(
            deck, new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 1)],
            renderTransition: (from, to, frame) =>
            {
                Assert.Equal((byte)1, from[0]);
                Assert.Equal((byte)2, to[0]);
                Assert.Equal(kind, frame.Kind);
                Assert.InRange(frame.Progress, 0, 1);
                blends++;
                return [3];
            });
        Assert.Equal(2, blends);
        Assert.Equal(4, package.Frames.Count);
        Assert.True(PresentationVideoFramePackageExecutor.ValidatePackage(package).IsValid);
        Assert.Equal(TimeSpan.FromSeconds(4).Ticks, package.Frames.Sum(frame => frame.Duration.Ticks));
        using var archive = new ZipArchive(new MemoryStream(package.Bytes), ZipArchiveMode.Read);
        Assert.Equal(
            new[] { "manifest.json", "encoder-deferred.txt" }.Concat(package.Frames.Select(frame => frame.FileName)),
            archive.Entries.Select(entry => entry.FullName));
        foreach (var frame in package.Frames)
            Assert.Equal(frame.ByteCount, archive.GetEntry(frame.FileName)!.Length);
        for (var i = 1; i < package.Frames.Count; i++)
            Assert.Equal(package.Frames[i - 1].StartTime + package.Frames[i - 1].Duration, package.Frames[i].StartTime);
    }

    [Fact]
    public void PackageLimitIncludesZipOverheadAndRejectsOversizedFramePayloads()
    {
        var deck = Presentation.CreateEmpty();
        var request = new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false);
        var image = new byte[1024 * 1024];
        PresentationSlideImageRenderer render = (_, _, _, _) => image;
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck, request, render);
        var exactSize = package.Bytes.Length;

        var atLimit = PresentationVideoFramePackageExecutor.BuildPackageWithLimit(exactSize, deck, request, render);
        Assert.Equal(package.Bytes, atLimit.Bytes);
        Assert.Throws<InvalidOperationException>(() =>
            PresentationVideoFramePackageExecutor.BuildPackageWithLimit(exactSize - 1, deck, request, render));
        Assert.Throws<InvalidOperationException>(() =>
            PresentationVideoFramePackageExecutor.BuildPackageWithLimit(image.Length - 1, deck, request, render));
    }

    [Fact]
    public void PackageStreamCapsCapacityDuringGrowthAndLengthChanges()
    {
        using var stream = new PresentationVideoFramePackageExecutor.PackageSizeLimitedStream(1000);
        stream.Write(new byte[600]);
        stream.Write(new byte[399]);
        Assert.Equal(1000, stream.Capacity);
        stream.WriteByte(0);
        Assert.Equal(1000, stream.Length);
        Assert.Throws<InvalidOperationException>(() => stream.WriteByte(0));
        Assert.Throws<InvalidOperationException>(() => stream.SetLength(1001));
        Assert.Throws<InvalidOperationException>(() => stream.Capacity = 1001);

        using var resized = new PresentationVideoFramePackageExecutor.PackageSizeLimitedStream(1000);
        resized.SetLength(600);
        resized.SetLength(999);
        Assert.InRange(resized.Capacity, 999, 1000);
    }

    [Fact]
    public void PackageStreamRejectsZipCentralDirectoryWhenFinalizationExceedsLimit()
    {
        using var stream = new PresentationVideoFramePackageExecutor.PackageSizeLimitedStream(64);
        var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        using (var entry = archive.CreateEntry("x", CompressionLevel.NoCompression).Open())
            entry.WriteByte(1);
        Assert.Throws<InvalidOperationException>(archive.Dispose);
        Assert.InRange(stream.Capacity, 0, 64);
    }
}
