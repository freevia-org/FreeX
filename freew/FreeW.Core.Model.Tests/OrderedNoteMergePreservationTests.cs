using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.Model.Tests;

public sealed class OrderedNoteMergePreservationTests
{
    private const int NoteId = 47;
    private const string ImagePart = "/word/media/note-image.png";
    private const string ImageRelationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DocumentMergePreservesOrderedNoteGraphsAndTransfersNestedResourcesWithCollisions(bool footnote)
    {
        var source = Create(footnote); var before = Snapshot(source);
        var target = new TextDocument();
        if (footnote) target.Footnotes[NoteId] = new Footnote(NoteId, "existing note");
        else target.Endnotes[NoteId] = new Endnote(NoteId, "existing note");
        target.Styles["NoteTable"] = new DocumentStyle { Id = "NoteTable", Name = "Existing table style", Type = StyleType.Table };
        target.Styles["NoteBody"] = new DocumentStyle { Id = "NoteBody", Name = "Existing style" };
        target.Preserved.OriginalNumbering = Numbering("target");
        target.Preserved.Parts.Add(new PreservedPart(ImagePart, [9], RelationshipType: ImageRelationship));
        target.Comments[9] = new Comment(9) { Content = { new Paragraph("existing comment") } };

        var inserted = DocumentMerge.Merge(target, 0, source.Document).Single().Should().BeOfType<Paragraph>().Which;
        var id = footnote ? inserted.Runs.Single().FootnoteId!.Value : inserted.Runs.Single().EndnoteId!.Value;
        id.Should().NotBe(NoteId); LegacyContent(target, footnote, NoteId).Single().PlainText.Should().Be("existing note");
        var copied = AssertOrderedGraph(source, target, footnote, id, merged: false);
        copied.StyleId.Should().Be("NoteBody_FreeW1");
        var copiedTable = (Table)Roots(target, footnote, id)[1];
        copiedTable.TableStyleId.Should().Be("NoteTable_FreeW1");
        copiedTable.Rows[0].Cells[0].NestedTables[0].TableStyleId.Should().Be("NoteTable_FreeW1");
        target.Styles["NoteTable_FreeW1"].Name.Should().Be("Note table");
        copied.PreservedNumbering.Should().Be(new PreservedNumbering(13, 0));
        copied.Runs.Single(run => run.CommentId is not null).CommentId.Should().NotBe(9);
        target.Comments[copied.Runs.Single(run => run.CommentId is not null).CommentId!.Value].Content.Single().PlainText.Should().Be("note comment");
        var drawing = copied.Runs.Single(run => run.PreservedDrawing is not null).PreservedDrawing!;
        drawing.References.Single().PreservedPartName.Should().Be("/word/media/note-image-freew-import1.png");
        var part = target.Preserved.Parts.Single(item => item.PartName == drawing.References.Single().PreservedPartName);
        part.Bytes.Should().Equal(1, 2, 3); part.Bytes.Should().NotBeSameAs(source.Document.Preserved.Parts.Single().Bytes);
        target.Preserved.ContentTypeDefaults.Should().Contain("png", "image/png");
        part.Bytes[0] = 90; copied.Runs.Single(run => run.Image is not null).Image!.AltText = "changed copy";
        copied.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Text = "changed copy";
        ((TabStop[])target.Styles[copied.StyleId!].Paragraph.TabStops)[0] = new TabStop(99);
        target.Styles[copied.StyleId!].Paragraph = ParagraphFormatting.Default with { SpaceBeforePt = 99 };
        Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MailMergeResolvesOrderedNoteFieldsWithoutFlatteningOrSharingPayloadsAndStyles(bool footnote)
    {
        var source = Create(footnote); var before = Snapshot(source);
        var merged = MailMerge.MergeRecordWithRules(source.Document,
            new Dictionary<string, string> { ["Recipient"] = "Resolved" }, new MergeState(), recordIndex: 1);
        var copied = AssertOrderedGraph(source, merged, footnote, NoteId, merged: true);
        var sourceStyle = source.Document.Styles["NoteBody"]; var copiedStyle = merged.Styles["NoteBody"];
        copiedStyle.Should().NotBeSameAs(sourceStyle);
        copiedStyle.Paragraph.Should().BeEquivalentTo(sourceStyle.Paragraph);
        copiedStyle.Paragraph.TabStops.Should().NotBeSameAs(sourceStyle.Paragraph.TabStops);
        copiedStyle.Run = copiedStyle.Run with { FontSizePt = 42 };
        copiedStyle.Paragraph = copiedStyle.Paragraph with { SpaceBeforePt = 81 };
        ((TabStop[])copiedStyle.Paragraph.TabStops)[0] = new TabStop(99);
        var sourceTabs = sourceStyle.Paragraph.TabStops; sourceTabs[0].Should().Be(new TabStop(12));
        var copiedImage = copied.Runs.Single(run => run.Image is not null).Image!;
        copiedImage.WidthPt = 92; copiedImage.AltText = "changed copy";
        var copiedPart = merged.Preserved.Parts.Single(item => item.PartName == ImagePart);
        copiedPart.Bytes.Should().NotBeSameAs(source.Document.Preserved.Parts.Single().Bytes); copiedPart.Bytes[0] = 93;
        merged.Preserved.OriginalNumbering!.SetAttributeValue("probe", "changed");
        Snapshot(source).Should().Be(before);
        var second = MailMerge.MergeRecord(source.Document, new Dictionary<string, string> { ["Recipient"] = "Second" });
        var secondNested = Nested(Roots(second, footnote, NoteId));
        secondNested.PlainText.Should().Contain("Second"); secondNested.Runs.Single(run => run.Image is not null).Image!.Bytes.Should().Equal(4, 5, 6);
        second.Styles["NoteBody"].Paragraph.SpaceBeforePt.Should().Be(3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StatefulMailMergeFieldsInsideNestedCellsFollowAuthoredParagraphTableParagraphOrder(bool footnote)
    {
        var document = new TextDocument(); var before = new Paragraph(); before.Runs.Add(Run.ComplexFieldRun(" SET NoteValue \"outer\" ", string.Empty));
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        var first = new Paragraph(); first.Runs.Add(Run.ComplexFieldRun(" REF NoteValue ", "stale-first"));
        var last = new Paragraph(); last.Runs.Add(Run.ComplexFieldRun(" REF NoteValue ", "stale-last"));
        cell.Paragraphs.AddRange([first, last]);
        var nested = Table.Create(1, 1); nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.ComplexFieldRun(" SET NoteValue \"nested\" ", string.Empty));
        cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1);
        var after = new Paragraph(); after.Runs.Add(Run.ComplexFieldRun(" REF NoteValue ", "stale-after"));
        SetOrdered(document, footnote, [before, table, after]);
        document.Blocks.Add(new Paragraph { Runs = { footnote ? Run.FootnoteReference(NoteId) : Run.EndnoteReference(NoteId) } });
        var merged = MailMerge.MergeRecordWithRules(document, new Dictionary<string, string>(), new MergeState(), recordIndex: 1);
        var roots = Roots(merged, footnote, NoteId); var copiedCell = ((Table)roots[1]).Rows[0].Cells[0];
        copiedCell.Paragraphs[0].PlainText.Should().Be("outer"); copiedCell.Paragraphs[1].PlainText.Should().Be("nested");
        ((Paragraph)roots[2]).PlainText.Should().Be("nested"); copiedCell.NestedTableParagraphOffsets.Should().Equal(1);
        first.PlainText.Should().Be("stale-first"); last.PlainText.Should().Be("stale-last"); after.PlainText.Should().Be("stale-after");
        EnsureValid(merged, footnote, NoteId);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void LegacyParagraphOnlyNotesKeepTheirExistingMergeBehavior(bool footnote, bool mailMerge)
    {
        var source = new TextDocument();
        source.Styles["Legacy"] = new DocumentStyle { Id = "Legacy", Name = "Legacy" };
        var paragraph = new Paragraph("legacy «Recipient»") { StyleId = "Legacy" };
        if (footnote) source.Footnotes[NoteId] = new Footnote(NoteId) { HasAutomaticReferenceMark = false, Content = { paragraph } };
        else source.Endnotes[NoteId] = new Endnote(NoteId) { HasAutomaticReferenceMark = false, Content = { paragraph } };
        source.Blocks.Add(new Paragraph { Runs = { footnote ? Run.FootnoteReference(NoteId) : Run.EndnoteReference(NoteId) } });
        var target = mailMerge ? MailMerge.MergeRecord(source, new Dictionary<string, string> { ["Recipient"] = "Resolved" }) : new TextDocument();
        if (!mailMerge) DocumentMerge.Merge(target, 0, source);
        var content = LegacyContent(target, footnote, NoteId); content.Should().ContainSingle();
        content[0].PlainText.Should().Be(mailMerge ? "legacy Resolved" : "legacy «Recipient»"); content[0].StyleId.Should().Be("Legacy");
        content[0].Should().NotBeSameAs(paragraph); HasOrdered(target, footnote, NoteId).Should().BeFalse();
        Automatic(target, footnote, NoteId).Should().BeFalse(); content[0].Runs[0].Text = "changed copy";
        paragraph.PlainText.Should().Be("legacy «Recipient»");
    }

    private sealed record Fixture(TextDocument Document, bool Footnote, Block[] Blocks, Paragraph Nested);
    private static Fixture Create(bool footnote)
    {
        var document = new TextDocument(); var format = RunFormatting.Default with { Bold = true, FontSizePt = 13 };
        document.Styles["NoteBody"] = new DocumentStyle { Id = "NoteBody", Name = "Note body", Run = format,
            Paragraph = ParagraphFormatting.Default with { SpaceBeforePt = 3, TabStops = new List<TabStop> { new(12) } } };
        document.Styles["NoteTable"] = new DocumentStyle { Id = "NoteTable", Name = "Note table", Type = StyleType.Table };
        document.Preserved.OriginalNumbering = Numbering("source");
        var before = new Paragraph { StyleId = "NoteBody", MarkFormatting = format };
        before.Runs.Add(new Run(string.Empty, format) { NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
        before.Runs.Add(new Run("before «Recipient»", format));
        var after = new Paragraph("after «Recipient»") { StyleId = "NoteBody", MarkFormatting = format };
        var table = Table.Create(1, 2); table.TableStyleId = "NoteTable"; table.ColumnWidthsPt.AddRange([140, 160]);
        var rootControl = new BlockContentControl(BlockContentControlKind.Group, Tag: "note-envelope");
        before.BlockContentControl = table.BlockContentControl = after.BlockContentControl = rootControl;
        table.Rows[0].RowContentControl = new(new ContentControl(ContentControlKind.RichText, Tag: "row"));
        var cellsControl = new TableContentControl(new ContentControl(ContentControlKind.RichText, Tag: "cells"));
        foreach (var target in table.Rows[0].Cells) target.CellContentControl = cellsControl;
        var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        cell.Paragraphs.AddRange([new Paragraph("cell-before «Recipient»"), new Paragraph("cell-after «Recipient»")]);
        var nested = Table.Create(1, 1); nested.TableStyleId = "NoteTable";
        var payload = nested.Rows[0].Cells[0].Paragraphs[0];
        payload.StyleId = "NoteBody"; payload.MarkFormatting = format; payload.PreservedNumbering = new(12, 0);
        payload.Runs.Add(Run.ComplexFieldRun(" MERGEFIELD Recipient ", "cached-recipient", formatting: format));
        payload.Runs.Add(new Run("cached-page", format) { FieldKind = RunFieldKind.PageNumber });
        payload.Runs.Add(new Run("rich", format) { HyperlinkUrl = "https://example.invalid/note", HyperlinkTooltip = "note link", CommentId = 9 });
        payload.Runs.Add(Run.FromImage(new InlineImage([4, 5, 6], 12, 9) { AltText = "note image" }));
        payload.Runs.Add(Run.FromPreservedDrawing(new PreservedDrawing("<w:drawing />",
            [new PreservedDrawingReference("rId7", ImagePart, ImageRelationship)])));
        payload.BookmarkNames.Add("NoteBookmark"); cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1);
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run("other cell", format));
        var blocks = new Block[] { before, table, after }; SetOrdered(document, footnote, blocks);
        document.Comments[9] = new Comment(9) { Content = { new Paragraph("note comment") } };
        document.Preserved.Parts.Add(new PreservedPart(ImagePart, [1, 2, 3], RelationshipType: ImageRelationship));
        document.Preserved.ContentTypeDefaults["png"] = "image/png";
        document.Blocks.Add(new Paragraph { Runs = { footnote ? Run.FootnoteReference(NoteId) : Run.EndnoteReference(NoteId) } });
        return new(document, footnote, blocks, payload);
    }

    private static Paragraph AssertOrderedGraph(Fixture source, TextDocument target, bool footnote, int id, bool merged)
    {
        var roots = Roots(target, footnote, id); roots.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
        roots.Zip(source.Blocks).Should().OnlyContain(pair => !ReferenceEquals(pair.First, pair.Second));
        var table = (Table)roots[1]; var sourceTable = (Table)source.Blocks[1]; var cell = table.Rows[0].Cells[0];
        table.Rows[0].Should().NotBeSameAs(sourceTable.Rows[0]); cell.Should().NotBeSameAs(sourceTable.Rows[0].Cells[0]);
        table.ColumnWidthsPt.Should().Equal(140, 160); cell.NestedTableParagraphOffsets.Should().Equal(1);
        table.Rows[0].RowContentControl!.Properties.Tag.Should().Be("row");
        table.Rows[0].RowContentControl.Should().NotBeSameAs(sourceTable.Rows[0].RowContentControl);
        table.Rows[0].Cells[0].CellContentControl.Should().BeSameAs(table.Rows[0].Cells[1].CellContentControl);
        table.Rows[0].Cells[0].CellContentControl.Should().NotBeSameAs(sourceTable.Rows[0].Cells[0].CellContentControl);
        roots[0].BlockContentControl.Should().BeSameAs(table.BlockContentControl); roots[2].BlockContentControl.Should().BeSameAs(table.BlockContentControl);
        table.BlockContentControl.Should().NotBeSameAs(sourceTable.BlockContentControl); table.BlockContentControl!.Tag.Should().Be("note-envelope");
        var payload = Nested(roots); payload.Should().NotBeSameAs(source.Nested);
        payload.MarkFormatting.Should().Be(source.Nested.MarkFormatting); payload.BookmarkNames.Should().Equal("NoteBookmark");
        payload.Runs[0].Formatting.Should().Be(source.Nested.Runs[0].Formatting);
        payload.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Text.Should().Be("cached-page");
        payload.Runs.Single(run => run.HyperlinkUrl is not null).HyperlinkUrl.Should().Be("https://example.invalid/note");
        payload.Runs.Single(run => run.HyperlinkUrl is not null).HyperlinkTooltip.Should().Be("note link");
        var image = payload.Runs.Single(run => run.Image is not null).Image!;
        image.Should().NotBeSameAs(source.Nested.Runs.Single(run => run.Image is not null).Image); image.Bytes.Should().Equal(4, 5, 6); image.AltText.Should().Be("note image");
        var recipient = payload.Runs[0]; recipient.Text.Should().Be(merged ? "Resolved" : "cached-recipient");
        if (merged) recipient.ComplexField.Should().BeNull(); else recipient.ComplexField!.Keyword.Should().Be("MERGEFIELD");
        ((Paragraph)roots[0]).Runs[0].Text.Should().BeEmpty(); ((Paragraph)roots[0]).Runs[0].NoteReferenceMark.Should().Be(footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote);
        ((Paragraph)roots[0]).PlainText.Should().Be(merged ? "before Resolved" : "before «Recipient»");
        ((Paragraph)roots[2]).PlainText.Should().Be(merged ? "after Resolved" : "after «Recipient»");
        LegacyContent(target, footnote, id).Should().Equal((Paragraph)roots[0], cell.Paragraphs[0], payload, cell.Paragraphs[1], table.Rows[0].Cells[1].Paragraphs[0], (Paragraph)roots[2]);
        EnsureValid(target, footnote, id); Automatic(target, footnote, id).Should().BeFalse();
        return payload;
    }
    private static void SetOrdered(TextDocument document, bool footnote, IReadOnlyList<Block> blocks)
    {
        if (footnote) document.Footnotes[NoteId] = Footnote.FromOrderedBlocks(NoteId, blocks);
        else document.Endnotes[NoteId] = Endnote.FromOrderedBlocks(NoteId, blocks);
        if (footnote) document.Footnotes[NoteId].HasAutomaticReferenceMark = false; else document.Endnotes[NoteId].HasAutomaticReferenceMark = false;
    }
    private static IReadOnlyList<Block> Roots(TextDocument document, bool footnote, int id) =>
        (footnote ? document.Footnotes[id].OrderedBlocks : document.Endnotes[id].OrderedBlocks)!;
    private static IReadOnlyList<Paragraph> LegacyContent(TextDocument document, bool footnote, int id) =>
        footnote ? document.Footnotes[id].Content : document.Endnotes[id].Content;
    private static bool HasOrdered(TextDocument document, bool footnote, int id) => footnote ? document.Footnotes[id].HasOrderedBlocks : document.Endnotes[id].HasOrderedBlocks;
    private static bool Automatic(TextDocument document, bool footnote, int id) => footnote ? document.Footnotes[id].HasAutomaticReferenceMark : document.Endnotes[id].HasAutomaticReferenceMark;
    private static void EnsureValid(TextDocument document, bool footnote, int id)
    { if (footnote) document.Footnotes[id].EnsureValidStructure(); else document.Endnotes[id].EnsureValidStructure(); }
    private static Paragraph Nested(IReadOnlyList<Block> roots) => ((Table)roots[1]).Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].Paragraphs[0];
    private static string Snapshot(Fixture fixture) => JsonSerializer.Serialize(new
    { Roots = fixture.Blocks.Cast<object>().ToArray(), Body = fixture.Document.Blocks.Cast<object>().ToArray(), fixture.Document.Styles,
        fixture.Document.Comments, Parts = fixture.Document.Preserved.Parts.ToArray(), Numbering = fixture.Document.Preserved.OriginalNumbering!.ToString() });
    private static XElement Numbering(string tag) => new(W + "numbering",
        new XElement(W + "abstractNum", new XAttribute(W + "abstractNumId", 12), new XElement(W + "name", new XAttribute(W + "val", tag)),
            new XElement(W + "lvl", new XAttribute(W + "ilvl", 0), new XElement(W + "start", new XAttribute(W + "val", 1)),
                new XElement(W + "numFmt", new XAttribute(W + "val", "decimal")), new XElement(W + "lvlText", new XAttribute(W + "val", "%1.")))),
        new XElement(W + "num", new XAttribute(W + "numId", 12), new XElement(W + "abstractNumId", new XAttribute(W + "val", 12))));
}
