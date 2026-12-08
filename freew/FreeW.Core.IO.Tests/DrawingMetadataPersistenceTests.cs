using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

/// <summary>Expected metadata is authored into original XML before the reader runs. No future
/// metadata API, decoder-output golden, native editor or import-profile substitution.</summary>
public sealed class DrawingMetadataPersistenceTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace Wpg = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";
    private static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAACklEQVR4nGMAAQAABQABDQottAAAAABJRU5ErkJggg==");

    [Theory]
    [InlineData(false, "values")] [InlineData(true, "values")]
    [InlineData(false, "zero-empty")] [InlineData(true, "zero-empty")]
    [InlineData(false, "absent")] [InlineData(true, "absent")]
    public void OriginalInlineNamesAndSixBodyPropertiesSurvivePublicCodecCloneAndTextHistory(bool footer, string variant)
    {
        var input = Authored(footer, grouped: false, nested: false, variant);
        AssertMetadata(input, footer, false, false, variant); AssertValid(input);
        var document = Read(input); AssertText(document, footer, false, false, ["first", "cat"]);
        AssertMetadata(Save(document), footer, false, false, variant);
        AssertPublicClones(document, footer, false, false, variant);
        EditSplitAndReplay(document, footer, false, false);
        var saved = Save(document); AssertMetadata(saved, footer, false, false, variant);
        var fresh = Read(saved); AssertText(fresh, footer, false, false, ["first", "cX", "at"]);
        AssertMetadata(Save(fresh), footer, false, false, variant);
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public void OriginalGroupAndChildNamesStayInTheirOwnRolesAcrossCloneAndTextHistory(bool footer, bool nested)
    {
        var input = Authored(footer, grouped: true, nested, "values");
        AssertMetadata(input, footer, true, nested, "values"); AssertValid(input);
        var document = Read(input); AssertText(document, footer, true, nested, ["first", "cat"]);
        AssertMetadata(Save(document), footer, true, nested, "values");
        AssertPublicClones(document, footer, true, nested, "values");
        EditSplitAndReplay(document, footer, true, nested);
        var saved = Save(document); AssertMetadata(saved, footer, true, nested, "values");
        AssertText(Read(saved), footer, true, nested, ["first", "cX", "at"]);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ExistingNondefaultGeometryPlacementAndParagraphAlignmentRemainSupported(bool footer)
    {
        var document = Create(footer, false, false); var shape = TextShape(document, footer, false, false);
        shape.Kind = ShapeKind.RoundedRectangle; shape.WidthPt = 240; shape.HeightPt = 72;
        shape.RotationAngle = 37.5; shape.FlipH = true; shape.FlipV = true;
        shape.TextDirection = ShapeTextDirection.Rotate270;
        shape.TextParagraphs[0].Formatting = shape.TextParagraphs[0].Formatting with { Alignment = TextAlignment.Center };
        shape.Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square, WrapTextSide = FloatingWrapTextSide.Largest,
            HorizontalAnchor = HorizontalAnchor.Margin, VerticalAnchor = VerticalAnchor.Page,
            HorizontalOffsetPt = -12.5, VerticalOffsetPt = 19.75, ZOrderIndex = 9 };
        var input = Save(document); AssertValid(input); AssertGeometry(input, footer);
        var read = Read(input); var recovered = TextShape(read, footer, false, false);
        recovered.Kind.Should().Be(ShapeKind.RoundedRectangle); recovered.WidthPt.Should().Be(240);
        recovered.RotationAngle.Should().Be(37.5); recovered.FlipH.Should().BeTrue(); recovered.FlipV.Should().BeTrue();
        recovered.TextDirection.Should().Be(ShapeTextDirection.Rotate270);
        recovered.Placement!.HorizontalOffsetPt.Should().Be(-12.5); recovered.Placement.VerticalOffsetPt.Should().Be(19.75);
        recovered.TextParagraphs[0].Formatting.Alignment.Should().Be(TextAlignment.Center);
        AssertGeometry(Save(read), footer); AssertGeometry(Save(CheckedSnapshotClone(read)), footer);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void OriginalPictureContainerAndObjectNamesSurviveCloneAndSiblingTextEdit(bool footer)
    {
        var source = Create(footer, false, false); var anchor = Story(source, footer).Paragraphs[0];
        var image = new InlineImage(Png.ToArray(), 24, 18) { RotationAngle = 13.25, FlipH = true,
            CropLeft = .1, CropRight = .05, CropTop = .2 };
        anchor.Runs.Insert(0, Run.FromImage(image));
        var input = Patch(WriteFixture(source), footer, root =>
        {
            var drawing = root.Descendants(W + "drawing").First();
            drawing.Descendants(Wp + "docPr").Single().SetAttributeValue("name", "Picture container Ж");
            drawing.Descendants(Pic + "cNvPr").Single().SetAttributeValue("name", "Picture object Ω");
            // CT_BlipFillProperties orders crop before stretch; author the original independently.
            var fill = drawing.Descendants(Pic + "blipFill").Single();
            var crop = fill.Element(A + "srcRect")!; crop.Remove(); fill.Element(A + "stretch")!.AddBeforeSelf(crop);
            // Author a valid independent source even if the existing HF writer reused image/shape IDs.
            var id = 100;
            foreach (var properties in root.Descendants(Wp + "docPr")) properties.SetAttributeValue("id", id++);
        });
        AssertValid(input); AssertPicture(input, footer);
        var document = Read(input); var story = Story(document, footer);
        story.Paragraphs[0].Runs.Should().HaveCount(2);
        var imported = story.Paragraphs[0].Runs[0].Image!; imported.Bytes.Should().Equal(Png);
        imported.CropLeft.Should().Be(.1); imported.CropRight.Should().Be(.05); imported.CropTop.Should().Be(.2);
        imported.RotationAngle.Should().Be(13.25); imported.FlipH.Should().BeTrue();
        AssertPicture(Save(document), footer);
        var clone = Create(false, false, false); clone.Header = null;
        SetStory(clone, footer, DocumentModelCloner.CloneHeaderFooter(story, RevisionClonePolicy.Preserve)!);
        AssertPicture(Save(clone), footer); AssertPicture(Save(CheckedSnapshotClone(document)), footer);
        var target = ShapeTextSourceTarget.ForHeaderFooter(document, 0, true, Slot(footer), 0, story.Paragraphs[0], 1);
        var text = target.Shape.TextParagraphs[1]; var bus = new DocumentCommandBus(new Context(document));
        var plan = StoryParagraphRunEditPlanner.PlanReplace(text, 0, 3, [new Run("dog", text.Runs[0].Formatting)]);
        plan.Should().NotBeNull(); bus.Execute(new EditShapeTextParagraphCommand(target, 1, text, plan!));
        bus.Undo().Should().BeTrue(); text.PlainText.Should().Be("cat");
        bus.Redo().Should().BeTrue(); text.PlainText.Should().Be("dog");
        AssertPicture(Save(document), footer); AssertPicture(Save(Read(Save(document))), footer);
        imported.Bytes.Should().Equal(Png);
    }

    private static byte[] Authored(bool footer, bool grouped, bool nested, string variant) =>
        Patch(WriteFixture(Create(footer, grouped, nested)), footer, root =>
        {
            var drawing = root.Element(W + "p")!.Element(W + "r")!.Element(W + "drawing")!;
            // The root group is wpg:wgp; its nested groups are wpg:grpSp, not another root wgp.
            foreach (var child in drawing.Descendants(Wpg + "wgp").Skip(1).ToArray()) child.Name = Wpg + "grpSp";
            drawing.Descendants(Wp + "docPr").First().SetAttributeValue("name", variant == "zero-empty" ? "" : "Outer Δ label");
            var shape = SourceShape(drawing, grouped, nested);
            if (grouped)
            {
                var group = drawing.Descendants(Wpg + "wgp").First(); group.Element(Wpg + "cNvPr")!.SetAttributeValue("name", "Group inner Ω");
                if (nested) group.Elements(Wpg + "grpSp").Single().Element(Wpg + "cNvPr")!.SetAttributeValue("name", "Nested inner Ж");
            }
            var nonvisual = shape.Element(Wps + "cNvPr");
            if (variant == "absent") nonvisual?.Remove();
            else
            {
                if (nonvisual is null) { nonvisual = new XElement(Wps + "cNvPr", new XAttribute("id", 901)); shape.AddFirst(nonvisual); }
                nonvisual.SetAttributeValue("name", variant == "zero-empty" ? "" : "Text object Ψ");
            }
            var body = shape.Element(Wps + "bodyPr")!;
            foreach (var name in BodyNames) body.Attribute(name)?.Remove();
            if (variant != "absent")
            {
                var zero = variant == "zero-empty";
                body.SetAttributeValue("lIns", zero ? 0 : 91440); body.SetAttributeValue("tIns", zero ? 0 : 45720);
                body.SetAttributeValue("rIns", zero ? 0 : 114300); body.SetAttributeValue("bIns", zero ? 0 : 68580);
                body.SetAttributeValue("anchor", zero ? "t" : "b"); body.SetAttributeValue("anchorCtr", zero ? "0" : "1");
            }
        });
    private static readonly string[] BodyNames = ["lIns", "tIns", "rIns", "bIns", "anchor", "anchorCtr"];
    private static void AssertMetadata(byte[] bytes, bool footer, bool grouped, bool nested, string variant)
    {
        var drawing = Xml(bytes, Part(footer)).Descendants(W + "drawing").First();
        ((string?)drawing.Descendants(Wp + "docPr").First().Attribute("name"))
            .Should().Be(variant == "zero-empty" ? "" : "Outer Δ label", "the original outer name is source data");
        var shape = SourceShape(drawing, grouped, nested);
        if (grouped)
        {
            var group = drawing.Descendants(Wpg + "wgp").First();
            ((string?)group.Element(Wpg + "cNvPr")!.Attribute("name")).Should().Be("Group inner Ω");
            if (nested) ((string?)group.Elements(Wpg + "grpSp").Single().Element(Wpg + "cNvPr")!.Attribute("name")).Should().Be("Nested inner Ж");
        }
        if (variant == "absent") shape.Element(Wps + "cNvPr").Should().BeNull();
        else ((string?)shape.Element(Wps + "cNvPr")?.Attribute("name")).Should().Be(variant == "zero-empty" ? "" : "Text object Ψ");
        var body = shape.Element(Wps + "bodyPr")!;
        string?[] expected = variant == "absent" ? new string?[] { null, null, null, null, null, null }
            : variant == "zero-empty" ? ["0", "0", "0", "0", "t", "0"] : ["91440", "45720", "114300", "68580", "b", "1"];
        BodyNames.Select(name => (string?)body.Attribute(name)).Should().Equal(expected, "all six properties retain presence and value");
    }
    private static void AssertPublicClones(TextDocument document, bool footer, bool grouped, bool nested, string variant)
    {
        var original = Story(document, footer); var copy = DocumentModelCloner.CloneHeaderFooter(original, RevisionClonePolicy.Preserve)!;
        copy.Should().NotBeSameAs(original); copy.Paragraphs[0].Should().NotBeSameAs(original.Paragraphs[0]);
        var clone = new TextDocument(); clone.Properties.Clear(); clone.Blocks.Add(new Paragraph("BODY_UNCHANGED")); SetStory(clone, footer, copy);
        AssertMetadata(Save(clone), footer, grouped, nested, variant);
        AssertMetadata(Save(CheckedSnapshotClone(document)), footer, grouped, nested, variant);
    }
    private static void EditSplitAndReplay(TextDocument document, bool footer, bool grouped, bool nested)
    {
        var story = Story(document, footer); int[] path = nested ? [0, 0] : grouped ? [0] : [];
        var target = ShapeTextSourceTarget.ForHeaderFooter(document, 0, true, Slot(footer), 0, story.Paragraphs[0], 0, path);
        target.IsCurrent.Should().BeTrue(); var shape = target.Shape; var paragraphs = shape.TextParagraphs.ToArray();
        var text = paragraphs[1]; var originalRuns = text.Runs.ToArray(); var bus = new DocumentCommandBus(new Context(document));
        var plan = StoryParagraphRunEditPlanner.PlanReplace(text, 1, 1, [new Run("X", text.Runs[0].Formatting)]);
        plan.Should().NotBeNull(); bus.Execute(new EditShapeTextParagraphCommand(target, 1, text, plan!));
        bus.Execute(new ReplaceSourceBoundShapeTextParagraphsCommand(target, [new Paragraph("first"), new Paragraph("cX"), new Paragraph("at")]));
        AssertText(document, footer, grouped, nested, ["first", "cX", "at"]);
        bus.Undo().Should().BeTrue(); shape.TextParagraphs.Should().Equal(paragraphs); text.PlainText.Should().Be("cXat");
        bus.Undo().Should().BeTrue(); text.Runs.Should().Equal(originalRuns); text.PlainText.Should().Be("cat");
        bus.Redo().Should().BeTrue(); bus.Redo().Should().BeTrue();
        AssertText(document, footer, grouped, nested, ["first", "cX", "at"]);
        document.Blocks.Single().Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_UNCHANGED");
    }
    private static void AssertText(TextDocument document, bool footer, bool grouped, bool nested, string[] expected) =>
        TextShape(document, footer, grouped, nested).TextParagraphs.Select(paragraph => paragraph.PlainText).Should().Equal(expected);
    private static Shape TextShape(TextDocument document, bool footer, bool grouped, bool nested)
    {
        var run = Story(document, footer).Paragraphs[0].Runs[0];
        if (!grouped) return run.Shape.Should().BeOfType<Shape>().Subject;
        var group = run.DrawingGroup.Should().BeOfType<DrawingGroup>().Subject;
        if (nested) group = group.Children[0].Should().BeOfType<DrawingGroup>().Subject;
        return group.Children[0].Should().BeOfType<Shape>().Subject;
    }
    private static XElement SourceShape(XElement drawing, bool grouped, bool nested)
    {
        if (!grouped) return drawing.Descendants(A + "graphicData").Single().Element(Wps + "wsp")!;
        var group = drawing.Descendants(Wpg + "wgp").First();
        if (nested) group = group.Elements(Wpg + "grpSp").Single();
        return group.Elements(Wps + "wsp").First();
    }
    private static void AssertGeometry(byte[] bytes, bool footer)
    {
        var drawing = Xml(bytes, Part(footer)).Descendants(W + "drawing").Single();
        var anchor = drawing.Element(Wp + "anchor")!;
        ((string?)anchor.Element(Wp + "extent")!.Attribute("cx")).Should().Be("3048000");
        anchor.Element(Wp + "positionH")!.Element(Wp + "posOffset")!.Value.Should().Be("-158750");
        anchor.Element(Wp + "positionV")!.Element(Wp + "posOffset")!.Value.Should().Be("250825");
        var shape = SourceShape(drawing, false, false); var transform = shape.Element(Wps + "spPr")!.Element(A + "xfrm")!;
        ((string?)transform.Attribute("rot")).Should().Be("2250000");
        ((string?)transform.Attribute("flipH")).Should().Be("1"); ((string?)transform.Attribute("flipV")).Should().Be("1");
        ((string?)shape.Element(Wps + "spPr")!.Element(A + "prstGeom")!.Attribute("prst")).Should().Be("roundRect");
        ((string?)shape.Element(Wps + "bodyPr")!.Attribute("rot")).Should().Be("-5400000");
        ((string?)shape.Element(Wps + "txbx")!.Element(W + "txbxContent")!.Elements(W + "p").First().Element(W + "pPr")!.Element(W + "jc")!.Attribute(W + "val")).Should().Be("center");
    }
    private static void AssertPicture(byte[] bytes, bool footer)
    {
        var drawing = Xml(bytes, Part(footer)).Descendants(W + "drawing").First();
        ((string?)drawing.Descendants(Wp + "docPr").Single().Attribute("name")).Should().Be("Picture container Ж");
        ((string?)drawing.Descendants(Pic + "cNvPr").Single().Attribute("name")).Should().Be("Picture object Ω");
        var run = Story(Read(bytes), footer).Paragraphs[0].Runs[0]; run.Image!.Bytes.Should().Equal(Png);
        run.Image.RotationAngle.Should().Be(13.25); run.Image.CropLeft.Should().Be(.1);
    }
    private static TextDocument Create(bool footer, bool grouped, bool nested)
    {
        var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY_UNCHANGED"));
        var shape = new Shape(ShapeKind.TextBox, 120, 60); shape.TextParagraphs.Add(new Paragraph("first")); shape.TextParagraphs.Add(new Paragraph("cat"));
        Run run;
        if (!grouped) run = Run.FromShape(shape);
        else
        {
            var group = Group(shape); if (nested) group = Group(group); run = Run.FromDrawingGroup(group);
        }
        var host = new Paragraph(); host.Runs.Add(run); SetStory(document, footer, new HeaderFooter { Paragraphs = { host } }); return document;
    }
    private static DrawingGroup Group(object first)
    {
        var group = new DrawingGroup { WidthPt = 200, HeightPt = 100 };
        group.Children.Add(first); group.ChildOffsets.Add((0, 0));
        group.Children.Add(new Shape(ShapeKind.Rectangle, 16, 12)); group.ChildOffsets.Add((180, 0)); return group;
    }
    private static void AssertValid(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false); using var package = WordprocessingDocument.Open(stream, false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error =>
            $"{error.Part?.Uri} {error.Path?.XPath} [{error.Node?.NamespaceUri}:{error.Node?.LocalName}]: {error.Description}")
            .Should().BeEmpty();
        package.PackageProperties.Creator.Should().BeNullOrEmpty(); package.PackageProperties.LastModifiedBy.Should().BeNullOrEmpty();
    }
    private static byte[] Patch(byte[] bytes, bool footer, Action<XElement> mutate)
    {
        using var output = new MemoryStream(); output.Write(bytes); output.Position = 0;
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry(Part(footer))!; XDocument xml; using (var input = entry.Open()) xml = XDocument.Load(input);
            mutate(xml.Root!); entry.Delete(); using var target = zip.CreateEntry(Part(footer)).Open(); xml.Save(target);
        }
        return output.ToArray();
    }
    private static TextDocument Read(byte[] bytes) { using var input = new MemoryStream(bytes, writable: false); return DocxFileAdapter.Docx().Load(input); }
    // Only the independently patched ORIGINAL fixture bypasses schema checking until patching is complete.
    private static byte[] WriteFixture(TextDocument document)
    { using var output = new MemoryStream(); DocxFileAdapter.Docx().Save(document, output); return output.ToArray(); }
    private static byte[] Save(TextDocument document)
    { var bytes = WriteFixture(document); AssertValid(bytes); return bytes; }
    private static TextDocument CheckedSnapshotClone(TextDocument document)
    {
        using var encoded = new MemoryStream(); DocxSnapshotCodec.FileAdapter.Save(document, encoded); AssertValid(encoded.ToArray());
        return DocxSnapshotCodec.Clone(document);
    }
    private static XDocument Xml(byte[] bytes, string name)
    { using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read); using var input = zip.GetEntry(name)!.Open(); return XDocument.Load(input); }
    private static string Part(bool footer) => footer ? "word/footer1.xml" : "word/header1.xml";
    private static StoryHeaderFooterSlot Slot(bool footer) => footer ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header;
    private static HeaderFooter Story(TextDocument document, bool footer) => (footer ? document.Footer : document.Header)!;
    private static void SetStory(TextDocument document, bool footer, HeaderFooter story) { if (footer) document.Footer = story; else document.Header = story; }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
