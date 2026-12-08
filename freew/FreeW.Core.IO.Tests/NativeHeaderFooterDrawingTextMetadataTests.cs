using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

/// <summary>Independent original-XML witnesses for the typed inner-text roles used by native
/// textbox clipboard startup. No clipboard harness, decoder-generated golden or profile override.</summary>
public sealed class NativeHeaderFooterDrawingTextMetadataTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string Date = "2026-02-03T04:05:06Z";
    private const string Url = "https://example.invalid/original-inner-link";

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public void CurrentAndPreviousParagraphPolicyAndTrackedMarkKeepTheirSeparateSourceRoles(bool grouped, bool absentPreviousStyle)
    {
        var input = Fixture(grouped, "paragraph", absentPreviousStyle); AssertValid(input);
        AssertParagraphXml(input, absentPreviousStyle);
        var document = Read(input); var shape = NativeShape(document, grouped); var paragraph = shape.TextParagraphs.Single();
        AssertParagraph(paragraph, absentPreviousStyle);
        var before = paragraph.Runs.ToArray(); var mark = paragraph.MarkFormatting; var revision = paragraph.ParagraphFormatRevision;
        EditBody(document); paragraph.Runs.Should().Equal(before); paragraph.MarkFormatting.Should().BeSameAs(mark);
        paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
        var saved = Save(document); AssertValid(saved); AssertParagraphXml(saved, absentPreviousStyle);
        var fresh = Read(saved); AssertParagraph(NativeShape(fresh, grouped).TextParagraphs.Single(), absentPreviousStyle);
        fresh.Blocks.Single().Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_EDITED");
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void TrackedLiteralCharacterStyleHyperlinkAndPriorRunFormattingSurviveDefaultSave(bool grouped)
    {
        var input = Fixture(grouped, "run", false); AssertValid(input); AssertRunXml(input);
        var document = Read(input); var shape = NativeShape(document, grouped); var run = shape.TextParagraphs.Single().Runs.Single();
        AssertRun(run); EditBody(document); AssertRun(run);
        var saved = Save(document); AssertValid(saved); AssertRunXml(saved);
        AssertRun(NativeShape(Read(saved), grouped).TextParagraphs.Single().Runs.Single());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void LockedPageFieldKeepsItsActualCachedTextFormattingAndInstruction(bool grouped)
    {
        var input = Fixture(grouped, "field", false); AssertValid(input); AssertFieldXml(input);
        var document = Read(input); var run = NativeShape(document, grouped).TextParagraphs.Single().Runs.Single();
        AssertField(run); EditBody(document); AssertField(run);
        var saved = Save(document); AssertValid(saved); AssertFieldXml(saved);
        AssertField(NativeShape(Read(saved), grouped).TextParagraphs.Single().Runs.Single());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void MissingCellWidthRemainsNullAndIsNotWrittenBackAsTheRecognitionGridWidth(bool emptyCellProperties)
    {
        var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY_ORIGINAL"));
        var shape = new Shape(ShapeKind.TextBox, 120, 60); shape.TextParagraphs.Add(new Paragraph("TEXT"));
        var anchor = new Paragraph("ANCHOR"); anchor.Runs.Add(Run.FromShape(shape));
        var table = Table.Create(1, 2); table.PreferredWidthPt = 360; table.ColumnWidthsPt.AddRange([180, 180]);
        table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("LEFT"));
        table.Rows[0].Cells[1].Paragraphs.Clear(); table.Rows[0].Cells[1].Paragraphs.Add(anchor);
        document.Header = HeaderFooter.FromOrderedBlocks([new Paragraph("LEAD"), table, new Paragraph("TAIL")]);
        var input = Patch(Save(document), "width", root =>
        {
            foreach (var cell in root.Element(W + "tbl")!.Elements(W + "tr").Elements(W + "tc"))
            { cell.Elements(W + "tcPr").Remove(); if (emptyCellProperties) cell.AddFirst(new XElement(W + "tcPr")); }
        });
        AssertValid(input); var original = Xml(input, "word/header1.xml");
        original.Descendants(W + "tcW").Should().BeEmpty();
        original.Descendants(W + "tcPr").Should().HaveCount(emptyCellProperties ? 2 : 0);
        original.Descendants(W + "gridCol").Select(column => (string?)column.Attribute(W + "w")).Should().Equal("3600", "3600");
        var loaded = Read(input); loaded.Header!.IsReadOnly.Should().BeFalse("source refusal: {0}", loaded.Header.OriginalSource?.UnsupportedReason);
        loaded.Header.HasOrderedBlocks.Should().BeTrue();
        var imported = loaded.Header.OrderedBlocks![1].Should().BeOfType<Table>().Subject;
        imported.ColumnWidthsPt.Should().Equal(180, 180); imported.PreferredWidthPt.Should().Be(360);
        imported.Rows[0].Cells.Should().OnlyContain(cell => cell.PreferredWidth == null);
        EditBody(loaded); var saved = Save(loaded); AssertValid(saved);
        // tcPr may acquire already-modeled inherited margins; no cell width was authored, so
        // neither the effective grid nor recognition-copy widths may become an explicit tcW.
        Xml(saved, "word/header1.xml").Descendants(W + "tcW").Should().BeEmpty();
        var fresh = Read(saved); var again = fresh.Header!.OrderedBlocks![1].Should().BeOfType<Table>().Subject;
        again.Rows[0].Cells.Should().OnlyContain(cell => cell.PreferredWidth == null);
        again.ColumnWidthsPt.Should().Equal(180, 180); again.Rows[0].Cells[1].Paragraphs.Single().Runs[1].Shape!.PlainText.Should().Be("TEXT");
    }

    private static byte[] Fixture(bool grouped, string role, bool absentPreviousStyle)
    {
        var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY_ORIGINAL"));
        foreach (var id in new[] { "CurrentInner", "PreviousInner" })
            document.Styles[id] = new DocumentStyle { Id = id, Name = id, Type = StyleType.Paragraph };
        document.Styles["InnerCharacter"] = new DocumentStyle { Id = "InnerCharacter", Name = "Inner character", Type = StyleType.Character };
        var paragraph = new Paragraph("LITERAL") { StyleId = "CurrentInner" };
        if (role == "paragraph")
        {
            paragraph.Formatting = paragraph.Formatting with { Alignment = TextAlignment.Center,
                TabStops = [new TabStop(36, TabStopAlignment.Right, TabLeader.Dots)], Rtl = false, RtlIsSet = true };
            paragraph.ParagraphFormatRevision = new(ParagraphFormatting.Default with { Alignment = TextAlignment.Right,
                TabStops = [new TabStop(54, TabStopAlignment.Decimal, TabLeader.Dashes)], Rtl = true, RtlIsSet = true }, "Initial paragraph reviewer", Date)
                { PreviousStyle = new(absentPreviousStyle ? null : "PreviousInner") };
            paragraph.MarkFormatting = RunFormatting.Default with { Bold = true, FontSizePt = 13, ColorHex = "#4188AF" };
            paragraph.MarkRevision = RevisionKind.Inserted; paragraph.MarkRevisionAuthor = "Initial mark reviewer"; paragraph.MarkRevisionDateXml = Date;
        }
        else if (role == "run")
        {
            var run = paragraph.Runs[0]; run.StyleId = "InnerCharacter";
            run.Formatting = RunFormatting.Default with { Bold = true, FontSizePt = 14 };
            run.FormatRevision = new(RunFormatting.Default with { Italic = true, FontSizePt = 11 }, "Initial format reviewer", Date);
            run.Revision = RevisionKind.Inserted; run.RevisionAuthor = "Initial run reviewer"; run.RevisionDateXml = Date;
            run.HyperlinkUrl = "https://example.invalid/initial"; run.HyperlinkTooltip = "Initial tooltip";
        }
        else { paragraph.Runs[0].Text = "PAGE_CACHE_27"; paragraph.Runs[0].FieldKind = RunFieldKind.PageNumber;
            paragraph.Runs[0].FieldLocked = true; paragraph.Runs[0].Formatting = RunFormatting.Default with { Bold = true, FontSizePt = 14 }; }
        var shape = new Shape(ShapeKind.TextBox, 240, 100); shape.TextParagraphs.Add(paragraph);
        var anchor = new Paragraph("ANCHOR");
        if (!grouped) anchor.Runs.Add(Run.FromShape(shape));
        else
        {
            var group = new DrawingGroup { WidthPt = 280, HeightPt = 140 };
            group.Children.Add(shape); group.ChildOffsets.Add((7, 9)); anchor.Runs.Add(Run.FromDrawingGroup(group));
        }
        document.Header = new HeaderFooter { Paragraphs = { anchor } };
        var bytes = Save(document);
        // The expectations below are independently authored into the ORIGINAL package before
        // import, including distinct authors for each metadata role and a different link target.
        return Patch(bytes, role, root =>
        {
            var text = root.Descendants(W + "txbxContent").Single();
            foreach (var change in text.Descendants(W + "pPrChange"))
            { change.SetAttributeValue(W + "author", "Paragraph reviewer"); change.Descendants(W + "bidi").Single().SetAttributeValue(W + "val", "1"); }
            foreach (var change in text.Descendants(W + "rPrChange")) change.SetAttributeValue(W + "author", "Format reviewer");
            foreach (var marker in text.Descendants(W + "ins")) marker.SetAttributeValue(W + "author", marker.Parent!.Name == W + "rPr" ? "Mark reviewer" : "Run reviewer");
            if (role == "run") text.Descendants(W + "hyperlink").Single().SetAttributeValue(W + "tooltip", "Authored tooltip");
        });
    }

    private static void AssertParagraph(Paragraph paragraph, bool absent)
    {
        paragraph.StyleId.Should().Be("CurrentInner"); paragraph.Formatting.Alignment.Should().Be(TextAlignment.Center);
        paragraph.Formatting.RtlIsSet.Should().BeTrue(); paragraph.Formatting.Rtl.Should().BeFalse();
        paragraph.Formatting.TabStops.Should().Equal(new TabStop(36, TabStopAlignment.Right, TabLeader.Dots));
        var revision = paragraph.ParagraphFormatRevision.Should().BeOfType<ParagraphFormatRevision>().Subject;
        revision.Author.Should().Be("Paragraph reviewer"); revision.DateXml.Should().Be(Date);
        revision.PreviousStyle.Should().NotBeNull(); revision.PreviousStyle!.StyleId.Should().Be(absent ? null : "PreviousInner");
        revision.PreviousParagraphFormatting.Alignment.Should().Be(TextAlignment.Right);
        revision.PreviousParagraphFormatting.Rtl.Should().BeTrue(); revision.PreviousParagraphFormatting.RtlIsSet.Should().BeTrue();
        revision.PreviousParagraphFormatting.TabStops.Should().Equal(new TabStop(54, TabStopAlignment.Decimal, TabLeader.Dashes));
        paragraph.MarkRevision.Should().Be(RevisionKind.Inserted); paragraph.MarkRevisionAuthor.Should().Be("Mark reviewer"); paragraph.MarkRevisionDateXml.Should().Be(Date);
        paragraph.MarkFormatting.Should().NotBeNull(); var mark = paragraph.MarkFormatting!;
        mark.Bold.Should().BeTrue(); mark.FontSizePt.Should().Be(13); mark.ColorHex.Should().Be("#4188AF");
        paragraph.PlainText.Should().Be("LITERAL");
    }
    private static void AssertRun(Run run)
    {
        run.Text.Should().Be("LITERAL"); run.StyleId.Should().Be("InnerCharacter");
        run.Revision.Should().Be(RevisionKind.Inserted); run.RevisionAuthor.Should().Be("Run reviewer"); run.RevisionDateXml.Should().Be(Date);
        run.Formatting.Bold.Should().BeTrue(); run.Formatting.FontSizePt.Should().Be(14);
        run.HyperlinkUrl.Should().Be(Url); run.HyperlinkAnchor.Should().BeNull(); run.HyperlinkTooltip.Should().Be("Authored tooltip");
        run.FormatRevision.Should().NotBeNull(); var revision = run.FormatRevision!;
        revision.Author.Should().Be("Format reviewer"); revision.DateXml.Should().Be(Date);
        revision.PreviousFormatting.Italic.Should().BeTrue(); revision.PreviousFormatting.FontSizePt.Should().Be(11);
    }
    private static void AssertField(Run run)
    { run.FieldKind.Should().Be(RunFieldKind.PageNumber); run.FieldLocked.Should().BeTrue(); run.Text.Should().Be("PAGE_CACHE_27");
        run.Formatting.Bold.Should().BeTrue(); run.Formatting.FontSizePt.Should().Be(14); }
    private static void AssertParagraphXml(byte[] bytes, bool absent)
    {
        var paragraph = Xml(bytes, "word/header1.xml").Descendants(W + "txbxContent").Single().Element(W + "p")!;
        var current = paragraph.Element(W + "pPr")!; ((string?)current.Element(W + "pStyle")!.Attribute(W + "val")).Should().Be("CurrentInner");
        ((string?)current.Element(W + "bidi")!.Attribute(W + "val")).Should().Be("0");
        ((string?)current.Element(W + "tabs")!.Element(W + "tab")!.Attribute(W + "pos")).Should().Be("720");
        var change = current.Element(W + "pPrChange")!; ((string?)change.Attribute(W + "author")).Should().Be("Paragraph reviewer");
        ((string?)change.Attribute(W + "date")).Should().Be(Date); var prior = change.Element(W + "pPr")!;
        ((string?)prior.Element(W + "pStyle")?.Attribute(W + "val")).Should().Be(absent ? null : "PreviousInner");
        prior.Element(W + "bidi").Should().NotBeNull();
        var previousDirectionToken = (string?)prior.Element(W + "bidi")!.Attribute(W + "val");
        (previousDirectionToken is null or "1" or "true" or "on").Should().BeTrue("the authored previous bidi declaration remains present and true");
        ((string?)prior.Element(W + "tabs")!.Element(W + "tab")!.Attribute(W + "pos")).Should().Be("1080");
        var mark = current.Element(W + "rPr")!; ((string?)mark.Element(W + "ins")!.Attribute(W + "author")).Should().Be("Mark reviewer");
        ((string?)mark.Element(W + "ins")!.Attribute(W + "date")).Should().Be(Date);
        ((string?)mark.Element(W + "color")!.Attribute(W + "val")).Should().Be("4188AF");
    }
    private static void AssertRunXml(byte[] bytes)
    {
        var content = Xml(bytes, "word/header1.xml").Descendants(W + "txbxContent").Single();
        // CT_RunTrackChange cannot contain a hyperlink. The public writer deliberately keeps
        // the link outside the revision (DocxWriter.Content), while retaining both roles.
        var hyperlink = content.Descendants(W + "hyperlink").Should().ContainSingle().Which;
        var inserted = hyperlink.Elements(W + "ins").Should().ContainSingle().Which;
        content.Descendants(W + "ins").Should().ContainSingle().Which.Should().BeSameAs(inserted);
        ((string?)inserted.Attribute(W + "author")).Should().Be("Run reviewer");
        ((string?)inserted.Attribute(W + "date")).Should().Be(Date);
        ((string?)hyperlink.Attribute(W + "tooltip")).Should().Be("Authored tooltip");
        var id = (string)hyperlink.Attribute(R + "id")!;
        var relationship = Xml(bytes, "word/_rels/header1.xml.rels").Root!.Elements(Rel + "Relationship").Single(element => (string?)element.Attribute("Id") == id);
        ((string?)relationship.Attribute("Type")).Should().Be(R.NamespaceName + "/hyperlink");
        ((string?)relationship.Attribute("TargetMode")).Should().Be("External"); ((string?)relationship.Attribute("Target")).Should().Be(Url);
        var run = inserted.Elements(W + "r").Should().ContainSingle().Which;
        ((string?)run.Element(W + "rPr")!.Element(W + "rStyle")!.Attribute(W + "val")).Should().Be("InnerCharacter");
        var previous = run.Element(W + "rPr")!.Element(W + "rPrChange")!;
        ((string?)previous.Attribute(W + "author")).Should().Be("Format reviewer"); ((string?)previous.Attribute(W + "date")).Should().Be(Date);
        previous.Element(W + "rPr")!.Element(W + "i").Should().NotBeNull();
    }
    private static void AssertFieldXml(byte[] bytes)
    {
        var field = Xml(bytes, "word/header1.xml").Descendants(W + "fldSimple").Single();
        ((string?)field.Attribute(W + "instr")).Should().Be(" PAGE "); ((string?)field.Attribute(W + "fldLock")).Should().Be("1");
        field.Elements(W + "r").Should().ContainSingle(); field.Descendants(W + "t").Single().Value.Should().Be("PAGE_CACHE_27");
        field.Element(W + "r")!.Element(W + "rPr")!.Element(W + "b").Should().NotBeNull();
    }
    private static Shape NativeShape(TextDocument document, bool grouped)
    {
        var story = document.Header!; story.IsReadOnly.Should().BeFalse("the actual mapped inner roles must not retire an editable native textbox; source refusal: {0}", story.OriginalSource?.UnsupportedReason);
        story.OriginalSource.Should().BeNull(); var anchor = story.Paragraphs.Single();
        var target = ShapeTextSourceTarget.ForHeaderFooter(document, 0, true, StoryHeaderFooterSlot.Header, 0, anchor, 1, grouped ? [0] : []);
        target.IsCurrent.Should().BeTrue(); return target.Shape;
    }
    private static void EditBody(TextDocument document)
    { var bus = new DocumentCommandBus(new Context(document)); bus.Execute(new ReplaceParagraphRunsCommand(0, paragraph =>
        { paragraph.Runs.Clear(); paragraph.Runs.Add(new Run("BODY_EDITED", RunFormatting.Default)); })); }
    private static byte[] Patch(byte[] bytes, string role, Action<XElement> mutate)
    {
        using var buffer = new MemoryStream(); buffer.Write(bytes); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, true))
        {
            Replace("word/header1.xml", mutate);
            if (role == "run") Replace("word/_rels/header1.xml.rels", root => root.Elements(Rel + "Relationship").Single()
                .SetAttributeValue("Target", Url));
            void Replace(string name, Action<XElement> change)
            { var entry = zip.GetEntry(name)!; XDocument xml; using (var source = entry.Open()) xml = XDocument.Load(source);
                change(xml.Root!); entry.Delete(); using var target = zip.CreateEntry(name).Open(); xml.Save(target); }
        }
        return buffer.ToArray();
    }
    private static void AssertValid(byte[] bytes)
    { using var package = WordprocessingDocument.Open(new MemoryStream(bytes, false), false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error => $"{error.Part?.Uri} {error.Path?.XPath}: {error.Description}").Should().BeEmpty();
        package.PackageProperties.Creator.Should().BeNullOrEmpty(); package.PackageProperties.LastModifiedBy.Should().BeNullOrEmpty(); }
    private static TextDocument Read(byte[] bytes) { using var input = new MemoryStream(bytes, false); return DocxFileAdapter.Docx().Load(input); }
    private static byte[] Save(TextDocument document) { using var output = new MemoryStream(); DocxFileAdapter.Docx().Save(document, output); return output.ToArray(); }
    private static XDocument Xml(byte[] bytes, string name)
    { using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read); using var input = zip.GetEntry(name)!.Open(); return XDocument.Load(input); }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
