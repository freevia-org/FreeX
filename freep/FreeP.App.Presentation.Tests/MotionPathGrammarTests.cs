using System.IO.Compression;
using System.Xml.Linq;
using FreeP.Core.IO;

namespace FreeP.App.Compositor.Tests;

public sealed class MotionPathGrammarTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoundTrip_DistinguishesEndFromClose(bool closed)
    {
        var path = "M 0 0 L 1 0 " + (closed ? "Z " : "") + "E L 9 9";
        using var source = CreatePackage(path);
        var presentation = PptxPackageReader.Read(source);
        var motion = presentation.Slides[0].Animations.Single().Motion!;
        motion.Segments.Select(s => s.Kind).Should().Equal(closed
            ? new[] { MotionPathSegmentKind.Move, MotionPathSegmentKind.Line, MotionPathSegmentKind.Close }
            : new[] { MotionPathSegmentKind.Move, MotionPathSegmentKind.Line });
        var end = MotionPathEvaluator.Sample(motion, 1);
        end.dx.Should().BeApproximately(closed ? 0 : 1, 1e-6);
        end.dy.Should().BeApproximately(0, 1e-6);
        if (closed)
            MotionPathEvaluator.Sample(motion, 0.75).dx.Should().BeApproximately(0.5, 1e-6);

        using var output = new MemoryStream();
        PptxPackageWriter.Write(presentation, output);
        var serialized = ReadPath(output);
        serialized.Should().EndWith(closed ? "Z E" : "E");
        output.Position = 0;
        var reread = PptxPackageReader.Read(output).Slides[0].Animations.Single().Motion!;
        reread.Segments.Select(s => s.Kind).Should().Equal(motion.Segments.Select(s => s.Kind));
    }

    [Fact]
    public void Read_MixedRelativeCommandsPreserveCubicControlsAndCloseOrigin()
    {
        using var source = CreatePackage("M 0.1 0.2 l 0.3 0.1 c 0.1 0 0.2 0.1 0.3 0.2 Z l 0.2 0 E");
        var presentation = PptxPackageReader.Read(source);
        var motion = presentation.Slides[0].Animations.Single().Motion!;
        var curve = motion.Segments[2];
        curve.Kind.Should().Be(MotionPathSegmentKind.Cubic);
        curve.X1.Should().BeApproximately(0.5, 1e-6);
        curve.Y1.Should().BeApproximately(0.3, 1e-6);
        curve.X2.Should().BeApproximately(0.6, 1e-6);
        curve.Y2.Should().BeApproximately(0.4, 1e-6);
        curve.X.Should().BeApproximately(0.7, 1e-6);
        curve.Y.Should().BeApproximately(0.5, 1e-6);
        motion.Segments[4].X.Should().BeApproximately(0.3, 1e-6);
        motion.Segments[4].Y.Should().BeApproximately(0.2, 1e-6);
        MotionPathEvaluator.Sample(motion, 1).dx.Should().BeApproximately(0.2, 1e-6);
        using var output = new MemoryStream();
        PptxPackageWriter.Write(presentation, output);
        output.Position = 0;
        var reread = PptxPackageReader.Read(output).Slides[0].Animations.Single().Motion!;
        var roundTripCurve = reread.Segments[2];
        roundTripCurve.X1.Should().BeApproximately(curve.X1, 1e-6);
        roundTripCurve.Y1.Should().BeApproximately(curve.Y1, 1e-6);
        roundTripCurve.X2.Should().BeApproximately(curve.X2, 1e-6);
        roundTripCurve.Y2.Should().BeApproximately(curve.Y2, 1e-6);
        roundTripCurve.X.Should().BeApproximately(curve.X, 1e-6);
        roundTripCurve.Y.Should().BeApproximately(curve.Y, 1e-6);
        MotionPathEvaluator.Sample(reread, 1).dx.Should().BeApproximately(0.2, 1e-6);
    }

    private static MemoryStream CreatePackage(string path)
    {
        var presentation = Presentation.CreateEmpty();
        var slide = presentation.Slides[0];
        slide.Shapes.Add(new SlideShape { Id = 2, Kind = SlideShapeKind.AutoShape, ExtentCxEmu = 914400, ExtentCyEmu = 914400 });
        var motion = new MotionPath { Origin = "parent" };
        motion.Segments.Add(MotionPathSegment.MoveTo(0, 0));
        motion.Segments.Add(MotionPathSegment.LineTo(1, 0));
        slide.Animations.Add(new ShapeAnimation { ShapeId = 2, Kind = AnimationKind.Motion, Motion = motion });
        var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var entry = zip.GetEntry("ppt/slides/slide1.xml")!;
            XDocument xml;
            using (var input = entry.Open())
                xml = XDocument.Load(input);
            xml.Descendants().Single(e => e.Name.LocalName == "animMotion").SetAttributeValue("path", path);
            entry.Delete();
            using var output = zip.CreateEntry("ppt/slides/slide1.xml").Open();
            xml.Save(output);
        }
        stream.Position = 0;
        return stream;
    }

    private static string ReadPath(Stream stream)
    {
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        using var input = zip.GetEntry("ppt/slides/slide1.xml")!.Open();
        return XDocument.Load(input).Descendants().Single(e => e.Name.LocalName == "animMotion").Attribute("path")!.Value;
    }
}
