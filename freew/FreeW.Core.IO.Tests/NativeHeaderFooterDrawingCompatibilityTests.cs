using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

public sealed class NativeHeaderFooterDrawingCompatibilityTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace Wpg = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ActualFillBlueWordArtRetainsMappedPayloadNamesFontWarpAndFitThroughBodyEditAndDefaultSave(bool grouped)
    {
        var input = WordArtFixture(grouped); AssertValid(input); AssertWordArtXml(input, grouped);
        var document = Read(input); var wordArt = WordArt(document, grouped); AssertWordArt(wordArt, grouped);
        EditBody(document); WordArt(document, grouped).Should().BeSameAs(wordArt); AssertWordArt(wordArt, grouped);
        var saved = Save(document); AssertValid(saved); AssertWordArtXml(saved, grouped);
        var fresh = Read(saved); AssertWordArt(WordArt(fresh, grouped), grouped);
        fresh.Blocks.Single().Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_EDITED");
    }

    [Theory]
    [InlineData("body-extra")] [InlineData("effect-extra")]
    public void WordArtLookalikeWithAdditionalUnrepresentedDataRequiresActualSourceRetention(string mutation)
    {
        var input = Patch(WordArtFixture(true), root =>
        {
            var shape = root.Descendants(Wps + "wsp").First();
            if (mutation == "body-extra") shape.Element(Wps + "bodyPr")!.SetAttributeValue("anchor", "b");
            else shape.Element(Wps + "spPr")!.Add(new XElement(A + "effectLst",
                new XElement(A + "glow", new XAttribute("rad", "12700"),
                    new XElement(A + "srgbClr", new XAttribute("val", "FF0000")))));
        });
        AssertValid(input); AssertSourceRetainedOrRefused(input);
    }

    [Theory]
    [InlineData("nonvisual-extra")] [InlineData("style-extra")]
    public void NearNeutralLegacyMarkerDoesNotCertifyAdditionalSourceMetadata(string mutation)
    {
        var placeholder = new Shape(ShapeKind.Rectangle, 90, 40, "#C0C0C0");
        var input = Patch(Write(GroupDocument(placeholder)), root =>
        {
            var shape = root.Descendants(Wpg + "wgp").Single().Elements(Wps + "wsp").First();
            shape.Element(Wps + "cNvPr")!.SetAttributeValue("name", "GroupChild:Image");
            if (mutation == "nonvisual-extra") shape.Element(Wps + "cNvPr")!.SetAttributeValue("descr", "Authored extra description");
            else shape.Element(Wps + "spPr")!.Add(new XElement(A + "ln", new XAttribute("w", "12700"),
                new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", "FF0000")))));
        });
        AssertValid(input); AssertSourceRetainedOrRefused(input);
    }

    [Theory]
    [InlineData("GroupChild:Image:UnrecognizedSuffix")]
    [InlineData("GroupChild:SmartArtUnrecognizedSuffix")]
    [InlineData("GroupChild:Chart:UnrecognizedKind")]
    [InlineData("GroupChild:WordArt:FillBlue")]
    public void TextlessLegacyDecoderPrefixesOutsideFiniteProtocolRequireActualSourceRetention(string marker)
    {
        var input = Patch(Write(GroupDocument(new Shape(ShapeKind.Rectangle, 90, 40, "#C0C0C0"))), root =>
            root.Descendants(Wpg + "wgp").Single().Elements(Wps + "wsp").First()
                .Element(Wps + "cNvPr")!.SetAttributeValue("name", marker));
        AssertValid(input);
        var source = Xml(input).Descendants(Wpg + "wgp").Single().Elements(Wps + "wsp").First();
        ((string?)source.Element(Wps + "cNvPr")!.Attribute("name")).Should().Be(marker);
        source.Elements(Wps + "txbx").Should().BeEmpty("no actual text payload can take precedence over the legacy decoder prefix");
        ((string?)source.Element(Wps + "spPr")!.Element(A + "solidFill")!.Element(A + "srgbClr")!.Attribute("val")).Should().Be("C0C0C0");
        AssertSourceRetainedOrRefused(input);
    }

    [Fact]
    public void RichTextboxWhoseLabelSelectsWordArtMustNotFlattenItsParagraphAndRevisionData()
    {
        var shape = new Shape(ShapeKind.TextBox, 90, 40, "#1F4E79")
        { NonVisualNames = new(null, "GroupChild:WordArt:FillBlue") };
        shape.TextParagraphs.Add(new Paragraph("FIRST") { MarkRevision = RevisionKind.Inserted,
            MarkRevisionAuthor = "Fixture reviewer", MarkRevisionDateXml = "2026-02-03T04:05:06Z" });
        shape.TextParagraphs.Add(new Paragraph("SECOND"));
        var input = Write(GroupDocument(shape)); AssertValid(input);
        var content = Xml(input).Descendants(Wps + "txbx").Single().Element(W + "txbxContent")!;
        content.Elements(W + "p").Should().HaveCount(2); content.Descendants(W + "ins").Should().ContainSingle();
        Xml(input).Descendants(Wps + "bodyPr").First().Elements(A + "prstTxWarp").Should().BeEmpty();
        AssertSourceRetainedOrRefused(input);
    }

    private static byte[] WordArtFixture(bool grouped)
    {
        var wordArt = new WordArt("ACTUAL_WORDART", WordArtStyle.FillBlue, 18)
        {
            FontFamily = "Carlito", Bold = true, WidthPt = 90, HeightPt = 40,
            Warp = grouped ? WordArtWarp.Wave1 : WordArtWarp.ArchUp,
            TextFitMode = grouped ? WordArtTextFitMode.NormalAutoFit : WordArtTextFitMode.NoAutoFit,
            NormalAutoFitFontScale = grouped ? 80000 : null, NormalAutoFitLineSpacingReduction = grouped ? 20000 : null,
            NonVisualNames = grouped ? new(null, "GroupChild:Image") : new("Container Ω", "Object Ψ"),
            RotationAngle = 15, FlipH = true,
        };
        if (grouped)
        {
            // Author the input frame independently: the group writer historically replaced the
            // explicit WordArt extent with its text-size estimate. Reader fidelity must be tested
            // against the authored wire, and public Save must preserve that same frame.
            return Patch(Write(GroupDocument(wordArt)), root =>
            {
                var extent = root.Descendants(Wpg + "wgp").Single().Elements(Wps + "wsp").First()
                    .Element(Wps + "spPr")!.Element(A + "xfrm")!.Element(A + "ext")!;
                extent.SetAttributeValue("cx", "1143000"); extent.SetAttributeValue("cy", "508000");
            });
        }
        var document = Base(); var anchor = new Paragraph(); anchor.Runs.Add(Run.FromWordArt(wordArt));
        document.Header = new HeaderFooter { Paragraphs = { anchor } }; return Write(document);
    }
    private static TextDocument GroupDocument(object child)
    {
        var group = new DrawingGroup { WidthPt = 160, HeightPt = 70 };
        group.Children.Add(child); group.ChildOffsets.Add((7, 9));
        group.Children.Add(new Shape(ShapeKind.Ellipse, 16, 12)); group.ChildOffsets.Add((120, 0));
        var document = Base(); var anchor = new Paragraph(); anchor.Runs.Add(Run.FromDrawingGroup(group));
        document.Header = new HeaderFooter { Paragraphs = { anchor } }; return document;
    }
    private static TextDocument Base()
    { var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY_ORIGINAL")); return document; }
    private static WordArt WordArt(TextDocument document, bool grouped)
    {
        var story = document.Header!; story.IsReadOnly.Should().BeFalse("the complete mapped WordArt payload is native");
        story.OriginalSource.Should().BeNull(); var run = story.Paragraphs.Single().Runs.Single(); run.PreservedDrawing.Should().BeNull(); run.Shape.Should().BeNull();
        if (!grouped) { run.DrawingGroup.Should().BeNull(); return run.WordArt.Should().BeOfType<WordArt>().Subject; }
        run.WordArt.Should().BeNull(); var group = run.DrawingGroup.Should().BeOfType<DrawingGroup>().Subject;
        group.Children.Should().HaveCount(2); group.Children[1].Should().BeOfType<Shape>().Which.Kind.Should().Be(ShapeKind.Ellipse);
        return group.Children[0].Should().BeOfType<WordArt>().Subject;
    }
    private static void AssertWordArt(WordArt wordArt, bool grouped)
    {
        wordArt.Text.Should().Be("ACTUAL_WORDART"); wordArt.Style.Should().Be(WordArtStyle.FillBlue);
        wordArt.FontFamily.Should().Be("Carlito"); wordArt.Bold.Should().BeTrue(); wordArt.FontSizePt.Should().Be(18);
        wordArt.WidthPt.Should().Be(90); wordArt.HeightPt.Should().Be(40); wordArt.RotationAngle.Should().Be(15); wordArt.FlipH.Should().BeTrue();
        wordArt.Warp.Should().Be(grouped ? WordArtWarp.Wave1 : WordArtWarp.ArchUp);
        wordArt.TextFitMode.Should().Be(grouped ? WordArtTextFitMode.NormalAutoFit : WordArtTextFitMode.NoAutoFit);
        wordArt.NormalAutoFitFontScale.Should().Be(grouped ? 80000 : null);
        wordArt.NormalAutoFitLineSpacingReduction.Should().Be(grouped ? 20000 : null);
        wordArt.NonVisualNames.Should().Be(grouped ? new DrawingNonVisualNames(null, "GroupChild:Image") : new DrawingNonVisualNames("Container Ω", "Object Ψ"));
    }
    private static void AssertWordArtXml(byte[] bytes, bool grouped)
    {
        var root = Xml(bytes); var shape = root.Descendants(Wps + "wsp").First();
        var extent = shape.Element(Wps + "spPr")!.Element(A + "xfrm")!.Element(A + "ext")!;
        ((string?)extent.Attribute("cx")).Should().Be("1143000", "the original and saved authored frame is 90pt wide");
        ((string?)extent.Attribute("cy")).Should().Be("508000", "the original and saved authored frame is 40pt high");
        ((string?)shape.Element(Wps + "spPr")!.Element(A + "solidFill")!.Element(A + "srgbClr")!.Attribute("val")).Should().Be("1F4E79");
        ((string?)shape.Element(Wps + "cNvPr")!.Attribute("name")).Should().Be(grouped ? "GroupChild:Image" : "Object Ψ");
        if (!grouped) ((string?)root.Descendants(Wp + "docPr").Single().Attribute("name")).Should().Be("Container Ω");
        var body = shape.Element(Wps + "bodyPr")!;
        ((string?)body.Element(A + "prstTxWarp")!.Attribute("prst")).Should().Be(grouped ? "textWave1" : "textArchUp");
        if (grouped)
        {
            ((string?)body.Element(A + "normAutofit")!.Attribute("fontScale")).Should().Be("80000");
            ((string?)body.Element(A + "normAutofit")!.Attribute("lnSpcReduction")).Should().Be("20000");
        }
        else body.Elements(A + "noAutofit").Should().ContainSingle();
        var run = shape.Element(Wps + "txbx")!.Element(W + "txbxContent")!.Elements(W + "p").Should().ContainSingle().Which.Elements(W + "r").Should().ContainSingle().Which;
        run.Element(W + "t")!.Value.Should().Be("ACTUAL_WORDART");
        ((string?)run.Element(W + "rPr")!.Element(W + "sz")!.Attribute(W + "val")).Should().Be("36");
        ((string?)run.Element(W + "rPr")!.Element(W + "rFonts")!.Attribute(W + "ascii")).Should().Be("Carlito");
    }
    private static void AssertSourceRetainedOrRefused(byte[] input)
    {
        var original = Entry(input); var document = Read(input);
        if (document.Header!.OriginalSource is { } source)
        {
            source.MatchesParts(document.Preserved.Parts, document.Preserved.ContentTypeDefaults).Should().BeTrue();
            document.Preserved.Parts.Single(part => part.PartName == "/word/header1.xml").Bytes.Should().Equal(original);
        }
        EditBody(document);
        using var output = new MemoryStream(); var sentinel = new byte[] { 83, 65, 70, 69 }; output.Write(sentinel); output.Position = 0;
        try { DocxFileAdapter.Docx().Save(document, output); }
        catch (NotSupportedException) { output.ToArray().Should().Equal(sentinel); return; }
        var saved = output.ToArray(); Entry(saved).Should().Equal(original, "additional unrepresented metadata must not be normalized away");
        var fresh = Read(saved); fresh.Blocks.Single().Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_EDITED");
        Entry(Save(fresh)).Should().Equal(original);
    }
    private static void EditBody(TextDocument document)
    { var bus = new DocumentCommandBus(new Context(document)); bus.Execute(new ReplaceParagraphRunsCommand(0, paragraph =>
        { paragraph.Runs.Clear(); paragraph.Runs.Add(new Run("BODY_EDITED", RunFormatting.Default)); }));
        document.Blocks.Single().Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_EDITED"); }
    private static byte[] Patch(byte[] bytes, Action<XElement> mutation)
    {
        using var buffer = new MemoryStream(); buffer.Write(bytes); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, true))
        {
            var entry = zip.GetEntry("word/header1.xml")!; XDocument xml; using (var source = entry.Open()) xml = XDocument.Load(source);
            mutation(xml.Root!); entry.Delete(); using var output = zip.CreateEntry("word/header1.xml").Open(); xml.Save(output);
        }
        return buffer.ToArray();
    }
    private static void AssertValid(byte[] bytes)
    { using var package = WordprocessingDocument.Open(new MemoryStream(bytes, false), false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error => $"{error.Part?.Uri} {error.Path?.XPath}: {error.Description}").Should().BeEmpty();
        package.PackageProperties.Creator.Should().BeNullOrEmpty(); package.PackageProperties.LastModifiedBy.Should().BeNullOrEmpty(); }
    private static TextDocument Read(byte[] bytes) { using var input = new MemoryStream(bytes, false); return DocxFileAdapter.Docx().Load(input); }
    private static byte[] Write(TextDocument document) { using var output = new MemoryStream(); DocxWriter.Write(document, output); return output.ToArray(); }
    private static byte[] Save(TextDocument document) { using var output = new MemoryStream(); DocxFileAdapter.Docx().Save(document, output); return output.ToArray(); }
    private static byte[] Entry(byte[] bytes)
    { using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read); using var source = zip.GetEntry("word/header1.xml")!.Open(); using var output = new MemoryStream(); source.CopyTo(output); return output.ToArray(); }
    private static XDocument Xml(byte[] bytes) => XDocument.Load(new MemoryStream(Entry(bytes), false));
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
