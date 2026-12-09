using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

// Original XML supplies the prior-only character link. The initial same-topology control
// proves the public writer/reader grammar before the additional prior-style requirement.
public sealed class NativeHeaderFooterPriorCharacterStyleTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string PriorStyle = "PriorCharacter";
    private const string Author = "Fixture reviewer";
    private const string Date = "2026-01-02T03:04:05Z";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PriorOnlyRunStyleKeepsItsNativeShapeAndSeparatePropertiesThroughSaveAndRejectHistory(bool footer, bool grouped)
    {
        var ordinary = Fixture(footer, grouped); AssertValid(ordinary);
        var control = Read(ordinary); AssertDefaultEditable(control);
        var ordinaryTarget = NativeTarget(control, footer, grouped);
        ordinaryTarget.Shape.TextParagraphs.Single().Runs.Single().FormatRevision!.PreviousStyleId.Should().BeNull();
        var input = Patch(ordinary, footer, previous => previous.AddFirst(
            new XElement(W + "rStyle", new XAttribute(W + "val", PriorStyle))));
        AssertValid(input); AssertWire(input, footer);

        var document = Read(input); AssertDefaultEditable(document);
        var target = NativeTarget(document, footer, grouped);
        var paragraph = target.Shape.TextParagraphs.Single(); var run = paragraph.Runs.Single();
        var current = run.Formatting; var revision = run.FormatRevision!;
        run.StyleId.Should().BeNull(); current.Bold.Should().BeTrue(); current.FontSizePt.Should().Be(14);
        revision.Should().NotBeNull(); revision.PreviousStyleId.Should().Be(PriorStyle);
        revision.PreviousFormatting.Italic.Should().BeTrue(); revision.PreviousFormatting.FontSizePt.Should().Be(11);
        revision.Author.Should().Be(Author); revision.DateXml.Should().Be(Date);
        var body = document.Blocks.Single(); var anchor = target.AnchorParagraph;
        var outerRuns = anchor.Runs.ToArray(); var innerParagraphs = target.Shape.TextParagraphs.ToArray();
        var styles = document.Styles.ToArray(); var catalog = JsonSerializer.Serialize(document.Styles);
        var saved = Save(document); AssertValid(saved); AssertWire(saved, footer);
        var fresh = Read(saved); var freshRun = NativeTarget(fresh, footer, grouped).Shape.TextParagraphs.Single().Runs.Single();
        freshRun.StyleId.Should().BeNull(); freshRun.FormatRevision.Should().Be(revision);
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
        run.Formatting.Should().BeSameAs(current); run.FormatRevision.Should().BeSameAs(revision);
        JsonSerializer.Serialize(document.Styles).Should().Be(catalog);

        var bus = new DocumentCommandBus(new Context(document)); var initial = bus.GetCommittedState();
        var changed = 0; bus.Changed += () => changed++;
        var entry = RevisionList.Enumerate(document).Should().ContainSingle().Which;
        entry.Kind.Should().Be(RevisionEntryKind.Formatting); entry.Run.Should().BeSameAs(run);
        RevisionResolutionCoordinator.Reject(bus, document, entry).Should().BeTrue();
        var accepted = bus.GetCommittedState(); AssertResolved(); AssertUnrelatedOwners();
        bus.Undo().Should().BeTrue();
        run.StyleId.Should().BeNull(); run.Formatting.Should().BeSameAs(current); run.FormatRevision.Should().BeSameAs(revision);
        bus.GetCommittedState().Identity.Should().Be(initial.Identity); AssertUnrelatedOwners();
        bus.Redo().Should().BeTrue(); AssertResolved(); AssertUnrelatedOwners();
        bus.GetCommittedState().Identity.Should().Be(accepted.Identity); changed.Should().Be(3);
        var rejectedFresh = NativeTarget(Read(Save(document)), footer, grouped).Shape.TextParagraphs.Single().Runs.Single();
        rejectedFresh.StyleId.Should().Be(PriorStyle); rejectedFresh.FormatRevision.Should().BeNull();
        rejectedFresh.Formatting.Italic.Should().BeTrue(); rejectedFresh.Formatting.FontSizePt.Should().Be(11);

        void AssertResolved()
        {
            run.StyleId.Should().Be(PriorStyle); run.Formatting.Should().BeSameAs(revision.PreviousFormatting);
            run.FormatRevision.Should().BeNull(); RevisionList.Enumerate(document).Should().BeEmpty();
        }
        void AssertUnrelatedOwners()
        {
            document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(body);
            ((Paragraph)body).PlainText.Should().Be("BODY_SENTINEL");
            target.IsCurrent.Should().BeTrue(); target.AnchorParagraph.Should().BeSameAs(anchor);
            anchor.Runs.Should().Equal(outerRuns); target.Shape.TextParagraphs.Should().Equal(innerParagraphs);
            paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
            document.Styles.Should().HaveCount(styles.Length);
            foreach (var pair in styles) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
            JsonSerializer.Serialize(document.Styles).Should().Be(catalog);
        }
    }

    [Theory]
    [InlineData("duplicate-style")]
    [InlineData("missing-style-value")]
    [InlineData("empty-style-value")]
    [InlineData("nested-change")]
    [InlineData("atomic-cache")]
    public void UnsupportedPreviousStyleGrammarRemainsPreservedOnlyWithoutLosingItsOriginalPart(string mode)
    {
        var ordinary = Fixture(footer: false, grouped: false);
        NativeTarget(Read(ordinary), footer: false, grouped: false).Shape.PlainText.Should().Be("TARGET");
        var input = Patch(ordinary, footer: false, previous =>
        {
            previous.AddFirst(new XElement(W + "rStyle", new XAttribute(W + "val", PriorStyle)));
            switch (mode)
            {
                case "duplicate-style": previous.AddFirst(new XElement(W + "rStyle", new XAttribute(W + "val", PriorStyle))); break;
                case "missing-style-value": previous.Element(W + "rStyle")!.Attribute(W + "val")!.Remove(); break;
                case "empty-style-value": previous.Element(W + "rStyle")!.SetAttributeValue(W + "val", ""); break;
                case "nested-change": previous.Add(new XElement(W + "rPrChange", new XAttribute(W + "id", "99"),
                    new XAttribute(W + "author", Author), new XAttribute(W + "date", Date), new XElement(W + "rPr"))); break;
                case "atomic-cache":
                    var run = previous.Parent!.Parent!.Parent!;
                    run.ReplaceWith(new XElement(W + "fldSimple", new XAttribute(W + "instr", " PAGE "),
                        new XAttribute(W + "fldLock", "1"), new XElement(run))); break;
                default: throw new ArgumentOutOfRangeException(nameof(mode));
            }
        });
        // Negative grammar is intentionally unsupported; do not call it schema-valid or
        // normalize it into the valid prior-style positive fixture.
        var originalHeader = Part(input, "word/header1.xml");
        var document = Read(input); document.Header.Should().NotBeNull();
        document.Header!.IsReadOnly.Should().BeTrue(); document.Header.OriginalSource.Should().NotBeNull();
        document.Header.Paragraphs.Should().BeEmpty();
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new ReplaceParagraphRunsCommand(0, paragraph =>
        { paragraph.Runs.Clear(); paragraph.Runs.Add(new Run("BODY_EDITED")); }));
        var story = document.Header; var source = story.OriginalSource!;
        source.Constraints.Should().HaveFlag(HeaderFooterSourceConstraints.WriterOwnedDependencies);
        source.MatchesParts(document.Preserved.Parts, document.Preserved.ContentTypeDefaults).Should().BeTrue();
        var parts = document.Preserved.Parts.ToArray(); var partBytes = parts.Select(part => part.Bytes.ToArray()).ToArray();
        var originalPart = parts.Single(part => part.PartName == "/word/header1.xml");
        originalPart.Bytes.Should().Equal(originalHeader);
        var body = document.Paragraphs.Single(); var bodyRuns = body.Runs.ToArray();
        var beforeBody = JsonSerializer.Serialize(body); var styles = document.Styles.ToArray();
        var beforeCatalog = JsonSerializer.Serialize(document.Styles); var beforeProperties = JsonSerializer.Serialize(document.Properties);
        var before = bus.GetCommittedState(); var changed = 0; bus.Changed += () => changed++;
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        using var destination = new MemoryStream(); destination.Write(new byte[] { 1, 3, 5, 7, 9 }); destination.Position = 2;
        var beforeDestination = destination.ToArray(); var beforePosition = destination.Position;
        Action save = () => DocxFileAdapter.Docx().Save(document, destination);

        save.Should().Throw<NotSupportedException>().WithMessage("*unsupported reference or package-policy transformation*");

        destination.ToArray().Should().Equal(beforeDestination); destination.Position.Should().Be(beforePosition);
        document.Header.Should().BeSameAs(story); story.OriginalSource.Should().BeSameAs(source); story.Paragraphs.Should().BeEmpty();
        source.MatchesParts(document.Preserved.Parts, document.Preserved.ContentTypeDefaults).Should().BeTrue();
        document.Preserved.Parts.Should().Equal(parts);
        for (var index = 0; index < parts.Length; index++) parts[index].Bytes.Should().Equal(partBytes[index]);
        body.Runs.Should().Equal(bodyRuns); body.PlainText.Should().Be("BODY_EDITED"); JsonSerializer.Serialize(body).Should().Be(beforeBody);
        document.Styles.Should().HaveCount(styles.Length);
        foreach (var pair in styles) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
        JsonSerializer.Serialize(document.Styles).Should().Be(beforeCatalog); JsonSerializer.Serialize(document.Properties).Should().Be(beforeProperties);
        bus.GetCommittedState().Identity.Should().Be(before.Identity); changed.Should().Be(0);
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        Part(input, "word/header1.xml").Should().Equal(originalHeader);
    }

    private static byte[] Fixture(bool footer, bool grouped)
    {
        var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY_SENTINEL"));
        document.Styles[PriorStyle] = new DocumentStyle { Id = PriorStyle, Name = "Prior character", Type = StyleType.Character,
            Run = RunFormatting.Default with { Underline = true } };
        var paragraph = new Paragraph { Runs = { new Run("TARGET", RunFormatting.Default with { Bold = true, FontSizePt = 14 })
        { FormatRevision = new(RunFormatting.Default with { Italic = true, FontSizePt = 11 }, Author, Date) } } };
        var shape = new Shape(ShapeKind.TextBox, 240, 100); shape.TextParagraphs.Add(paragraph);
        var anchor = new Paragraph("ANCHOR");
        if (grouped)
        {
            var group = new DrawingGroup { WidthPt = 280, HeightPt = 140 };
            group.Children.Add(shape); group.ChildOffsets.Add((7, 9)); anchor.Runs.Add(Run.FromDrawingGroup(group));
        }
        else anchor.Runs.Add(Run.FromShape(shape));
        var story = new HeaderFooter { Paragraphs = { anchor } };
        if (footer) document.Footer = story; else document.Header = story;
        return Save(document);
    }
    private static ShapeTextSourceTarget NativeTarget(TextDocument document, bool footer, bool grouped)
    {
        var story = footer ? document.Footer : document.Header;
        story.Should().NotBeNull(); story!.IsReadOnly.Should().BeFalse("the complete prior properties are representable; source refusal: {0}", story.OriginalSource?.UnsupportedReason);
        story.OriginalSource.Should().BeNull(); var anchor = story.Paragraphs.Should().ContainSingle().Which;
        anchor.Runs.Should().HaveCount(2); var drawing = anchor.Runs[1]; drawing.PreservedDrawing.Should().BeNull();
        if (grouped) drawing.DrawingGroup.Should().NotBeNull(); else drawing.Shape.Should().NotBeNull();
        var target = ShapeTextSourceTarget.ForHeaderFooter(document, 0, true,
            footer ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header, 0, anchor, 1, grouped ? [0] : []);
        target.IsCurrent.Should().BeTrue(); target.Shape.Kind.Should().Be(ShapeKind.TextBox); return target;
    }
    private static void AssertDefaultEditable(TextDocument document)
    { document.Protection.Mode.Should().Be(ProtectionMode.None); document.MarkedAsFinal.Should().BeFalse(); }
    private static byte[] Patch(byte[] bytes, bool footer, Action<XElement> change)
    {
        using var buffer = new MemoryStream(); buffer.Write(bytes); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            var name = footer ? "word/footer1.xml" : "word/header1.xml"; var xml = Xml(zip, name);
            change(xml.Descendants(W + "txbxContent").Single().Descendants(W + "rPrChange").Single().Element(W + "rPr")!);
            zip.GetEntry(name)!.Delete(); using var target = zip.CreateEntry(name).Open(); xml.Save(target);
        }
        return buffer.ToArray();
    }
    private static void AssertWire(byte[] bytes, bool footer)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
        var properties = Xml(zip, footer ? "word/footer1.xml" : "word/header1.xml").Descendants(W + "txbxContent").Single()
            .Descendants(W + "r").Single().Element(W + "rPr")!;
        properties.Element(W + "rStyle").Should().BeNull(); var change = properties.Element(W + "rPrChange")!;
        change.Should().BeSameAs(properties.Elements().Last());
        var previous = change.Elements(W + "rPr").Should().ContainSingle().Which;
        previous.Elements().First().Name.Should().Be(W + "rStyle");
        ((string?)previous.Element(W + "rStyle")!.Attribute(W + "val")).Should().Be(PriorStyle);
        previous.Element(W + "i").Should().NotBeNull();
        ((string?)previous.Element(W + "sz")!.Attribute(W + "val")).Should().Be("22");
        ((string?)change.Attribute(W + "author")).Should().Be(Author); ((string?)change.Attribute(W + "date")).Should().Be(Date);
    }
    private static void AssertValid(byte[] bytes)
    {
        using var package = WordprocessingDocument.Open(new MemoryStream(bytes, false), false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error => error.Description).Should().BeEmpty();
        package.PackageProperties.Creator.Should().BeNullOrEmpty(); package.PackageProperties.LastModifiedBy.Should().BeNullOrEmpty();
    }
    private static byte[] Save(TextDocument document)
    { using var bytes = new MemoryStream(); DocxFileAdapter.Docx().Save(document, bytes); return bytes.ToArray(); }
    private static TextDocument Read(byte[] bytes)
    { using var input = new MemoryStream(bytes, false); return DocxFileAdapter.Docx().Load(input); }
    private static XDocument Xml(ZipArchive zip, string name)
    { using var source = zip.GetEntry(name)!.Open(); return XDocument.Load(source); }
    private static byte[] Part(byte[] bytes, string name)
    { using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read); using var source = zip.GetEntry(name)!.Open();
        using var copy = new MemoryStream(); source.CopyTo(copy); return copy.ToArray(); }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
