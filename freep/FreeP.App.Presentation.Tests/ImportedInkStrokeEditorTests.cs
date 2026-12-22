using System.Text;
using System.IO.Compression;
using System.Xml.Linq;
using Free.Shared.Pdf;
using FreeP.App.Compositor;
using FreeP.Core.IO;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class ImportedInkStrokeEditorTests
{
    [Fact]
    public void TransformedNativeInkRetainsAndRepositionsItsAlternatePreview()
    {
        var (presentation, shape, _) = CreateInk();
        XNamespace p = "http://schemas.openxmlformats.org/presentationml/2006/main";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var info = shape.PreservedObject!;
        info.WasAlternateContent = true;
        info.McRequiresToken = "p14";
        info.McRequiresNsUri = "http://schemas.microsoft.com/office/powerpoint/2010/main";
        info.AlternateContentFallbackXml = new XElement(p + "pic",
            new XElement(p + "nvPicPr", new XElement(p + "cNvPr", new XAttribute("id", shape.Id), new XAttribute("name", "ink"))),
            new XElement(p + "blipFill", new XElement(a + "blip", new XAttribute(r + "embed", "oldPreview"))),
            new XElement(p + "spPr", new XElement(a + "xfrm",
                new XElement(a + "off", new XAttribute("x", 0), new XAttribute("y", 0)),
                new XElement(a + "ext", new XAttribute("cx", 500 * 9525), new XAttribute("cy", 500 * 9525)))))
            .ToString(SaveOptions.DisableFormatting);
        shape.Picture = new ImagePart { Bytes = [1, 2, 3], ContentType = "image/png" };
        shape.OffsetXEmu = 40 * 9525;
        shape.RotationDeg = 45;
        using var package = new MemoryStream();
        PptxPackageWriter.Write(presentation, package);
        package.Position = 0;
        using (var zip = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var slideStream = zip.GetEntry("ppt/slides/slide1.xml")!.Open();
            var slideXml = XDocument.Load(slideStream);
            var preview = slideXml.Descendants(p + "pic").Single();
            preview.Descendants(a + "off").Single().Attribute("x")!.Value.Should().Be((40 * 9525).ToString());
            preview.Descendants(a + "xfrm").Single().Attribute("rot")!.Value.Should().Be((45 * 60000).ToString());
            var previewId = preview.Descendants(a + "blip").Single().Attribute(r + "embed")!.Value;
            previewId.Should().NotBe("oldPreview");
            using var relStream = zip.GetEntry("ppt/slides/_rels/slide1.xml.rels")!.Open();
            XDocument.Load(relStream).Root!.Elements().Should().Contain(e => e.Attribute("Id")!.Value == previewId);
        }
        package.Position = 0;
        var loaded = PptxPackageReader.Read(package).Slides[0].Shapes.Single(s => s.Kind == SlideShapeKind.Ink);
        loaded.PreservedObject!.AlternateContentFallbackXml.Should().Contain("pic");
        loaded.Picture.Should().NotBeNull();
    }

    [Fact]
    public void TransformedInkUsesTheSameCoordinatesForRenderingSelectionAndRoundTrip()
    {
        var (presentation, shape, _) = CreateInk();
        var bus = new PresentationCommandBus(presentation);
        bus.Execute(new ResizeShapeCommand(0, shape.Id, 100 * 9525, 50 * 9525, 1000 * 9525, 250 * 9525));
        bus.Execute(new FlipShapeCommand(0, shape.Id, horizontal: true));
        bus.Execute(new RotateShapeCommand(0, shape.Id, 90));

        var stroke = SlideShowInkRenderPlanner.Build(shape, presentation)[0];
        stroke.Points[0].X.Should().BeApproximately(715, 0.01);
        stroke.Points[0].Y.Should().BeApproximately(655, 0.01);
        ImportedInkStrokeEditor.HitTestSlide(presentation.Slides[0], presentation, 715, 600, 2)!
            .Value.Shape.Should().BeSameAs(shape);
        ImportedInkStrokeEditor.HitTest(shape, presentation, 50, 20, 2).Should().BeNull();
        var pdf = PresentationPdfExporter.BuildSlidePage(presentation.Slides[0],
            presentation.SlideSizeCxEmu, presentation.SlideSizeCyEmu, includeCommentsAndInkMarkup: true);
        pdf.Ops.OfType<PdfLine>().Should().Contain(line =>
            Math.Abs(line.X1 - 715 * 0.75) < 0.01
            && Math.Abs(line.Y1 - (presentation.SlideSizeCyEmu / 12700d - 655 * 0.75)) < 0.01);

        using var package = new MemoryStream();
        PptxPackageWriter.Write(presentation, package);
        package.Position = 0;
        var reloaded = PptxPackageReader.Read(package);
        var loaded = reloaded.Slides[0].Shapes.Single(s => s.Kind == SlideShapeKind.Ink);
        loaded.FlipH.Should().BeTrue();
        loaded.RotationDeg.Should().BeApproximately(90, 0.01);
        loaded.ExtentCxEmu.Should().Be(1000 * 9525);
        var loadedStroke = SlideShowInkRenderPlanner.Build(loaded, reloaded)[0];
        loadedStroke.Points[0].X.Should().BeApproximately(715, 0.01);
        loadedStroke.Points[0].Y.Should().BeApproximately(655, 0.01);
        ImportedInkStrokeEditor.TryCreateErase(0, loaded, 0, out var erase).Should().BeTrue();
        var loadedBus = new PresentationCommandBus(reloaded);
        loadedBus.Execute(erase!);
        SlideShowInkRenderPlanner.Build(loaded, reloaded).Should().ContainSingle();
        loadedBus.Undo();
        SlideShowInkRenderPlanner.Build(loaded, reloaded).Should().HaveCount(2);

        bus.Undo();
        bus.Undo();
        bus.Undo();
        SlideShowInkRenderPlanner.Build(shape, presentation)[0].Points[0].X.Should().BeApproximately(10, 0.01);
    }

    [Theory]
    [InlineData(true, false, 490, 20)]
    [InlineData(false, true, 10, 480)]
    [InlineData(true, true, 490, 480)]
    public void FlipsUseTheFrameCenter(bool horizontal, bool vertical, double x, double y)
    {
        var (presentation, shape, _) = CreateInk();
        shape.FlipH = horizontal;
        shape.FlipV = vertical;
        var point = SlideShowInkRenderPlanner.Build(shape, presentation)[0].Points[0];
        point.X.Should().BeApproximately(x, 0.01);
        point.Y.Should().BeApproximately(y, 0.01);
    }

    [Fact]
    public void ModifierKeysDoNotTurnStrokeDeleteIntoShapeDelete()
    {
        var (presentation, shape, _) = CreateInk();
        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        var router = new CanvasGestureRouter(editor);
        router.HandlePointerPressed(new CanvasGesturePressRequest(
            new(50, 20), new(50, 20), 2, Free.Shared.Shell.FreeKeyModifiers.None,
            CanvasGestureHandleKind.None, null, false, false)).Handled.Should().BeTrue();

        router.HandleKeyDown(CanvasGestureKey.None, Free.Shared.Shell.FreeKeyModifiers.Control).Handled.Should().BeFalse();
        router.ProjectSelectedInk(SlideTransformCore.Identity).Should().HaveCount(2);
        router.HandleKeyDown(CanvasGestureKey.Delete, Free.Shared.Shell.FreeKeyModifiers.None).Handled.Should().BeTrue();
        presentation.Slides[0].Shapes.Should().Contain(shape);
        SlideShowInkRenderPlanner.Build(shape, presentation).Should().ContainSingle();
    }

    [Fact]
    public void TransparentInkDoesNotInterceptVisibleLowerStroke()
    {
        var (presentation, lower, _) = CreateInk();
        var upper = SlideCloner.CloneShape(lower);
        upper.Id = lower.Id + 1;
        var info = upper.PreservedObject!;
        var path = info.PartContentTypes.Single(p => p.Value.Contains("inkml")).Key;
        var xml = XDocument.Parse(Encoding.UTF8.GetString(info.Parts[path]));
        foreach (var trace in xml.Descendants().Where(e => e.Name.LocalName == "trace"))
            trace.SetAttributeValue(XName.Get("opacity", "https://freex.local/freep/ink/2026"), "0");
        info.Parts[path] = Encoding.UTF8.GetBytes(xml.ToString());
        presentation.Slides[0].Shapes.Add(upper);

        ImportedInkStrokeEditor.HitTestSlide(presentation.Slides[0], presentation, 50, 20, 2)!
            .Value.Shape.Should().BeSameAs(lower);
    }

    [Fact]
    public void FullSlideInkFramesOnlyOccludeWhereTheirStrokesAreVisible()
    {
        var (presentation, lower, _) = CreateInk();
        var slide = presentation.Slides[0];
        var upper = SlideCloner.CloneShape(lower);
        upper.Id = lower.Id + 1;
        var info = upper.PreservedObject!;
        var path = info.PartContentTypes.Single(p => p.Value.Contains("inkml")).Key;
        var xml = XDocument.Parse(Encoding.UTF8.GetString(info.Parts[path]));
        var traces = xml.Descendants().Where(e => e.Name.LocalName == "trace").ToArray();
        traces[0].Value = "10 200, 100 200";
        traces[1].Value = "80 250, 120 250";
        info.Parts[path] = Encoding.UTF8.GetBytes(xml.ToString());
        slide.Shapes.Add(upper);

        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        var router = new CanvasGestureRouter(editor);
        router.HandlePointerPressed(new CanvasGesturePressRequest(
            new(50, 20), new(50, 20), 2, Free.Shared.Shell.FreeKeyModifiers.None,
            CanvasGestureHandleKind.None, null, false, false)).Handled.Should().BeTrue();
        editor.SelectedShapeIds.Should().Equal(lower.Id);
        ImportedInkStrokeEditor.HitTestSlide(slide, presentation, 50, 200, 2)!.Value.Shape.Should().BeSameAs(upper);

        upper.IsHidden = true;
        ImportedInkStrokeEditor.HitTestSlide(slide, presentation, 50, 200, 2).Should().BeNull();
        upper.IsHidden = false;
        var cover = new SlideShape
        {
            Id = upper.Id + 1, Kind = SlideShapeKind.AutoShape,
            ExtentCxEmu = 500 * 9525, ExtentCyEmu = 500 * 9525
        };
        slide.Shapes.Add(cover);
        ImportedInkStrokeEditor.HitTestSlide(slide, presentation, 50, 20, 2).Should().BeNull();
        cover.IsHidden = true;
        ImportedInkStrokeEditor.HitTestSlide(slide, presentation, 50, 20, 2)!.Value.Shape.Should().BeSameAs(lower);
    }

    [Fact]
    public void ExtensionTracesAndTracesInsideMetadataCannotBeEdited()
    {
        var (presentation, shape, path) = CreateInk();
        var info = shape.PreservedObject!;
        var original = info.Parts[path];
        var xml = XDocument.Parse(Encoding.UTF8.GetString(original));
        xml.Root!.Add(new XElement(XName.Get("trace", "urn:extension"), "10 20, 100 20"));
        info.Parts[path] = Encoding.UTF8.GetBytes(xml.ToString());
        ImportedInkStrokeEditor.HitTest(shape, presentation, 50, 20, 2).Should().BeNull();
        ImportedInkStrokeEditor.TryCreateErase(0, shape, 2, out _).Should().BeFalse();

        xml = XDocument.Parse(Encoding.UTF8.GetString(original));
        var trace = xml.Descendants().First(e => e.Name.LocalName == "trace");
        trace.Remove();
        xml.Root!.Add(new XElement(xml.Root.Name.Namespace + "annotationXML", trace));
        info.Parts[path] = Encoding.UTF8.GetBytes(xml.ToString());
        ImportedInkStrokeEditor.TryCreateErase(0, shape, 0, out _).Should().BeFalse();

        info.Parts[path] = Encoding.UTF8.GetBytes("<ink><trace>10 20, 100 20</trace></ink>");
        ImportedInkStrokeEditor.TryCreateErase(0, shape, 0, out _).Should().BeFalse();
    }

    [Fact]
    public void ErasePreservesOtherTracesAndMetadataAcrossUndoRedoAndPackageRoundTrip()
    {
        var (presentation, shape, path) = CreateInk();
        var original = shape.PreservedObject!.Parts[path].ToArray();
        var bus = new PresentationCommandBus(presentation);
        var editor = new EditingSession(presentation, bus);
        var router = new CanvasGestureRouter(editor);

        var hit = ImportedInkStrokeEditor.HitTest(shape, presentation, 50, 20, 2);
        hit!.TraceIndex.Should().Be(0);
        router.HandlePointerPressed(new CanvasGesturePressRequest(
            new(50, 20), new(50, 20), 2, Free.Shared.Shell.FreeKeyModifiers.None,
            CanvasGestureHandleKind.None, null, false, false)).Handled.Should().BeTrue();
        router.ProjectSelectedInk(SlideTransformCore.Identity).Should().HaveCount(2);
        router.HandleKeyDown(CanvasGestureKey.Delete, Free.Shared.Shell.FreeKeyModifiers.None).Handled.Should().BeTrue();

        var edited = XDocument.Parse(Encoding.UTF8.GetString(shape.PreservedObject!.Parts[path]));
        edited.Descendants().Where(e => e.Name.LocalName == "trace").Should().ContainSingle()
            .Which.Value.Should().Contain("80 90");
        edited.Descendants().Single(e => e.Name.LocalName == "annotation").Value.Should().Be("keep");
        bus.Undo();
        shape.PreservedObject!.Parts[path].Should().Equal(original);
        bus.Redo();

        using var package = new MemoryStream();
        PptxPackageWriter.Write(presentation, package);
        package.Position = 0;
        var reloaded = PptxPackageReader.Read(package);
        var reloadedShape = reloaded.Slides[0].Shapes.Single(s => s.Kind == SlideShapeKind.Ink);
        var strokes = SlideShowInkRenderPlanner.Build(reloadedShape, reloaded);
        strokes.Should().ContainSingle();
        strokes[0].Points[0].X.Should().BeApproximately(80, 0.01);
    }

    [Fact]
    public void LastTraceDeletesShapeAndUndoRestoresIt()
    {
        var (presentation, shape, _) = CreateInk();
        var bus = new PresentationCommandBus(presentation);
        ImportedInkStrokeEditor.TryCreateErase(0, shape, 0, out var first).Should().BeTrue();
        bus.Execute(first!);
        var editor = new EditingSession(presentation, bus);
        editor.Select(shape.Id);
        editor.TryEraseInkStroke(shape.Id, 0).Should().BeTrue();
        editor.SelectedShapeIds.Should().BeEmpty();
        presentation.Slides[0].Shapes.Should().NotContain(shape);
        bus.Undo();
        presentation.Slides[0].Shapes.Should().Contain(shape);
    }

    [Fact]
    public void ReferencedOrTransformedInkIsNotDestructivelyEdited()
    {
        var (presentation, shape, path) = CreateInk();
        var info = shape.PreservedObject!;
        var xml = XDocument.Parse(Encoding.UTF8.GetString(info.Parts[path]));
        xml.Root!.Add(new XElement(xml.Root.Name.Namespace + "traceView", new XAttribute("traceDataRef", "#a")));
        info.Parts[path] = Encoding.UTF8.GetBytes(xml.ToString());
        ImportedInkStrokeEditor.HitTest(shape, presentation, 50, 20, 2).Should().BeNull();
        ImportedInkStrokeEditor.TryCreateErase(0, shape, 0, out _).Should().BeFalse();
        shape.RotationDeg = 15;
        ImportedInkStrokeEditor.TryCreateErase(0, shape, 0, out _).Should().BeFalse();
    }

    [Fact]
    public void UnsupportedEncodingAndAmbiguousPartsAreNotEdited()
    {
        var (presentation, shape, path) = CreateInk();
        var info = shape.PreservedObject!;
        var original = info.Parts[path];
        var xml = XDocument.Parse(Encoding.UTF8.GetString(original));
        xml.Descendants().First(e => e.Name.LocalName == "trace").SetAttributeValue("continuation", "begin");
        info.Parts[path] = Encoding.UTF8.GetBytes(xml.ToString());
        ImportedInkStrokeEditor.HitTest(shape, presentation, 50, 20, 2).Should().BeNull();
        info.Parts[path] = original;
        info.Parts["ppt/ink/other.xml"] = original.ToArray();
        info.PartContentTypes["ppt/ink/other.xml"] = "application/inkml+xml";
        ImportedInkStrokeEditor.TryCreateErase(0, shape, 0, out _).Should().BeFalse();
    }

    [Fact]
    public void EditedInkDropsStaleAlternatePreviewAndUndoRestoresIt()
    {
        var (presentation, shape, _) = CreateInk();
        var original = shape.PreservedObject!;
        original.WasAlternateContent = true;
        original.AlternateContentFallbackXml = "<fallback/>";
        shape.Picture = new ImagePart { Bytes = [1, 2, 3], ContentType = "image/png" };
        var picture = shape.Picture;
        var bus = new PresentationCommandBus(presentation);
        ImportedInkStrokeEditor.TryCreateErase(0, shape, 0, out var command).Should().BeTrue();
        bus.Execute(command!);
        shape.PreservedObject!.WasAlternateContent.Should().BeFalse();
        shape.Picture.Should().BeNull();
        bus.Undo();
        shape.PreservedObject.Should().BeSameAs(original);
        shape.Picture.Should().BeSameAs(picture);
    }

    private static (Presentation Presentation, SlideShape Shape, string Path) CreateInk()
    {
        var presentation = Presentation.CreateEmpty();
        var state = SlideShowInkExecutionPlanner.CreateState(committedStrokes:
        [
            new SlideShowInkStroke("seed", 0, SlideShowPresenterPointerMode.Pen,
                new SlideShowInkState("#112233", 2, 1), [new(10, 20), new(100, 100)])
        ]);
        SlideShowInkPersistencePlanner.ApplyRetentionOnExit(presentation, state);
        var shape = presentation.Slides[0].Shapes.Single(s => s.Kind == SlideShapeKind.Ink);
        shape.OffsetXEmu = shape.OffsetYEmu = 0;
        shape.ExtentCxEmu = shape.ExtentCyEmu = 500 * 9525;
        var info = shape.PreservedObject!;
        var content = XElement.Parse(info.RawXml);
        var transform = content.Elements().Single(e => e.Name.LocalName == "xfrm");
        var offset = transform.Elements().Single(e => e.Name.LocalName == "off");
        var extent = transform.Elements().Single(e => e.Name.LocalName == "ext");
        offset.SetAttributeValue("x", 0);
        offset.SetAttributeValue("y", 0);
        extent.SetAttributeValue("cx", 500 * 9525);
        extent.SetAttributeValue("cy", 500 * 9525);
        info.RawXml = content.ToString(SaveOptions.DisableFormatting);
        var path = info.PartContentTypes.Single(p => p.Value.Contains("inkml")).Key;
        info.Parts[path] = Encoding.UTF8.GetBytes(
            """
            <ink xmlns="http://www.w3.org/2003/InkML">
              <definitions><traceFormat><channel name="X" units="px"/><channel name="Y" units="px"/></traceFormat></definitions>
              <annotation type="custom">keep</annotation>
              <trace xml:id="a">10 20, 100 20</trace>
              <trace xml:id="b">80 90, 120 90</trace>
            </ink>
            """);
        return (presentation, shape, path);
    }
}
