using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class DocumentShapeClipboardBuilderTests
{
    [Fact]
    public void SelectedBreakCopiesPriorPPrAndDeepTabsAndPreservesWrapperAliases()
    {
        var document = TextDocument.CreateEmpty(); var tabs = new List<TabStop> { new(18) }; var priorTabs = new List<TabStop> { new(36) };
        var wrapper = new BlockContentControl(BlockContentControlKind.RichText); var xml = new BlockCustomXml("region", "urn:fixture");
        var first = new Paragraph("AB") { StyleId = "Normal", Formatting = ParagraphFormatting.Default with { TabStops = tabs },
            ParagraphFormatRevision = new(ParagraphFormatting.Default with { TabStops = priorTabs }, "prior", "date") { PreviousStyle = new("Normal") },
            MarkFormatting = RunFormatting.Default with { Bold = true }, MarkRevision = RevisionKind.Inserted, MarkRevisionAuthor = "mark", MarkRevisionDateXml = "mark-date", BlockContentControl = wrapper, BlockCustomXml = xml };
        var last = new Paragraph("CD") { BlockContentControl = wrapper, BlockCustomXml = xml, MarkFormatting = RunFormatting.Default with { Italic = true }, MarkRevision = RevisionKind.Deleted, MarkRevisionAuthor = "UNSELECTED" };
        var result = DocumentShapeClipboardBuilder.Build(document, [new(first, 0, 2, true), new(last, 0, 2)]);
        result.RefusalReason.Should().BeNull(); result.Text.Should().Be("AB\nCD"); var paragraphs = result.NativeDocument!.Blocks.Cast<Paragraph>().ToArray();
        paragraphs[0].ParagraphFormatRevision!.PreviousStyle.Should().Be(first.ParagraphFormatRevision!.PreviousStyle); paragraphs[0].MarkRevision.Should().Be(RevisionKind.Inserted);
        paragraphs[1].MarkRevision.Should().Be(RevisionKind.None); paragraphs[1].MarkFormatting.Should().BeNull(); paragraphs[1].MarkRevisionAuthor.Should().BeNull();
        paragraphs[0].BlockContentControl.Should().BeSameAs(paragraphs[1].BlockContentControl).And.NotBeSameAs(wrapper);
        paragraphs[0].BlockCustomXml.Should().BeSameAs(paragraphs[1].BlockCustomXml).And.NotBeSameAs(xml);
        tabs.Add(new(72)); priorTabs.Add(new(90)); paragraphs[0].Formatting.TabStops.Should().Equal(new TabStop(18));
        paragraphs[0].ParagraphFormatRevision!.PreviousParagraphFormatting.TabStops.Should().Equal(new TabStop(36));
    }

    [Fact]
    public void ExplicitLastSelectedPilcrowIsEncodedByAnUnownedTrailingEmptyFragment()
    {
        var document = TextDocument.CreateEmpty(); var paragraph = new Paragraph { MarkFormatting = RunFormatting.Default with { Italic = true }, MarkRevision = RevisionKind.Inserted, MarkRevisionAuthor = "mark" };
        var result = DocumentShapeClipboardBuilder.Build(document, [new(paragraph, 0, 0, true)]);
        result.Text.Should().Be("\n"); result.NativeDocument!.Blocks.Should().HaveCount(2);
        var actual = result.NativeDocument.Blocks.Cast<Paragraph>().ToArray(); actual[0].MarkRevision.Should().Be(RevisionKind.Inserted); actual[0].MarkFormatting.Should().Be(paragraph.MarkFormatting);
        actual[1].MarkRevision.Should().Be(RevisionKind.None); actual[1].MarkFormatting.Should().BeNull(); actual[1].PlainText.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void WholeAtomicCacheAndInstructionCopyButPartialCacheNeverManufacturesAField(bool partial)
    {
        var document = TextDocument.CreateEmpty(); var source = new Paragraph(); source.Runs.Add(Run.ComplexFieldRun(" PAGE ", "CACHE"));
        var result = DocumentShapeClipboardBuilder.Build(document, [new(source, partial ? 1 : 0, 5)]);
        if (partial) { result.NativeDocument.Should().BeNull(); result.RefusalReason.Should().Contain("partial atomic"); }
        else
        {
            var field = result.NativeDocument!.Blocks.Cast<Paragraph>().Single().Runs.Should().ContainSingle().Which;
            field.Text.Should().Be("CACHE"); field.ComplexField!.Instruction.Should().Be(" PAGE "); field.ComplexField.Should().NotBeSameAs(source.Runs[0].ComplexField);
        }
        source.Runs[0].Text.Should().Be("CACHE");
    }

    [Fact]
    public void NativeStyleAndEmbeddedFontPayloadsAreDetachedFromCanonicalSource()
    {
        var document = TextDocument.CreateEmpty(); var paragraph = new Paragraph("AB") { StyleId = "Normal" };
        document.EmbeddedFonts.Add(new("Fixture", [1, 2, 3])); var style = document.Styles["Normal"]; style.Paragraph = style.Paragraph with { TabStops = [new(18)] };
        var result = DocumentShapeClipboardBuilder.Build(document, [new(paragraph, 0, 2)]); var native = result.NativeDocument!;
        native.Styles["Normal"].Should().NotBeSameAs(style); native.EmbeddedFonts[0].Regular.Should().NotBeSameAs(document.EmbeddedFonts[0].Regular);
        style.Run = style.Run with { Bold = true }; document.EmbeddedFonts[0].Regular![0] = 9;
        native.Styles["Normal"].Run.Bold.Should().BeFalse(); native.EmbeddedFonts[0].Regular.Should().Equal(1, 2, 3);
    }

    [Theory]
    [InlineData("unknown-style")] [InlineData("resource")] [InlineData("surrogate")]
    public void UnknownOrUnrepresentableNativeSelectionsRefuseWithoutChangingSource(string problem)
    {
        var document = TextDocument.CreateEmpty(); var paragraph = new Paragraph(problem == "surrogate" ? "A😀B" : "AB");
        if (problem == "unknown-style") paragraph.StyleId = "Missing";
        if (problem == "resource") paragraph.Runs[0].FootnoteId = 12;
        var runs = paragraph.Runs.ToArray(); var result = DocumentShapeClipboardBuilder.Build(document, [new(paragraph, problem == "surrogate" ? 2 : 0, paragraph.PlainText.Length)]);
        result.NativeDocument.Should().BeNull(); result.RefusalReason.Should().NotBeNullOrEmpty(); paragraph.Runs.Should().Equal(runs);
    }
    [Fact]
    public void PartialCopyDoesNotClampAnUnselectedBookmarkPairIntoItsNativeFragment()
    {
        var document = TextDocument.CreateEmpty(); var paragraph = new Paragraph(); paragraph.Runs.AddRange([new Run("AB"), new Run("CD")]);
        paragraph.BookmarkBoundaries.AddRange([new("outside", BookmarkBoundaryKind.Start, 0), new("outside", BookmarkBoundaryKind.End, 1)]);
        var originalRuns = paragraph.Runs.ToArray(); var boundaries = paragraph.BookmarkBoundaries.ToArray();
        var result = DocumentShapeClipboardBuilder.Build(document, [new(paragraph, 2, 4)]);
        result.Text.Should().Be("CD"); result.NativeDocument.Should().BeNull(); result.RefusalReason.Should().Contain("bookmark");
        paragraph.Runs.Should().Equal(originalRuns); paragraph.BookmarkBoundaries.Should().Equal(boundaries); paragraph.PlainText.Should().Be("ABCD");
    }

    [Fact]
    public void RealPngNeverBecomesASupportedNativeTextboxTextFragment()
    {
        var document = TextDocument.CreateEmpty(); var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z/D/PwAG/gL+DHWJ3gAAAABJRU5ErkJggg==");
        var paragraph = new Paragraph("AB"); var image = Run.FromImage(new InlineImage(png, 12, 12)); paragraph.Runs.Add(image);
        var result = DocumentShapeClipboardBuilder.Build(document, [new(paragraph, 0, paragraph.PlainText.Length, true)]);
        result.NativeDocument.Should().BeNull(); result.RefusalReason.Should().NotBeNullOrEmpty(); paragraph.Runs[^1].Should().BeSameAs(image); image.Image!.Bytes.Should().Equal(png);
    }

}
