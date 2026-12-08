using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

/// <summary>Public default DOCX import, canonical HF textbox commands, and fresh default reopen.
/// Relationship-backed preserved groups and mixed-root topology are separate admission contrasts.
/// These tests do not substitute the explicit StrictOrdered import profile.</summary>
public sealed class HeaderFooterShapeTextCommandRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAACklEQVR4nGMAAQAABQABDQottAAAAABJRU5ErkJggg==");

    [Theory]
    [InlineData("direct-header")]
    [InlineData("direct-footer")]
    [InlineData("group-header")]
    [InlineData("nested-group-footer")]
    [InlineData("table-direct-header")]
    [InlineData("table-group-footer")]
    public void DefaultOpenedTextBoxSupportsCanonicalEditSplitUndoRedoAndPublicSave(string surface)
    {
        var footer = surface.EndsWith("footer", StringComparison.Ordinal);
        var table = surface.StartsWith("table-", StringComparison.Ordinal);
        var grouped = surface.Contains("group", StringComparison.Ordinal);
        var nested = surface.StartsWith("nested-", StringComparison.Ordinal);
        var input = Write(Create(footer, grouped, nested, table));
        AssertSourcePackage(input, footer, mixed: false, table);
        var document = ReadDefault(input);
        var story = Story(document, footer);
        var anchor = AssertAnchor(story, table, mixed: false);
        var sourceRuns = anchor.Runs.ToArray();
        var body = document.Blocks.Single().Should().BeOfType<Paragraph>().Subject;
        var bodyRuns = body.Runs.ToArray(); var properties = document.Properties.ToCoreProperties();
        int[] path = nested ? new[] { 0, 0 } : grouped ? new[] { 0 } : [];
        var target = ShapeTextSourceTarget.ForHeaderFooter(document, 0, true,
            footer ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header,
            table ? 1 : 0, anchor, 1, path);
        target.IsCurrent.Should().BeTrue(); target.Document.Should().BeSameAs(document);
        target.AnchorParagraph.Should().BeSameAs(anchor); target.AnchorRun.Should().BeSameAs(sourceRuns[1]);
        target.ChildPath.Should().Equal(path);
        var shape = target.Shape; AssertDrawing(anchor, grouped, nested, ["first", "cat"]);
        var originalParagraphs = shape.TextParagraphs.ToArray();
        var text = originalParagraphs[1]; var originalTextRuns = text.Runs.ToArray();
        target.CanEditParagraph(1, text, 1, 1).Should().BeTrue();
        var bus = new DocumentCommandBus(new Context(document));
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
        var plan = StoryParagraphRunEditPlanner.PlanReplace(text, 1, 1,
            [new Run("X", text.Runs[0].Formatting)]);
        plan.Should().NotBeNull();
        bus.Execute(new EditShapeTextParagraphCommand(target, 1, text, plan!));
        text.PlainText.Should().Be("cXat"); shape.TextParagraphs.Should().Equal(originalParagraphs);
        if (!grouped) target.AnchorRun.Text.Should().Be("first\ncXat");
        else target.AnchorRun.Text.Should().BeEmpty();
        var editedRuns = text.Runs.ToArray();
        var firstHalf = DocumentModelCloner.CloneParagraph(text, RevisionClonePolicy.Preserve);
        var secondHalf = DocumentModelCloner.CloneParagraph(text, RevisionClonePolicy.Preserve);
        firstHalf.Runs.Clear(); firstHalf.Runs.Add(new Run("cX", text.Runs[0].Formatting));
        secondHalf.Runs.Clear(); secondHalf.Runs.Add(new Run("at", text.Runs[0].Formatting));
        bus.Execute(new ReplaceSourceBoundShapeTextParagraphsCommand(target,
            [originalParagraphs[0], firstHalf, secondHalf]));
        var acceptedSplit = shape.TextParagraphs.ToArray();
        AssertDrawing(anchor, grouped, nested, ["first", "cX", "at"]);
        acceptedSplit[1].Should().NotBeSameAs(firstHalf, "the command owns its accepted snapshot");
        if (!grouped) target.AnchorRun.Text.Should().Be("first\ncX\nat");

        bus.Undo().Should().BeTrue(); shape.TextParagraphs.Should().Equal(originalParagraphs);
        text.Runs.Should().Equal(editedRuns); text.PlainText.Should().Be("cXat");
        bus.Undo().Should().BeTrue(); shape.TextParagraphs.Should().Equal(originalParagraphs);
        text.Runs.Should().Equal(originalTextRuns); text.PlainText.Should().Be("cat");
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        bus.Redo().Should().BeTrue(); text.PlainText.Should().Be("cXat");
        bus.Redo().Should().BeTrue(); shape.TextParagraphs.Should().Equal(acceptedSplit);
        AssertDrawing(anchor, grouped, nested, ["first", "cX", "at"]);
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse(); target.IsCurrent.Should().BeTrue();
        anchor.Runs.Should().Equal(sourceRuns); body.Runs.Should().Equal(bodyRuns);
        body.PlainText.Should().Be("BODY_UNCHANGED"); document.Properties.ToCoreProperties().Should().Be(properties);
        AssertAnchor(story, table, mixed: false).Should().BeSameAs(anchor);

        var saved = SaveDefault(document); AssertSourcePackage(saved, footer, mixed: false, table);
        anchor.Runs.Should().Equal(sourceRuns); shape.TextParagraphs.Should().Equal(acceptedSplit);
        body.Runs.Should().Equal(bodyRuns); document.Properties.ToCoreProperties().Should().Be(properties);
        var reopened = ReadDefault(saved);
        var reopenedAnchor = AssertAnchor(Story(reopened, footer), table, mixed: false);
        AssertDrawing(reopenedAnchor, grouped, nested, ["first", "cX", "at"]);
        reopened.Blocks.Single().Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_UNCHANGED");
        var freshTarget = ShapeTextSourceTarget.ForHeaderFooter(reopened, 0, true,
            footer ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header,
            table ? 1 : 0, reopenedAnchor, 1, path);
        freshTarget.IsCurrent.Should().BeTrue();
        freshTarget.CanEditParagraph(2, freshTarget.Shape.TextParagraphs[2], 0, 2).Should().BeTrue();
    }

    [Fact]
    public void RelationshipBackedGroupKeepsItsDependencyBytesWithoutAcquiringTextCommandAuthority()
    {
        var input = Write(Create(footer: false, grouped: true, nested: false, table: false, image: true));
        AssertSourcePackage(input, footer: false, mixed: false, table: false);
        var document = ReadDefault(input); var story = Story(document, footer: false);
        var anchor = AssertAnchor(story, table: false, mixed: false); var run = anchor.Runs[1];
        run.Shape.Should().BeNull(); run.DrawingGroup.Should().BeNull();
        run.PreservedDrawing.Should().NotBeNull(); var preserved = run.PreservedDrawing!;
        preserved.References.Should().ContainSingle();
        var reference = preserved.References[0];
        reference.RelationshipType.Should().EndWith("/image");
        var resource = document.Preserved.Parts.Single(part => part.PartName == reference.PreservedPartName);
        resource.Bytes.Should().Equal(Png);
        Entry(input, reference.PreservedPartName.TrimStart('/')).Should().Equal(Png);
        Action capture = () => ShapeTextSourceTarget.ForHeaderFooter(document, 0, true,
            StoryHeaderFooterSlot.Header, 0, anchor, 1, [0]);
        capture.Should().Throw<InvalidOperationException>();
        var runs = anchor.Runs.ToArray(); var parts = document.Preserved.Parts.ToArray();
        var saved = SaveDefault(document);
        anchor.Runs.Should().Equal(runs); run.PreservedDrawing.Should().BeSameAs(preserved);
        document.Preserved.Parts.Should().Equal(parts);
        foreach (var part in parts) Entry(saved, part.PartName.TrimStart('/')).Should().Equal(part.Bytes);
        AssertStoryImageReference(saved, "word/header1.xml", Png);
        EntryXml(saved, "word/_rels/document.xml.rels").Root!.Elements(Rel + "Relationship")
            .Should().NotContain(element => ((string?)element.Attribute("Type"))!.EndsWith("/image", StringComparison.Ordinal));
        var reopened = ReadDefault(saved); var again = AssertAnchor(Story(reopened, false), false, false).Runs[1];
        again.Shape.Should().BeNull(); again.DrawingGroup.Should().BeNull();
        again.PreservedDrawing.Should().NotBeNull();
        again.PreservedDrawing!.References.Should().ContainSingle();
        reopened.Preserved.Parts.Single(part => part.PartName == again.PreservedDrawing.References[0].PreservedPartName)
            .Bytes.Should().Equal(Png);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DefaultMixedLeadTableTextBoxTailKeepsItsPhysicalOrderedTopology(bool footer)
    {
        var input = Write(Create(footer, grouped: false, nested: false, table: true, mixed: true));
        AssertSourcePackage(input, footer, mixed: true, table: true);
        var document = ReadDefault(input); var story = Story(document, footer);
        // Admission/topology precede command use. A flat fallback cannot satisfy the physical cell owner.
        story.HasOrderedBlocks.Should().BeTrue("default Open must retain the authored p/tbl/p textbox host");
        story.OrderedBlocks!.Select(block => block.GetType()).Should()
            .Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
        var anchor = AssertAnchor(story, table: true, mixed: true);
        var target = ShapeTextSourceTarget.ForHeaderFooter(document, 0, true,
            footer ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header, 2, anchor, 1);
        target.IsCurrent.Should().BeTrue(); AssertDrawing(anchor, false, false, ["first", "cat"]);
        var saved = SaveDefault(document); AssertSourcePackage(saved, footer, mixed: true, table: true);
        var fresh = Story(ReadDefault(saved), footer);
        fresh.HasOrderedBlocks.Should().BeTrue(); AssertAnchor(fresh, true, true);
        AssertDrawing(fresh.Paragraphs[2], false, false, ["first", "cat"]);
    }

    private static TextDocument Create(bool footer, bool grouped, bool nested, bool table, bool mixed = false, bool image = false)
    {
        var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY_UNCHANGED"));
        document.Styles["ShapeText"] = new DocumentStyle { Id = "ShapeText", Name = "Shape text", Type = StyleType.Paragraph };
        var shape = new Shape(ShapeKind.TextBox, 120, 60) { FillColorHex = "#70AD47" };
        shape.TextParagraphs.Add(Text("first")); shape.TextParagraphs.Add(Text("cat"));
        Run drawing;
        if (!grouped) drawing = Run.FromShape(shape);
        else
        {
            var group = Group(shape, image);
            if (nested)
            {
                var outer = new DrawingGroup { WidthPt = 240, HeightPt = 100 };
                outer.Children.Add(group); outer.ChildOffsets.Add((6, 8));
                outer.Children.Add(new Shape(ShapeKind.Rectangle, 16, 12)); outer.ChildOffsets.Add((210, 0));
                group = outer;
            }
            drawing = Run.FromDrawingGroup(group);
        }
        var anchor = new Paragraph("ANCHOR_LITERAL"); anchor.Runs.Add(drawing);
        HeaderFooter story;
        if (!table) story = new HeaderFooter { Paragraphs = { anchor } };
        else
        {
            var layout = Table.Create(1, 2); layout.PreferredWidthPt = 360;
            layout.ColumnWidthsPt.AddRange([180, 180]);
            layout.Rows[0].Cells[0].Paragraphs.Clear(); layout.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("CELL_UNCHANGED"));
            layout.Rows[0].Cells[1].Paragraphs.Clear(); layout.Rows[0].Cells[1].Paragraphs.Add(anchor);
            story = mixed ? HeaderFooter.FromOrderedBlocks([new Paragraph("LEAD"), layout, new Paragraph("TAIL")])
                : new HeaderFooter { Table = layout, Paragraphs = { layout.Rows[0].Cells[0].Paragraphs[0], anchor } };
        }
        story.EnsureValidStructure();
        if (footer) document.Footer = story; else document.Header = story;
        return document;
    }
    private static Paragraph Text(string value)
    {
        var paragraph = new Paragraph { StyleId = "ShapeText" };
        paragraph.Runs.Add(new Run(value, RunFormatting.Default with { Bold = true, FontFamily = "Calibri", FontSizePt = 11 }));
        return paragraph;
    }
    private static DrawingGroup Group(Shape shape, bool image)
    {
        var group = new DrawingGroup { WidthPt = 180, HeightPt = 80 };
        group.Children.Add(shape); group.ChildOffsets.Add((0, 0));
        group.Children.Add(image ? new InlineImage(Png.ToArray(), 16, 12) : new Shape(ShapeKind.Rectangle, 16, 12));
        group.ChildOffsets.Add((150, 4)); return group;
    }
    private static Paragraph AssertAnchor(HeaderFooter story, bool table, bool mixed)
    {
        story.IsReadOnly.Should().BeFalse(); story.OriginalSource.Should().BeNull(); story.EnsureValidStructure();
        if (!table) { story.Table.Should().BeNull(); story.Paragraphs.Should().ContainSingle(); }
        else
        {
            if (!mixed) story.Table.Should().NotBeNull();
            var layout = mixed ? (Table)story.OrderedBlocks![1] : story.Table!;
            layout.Rows.Should().ContainSingle(); layout.Rows[0].Cells.Should().HaveCount(2);
            layout.ColumnWidthsPt.Should().Equal(180, 180); layout.PreferredWidthPt.Should().Be(360);
            layout.Rows[0].Cells[0].PlainText.Should().Be("CELL_UNCHANGED");
            layout.Rows[0].Cells[1].Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(story.Paragraphs[mixed ? 2 : 1]);
            if (mixed)
            {
                story.Paragraphs.Should().HaveCount(4); story.Paragraphs[0].PlainText.Should().Be("LEAD");
                story.Paragraphs[3].PlainText.Should().Be("TAIL");
            }
            else story.Paragraphs.Should().HaveCount(2);
        }
        var anchor = story.Paragraphs[table ? mixed ? 2 : 1 : 0];
        anchor.Runs.Should().HaveCount(2); anchor.Runs[0].Text.Should().Be("ANCHOR_LITERAL");
        return anchor;
    }
    private static void AssertDrawing(Paragraph anchor, bool grouped, bool nested, string[] texts)
    {
        var run = anchor.Runs[1]; run.PreservedDrawing.Should().BeNull(); Shape shape;
        if (!grouped)
        {
            run.DrawingGroup.Should().BeNull(); run.Shape.Should().NotBeNull(); shape = run.Shape!;
            run.Text.Should().Be(string.Join('\n', texts));
        }
        else
        {
            run.Shape.Should().BeNull(); run.Text.Should().BeEmpty();
            run.DrawingGroup.Should().NotBeNull(); var group = run.DrawingGroup!;
            group.Children.Should().HaveCount(2); group.Placement.Wrapping.Should().Be(ImageWrapping.Square);
            if (nested)
            {
                group.WidthPt.Should().BeApproximately(240, .01); group.HeightPt.Should().BeApproximately(100, .01);
                group.ChildOffsets[0].X.Should().BeApproximately(6, .01); group.ChildOffsets[0].Y.Should().BeApproximately(8, .01);
                group.Children[1].Should().BeOfType<Shape>().Which.Kind.Should().Be(ShapeKind.Rectangle);
                group = group.Children[0].Should().BeOfType<DrawingGroup>().Subject;
            }
            group.WidthPt.Should().BeApproximately(180, .01); group.HeightPt.Should().BeApproximately(80, .01);
            group.ChildOffsets[1].X.Should().BeApproximately(150, .01); group.ChildOffsets[1].Y.Should().BeApproximately(4, .01);
            group.Children[1].Should().BeOfType<Shape>().Which.Kind.Should().Be(ShapeKind.Rectangle);
            shape = group.Children[0].Should().BeOfType<Shape>().Subject;
        }
        shape.Kind.Should().Be(ShapeKind.TextBox); shape.WidthPt.Should().BeApproximately(120, .01);
        shape.HeightPt.Should().BeApproximately(60, .01); shape.FillColorHex.Should().Be("#70AD47");
        shape.TextParagraphs.Select(paragraph => paragraph.PlainText).Should().Equal(texts);
        foreach (var paragraph in shape.TextParagraphs)
        {
            paragraph.StyleId.Should().Be("ShapeText"); paragraph.Runs.Should().NotBeEmpty();
            paragraph.Runs.Should().OnlyContain(value => value.Formatting.Bold && value.Formatting.FontFamily == "Calibri"
                && value.Formatting.FontSizePt == 11);
        }
    }
    private static void AssertSourcePackage(byte[] bytes, bool footer, bool mixed, bool table)
    {
        var root = EntryXml(bytes, footer ? "word/footer1.xml" : "word/header1.xml").Root!;
        root.Name.Should().Be(W + (footer ? "ftr" : "hdr"));
        root.Descendants(W + "txbxContent").Should().ContainSingle();
        root.Descendants(W + "pPrChange").Should().BeEmpty();
        if (mixed) root.Elements().Select(element => element.Name).Should().Equal(W + "p", W + "tbl", W + "p");
        else if (table) root.Elements(W + "tbl").Should().ContainSingle();
        else root.Elements(W + "p").Should().ContainSingle();
        foreach (var name in new[] { "docProps/core.xml", "docProps/app.xml" })
        {
            using var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            var entry = archive.GetEntry(name);
            if (entry is null) continue; // Omitted optional properties contain no personal metadata.
            using var source = entry.Open();
            XDocument.Load(source).Descendants().Where(element => element.Name.LocalName is
                "creator" or "lastModifiedBy" or "Company" or "Manager" or "HyperlinkBase")
                .Should().OnlyContain(element => string.IsNullOrWhiteSpace(element.Value));
        }
    }
    private static void AssertStoryImageReference(byte[] bytes, string storyPart, byte[] image)
    {
        var rels = EntryXml(bytes, "word/_rels/" + Path.GetFileName(storyPart) + ".rels").Root!.Elements(Rel + "Relationship");
        var relationship = rels.Should().ContainSingle(element => ((string?)element.Attribute("Type"))!
            .EndsWith("/image", StringComparison.Ordinal)).Which;
        EntryXml(bytes, storyPart).Descendants().Attributes(R + "embed").Select(attribute => attribute.Value)
            .Should().Contain((string)relationship.Attribute("Id")!);
        var target = (string)relationship.Attribute("Target")!;
        var part = new Uri(new Uri("https://package.invalid/" + storyPart), target).AbsolutePath.TrimStart('/');
        Entry(bytes, part).Should().Equal(image);
    }
    private static HeaderFooter Story(TextDocument document, bool footer) =>
        (footer ? document.FinalSectionHeadersFooters.Footer : document.FinalSectionHeadersFooters.Header)!;
    private static TextDocument ReadDefault(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, writable: false);
        return DocumentFileAdapterCatalog.CreateDefaultAdapters().Single(adapter =>
            adapter.Extension == ".docx" && adapter.FormatName == "Word Document").Load(input);
    }
    private static byte[] Write(TextDocument document)
    { using var output = new MemoryStream(); DocxWriter.Write(document, output); return output.ToArray(); }
    private static byte[] SaveDefault(TextDocument document)
    { using var output = new MemoryStream(); new DocxFileAdapter().Save(document, output); return output.ToArray(); }
    private static XDocument EntryXml(byte[] bytes, string name) => XDocument.Load(new MemoryStream(Entry(bytes, name), writable: false));
    private static byte[] Entry(byte[] bytes, string name)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        var entry = archive.GetEntry(name); entry.Should().NotBeNull("the public package must retain " + name);
        using var source = entry!.Open(); using var copy = new MemoryStream(); source.CopyTo(copy); return copy.ToArray();
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
