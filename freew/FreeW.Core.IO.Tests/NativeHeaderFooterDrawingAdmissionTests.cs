using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

/// <summary>Default-adapter admission and losslessness, independently authored before import.
/// Invalid-schema safety inputs are explicitly separated from supported Word markup. A negative
/// succeeds only by preserving its actual source graph through public save/reopen, or by refusing
/// before touching the destination. Merely returning a non-native model is not success.</summary>
public sealed class NativeHeaderFooterDrawingAdmissionTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace Wpg = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";
    private static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private static readonly byte[] Gif = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");

    [Theory]
    [InlineData(false, "roundRect")] [InlineData(true, "ellipse")]
    [InlineData(false, "adjusted")] [InlineData(true, "custom")]
    public void MappedOriginalNamesBodyValuesGeometryAndPlacementRemainEditableAndLossless(bool footer, string geometry)
    {
        var input = AuthoredText(footer, geometry); AssertValid(input);
        AssertTextXml(input, footer, geometry); AssertBlankMetadata(input);
        var document = Read(input); var anchor = AssertMixed(document, footer);
        var shape = anchor.Runs[1].Shape.Should().BeOfType<Shape>().Subject;
        shape.NonVisualNames.Should().Be(new DrawingNonVisualNames("Container Ω", "Object Ж"));
        shape.TextBodyProperties.Should().Be(new ShapeTextBodyProperties(91440, 45720, 114300, 68580, ShapeTextAnchor.Bottom, true));
        shape.RotationAngle.Should().Be(37.5); shape.FlipH.Should().BeTrue(); shape.FlipV.Should().BeTrue();
        shape.Placement!.HorizontalOffsetPt.Should().Be(-12.5); shape.Placement.VerticalOffsetPt.Should().Be(19.75);
        shape.Placement.HorizontalAnchor.Should().Be(HorizontalAnchor.Margin);
        shape.Placement.VerticalAnchor.Should().Be(VerticalAnchor.Page);
        shape.Placement.WrapTextSide.Should().Be(FloatingWrapTextSide.Largest);
        if (geometry == "custom")
        {
            shape.CustomGeometry.Should().NotBeNull();
            shape.CustomGeometry!.Width.Should().Be(21600); shape.CustomGeometry.Height.Should().Be(21600);
            shape.CustomGeometry.Segments.Select(segment => segment.Kind).Should()
                .Equal(CustomSegmentKind.MoveTo, CustomSegmentKind.LineTo, CustomSegmentKind.LineTo, CustomSegmentKind.Close);
            shape.CustomGeometry.Segments[1].Point.Should().Be(new CustomPoint(21600, 0));
        }
        else if (geometry == "adjusted") shape.PresetAdjustments.Should().Equal(new ShapeAdjustment("adj", "val 25000"));
        else shape.Kind.Should().Be(geometry == "ellipse" ? ShapeKind.Ellipse : ShapeKind.RoundedRectangle);
        EditText(document, footer, anchor, []);
        var saved = Save(document); AssertValid(saved); AssertTextXml(saved, footer, geometry);
        var fresh = Read(saved); var again = AssertMixed(fresh, footer);
        again.Runs[1].Shape!.TextParagraphs.Single().PlainText.Should().Be("EDITED_TEXT");
        AssertTextXml(Save(fresh), footer, geometry);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ExplicitZeroAndFalseBodyValuesAreNotConfusedWithAbsentValues(bool authored)
    {
        var input = Patch(AuthoredText(false, "roundRect"), "word/header1.xml", root =>
        {
            var sourceBody = root.Descendants(Wps + "bodyPr").Single();
            foreach (var name in new[] { "lIns", "tIns", "rIns", "bIns", "anchor", "anchorCtr" }) sourceBody.Attribute(name)?.Remove();
            if (authored)
            {
                foreach (var name in new[] { "lIns", "tIns", "rIns", "bIns" }) sourceBody.SetAttributeValue(name, "0");
                sourceBody.SetAttributeValue("anchor", "t"); sourceBody.SetAttributeValue("anchorCtr", "0");
            }
        });
        AssertValid(input); var document = Read(input); var anchor = AssertMixed(document, false);
        anchor.Runs[1].Shape!.TextBodyProperties.Should().Be(authored
            ? new ShapeTextBodyProperties(0, 0, 0, 0, ShapeTextAnchor.Top, false) : null);
        EditBody(document); var saved = Save(document); AssertValid(saved);
        var body = Xml(saved, "word/header1.xml").Descendants(Wps + "bodyPr").Single();
        foreach (var name in new[] { "lIns", "tIns", "rIns", "bIns", "anchor", "anchorCtr" })
            ((string?)body.Attribute(name)).Should().Be(authored ? name == "anchor" ? "t" : "0" : null);
        var fresh = Read(saved); AssertMixed(fresh, false).Runs[1].Shape!.TextBodyProperties.Should()
            .Be(anchor.Runs[1].Shape!.TextBodyProperties);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void RealGifCropAndNestedGroupTransformsKeepTheirOwnRolesAndResourceBytes(bool nested)
    {
        var input = PictureGroup(nested); AssertValid(input); AssertBlankMetadata(input); AssertGifGraph(input);
        AssertGroupXml(input, nested);
        var document = Read(input); var anchor = AssertMixed(document, false);
        anchor.Runs[1].PreservedDrawing.Should().BeNull("this is the closed modeled group, not a placeholder");
        var outer = anchor.Runs[1].DrawingGroup.Should().BeOfType<DrawingGroup>().Subject;
        outer.RotationAngle.Should().Be(-10); outer.FlipV.Should().BeTrue();
        var group = nested ? outer.Children[0].Should().BeOfType<DrawingGroup>().Subject : outer;
        if (nested)
        {
            outer.ChildOffsets[0].X.Should().Be(8); outer.ChildOffsets[0].Y.Should().Be(12);
            group.RotationAngle.Should().Be(15); group.FlipH.Should().BeTrue();
        }
        var image = group.Children[1].Should().BeOfType<InlineImage>().Subject;
        image.Format.Should().Be(ImageFormat.Gif); image.Bytes.Should().Equal(Gif);
        image.CropLeft.Should().Be(.1); image.CropTop.Should().Be(.2); image.CropRight.Should().Be(.05);
        image.RotationAngle.Should().Be(13.25); image.FlipH.Should().BeTrue();
        outer.NonVisualNames.Should().Be(new DrawingNonVisualNames("Group container", "Outer group"));
        if (nested) group.NonVisualNames!.ObjectName.Should().Be("Inner group");
        group.ChildOffsets[1].X.Should().Be(140); group.ChildOffsets[1].Y.Should().Be(4);
        EditText(document, false, anchor, nested ? [0, 0] : [0]);
        var saved = Save(document); AssertValid(saved); AssertGifGraph(saved); AssertGroupXml(saved, nested);
        var fresh = Read(saved); var again = AssertMixed(fresh, false).Runs[1].DrawingGroup!;
        var inner = nested ? (DrawingGroup)again.Children[0] : again;
        ((Shape)inner.Children[0]).PlainText.Should().Be("EDITED_TEXT");
        ((InlineImage)inner.Children[1]).Bytes.Should().Equal(Gif);
        AssertGifGraph(Save(fresh)); AssertGroupXml(Save(fresh), nested);
    }

    [Theory]
    [InlineData("unknown-geometry-child", true)]
    [InlineData("duplicate-geometry", true)]
    [InlineData("invalid-coordinate", true)]
    [InlineData("unsupported-inner-rPr", false)]
    [InlineData("unmapped-picture-effect", false)]
    [InlineData("unmapped-body-property", false)]
    [InlineData("wrong-image-relationship-type", false)]
    [InlineData("unmapped-blip-metadata", false)]
    public void NearMissCannotLoseItsActualSourceGraphDuringUnrelatedBodyEdit(string role, bool invalidSchema)
    {
        var picture = role.Contains("picture", StringComparison.Ordinal) || role.Contains("image", StringComparison.Ordinal)
            || role.Contains("blip", StringComparison.Ordinal);
        var baseline = picture ? PictureGroup(false) : AuthoredText(false, "roundRect");
        AssertValid(baseline);
        AssertBlankMetadata(baseline);
        var input = role == "wrong-image-relationship-type"
            ? Patch(baseline, "word/_rels/header1.xml.rels", root => root.Elements(Rel + "Relationship").Single()
                .SetAttributeValue("Type", R.NamespaceName + "/customXml"))
            : Patch(baseline, "word/header1.xml", root => Mutate(root, role));
        // Wrong Type is an intentionally inconsistent OPC relationship, not malformed DrawingML.
        if (role != "wrong-image-relationship-type")
        {
            if (invalidSchema) SchemaErrors(input).Should().NotBeEmpty("this row is explicitly invalid-schema safety input");
            else AssertValid(input);
        }
        AssertSourceRetainedOrRefused(input);
    }

    [Fact]
    public void UnsupportedDirectWpsWithoutAnyRelationshipStillRequiresSourcePreservation()
    {
        var input = Patch(AuthoredText(false, "roundRect"), "word/header1.xml", root =>
        {
            var drawing = new XElement(root.Descendants(W + "drawing").Single());
            drawing.Descendants(Wps + "bodyPr").Single().SetAttributeValue("numCol", "2");
            root.ReplaceNodes(new XElement(W + "p", new XElement(W + "r", drawing)));
        });
        AssertValid(input); AssertBlankMetadata(input);
        OptionalEntry(input, "word/_rels/header1.xml.rels").Should().BeNull();
        Xml(input, "word/header1.xml").Descendants(W + "drawing").Should().ContainSingle();
        AssertSourceRetainedOrRefused(input);
    }

    [Fact]
    public void GroupPictureDescriptionAndDecorativeMetadataCannotBeCertifiedFromNamesAlone()
    {
        var input = Patch(PictureGroup(false), "word/header1.xml", root =>
        {
            var properties = root.Descendants(Pic + "cNvPr").Single();
            properties.SetAttributeValue("descr", "Authored picture description");
            XNamespace decorative = "http://schemas.microsoft.com/office/drawing/2017/decorative";
            properties.Add(new XElement(A + "extLst", new XElement(A + "ext",
                new XAttribute("uri", "{C183D7F6-B498-43B3-948B-1728B52AA6E4}"),
                new XElement(decorative + "decorative", new XAttribute("val", "1")))));
        });
        AssertValid(input); AssertBlankMetadata(input); AssertGifGraph(input);
        ((string?)Xml(input, "word/header1.xml").Descendants(Pic + "cNvPr").Single().Attribute("descr"))
            .Should().Be("Authored picture description");
        AssertSourceRetainedOrRefused(input);
    }

    [Fact]
    public void ChartAndSmartArtRemainPreservedWithTheirSixRealDependenciesWithoutTextboxAuthority()
    {
        // This is the existing public-writer preserved chart/diagram graph contrast, not a
        // claim that its opaque internal drawing grammar is modeled or certified.
        var input = ChartGroup(); AssertBlankMetadata(input); var dependencies = DependencyParts(input);
        dependencies.Should().HaveCount(6);
        var document = Read(input); var story = document.Header!;
        var run = story.Paragraphs.Single().Runs.Single(); run.PreservedDrawing.Should().NotBeNull();
        run.PreservedDrawing!.References.Should().HaveCount(6); run.DrawingGroup.Should().BeNull(); run.Shape.Should().BeNull();
        Action capture = () => ShapeTextSourceTarget.ForHeaderFooter(document, 0, true,
            StoryHeaderFooterSlot.Header, 0, story.Paragraphs[0], 0, [0]);
        capture.Should().Throw<InvalidOperationException>();
        EditBody(document); var saved = Save(document);
        foreach (var part in dependencies) Entry(saved, part.Key).Should().Equal(part.Value);
        DependencyParts(saved).Keys.Should().BeEquivalentTo(dependencies.Keys);
        var fresh = Read(saved); var again = fresh.Header!.Paragraphs.Single().Runs.Single();
        again.PreservedDrawing.Should().NotBeNull(); again.PreservedDrawing!.References.Should().HaveCount(6);
        again.DrawingGroup.Should().BeNull(); again.Shape.Should().BeNull();
        fresh.Blocks.Single().Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_EDITED");
        foreach (var part in dependencies) Entry(Save(fresh), part.Key).Should().Equal(part.Value);
    }

    private static void Mutate(XElement root, string role)
    {
        var shape = root.Descendants(Wps + "wsp").SingleOrDefault();
        switch (role)
        {
            case "unknown-geometry-child": shape!.Element(Wps + "spPr")!.Element(A + "prstGeom")!.Add(new XElement(A + "unknownGeometry")); break;
            case "duplicate-geometry":
                var geometry = shape!.Element(Wps + "spPr")!.Element(A + "prstGeom")!; geometry.AddAfterSelf(new XElement(geometry)); break;
            case "invalid-coordinate": shape!.Descendants(A + "xfrm").Single().Element(A + "off")!.SetAttributeValue("x", "not-an-emu"); break;
            case "unsupported-inner-rPr":
                var run = shape!.Descendants(W + "r").Single();
                var formatting = run.Element(W + "rPr");
                if (formatting is null) { formatting = new XElement(W + "rPr"); run.AddFirst(formatting); }
                formatting.Add(new XElement(W + "iCs")); break;
            case "unmapped-picture-effect": root.Descendants(A + "blip").Single().Add(new XElement(A + "biLevel", new XAttribute("thresh", "50000"))); break;
            case "unmapped-body-property": shape!.Element(Wps + "bodyPr")!.SetAttributeValue("wrap", "none"); break;
            case "unmapped-blip-metadata": root.Descendants(A + "blip").Single().SetAttributeValue("cstate", "email"); break;
            default: throw new ArgumentOutOfRangeException(nameof(role));
        }
    }

    private static void AssertSourceRetainedOrRefused(byte[] input)
    {
        TextDocument document;
        try { document = Read(input); }
        catch (NotSupportedException) { return; } // Explicit public refusal, before any destination exists.
        var source = Entry(input, "word/header1.xml");
        var sourceCopy = input.ToArray();
        var graph = DependencyParts(input); var relationships = OptionalEntry(input, "word/_rels/header1.xml.rels");
        EditBody(document);
        input.Should().Equal(sourceCopy, "import and the unrelated BODY command never modify the original package bytes");
        // Use the real public adapter, with a pre-existing destination sentinel. A refusal after
        // destructive stream output is not accepted as a preservation success.
        using var output = new MemoryStream(); var sentinel = new byte[] { 83, 65, 70, 69 };
        output.Write(sentinel); output.Position = 0;
        try { DocxFileAdapter.Docx().Save(document, output); }
        catch (NotSupportedException) { output.ToArray().Should().Equal(sentinel); return; }
        var saved = output.ToArray(); Entry(saved, "word/header1.xml").Should().Equal(source,
            "unmapped original attributes, children and namespace context must survive, even when no relationship exists");
        if (relationships is null) OptionalEntry(saved, "word/_rels/header1.xml.rels").Should().BeNull();
        else OptionalEntry(saved, "word/_rels/header1.xml.rels").Should().Equal(relationships);
        foreach (var part in graph) Entry(saved, part.Key).Should().Equal(part.Value);
        AssertContentTypesRetained(input, saved, graph.Keys);
        var fresh = Read(saved); fresh.Blocks.Single().Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_EDITED");
        if (fresh.Header!.OriginalSource is { } original)
            original.MatchesParts(fresh.Preserved.Parts, fresh.Preserved.ContentTypeDefaults).Should().BeTrue();
        var resaved = Save(fresh); Entry(resaved, "word/header1.xml").Should().Equal(source);
        if (relationships is null) OptionalEntry(resaved, "word/_rels/header1.xml.rels").Should().BeNull();
        else OptionalEntry(resaved, "word/_rels/header1.xml.rels").Should().Equal(relationships);
        AssertContentTypesRetained(input, resaved, graph.Keys);
        foreach (var part in graph) Entry(resaved, part.Key).Should().Equal(part.Value);
    }

    private static byte[] AuthoredText(bool footer, string geometry)
    {
        var document = Base(); var shape = new Shape(ShapeKind.RoundedRectangle, 240, 72);
        shape.TextParagraphs.Add(new Paragraph("ORIGINAL_TEXT"));
        shape.Placement = Placement();
        var anchor = new Paragraph("ANCHOR"); anchor.Runs.Add(Run.FromShape(shape));
        PutMixed(document, footer, anchor);
        return Patch(Write(document), Part(footer), root =>
        {
            var drawing = root.Descendants(W + "drawing").Single();
            drawing.Descendants(Wp + "docPr").Single().SetAttributeValue("name", "Container Ω");
            var wsp = drawing.Descendants(Wps + "wsp").Single();
            var properties = wsp.Element(Wps + "cNvPr");
            if (properties is null) { properties = new XElement(Wps + "cNvPr", new XAttribute("id", "901")); wsp.AddFirst(properties); }
            properties.SetAttributeValue("name", "Object Ж");
            var body = wsp.Element(Wps + "bodyPr")!;
            body.SetAttributeValue("lIns", "91440"); body.SetAttributeValue("tIns", "45720");
            body.SetAttributeValue("rIns", "114300"); body.SetAttributeValue("bIns", "68580");
            body.SetAttributeValue("anchor", "b"); body.SetAttributeValue("anchorCtr", "1");
            var transform = wsp.Element(Wps + "spPr")!.Element(A + "xfrm")!;
            transform.SetAttributeValue("rot", "2250000"); transform.SetAttributeValue("flipH", "1"); transform.SetAttributeValue("flipV", "1");
            var preset = wsp.Element(Wps + "spPr")!.Element(A + "prstGeom")!;
            if (geometry == "custom") preset.ReplaceWith(new XElement(A + "custGeom",
                new XElement(A + "avLst"), new XElement(A + "gdLst"), new XElement(A + "ahLst"), new XElement(A + "cxnLst"),
                new XElement(A + "rect", new XAttribute("l", "0"), new XAttribute("t", "0"), new XAttribute("r", "r"), new XAttribute("b", "b")),
                new XElement(A + "pathLst", new XElement(A + "path", new XAttribute("w", "21600"), new XAttribute("h", "21600"),
                    new XElement(A + "moveTo", new XElement(A + "pt", new XAttribute("x", "0"), new XAttribute("y", "0"))),
                    new XElement(A + "lnTo", new XElement(A + "pt", new XAttribute("x", "21600"), new XAttribute("y", "0"))),
                    new XElement(A + "lnTo", new XElement(A + "pt", new XAttribute("x", "10800"), new XAttribute("y", "21600"))), new XElement(A + "close")))));
            else
            {
                preset.SetAttributeValue("prst", geometry == "adjusted" ? "roundRect" : geometry);
                preset.Element(A + "avLst")!.ReplaceNodes(geometry == "adjusted"
                    ? new XElement(A + "gd", new XAttribute("name", "adj"), new XAttribute("fmla", "val 25000")) : null);
            }
        });
    }

    private static byte[] PictureGroup(bool nested)
    {
        var shape = new Shape(ShapeKind.TextBox, 120, 60); shape.TextParagraphs.Add(new Paragraph("ORIGINAL_TEXT"));
        var group = new DrawingGroup { WidthPt = 180, HeightPt = 80 };
        group.Children.Add(shape); group.ChildOffsets.Add((0, 0));
        group.Children.Add(new InlineImage(Gif.ToArray(), 24, 18, ImageFormat.Gif) { RotationAngle = 13.25, FlipH = true }); group.ChildOffsets.Add((140, 4));
        if (nested)
        {
            group.RotationAngle = 15; group.FlipH = true;
            var outer = new DrawingGroup { WidthPt = 240, HeightPt = 100 };
            outer.Children.Add(group); outer.ChildOffsets.Add((8, 12));
            outer.Children.Add(new Shape(ShapeKind.Rectangle, 16, 12)); outer.ChildOffsets.Add((210, 0)); group = outer;
        }
        group.RotationAngle = -10; group.FlipV = true; group.Placement = Placement();
        var document = Base(); var anchor = new Paragraph("ANCHOR"); anchor.Runs.Add(Run.FromDrawingGroup(group)); PutMixed(document, false, anchor);
        return Patch(Write(document), "word/header1.xml", root =>
        {
            root.Descendants(Wp + "docPr").Single().SetAttributeValue("name", "Group container");
            root.Descendants(Wpg + "wgp").Single().Element(Wpg + "cNvPr")!.SetAttributeValue("name", "Outer group");
            if (nested) root.Descendants(Wpg + "grpSp").Single().Element(Wpg + "cNvPr")!.SetAttributeValue("name", "Inner group");
            var pic = root.Descendants(Pic + "pic").Single();
            pic.Descendants(Pic + "cNvPr").Single().SetAttributeValue("name", "GIF object");
            var fill = pic.Element(Pic + "blipFill")!;
            fill.Element(A + "stretch")!.AddBeforeSelf(new XElement(A + "srcRect", new XAttribute("l", "10000"),
                new XAttribute("t", "20000"), new XAttribute("r", "5000")));
            var id = 100;
            foreach (var properties in root.Descendants(Wp + "docPr")) properties.SetAttributeValue("id", id++);
        });
    }

    private static FloatingPlacement Placement() => new() { Wrapping = ImageWrapping.Square,
        WrapTextSide = FloatingWrapTextSide.Largest, HorizontalAnchor = HorizontalAnchor.Margin,
        VerticalAnchor = VerticalAnchor.Page, HorizontalOffsetPt = -12.5, VerticalOffsetPt = 19.75, ZOrderIndex = 9 };
    private static TextDocument Base()
    { var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY_ORIGINAL")); return document; }
    private static void PutMixed(TextDocument document, bool footer, Paragraph anchor)
    {
        var table = Table.Create(1, 2); table.PreferredWidthPt = 360; table.ColumnWidthsPt.AddRange([180, 180]);
        table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("CELL_UNCHANGED"));
        table.Rows[0].Cells[1].Paragraphs.Clear(); table.Rows[0].Cells[1].Paragraphs.Add(anchor);
        var story = HeaderFooter.FromOrderedBlocks([new Paragraph("LEAD"), table, new Paragraph("TAIL")]);
        if (footer) document.Footer = story; else document.Header = story;
    }
    private static Paragraph AssertMixed(TextDocument document, bool footer)
    {
        var story = (footer ? document.Footer : document.Header)!;
        story.IsReadOnly.Should().BeFalse(); story.OriginalSource.Should().BeNull();
        story.HasOrderedBlocks.Should().BeTrue("the original p/table/p physical topology must be native, not flattened");
        story.OrderedBlocks!.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
        story.Paragraphs.Select(paragraph => paragraph.PlainText).Take(2).Should().Equal("LEAD", "CELL_UNCHANGED");
        story.Paragraphs.Last().PlainText.Should().Be("TAIL");
        var table = (Table)story.OrderedBlocks![1]; table.ColumnWidthsPt.Should().Equal(180, 180);
        var anchor = table.Rows[0].Cells[1].Paragraphs.Single(); anchor.Should().BeSameAs(story.Paragraphs[2]);
        anchor.Runs[0].Text.Should().Be("ANCHOR"); return anchor;
    }
    private static void EditText(TextDocument document, bool footer, Paragraph anchor, int[] path)
    {
        var target = ShapeTextSourceTarget.ForHeaderFooter(document, 0, true,
            footer ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header, 2, anchor, 1, path);
        target.IsCurrent.Should().BeTrue(); var paragraph = target.Shape.TextParagraphs.Single();
        var bus = new DocumentCommandBus(new Context(document));
        var plan = StoryParagraphRunEditPlanner.PlanReplace(paragraph, 0, paragraph.PlainText.Length, [new Run("EDITED_TEXT", RunFormatting.Default)]);
        plan.Should().NotBeNull(); bus.Execute(new EditShapeTextParagraphCommand(target, 0, paragraph, plan!));
        paragraph.PlainText.Should().Be("EDITED_TEXT"); bus.Undo().Should().BeTrue(); paragraph.PlainText.Should().Be("ORIGINAL_TEXT");
        bus.Redo().Should().BeTrue(); paragraph.PlainText.Should().Be("EDITED_TEXT");
    }
    private static void EditBody(TextDocument document)
    {
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new ReplaceParagraphRunsCommand(0, paragraph => { paragraph.Runs.Clear(); paragraph.Runs.Add(new Run("BODY_EDITED", RunFormatting.Default)); }));
        document.Blocks.Single().Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_EDITED");
    }

    private static void AssertTextXml(byte[] bytes, bool footer, string geometry)
    {
        var root = Xml(bytes, Part(footer)); root.Root!.Elements().Select(element => element.Name).Should().Equal(W + "p", W + "tbl", W + "p");
        ((string?)root.Descendants(Wp + "docPr").Single().Attribute("name")).Should().Be("Container Ω");
        var shape = root.Descendants(Wps + "wsp").Single();
        ((string?)shape.Element(Wps + "cNvPr")!.Attribute("name")).Should().Be("Object Ж");
        var body = shape.Element(Wps + "bodyPr")!;
        body.Attributes().Where(attribute => new[] { "lIns", "tIns", "rIns", "bIns", "anchor", "anchorCtr" }.Contains(attribute.Name.LocalName))
            .ToDictionary(attribute => attribute.Name.LocalName, attribute => attribute.Value).Should().BeEquivalentTo(new Dictionary<string, string>
                { ["lIns"] = "91440", ["tIns"] = "45720", ["rIns"] = "114300", ["bIns"] = "68580", ["anchor"] = "b", ["anchorCtr"] = "1" });
        var transform = shape.Element(Wps + "spPr")!.Element(A + "xfrm")!;
        ((string?)transform.Attribute("rot")).Should().Be("2250000"); ((string?)transform.Attribute("flipH")).Should().Be("1"); ((string?)transform.Attribute("flipV")).Should().Be("1");
        var placement = root.Descendants(Wp + "anchor").Single();
        placement.Element(Wp + "positionH")!.Attribute("relativeFrom")!.Value.Should().Be("margin");
        placement.Element(Wp + "positionH")!.Element(Wp + "posOffset")!.Value.Should().Be("-158750");
        placement.Element(Wp + "positionV")!.Attribute("relativeFrom")!.Value.Should().Be("page");
        placement.Element(Wp + "positionV")!.Element(Wp + "posOffset")!.Value.Should().Be("250825");
        placement.Element(Wp + "wrapSquare")!.Attribute("wrapText")!.Value.Should().Be("largest");
        if (geometry == "custom") shape.Descendants(A + "path").Single().Elements().Select(element => element.Name)
            .Should().Equal(A + "moveTo", A + "lnTo", A + "lnTo", A + "close");
        else
        {
            var preset = shape.Element(Wps + "spPr")!.Element(A + "prstGeom")!;
            ((string?)preset.Attribute("prst")).Should().Be(geometry == "adjusted" ? "roundRect" : geometry);
            if (geometry == "adjusted") ((string?)preset.Descendants(A + "gd").Single().Attribute("fmla")).Should().Be("val 25000");
        }
    }
    private static void AssertGroupXml(byte[] bytes, bool nested)
    {
        var root = Xml(bytes, "word/header1.xml"); var outer = root.Descendants(Wpg + "wgp").Single();
        ((string?)root.Descendants(Wp + "docPr").Single().Attribute("name")).Should().Be("Group container");
        ((string?)outer.Element(Wpg + "cNvPr")!.Attribute("name")).Should().Be("Outer group");
        var transform = outer.Element(Wpg + "grpSpPr")!.Element(A + "xfrm")!;
        ((string?)transform.Attribute("rot")).Should().Be("-600000"); ((string?)transform.Attribute("flipV")).Should().Be("1");
        var group = nested ? outer.Elements(Wpg + "grpSp").Single() : outer;
        if (nested)
        {
            ((string?)group.Element(Wpg + "cNvPr")!.Attribute("name")).Should().Be("Inner group");
            var innerTransform = group.Element(Wpg + "grpSpPr")!.Element(A + "xfrm")!;
            ((string?)innerTransform.Attribute("rot")).Should().Be("900000"); ((string?)innerTransform.Attribute("flipH")).Should().Be("1");
        }
        var picture = group.Elements(Pic + "pic").Should().ContainSingle().Which;
        var imageTransform = picture.Element(Pic + "spPr")!.Element(A + "xfrm")!;
        ((string?)imageTransform.Attribute("rot")).Should().Be("795000");
        ((string?)imageTransform.Attribute("flipH")).Should().Be("1");
        var crop = group.Descendants(A + "srcRect").Single();
        ((string?)crop.Attribute("l")).Should().Be("10000"); ((string?)crop.Attribute("t")).Should().Be("20000"); ((string?)crop.Attribute("r")).Should().Be("5000");
        var properties = group.Descendants(Pic + "cNvPr").Single(); ((string?)properties.Attribute("name")).Should().Be("GIF object");
    }
    private static void AssertGifGraph(byte[] bytes)
    {
        Gif.Take(6).Should().Equal(System.Text.Encoding.ASCII.GetBytes("GIF89a"));
        var relationship = Xml(bytes, "word/_rels/header1.xml.rels").Root!.Elements(Rel + "Relationship").Single();
        ((string?)relationship.Attribute("Type")).Should().Be(R.NamespaceName + "/image");
        var id = (string)relationship.Attribute("Id")!;
        ((string?)Xml(bytes, "word/header1.xml").Descendants(A + "blip").Single().Attribute(R + "embed")).Should().Be(id);
        var part = Resolve((string)relationship.Attribute("Target")!); part.Should().EndWith(".gif"); Entry(bytes, part).Should().Equal(Gif);
    }
    private static Dictionary<string, byte[]> DependencyParts(byte[] bytes)
    {
        var relationships = OptionalEntry(bytes, "word/_rels/header1.xml.rels");
        return relationships is null ? [] : XDocument.Load(new MemoryStream(relationships, false)).Root!.Elements(Rel + "Relationship")
            .Where(value => (string?)value.Attribute("TargetMode") != "External")
            .ToDictionary(value => Resolve((string)value.Attribute("Target")!), value => Entry(bytes, Resolve((string)value.Attribute("Target")!)));
    }
    private static string Resolve(string target) => new Uri(new Uri("https://package.invalid/word/header1.xml"), target).AbsolutePath.TrimStart('/');
    private static void AssertContentTypesRetained(byte[] before, byte[] after, IEnumerable<string> parts)
    {
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        foreach (var part in parts)
        {
            static string? ContentType(XDocument xml, XNamespace ns, string name) =>
                (string?)xml.Root!.Elements(ns + "Override").SingleOrDefault(value => (string?)value.Attribute("PartName") == "/" + name)?.Attribute("ContentType")
                ?? (string?)xml.Root!.Elements(ns + "Default").Single(value => (string?)value.Attribute("Extension") == Path.GetExtension(name).TrimStart('.')).Attribute("ContentType");
            ContentType(Xml(after, "[Content_Types].xml"), ct, part).Should().Be(ContentType(Xml(before, "[Content_Types].xml"), ct, part));
        }
    }

    private static byte[] ChartGroup()
    {
        var chart = Chart.Create(ChartKind.Column, ["One", "Two"], [5.0, 8.0], title: "Grouped values");
        chart.WidthPt = 90; chart.HeightPt = 48;
        var smartArt = SmartArt.Create(SmartArtKind.Process, ["Plan", "Finish"]);
        smartArt.WidthPt = 84; smartArt.HeightPt = 42;
        var group = new DrawingGroup { WidthPt = 200, HeightPt = 90 };
        group.Children.Add(chart); group.ChildOffsets.Add((0, 0));
        group.Children.Add(smartArt); group.ChildOffsets.Add((108, 18));
        var document = new TextDocument(); document.Properties.Clear();
        var paragraph = new Paragraph(); paragraph.Runs.Add(Run.FromDrawingGroup(group)); document.Blocks.Add(paragraph);
        var bytes = Write(document);
        var sourceDocument = Xml(bytes, "word/document.xml");
        var drawing = new XElement(sourceDocument.Descendants(W + "drawing").Single());
        var originalRelationships = Xml(bytes, "word/_rels/document.xml.rels").Root!.Elements(Rel + "Relationship").ToArray();
        static bool IsDependency(XElement relationship) => ((string?)relationship.Attribute("Type"))!
            .EndsWith("/chart", StringComparison.Ordinal) || ((string?)relationship.Attribute("Type"))!
            .Contains("diagram", StringComparison.OrdinalIgnoreCase);
        var groupRelationships = originalRelationships.Where(IsDependency).Select(value => new XElement(value)).ToArray();
        groupRelationships.Should().HaveCount(6);
        var body = sourceDocument.Root!.Element(W + "body")!;
        body.ReplaceNodes(new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "BODY_UNCHANGED"))),
            new XElement(W + "sectPr", new XElement(W + "headerReference",
                new XAttribute(W + "type", "default"), new XAttribute(R + "id", "rIdHeader1"))));
        var documentRelationships = new XDocument(new XElement(Rel + "Relationships",
            originalRelationships.Where(value => !IsDependency(value)).Select(value => new XElement(value)),
            new XElement(Rel + "Relationship", new XAttribute("Id", "rIdHeader1"),
                new XAttribute("Type", R.NamespaceName + "/header"), new XAttribute("Target", "header1.xml"))));
        var header = new XDocument(new XElement(W + "hdr", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName), new XElement(W + "p", new XElement(W + "r", drawing))));
        var contentTypes = Xml(bytes, "[Content_Types].xml");
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        contentTypes.Root!.Add(new XElement(ct + "Override", new XAttribute("PartName", "/word/header1.xml"),
            new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml")));
        using var source = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        using var output = new MemoryStream();
        using (var destination = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                if (entry.FullName is "[Content_Types].xml" or "word/document.xml" or "word/_rels/document.xml.rels") continue;
                using var input = entry.Open(); using var target = destination.CreateEntry(entry.FullName).Open(); input.CopyTo(target);
            }
            Add("[Content_Types].xml", contentTypes); Add("word/document.xml", sourceDocument);
            Add("word/_rels/document.xml.rels", documentRelationships); Add("word/header1.xml", header);
            Add("word/_rels/header1.xml.rels", new XDocument(new XElement(Rel + "Relationships", groupRelationships)));
            void Add(string name, XDocument xml) { using var target = destination.CreateEntry(name).Open(); xml.Save(target); }
        }
        return output.ToArray();
    }
    private static void AssertBlankMetadata(byte[] bytes)
    {
        using var package = WordprocessingDocument.Open(new MemoryStream(bytes, false), false);
        package.PackageProperties.Creator.Should().BeNullOrEmpty(); package.PackageProperties.LastModifiedBy.Should().BeNullOrEmpty();
    }
    private static string[] SchemaErrors(byte[] bytes)
    {
        using var package = WordprocessingDocument.Open(new MemoryStream(bytes, false), false);
        return new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error => $"{error.Part?.Uri} {error.Path?.XPath}: {error.Description}").ToArray();
    }
    private static void AssertValid(byte[] bytes) => SchemaErrors(bytes).Should().BeEmpty();
    private static byte[] Patch(byte[] bytes, string name, Action<XElement> mutation)
    {
        using var output = new MemoryStream(); output.Write(bytes); output.Position = 0;
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var entry = zip.GetEntry(name)!; XDocument xml; using (var source = entry.Open()) xml = XDocument.Load(source);
            mutation(xml.Root!); entry.Delete(); using var target = zip.CreateEntry(name).Open(); xml.Save(target);
        }
        return output.ToArray();
    }
    private static string Part(bool footer) => footer ? "word/footer1.xml" : "word/header1.xml";
    private static TextDocument Read(byte[] bytes)
    { using var input = new MemoryStream(bytes, false); return DocumentFileAdapterCatalog.CreateDefaultAdapters().Single(adapter => adapter.Extension == ".docx" && adapter.FormatName == "Word Document").Load(input); }
    private static byte[] Write(TextDocument document) { using var output = new MemoryStream(); DocxWriter.Write(document, output); return output.ToArray(); }
    private static byte[] Save(TextDocument document) { using var output = new MemoryStream(); DocxFileAdapter.Docx().Save(document, output); return output.ToArray(); }
    private static XDocument Xml(byte[] bytes, string name) => XDocument.Load(new MemoryStream(Entry(bytes, name), false));
    private static byte[] Entry(byte[] bytes, string name) => OptionalEntry(bytes, name) ?? throw new InvalidOperationException("Missing original graph part: " + name);
    private static byte[]? OptionalEntry(byte[] bytes, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
        var entry = zip.GetEntry(name); if (entry is null) return null;
        using var source = entry.Open(); using var output = new MemoryStream(); source.CopyTo(output); return output.ToArray();
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
