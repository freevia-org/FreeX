using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using FreeP.App.Compositor;
using FreeP.Core.IO;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

/// <summary>
/// p:cTn/@repeatCount is expressed in thousandths of a pass, unlike @accel/@decel.
///
/// These tests deliberately do NOT compare the writer's output against the reader's own
/// interpretation (that symmetry is exactly what hid the bug on FreeP-to-FreeP round trips).
/// Instead:
///  - the read-side test splices literal repeat counts into an
///    otherwise-valid slide (simulating a file authored by real PowerPoint) and asserts the
///    resulting model value, independent of the writer;
///  - the write-side test asserts the literal XML text the writer emits for a model
///    RepeatCount of 3, independent of the reader.
/// </summary>
public sealed class AnimationRepeatCountScalingTests
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";

    private static Presentation BuildPulsePresentation(double? repeatCount)
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 7,
            Kind = SlideShapeKind.AutoShape,
            AutoShapeKind = Free.Shared.Drawing.DrawingShapeKind.Rectangle,
            ExtentCxEmu = 4572000,
            ExtentCyEmu = 1371600,
        });
        presentation.Slides[0].Animations.Add(new ShapeAnimation
        {
            ShapeId = 7,
            Kind = AnimationKind.Emphasis,
            Preset = AnimationPreset.Pulse,
            RepeatCount = repeatCount,
        });
        return presentation;
    }

    private static XElement FindWithEffectCTn(XDocument slideXml) =>
        slideXml.Descendants(P + "cTn")
            .Single(element => element.Attribute("nodeType")?.Value == "withEffect");

    [Theory]
    [InlineData(2147483.648)]
    [InlineData(4294967.295)]
    public void LargeFiniteRepeatCountRoundTrips(double count)
    {
        var presentation = BuildPulsePresentation(count);
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        PptxPackageReader.Read(new MemoryStream(stream.ToArray())).Slides[0].Animations.Single()
            .RepeatCount.Should().Be(count);
    }

    [Theory]
    [InlineData(4294967.296)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    public void UnrepresentableRepeatCountIsRejected(double count)
    {
        var animation = new ShapeAnimation();
        Assert.Throws<ArgumentOutOfRangeException>(() => animation.RepeatCount = count);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    public void NestedScaleAutoReverse_UsesOnlyTheTargetBehaviorAndRetainsItsLocation(
        bool scaleReverse, bool setReverse, bool expected)
    {
        var presentation = BuildPulsePresentation(1.5);
        presentation.Slides[0].Animations[0].Preset = AnimationPreset.Grow;
        using var original = new MemoryStream();
        PptxPackageWriter.Write(presentation, original);
        using var patched = RewriteSlide(original.ToArray(), xml =>
        {
            xml.Descendants(P + "animScale").Single().Element(P + "cBhvr")!
                .Element(P + "cTn")!.SetAttributeValue("autoRev", scaleReverse ? "1" : "0");
            xml.Descendants(P + "set").First().Element(P + "cBhvr")!
                .Element(P + "cTn")!.SetAttributeValue("autoRev", setReverse ? "1" : "0");
        });
        var loaded = PptxPackageReader.Read(patched);
        var animation = loaded.Slides[0].Animations.Single();
        animation.AutoReverse.Should().Be(expected);
        if (expected)
            animation.BehaviorAutoReverse!.Should().ContainSingle().Which
                .Should().Be(new AnimationBehaviorReverse("animScale", 0, true));
        else
            animation.BehaviorAutoReverse.Should().BeNull();
        using var saved = new MemoryStream();
        PptxPackageWriter.Write(loaded, saved);
        using var zip = new ZipArchive(new MemoryStream(saved.ToArray()), ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("ppt/slides/slide1.xml")!.Open());
        var result = XDocument.Parse(reader.ReadToEnd());
        FindWithEffectCTn(result).Attribute("autoRev").Should().BeNull();
        result.Descendants(P + "animScale").Single().Element(P + "cBhvr")!
            .Element(P + "cTn")!.Attribute("autoRev")?.Value.Should().Be(expected ? "1" : null);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void MultipleNestedBehaviors_PromoteOnlyUniformReverse(bool secondReverse, bool expectedReverse)
    {
        var presentation = BuildPulsePresentation(1.5);
        presentation.Slides[0].Animations[0].Preset = AnimationPreset.Grow;
        using var original = new MemoryStream();
        PptxPackageWriter.Write(presentation, original);
        using var patched = RewriteSlide(original.ToArray(), xml =>
        {
            var scale = xml.Descendants(P + "animScale").Single();
            scale.Element(P + "cBhvr")!.Element(P + "cTn")!.SetAttributeValue("autoRev", "1");
            var second = new XElement(scale);
            second.Element(P + "cBhvr")!.Element(P + "cTn")!
                .SetAttributeValue("autoRev", secondReverse ? "1" : "0");
            scale.AddAfterSelf(second);
        });
        var animation = PptxPackageReader.Read(patched).Slides[0].Animations.Single();
        animation.AutoReverse.Should().Be(expectedReverse);
        animation.BehaviorAutoReverse.Should().Equal(
            new AnimationBehaviorReverse("animScale", 0, true),
            new AnimationBehaviorReverse("animScale", 1, secondReverse));
    }

    private static MemoryStream RewriteSlide(byte[] bytes, Action<XDocument> edit)
    {
        var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var input = entry.Open();
                using var destination = target.CreateEntry(entry.FullName).Open();
                if (entry.FullName != "ppt/slides/slide1.xml")
                    input.CopyTo(destination);
                else
                {
                    var xml = XDocument.Load(input);
                    edit(xml);
                    xml.Save(destination);
                }
            }
        }
        output.Position = 0;
        return output;
    }

    /// <summary>
    /// Read side: a foreign (real-PowerPoint-shaped) slide with a literal, spec-known
    /// Repeat counts must be read as passes, not raw thousandths.
    /// </summary>
    [Theory]
    [InlineData("1000", 1)]
    [InlineData("1500", 1.5)]
    [InlineData("3000", 3)]
    public void ReadingForeignScaledRepeatCountProducesUnscaledModelValue(string scaled, double expected)
    {
        // Start from a structurally-valid package (correct presetClass/presetID/spTgt/etc.)
        // written by our own writer with no repeat authored...
        var baseline = BuildPulsePresentation(repeatCount: null);
        using var baselineStream = new MemoryStream();
        PptxPackageWriter.Write(baseline, baselineStream);

        // ...then splice in a literal repeat count, independently of the writer.
        byte[] patched;
        using (var msOut = new MemoryStream())
        {
            using (var srcZip = new ZipArchive(new MemoryStream(baselineStream.ToArray()), ZipArchiveMode.Read))
            using (var dstZip = new ZipArchive(msOut, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var entry in srcZip.Entries)
                {
                    var dstEntry = dstZip.CreateEntry(entry.FullName, CompressionLevel.Fastest);
                    using var src = entry.Open();
                    using var dst = dstEntry.Open();
                    if (entry.FullName == "ppt/slides/slide1.xml")
                    {
                        using var reader = new StreamReader(src);
                        var slideXml = XDocument.Parse(reader.ReadToEnd());
                        var cTn = FindWithEffectCTn(slideXml);
                        cTn.SetAttributeValue("repeatCount", scaled);
                        slideXml.Save(dst, SaveOptions.DisableFormatting);
                    }
                    else
                    {
                        src.CopyTo(dst);
                    }
                }
            }
            patched = msOut.ToArray();
        }

        var reloaded = PptxPackageReader.Read(new MemoryStream(patched));
        var animation = reloaded.Slides[0].Animations.Single();

        animation.RepeatCount.Should().Be(expected);
        animation.RepeatIndefinitely.Should().BeFalse();
    }

    /// <summary>
    /// Write side: a model RepeatCount of 3 must be authored as the literal OOXML text
    /// "3000", asserted directly, not by reading it back
    /// through our own reader, which would just confirm the two bugs still agree with
    /// each other.
    /// </summary>
    [Theory]
    [InlineData(1, "1000")]
    [InlineData(1.5, "1500")]
    [InlineData(3, "3000")]
    [InlineData(0.5, "500")]
    public void WritingFiniteRepeatCountEmitsOoxmlScaledLiteral(double count, string scaled)
    {
        var presentation = BuildPulsePresentation(repeatCount: count);

        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        using var archive = new ZipArchive(new MemoryStream(stream.ToArray()), ZipArchiveMode.Read);
        using var reader = new StreamReader(archive.GetEntry("ppt/slides/slide1.xml")!.Open());
        var slideXml = XDocument.Parse(reader.ReadToEnd());

        var cTn = FindWithEffectCTn(slideXml);
        cTn.Attribute("repeatCount")!.Value.Should().Be(scaled);
    }

    /// <summary>
    /// Sibling no-regression: accel/decel on the very same p:cTn element were already
    /// correctly scaled (ReadTimingPercentage / AddAccelerationAttributes) and must stay
    /// that way — this fix must not touch that sibling behavior.
    /// </summary>
    [Fact]
    public void AccelerationAndDecelerationRemainCorrectlyScaledAlongsideRepeatCountFix()
    {
        var presentation = BuildPulsePresentation(repeatCount: 3);
        presentation.Slides[0].Animations.Single().Acceleration = 25000;
        presentation.Slides[0].Animations.Single().Deceleration = 35000;

        using var first = new MemoryStream();
        PptxPackageWriter.Write(presentation, first);
        using (var archive = new ZipArchive(new MemoryStream(first.ToArray()), ZipArchiveMode.Read))
        using (var reader = new StreamReader(archive.GetEntry("ppt/slides/slide1.xml")!.Open()))
        {
            var slideXml = XDocument.Parse(reader.ReadToEnd());
            var cTn = FindWithEffectCTn(slideXml);
            cTn.Attribute("accel")!.Value.Should().Be("25000");
            cTn.Attribute("decel")!.Value.Should().Be("35000");
            cTn.Attribute("repeatCount")!.Value.Should().Be("3000");
        }

        var reloaded = PptxPackageReader.Read(new MemoryStream(first.ToArray()));
        var animation = reloaded.Slides[0].Animations.Single();
        animation.Acceleration.Should().Be(25000);
        animation.Deceleration.Should().Be(35000);
        animation.RepeatCount.Should().Be(3);
    }

    /// <summary>
    /// Sibling no-regression: repeatCount="indefinite" is a distinct literal token (not a
    /// scaled number) and must keep round-tripping as RepeatIndefinitely, untouched by the
    /// numeric scaling fix.
    /// </summary>
    [Fact]
    public void IndefiniteRepeatTokenIsUnaffectedByScalingFix()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 7,
            Kind = SlideShapeKind.AutoShape,
        });
        presentation.Slides[0].Animations.Add(new ShapeAnimation
        {
            ShapeId = 7,
            RepeatIndefinitely = true,
        });

        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        var reloaded = PptxPackageReader.Read(new MemoryStream(stream.ToArray()));
        var animation = reloaded.Slides[0].Animations.Single();

        animation.RepeatIndefinitely.Should().BeTrue();
        animation.RepeatCount.Should().BeNull();
    }
}
