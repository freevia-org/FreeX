using System.IO.Compression;
using System.Xml.Linq;
using FreeP.Core.IO;

namespace FreeP.App.Compositor.Tests;

public sealed class MotionPathGrammarTests
{
    [Fact]
    public void Reverse_ClosedContourKeepsAnchorAndReversesClosingEdgeAndCurve()
    {
        var path = new MotionPath();
        path.Segments.Add(MotionPathSegment.MoveTo(0.1, 0.2));
        path.Segments.Add(MotionPathSegment.CubicTo(0.2, 0.6, 0.6, 0.7, 0.8, 0.3));
        path.Segments.Add(MotionPathSegment.Close());
        var reversed = MotionPath.ReversedClone(path);
        reversed.Segments.Select(s => s.Kind).Should().Equal(
            MotionPathSegmentKind.Move, MotionPathSegmentKind.Line,
            MotionPathSegmentKind.Cubic, MotionPathSegmentKind.Close);
        reversed.Segments[0].X.Should().Be(0.1);
        reversed.Segments[0].Y.Should().Be(0.2);
        reversed.Segments[1].X.Should().Be(0.8);
        reversed.Segments[2].X1.Should().Be(0.6);
        reversed.Segments[2].Y1.Should().Be(0.7);
        reversed.Segments[2].X2.Should().Be(0.2);
        reversed.Segments[2].Y2.Should().Be(0.6);
        foreach (var t in new[] { 0d, 0.2, 0.5, 0.8, 1d })
        {
            var forward = MotionPathEvaluator.Sample(path, 1 - t);
            var backward = MotionPathEvaluator.Sample(reversed, t);
            backward.dx.Should().BeApproximately(forward.dx, 1e-5);
            backward.dy.Should().BeApproximately(forward.dy, 1e-5);
        }
    }

    [Fact]
    public void Reverse_IntermediateClosePreservesFollowingAndSeparateOpenContours()
    {
        var path = new MotionPath();
        path.Segments.Add(MotionPathSegment.MoveTo(0, 0));
        path.Segments.Add(MotionPathSegment.LineTo(1, 0));
        path.Segments.Add(MotionPathSegment.Close());
        path.Segments.Add(MotionPathSegment.LineTo(0, 1));
        path.Segments.Add(MotionPathSegment.MoveTo(2, 2));
        path.Segments.Add(MotionPathSegment.LineTo(3, 2));
        var reversed = MotionPath.ReversedClone(path);
        reversed.Segments.Select(s => s.Kind).Should().Equal(
            MotionPathSegmentKind.Move, MotionPathSegmentKind.Line, MotionPathSegmentKind.Move,
            MotionPathSegmentKind.Line, MotionPathSegmentKind.Move, MotionPathSegmentKind.Line,
            MotionPathSegmentKind.Line, MotionPathSegmentKind.Close);
        reversed.Segments[0].X.Should().Be(3);
        reversed.Segments[1].X.Should().Be(2);
        reversed.Segments[2].Y.Should().Be(1);
        reversed.Segments[3].Y.Should().Be(0);
    }

    [Fact]
    public void Reverse_TraversesDisconnectedSubpathsInReverseOrder()
    {
        var path = new MotionPath();
        path.Segments.Add(MotionPathSegment.MoveTo(0, 0));
        path.Segments.Add(MotionPathSegment.LineTo(1, 0));
        path.Segments.Add(MotionPathSegment.MoveTo(2, 0));
        path.Segments.Add(MotionPathSegment.LineTo(3, 0));
        var reversed = MotionPath.ReversedClone(path);
        foreach (var t in new[] { 0d, 0.25, 0.75, 1d })
        {
            var forward = MotionPathEvaluator.Sample(path, 1 - t);
            var backward = MotionPathEvaluator.Sample(reversed, t);
            backward.dx.Should().BeApproximately(forward.dx - 3, 1e-6);
            backward.dy.Should().BeApproximately(forward.dy, 1e-6);
        }
    }

    [Fact]
    public void RoundTrip_PreservesTinySignedCoordinatesAndCubicControls()
    {
        using var source = CreatePackage("M 0 0 C 0.0000000123 -0.0000000045 0.0000000678 0 0.00000009 0 E");
        var presentation = PptxPackageReader.Read(source);
        using var output = new MemoryStream();
        PptxPackageWriter.Write(presentation, output);
        output.Position = 0;
        var curve = PptxPackageReader.Read(output).Slides[0].Animations.Single().Motion!.Segments[1];
        curve.X1.Should().Be(0.0000000123);
        curve.Y1.Should().Be(-0.0000000045);
        curve.X2.Should().Be(0.0000000678);
        curve.X.Should().Be(0.00000009);
    }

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
