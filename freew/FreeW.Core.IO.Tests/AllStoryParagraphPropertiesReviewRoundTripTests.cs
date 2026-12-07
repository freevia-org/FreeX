using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

/// <summary>Registered DOCX adapter persistence, including its default legacy table projection and
/// an explicit ordered import profile, followed by source-owned selective review. No native
/// navigation, Word execution or shared in-memory/OPC identity equivalence.</summary>
public sealed class AllStoryParagraphPropertiesReviewRoundTripTests
{
    private const string Token = "SELECTED_PROPERTIES_SOURCE";
    private const string Author = "Properties reviewer";
    private const string Date = "2026-01-02T03:04:05Z";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData("body-nested-merged", false)]
    [InlineData("body-nested-merged", true)]
    [InlineData("nonfinal-header-cell", false)]
    [InlineData("nonfinal-header-cell", true)]
    [InlineData("nonfinal-header-legacy-cell", false)]
    [InlineData("nonfinal-header-legacy-cell", true)]
    [InlineData("final-footer", false)]
    [InlineData("final-footer", true)]
    [InlineData("ordered-note-cell", false)]
    [InlineData("ordered-note-cell", true)]
    [InlineData("body-textbox", false)]
    [InlineData("body-textbox", true)]
    [InlineData("grouped-header-textbox", false)]
    [InlineData("grouped-header-textbox", true)]
    public void FreshDocxImportResolvesOnlyItsSelectedPropertiesAndReplaysBeforeSavingAgain(string surface, bool accept)
    {
        var source = Create(surface); var original = Target(source, surface);
        var originalRevision = original.ParagraphFormatRevision;
        var input = Write(source); AssertRawProperties(input, pending: true, style: "Current", priorStyle: "Prior");
        // The default native subset deliberately leaves this unwrapped mixed story legacy.
        // Request the public strict profile when asserting its authored ordered-root topology.
        var orderedHeader = surface == "nonfinal-header-cell";
        var document = Read(input, orderedHeader: orderedHeader); AssertTopology(document, surface);
        var paragraph = Target(document, surface); AssertPending(paragraph, "Prior"); AssertSentinels(paragraph); AssertOther(document);
        var shapeOwners = surface == "grouped-header-textbox" ? GroupedShapeOwners(document) : null;
        original.StyleId.Should().Be("Current"); original.ParagraphFormatRevision.Should().BeSameAs(originalRevision);

        // All persistence/topology assertions precede the newly admitted owner/row capability.
        var row = PropertiesEntry(document, paragraph);
        var revision = paragraph.ParagraphFormatRevision!;
        var current = paragraph.Formatting; var previous = revision.PreviousParagraphFormatting;
        var run = paragraph.Runs.Single(); var runRevision = run.FormatRevision;
        var bus = new DocumentCommandBus(new Context(document));
        (accept ? RevisionResolutionCoordinator.Accept(bus, document, row)
            : RevisionResolutionCoordinator.Reject(bus, document, row)).Should().BeTrue();
        AssertResolved();
        bus.Undo().Should().BeTrue(); AssertPending(paragraph, "Prior");
        paragraph.ParagraphFormatRevision.Should().BeSameAs(revision); paragraph.Formatting.Should().BeSameAs(current);
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run); run.FormatRevision.Should().BeSameAs(runRevision);
        AssertOther(document); AssertTopology(document, surface); AssertShapeOwners();
        bus.Redo().Should().BeTrue(); AssertResolved();

        var output = Write(document);
        AssertRawProperties(output, pending: false, style: accept ? "Current" : "Prior", priorStyle: null,
            expectedCurrent: accept);
        var reopened = Read(output, orderedHeader: orderedHeader); AssertTopology(reopened, surface);
        var saved = Target(reopened, surface); saved.ParagraphFormatRevision.Should().BeNull();
        saved.StyleId.Should().Be(accept ? "Current" : "Prior"); AssertFormat(saved.Formatting, current: accept);
        AssertSentinels(saved); AssertOther(reopened);
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
        paragraph.ParagraphFormatRevision.Should().BeNull();
        original.StyleId.Should().Be("Current"); original.ParagraphFormatRevision.Should().BeSameAs(originalRevision);

        void AssertResolved()
        {
            paragraph.StyleId.Should().Be(accept ? "Current" : "Prior");
            paragraph.Formatting.Should().BeSameAs(accept ? current : previous);
            paragraph.ParagraphFormatRevision.Should().BeNull();
            paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
            run.FormatRevision.Should().BeSameAs(runRevision); AssertSentinels(paragraph); AssertOther(document);
            AssertTopology(document, surface); AssertShapeOwners();
        }
        void AssertShapeOwners()
        {
            if (shapeOwners is not null)
                GroupedShapeOwners(document).Should().Equal(shapeOwners, (a, b) => ReferenceEquals(a, b));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CapturedPriorAbsenceAndLegacyUnknownHaveDifferentHonestWriterProjections(bool legacyUnknown)
    {
        var source = Create("final-footer"); var sourceParagraph = Target(source, "final-footer");
        var revision = sourceParagraph.ParagraphFormatRevision!;
        sourceParagraph.ParagraphFormatRevision = revision with { PreviousStyle = legacyUnknown ? null : new ParagraphStyleSnapshot(null) };
        var acceptedSourceRevision = sourceParagraph.ParagraphFormatRevision;
        var input = Write(source);
        // Unknown does not survive as unknowable XML provenance: the existing writer deliberately
        // serializes the CURRENT style for a legacy three-argument direct-formatting revision.
        var serializedPriorStyle = legacyUnknown ? "Current" : null;
        AssertRawProperties(input, pending: true, style: "Current", priorStyle: serializedPriorStyle);
        var document = Read(input); var target = Target(document, "final-footer");
        AssertPending(target, serializedPriorStyle);
        if (legacyUnknown) acceptedSourceRevision!.PreviousStyle.Should().BeNull();
        else
        {
            acceptedSourceRevision!.PreviousStyle.Should().NotBeNull();
            acceptedSourceRevision.PreviousStyle!.StyleId.Should().BeNull();
        }
        sourceParagraph.ParagraphFormatRevision.Should().BeSameAs(acceptedSourceRevision);
        var row = PropertiesEntry(document, target); var bus = new DocumentCommandBus(new Context(document));
        RevisionResolutionCoordinator.Reject(bus, document, row).Should().BeTrue();
        target.StyleId.Should().Be(serializedPriorStyle); target.ParagraphFormatRevision.Should().BeNull();
        var output = Write(document);
        AssertRawProperties(output, pending: false, style: serializedPriorStyle, priorStyle: null, expectedCurrent: false);
        var reopened = Target(Read(output), "final-footer");
        reopened.StyleId.Should().Be(serializedPriorStyle); reopened.ParagraphFormatRevision.Should().BeNull();
        AssertFormat(reopened.Formatting, current: false); AssertSentinels(reopened);
        bus.Undo().Should().BeTrue(); AssertPending(target, serializedPriorStyle);
        bus.Redo().Should().BeTrue(); target.StyleId.Should().Be(serializedPriorStyle);
        sourceParagraph.StyleId.Should().Be("Current"); sourceParagraph.ParagraphFormatRevision.Should().BeSameAs(acceptedSourceRevision);
    }

    [Fact]
    public void ExplicitPreservingProfileKeepsOpaqueHeaderXmlAndRelationshipsWithoutGrantingAReviewRow()
        => AssertOpaqueSharedGraph("review.xml", documentRelationshipType: null, packageRelationshipType: null);

    [Fact]
    public void OpaqueHeaderAndMainCustomXmlRelationshipKeepOneCurrentSharedGraph()
        => AssertOpaqueSharedGraph("item1.xml",
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml", packageRelationshipType: null);

    [Fact]
    public void OpaqueHeaderAndPackageRootRelationshipKeepOneCurrentSharedGraph()
        => AssertOpaqueSharedGraph("review-package.xml", documentRelationshipType: null, packageRelationshipType: "urn:synthetic:package-review");

    private static void AssertOpaqueSharedGraph(string payloadName, string? documentRelationshipType, string? packageRelationshipType)
    {
        const string surface = "body-nested-merged";
        var source = Create(surface);
        var header = new PreservedPart("/word/opaque-review-header.xml", Encoding.UTF8.GetBytes(
            "<w:hdr xmlns:w=\"" + W + "\"><w:sdt><w:sdtContent><w:customXml><w:p><w:pPr><w:pPrChange w:id=\"11\" w:author=\"Opaque reviewer\"><w:pPr/></w:pPrChange></w:pPr><w:r><w:t>OPAQUE_SOURCE</w:t></w:r></w:p></w:customXml></w:sdtContent></w:sdt></w:hdr>"),
            "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml");
        var rels = new PreservedPart("/word/_rels/opaque-review-header.xml.rels", Encoding.UTF8.GetBytes(
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"opaque\" Type=\"urn:synthetic:review-payload\" Target=\"../customXml/" + payloadName + "\"/></Relationships>"));
        var payload = new PreservedPart("/customXml/" + payloadName, Encoding.UTF8.GetBytes("<synthetic-review/>"),
            RelationshipType: documentRelationshipType, PackageRelationshipType: packageRelationshipType);
        var parts = new[] { header, rels, payload };
        source.Preserved.Parts.AddRange(parts);
        source.Preserved.ContentTypeDefaults["rels"] = "application/vnd.openxmlformats-package.relationships+xml";
        source.Preserved.ContentTypeDefaults["xml"] = "application/xml";
        source.Header = HeaderFooter.FromPreservedSource(new HeaderFooterOriginalSource(header.PartName, "UnsupportedNestedWrapper", parts,
            requiredContentTypeDefaults: source.Preserved.ContentTypeDefaults));
        source.Header.OriginalSource!.MatchesParts(source.Preserved.Parts, source.Preserved.ContentTypeDefaults).Should().BeTrue();
        var expected = parts.ToDictionary(part => part.PartName.TrimStart('/'), part => part.Bytes.ToArray());
        // This contrast deliberately uses the existing explicit source-preserving production profile;
        // it does not claim default NativeRichTextSubset imports every opaque source as read-only.
        var input = Write(source, preserveOpaque: true); AssertRootRelationships(input);
        var document = Read(input, preserveOpaque: true);
        var opaque = document.Header!; opaque.IsReadOnly.Should().BeTrue(); opaque.Paragraphs.Should().BeEmpty();
        opaque.OriginalSource.Should().NotBeNull(); opaque.EnsurePreservedSourceProjectionUnchanged();
        AssertTopology(document, surface);
        var target = Target(document, surface); AssertPending(target, "Prior"); AssertSentinels(target);
        var row = PropertiesEntry(document, target);
        RevisionList.Enumerate(document).Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties)
            .Select(entry => entry.Paragraph).Should().Equal(new[] { (Paragraph)document.Blocks[0], target }, (a, b) => ReferenceEquals(a, b));
        AssertPackageGraph(document, "after import, before selective Reject");
        var bus = new DocumentCommandBus(new Context(document)); RevisionResolutionCoordinator.Reject(bus, document, row).Should().BeTrue();
        AssertPackageGraph(document, "after selective Reject, before save");
        var output = Write(document, preserveOpaque: true); AssertRootRelationships(output);
        foreach (var pair in expected) ReadEntry(output, pair.Key).Should().Equal(pair.Value);
        var reopened = Read(output, preserveOpaque: true); AssertPackageGraph(reopened, "fresh reopened output");
        reopened.Header!.IsReadOnly.Should().BeTrue(); reopened.Header.Paragraphs.Should().BeEmpty();
        reopened.Header.EnsurePreservedSourceProjectionUnchanged();
        AssertTopology(reopened, surface); AssertSentinels(Target(reopened, surface));
        Target(reopened, surface).StyleId.Should().Be("Prior"); AssertOther(reopened);
        bus.Undo().Should().BeTrue(); target.StyleId.Should().Be("Current");
        target.ParagraphFormatRevision.Should().NotBeNull(); AssertPackageGraph(document, "after Undo Reject");
        bus.Redo().Should().BeTrue(); target.StyleId.Should().Be("Prior");
        target.ParagraphFormatRevision.Should().BeNull(); AssertPackageGraph(document, "after Redo Reject");
        opaque.OriginalSource.Should().NotBeNull(); opaque.EnsurePreservedSourceProjectionUnchanged();
        var replayed = Write(document, preserveOpaque: true); AssertRootRelationships(replayed);
        foreach (var pair in expected) ReadEntry(replayed, pair.Key).Should().Equal(pair.Value);

        void AssertPackageGraph(TextDocument candidate, string phase)
        {
            // Scalar metadata only: no model cycles, raw XML, byte payloads or machine-local paths.
            var diagnostic = System.Text.Json.JsonSerializer.Serialize(new
            {
                Phase = phase,
                SourcePartNames = candidate.Header!.OriginalSource!.PartNames,
                Expected = parts.Select(Fingerprint).ToArray(),
                Actual = candidate.Preserved.Parts.Select(Fingerprint).ToArray(),
                ExpectedDefaults = source.Preserved.ContentTypeDefaults,
                ActualDefaults = candidate.Preserved.ContentTypeDefaults,
            });
            candidate.Header!.OriginalSource!.MatchesParts(candidate.Preserved.Parts, candidate.Preserved.ContentTypeDefaults)
                .Should().BeTrue("the original opaque graph must remain current: {0}", diagnostic);
            candidate.Preserved.Parts.GroupBy(part => part.PartName, StringComparer.OrdinalIgnoreCase)
                .Should().OnlyContain(group => group.Count() == 1, "one canonical record owns each OPC part");
            foreach (var original in parts)
            {
                var actual = candidate.Preserved.Parts.Single(part => part.PartName == original.PartName);
                actual.Bytes.Should().Equal(original.Bytes); actual.ContentTypeOverride.Should().Be(original.ContentTypeOverride);
                actual.RelationshipType.Should().Be(original.RelationshipType);
                actual.PackageRelationshipType.Should().Be(original.PackageRelationshipType);
            }
            foreach (var pair in source.Preserved.ContentTypeDefaults)
            {
                candidate.Preserved.ContentTypeDefaults.Should().ContainKey(pair.Key);
                candidate.Preserved.ContentTypeDefaults[pair.Key].Should().Be(pair.Value);
            }
        }
        void AssertRootRelationships(byte[] bytes)
        {
            using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
            if (documentRelationshipType is not null)
            {
                using var stream = zip.GetEntry("word/_rels/document.xml.rels")!.Open();
                XDocument.Load(stream).Root!.Elements(rel + "Relationship")
                    .Where(edge => (string?)edge.Attribute("Type") == documentRelationshipType)
                    .Should().ContainSingle().Which.Attribute("Target")!.Value.Should().Be("../customXml/" + payloadName);
            }
            if (packageRelationshipType is not null)
            {
                using var stream = zip.GetEntry("_rels/.rels")!.Open();
                XDocument.Load(stream).Root!.Elements(rel + "Relationship")
                    .Where(edge => (string?)edge.Attribute("Type") == packageRelationshipType)
                    .Should().ContainSingle().Which.Attribute("Target")!.Value.Should().Be("customXml/" + payloadName);
            }
        }
        static object Fingerprint(PreservedPart part) => new
        {
            part.PartName,
            Bytes = part.Bytes.Length,
            SHA256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(part.Bytes)),
            part.ContentTypeOverride,
            part.RelationshipType,
            part.PackageRelationshipType,
        };
    }

    private static TextDocument Create(string surface)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Properties.Clear();
        foreach (var id in new[] { "Prior", "Current", "OtherPrior", "OtherCurrent" })
            document.Styles[id] = new DocumentStyle { Id = id, Name = id };
        document.Styles["Emphasis"] = new DocumentStyle { Id = "Emphasis", Name = "Emphasis", Type = StyleType.Character };
        var other = new Paragraph("BODY_TRAP") { StyleId = "OtherCurrent",
            ParagraphFormatRevision = new(ParagraphFormatting.Default, "Other properties", "2026-01-01T00:00:00Z") { PreviousStyle = new("OtherPrior") } };
        document.Blocks.Add(other);
        var target = new Paragraph(Token) { StyleId = "Current", Formatting = Format(current: true),
            ParagraphFormatRevision = new(Format(current: false), Author, Date) { PreviousStyle = new("Prior") },
            MarkRevision = RevisionKind.Inserted, MarkRevisionAuthor = "Mark sentinel", MarkRevisionDateXml = "2026-01-03T00:00:00Z" };
        var run = target.Runs.Single(); run.StyleId = "Emphasis";
        run.Formatting = RunFormatting.Default with { Bold = true };
        run.Revision = RevisionKind.Deleted; run.RevisionAuthor = "Run sentinel"; run.RevisionDateXml = "2026-01-04T00:00:00Z";
        run.FormatRevision = new(RunFormatting.Default with { Italic = true }, "Run format sentinel", "2026-01-05T00:00:00Z");
        switch (surface)
        {
            case "body-nested-merged":
                var inner = Table.Create(1, 2); inner.Rows[0].GridBefore = 1; inner.Rows[0].Cells[0].GridSpan = 2;
                inner.Rows[0].Cells[0].Paragraphs.Clear(); inner.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("CELL_DECOY"));
                inner.Rows[0].Cells[1].Paragraphs.Clear(); inner.Rows[0].Cells[1].Paragraphs.Add(target);
                inner.ColumnWidthsPt.Clear(); inner.ColumnWidthsPt.AddRange([80, 80, 80, 80]);
                var outer = Table.Create(1, 1); outer.Rows[0].Cells[0].NestedTables.Add(inner);
                outer.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
                outer.Rows[0].Cells[0].Paragraphs.Single().Runs.Add(new Run("OUTER_FINAL")); document.Blocks.Add(outer); break;
            case "nonfinal-header-cell":
            case "nonfinal-header-legacy-cell":
                var section = new Section(new PageSettings());
                document.Blocks.Add(new Paragraph("SECTION_BOUNDARY") { SectionBreak = section });
                document.Blocks.Add(new Paragraph("FINAL_SECTION"));
                var storyTable = Cell(target);
                section.HeadersFooters.Header = surface == "nonfinal-header-cell"
                    ? HeaderFooter.FromOrderedBlocks([new Paragraph("HEADER_BEFORE"), storyTable, new Paragraph("HEADER_AFTER")])
                    : new HeaderFooter { Table = storyTable, Paragraphs = { target } }; break;
            case "final-footer": document.Footer = new HeaderFooter { Paragraphs = { target } }; break;
            case "ordered-note-cell":
                other.Runs.Add(Run.FootnoteReference(7));
                var leading = new Paragraph { Runs = { new Run(string.Empty) { NoteReferenceMark = NoteReferenceMarkKind.Footnote } } };
                document.Footnotes[7] = Footnote.FromOrderedBlocks(7, [leading, Cell(target)]); break;
            case "body-textbox": document.Blocks.Add(ShapeHost(target, grouped: false)); break;
            case "grouped-header-textbox": document.Header = new HeaderFooter { Paragraphs = { ShapeHost(target, grouped: true) } }; break;
            default: throw new ArgumentOutOfRangeException(nameof(surface));
        }
        return document;
    }
    private static ParagraphFormatting Format(bool current) => ParagraphFormatting.Default with
    {
        Alignment = current ? TextAlignment.Center : TextAlignment.Left, AlignmentIsSet = true,
        SpaceAfterPt = current ? 24 : 6, SpaceAfterIsSet = true,
        TabStops = new List<TabStop> { new(current ? 72 : 18) },
    };
    private static Table Cell(Paragraph paragraph)
    { var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph); return table; }
    private static Paragraph ShapeHost(Paragraph paragraph, bool grouped)
    {
        var shape = new Shape(ShapeKind.TextBox, 100, 50); shape.TextParagraphs.Add(paragraph);
        var host = new Paragraph("SHAPE_CARRIER");
        if (!grouped) host.Runs.Add(Run.FromShape(shape));
        else
        {
            var inner = new DrawingGroup { WidthPt = 128, HeightPt = 76 }; inner.Children.Add(shape); inner.ChildOffsets.Add((0, 0));
            var outer = new DrawingGroup { WidthPt = 240, HeightPt = 150 };
            outer.Children.Add(new Shape(ShapeKind.Rectangle, 20, 20)); outer.ChildOffsets.Add((0, 0));
            outer.Children.Add(inner); outer.ChildOffsets.Add((30, 20)); host.Runs.Add(Run.FromDrawingGroup(outer));
        }
        return host;
    }
    private static Paragraph Target(TextDocument document, string surface) => surface switch
    {
        "body-nested-merged" => ((Table)document.Blocks[1]).Rows[0].Cells[0].NestedTables.Single().Rows[0].Cells[1].Paragraphs.Single(),
        "nonfinal-header-cell" => document.Sections[0].HeadersFooters.Header!.OrderedBlocks!.OfType<Table>().Single().Rows[0].Cells[0].Paragraphs.Single(),
        "nonfinal-header-legacy-cell" => document.Sections[0].HeadersFooters.Header!.Table!.Rows[0].Cells[0].Paragraphs.Single(),
        "final-footer" => document.Footer!.Paragraphs.Single(),
        "ordered-note-cell" => document.Footnotes[7].OrderedBlocks!.OfType<Table>().Single().Rows[0].Cells[0].Paragraphs.Single(),
        "body-textbox" => ((Paragraph)document.Blocks[1]).Runs.Single(run => run.Shape is not null).Shape!.TextParagraphs.Single(),
        "grouped-header-textbox" => ((Shape)((DrawingGroup)document.Header!.Paragraphs.Single().Runs.Single(run => run.DrawingGroup is not null).DrawingGroup!.Children[1]).Children[0]).TextParagraphs.Single(),
        _ => throw new ArgumentOutOfRangeException(nameof(surface)),
    };
    private static void AssertTopology(TextDocument document, string surface)
    {
        Target(document, surface).PlainText.Should().Be(Token); AssertOther(document);
        switch (surface)
        {
            case "body-nested-merged":
                var root = (Table)document.Blocks[1]; root.Rows[0].Cells[0].NestedTableParagraphOffsets.Should().Equal(0);
                var row = root.Rows[0].Cells[0].NestedTables.Single().Rows.Single();
                row.GridBefore.Should().Be(1); row.Cells.Should().HaveCount(2); row.Cells[0].GridSpan.Should().Be(2);
                (row.GridBefore + row.Cells[0].GridSpan).Should().Be(3, "the right physical cell starts at logical grid column3"); break;
            case "nonfinal-header-cell":
                document.Sections.Should().HaveCount(2); document.Sections[0].HeadersFooters.Header!.HasOrderedBlocks.Should().BeTrue();
                document.FinalSectionHeadersFooters.Header.Should().BeNull();
                var roots = document.Sections[0].HeadersFooters.Header!.OrderedBlocks!;
                roots.Should().HaveCount(3); roots[0].Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("HEADER_BEFORE");
                roots[1].Should().BeOfType<Table>().Which.Rows[0].Cells[0].Paragraphs.Should().ContainSingle().Which
                    .Should().BeSameAs(Target(document, surface));
                roots[2].Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("HEADER_AFTER");
                document.Sections[0].HeadersFooters.Header!.EnsureValidStructure(); HeaderFooter.ValidateOrderedDocumentOwnership(document); break;
            case "nonfinal-header-legacy-cell":
                document.Sections.Should().HaveCount(2); document.FinalSectionHeadersFooters.Header.Should().BeNull();
                var legacy = document.Sections[0].HeadersFooters.Header!;
                legacy.HasOrderedBlocks.Should().BeFalse(); legacy.OrderedBlocks.Should().BeNull(); legacy.Table.Should().NotBeNull();
                legacy.Table!.Rows.Should().ContainSingle().Which.Cells.Should().ContainSingle();
                legacy.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(Target(document, surface)); break;
            case "ordered-note-cell":
                document.Footnotes[7].HasOrderedBlocks.Should().BeTrue(); document.Footnotes[7].EnsureValidStructure();
                ((Paragraph)document.Blocks[0]).Runs.Should().Contain(run => run.FootnoteId == 7); break;
            case "grouped-header-textbox":
                var group = document.Header!.Paragraphs.Single().Runs.Single(run => run.DrawingGroup is not null).DrawingGroup!;
                group.Children.Should().HaveCount(2); group.Children[0].Should().BeOfType<Shape>();
                var nested = group.Children[1].Should().BeOfType<DrawingGroup>().Subject;
                nested.Children.Should().ContainSingle().Which.Should().BeOfType<Shape>();
                group.WidthPt.Should().BeApproximately(240, 0.001); group.HeightPt.Should().BeApproximately(150, 0.001);
                group.ChildOffsets[1].X.Should().BeApproximately(30, 0.001); group.ChildOffsets[1].Y.Should().BeApproximately(20, 0.001);
                nested.WidthPt.Should().BeApproximately(128, 0.001); nested.HeightPt.Should().BeApproximately(76, 0.001);
                nested.ChildOffsets.Should().ContainSingle().Which.Should().Be((0.0, 0.0));
                var shape = (Shape)nested.Children[0]; shape.WidthPt.Should().BeApproximately(100, 0.001);
                shape.HeightPt.Should().BeApproximately(50, 0.001); shape.TextParagraphs.Should().ContainSingle().Which
                    .Should().BeSameAs(Target(document, surface)); break;
        }
    }
    private static object[] GroupedShapeOwners(TextDocument document)
    {
        var outer = document.Header!.Paragraphs.Single().Runs.Single(run => run.DrawingGroup is not null).DrawingGroup!;
        var inner = (DrawingGroup)outer.Children[1];
        return [outer, inner, (Shape)inner.Children[0]];
    }
    private static void AssertPending(Paragraph paragraph, string? priorStyle)
    {
        paragraph.StyleId.Should().Be("Current"); AssertFormat(paragraph.Formatting, current: true);
        paragraph.ParagraphFormatRevision.Should().NotBeNull();
        var revision = paragraph.ParagraphFormatRevision!; revision.Author.Should().Be(Author); revision.DateXml.Should().Be(Date);
        revision.PreviousStyle.Should().NotBeNull(); revision.PreviousStyle!.StyleId.Should().Be(priorStyle);
        AssertFormat(revision.PreviousParagraphFormatting, current: false);
    }
    private static void AssertFormat(ParagraphFormatting format, bool current)
    {
        format.Alignment.Should().Be(current ? TextAlignment.Center : TextAlignment.Left);
        format.SpaceAfterPt.Should().Be(current ? 24 : 6); format.SpaceAfterIsSet.Should().BeTrue();
        format.TabStops.Should().ContainSingle().Which.PositionPt.Should().Be(current ? 72 : 18);
    }
    private static void AssertSentinels(Paragraph paragraph)
    {
        var run = paragraph.Runs.Single(); run.Text.Should().Be(Token); run.StyleId.Should().Be("Emphasis");
        run.Revision.Should().Be(RevisionKind.Deleted); run.RevisionAuthor.Should().Be("Run sentinel"); run.RevisionDateXml.Should().Be("2026-01-04T00:00:00Z");
        run.FormatRevision.Should().NotBeNull(); run.FormatRevision!.Author.Should().Be("Run format sentinel");
        run.FormatRevision.DateXml.Should().Be("2026-01-05T00:00:00Z"); run.FormatRevision.PreviousFormatting.Italic.Should().BeTrue();
        paragraph.MarkRevision.Should().Be(RevisionKind.Inserted); paragraph.MarkRevisionAuthor.Should().Be("Mark sentinel");
        paragraph.MarkRevisionDateXml.Should().Be("2026-01-03T00:00:00Z");
    }
    private static void AssertOther(TextDocument document)
    {
        var other = (Paragraph)document.Blocks[0]; other.Runs[0].Text.Should().Be("BODY_TRAP"); other.StyleId.Should().Be("OtherCurrent");
        other.ParagraphFormatRevision.Should().NotBeNull(); other.ParagraphFormatRevision!.Author.Should().Be("Other properties");
        other.ParagraphFormatRevision.PreviousStyle!.StyleId.Should().Be("OtherPrior");
    }
    private static RevisionEntry PropertiesEntry(TextDocument document, Paragraph paragraph)
    {
        var rows = RevisionList.Enumerate(document).Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties
            && ReferenceEquals(entry.Paragraph, paragraph)).ToArray();
        rows.Should().ContainSingle("fresh persistence/topology must precede actual source-owned review admission"); return rows[0];
    }
    private static void AssertRawProperties(byte[] bytes, bool pending, string? style, string? priorStyle, bool expectedCurrent = true)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        var paragraphs = zip.Entries.Where(entry => entry.FullName.StartsWith("word/", StringComparison.Ordinal)
            && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).SelectMany(entry =>
            { using var stream = entry.Open(); return XDocument.Load(stream).Descendants(W + "p").ToArray(); });
        var paragraph = paragraphs.Single(p => p.Elements(W + "del").SelectMany(change => change.Descendants(W + "delText")).Any(text => text.Value == Token));
        var properties = paragraph.Element(W + "pPr")!;
        ((string?)properties.Element(W + "pStyle")?.Attribute(W + "val")).Should().Be(style);
        AssertRawFormat(properties, expectedCurrent);
        if (!pending) properties.Element(W + "pPrChange").Should().BeNull();
        else
        {
            var change = properties.Element(W + "pPrChange"); change.Should().NotBeNull();
            ((string?)change!.Attribute(W + "author")).Should().Be(Author); ((string?)change.Attribute(W + "date")).Should().Be(Date);
            var previous = change.Element(W + "pPr"); previous.Should().NotBeNull();
            ((string?)previous!.Element(W + "pStyle")?.Attribute(W + "val")).Should().Be(priorStyle);
            AssertRawFormat(previous, current: false);
        }
    }
    private static void AssertRawFormat(XElement properties, bool current)
    {
        ((string?)properties.Element(W + "jc")?.Attribute(W + "val")).Should().Be(current ? "center" : "left");
        ((string?)properties.Element(W + "spacing")?.Attribute(W + "after")).Should().Be(current ? "480" : "120");
        ((string?)properties.Element(W + "tabs")?.Elements(W + "tab").Single().Attribute(W + "pos")).Should().Be(current ? "1440" : "360");
    }
    private static byte[] Write(TextDocument document, bool preserveOpaque = false)
    {
        using var bytes = new MemoryStream(); Adapter(preserveOpaque).Save(document, bytes); var output = bytes.ToArray();
        using var zip = new ZipArchive(new MemoryStream(output, writable: false), ZipArchiveMode.Read);
        foreach (var name in new[] { "docProps/core.xml", "docProps/app.xml" })
            if (zip.GetEntry(name) is { } entry)
            {
                using var stream = entry.Open(); XDocument.Load(stream).Descendants().Where(element => element.Name.LocalName is
                    "creator" or "lastModifiedBy" or "Company" or "Manager" or "HyperlinkBase")
                    .Should().OnlyContain(element => string.IsNullOrWhiteSpace(element.Value));
            }
        return output;
    }
    private static TextDocument Read(byte[] bytes, bool preserveOpaque = false, bool orderedHeader = false)
    {
        using var input = new MemoryStream(bytes, writable: false);
        return (orderedHeader ? DocxFileAdapter.Docx(HeaderFooterImportMode.StrictOrdered) : Adapter(preserveOpaque)).Load(input);
    }
    private static DocxFileAdapter Adapter(bool preserveOpaque) => preserveOpaque
        ? DocxFileAdapter.Docx(HeaderFooterImportMode.SupportedOrderedOrPreserveSource) : DocxFileAdapter.Docx();
    private static byte[] ReadEntry(byte[] bytes, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        using var source = zip.GetEntry(name)!.Open(); using var output = new MemoryStream(); source.CopyTo(output); return output.ToArray();
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
