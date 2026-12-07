namespace FreeW.Core.Model.Tests;

public sealed class RevisionNavigationTargetTests
{
    [Theory]
    [InlineData("run")]
    [InlineData("format")]
    [InlineData("mark")]
    [InlineData("properties")]
    public void BodyPacketIsPureAndBindsOriginalRevisionRole(string role)
    {
        var document = new TextDocument(); var source = Revised(role); document.Blocks.Add(source);
        var entry = RevisionList.Enumerate(document).Single(); var formatting = source.Formatting;
        var run = source.Runs.Single(); var runFormat = run.Formatting;
        var packet = Required(document, entry);
        packet.Document.Should().BeSameAs(document); packet.Paragraph.Should().BeSameAs(source);
        packet.IsBody.Should().BeTrue(); packet.RootIndex.Should().Be(0); packet.TablePath.Should().BeEmpty();
        packet.IsCurrent(document).Should().BeTrue(); packet.IsCurrent(new TextDocument()).Should().BeFalse();
        source.Formatting = formatting with { SpaceBeforePt = 9 };
        // View-only admission is independent of an unrelated formatting value or editing permission.
        packet.IsCurrent(document).Should().BeTrue();
        source.Formatting = formatting;
        source.Runs.Single().Should().BeSameAs(run); run.Formatting.Should().BeSameAs(runFormat);
        RevisionList.Enumerate(document).Single().Target.Should().Be(entry.Target);
        RevisionList.Accept(document, entry).Should().BeTrue(); packet.IsCurrent(document).Should().BeFalse();
    }

    [Theory]
    [InlineData("run")]
    [InlineData("mark")]
    public void LegacyEqualityHashAndSevenFieldDeconstructionIgnoreNavigationStamp(string role)
    {
        var document = new TextDocument(); document.Blocks.Add(Revised(role));
        var first = RevisionList.Enumerate(document).Single(); var second = RevisionList.Enumerate(document).Single();
        var manual = new RevisionEntry(first.BlockIndex, first.Kind, first.Author, first.DateXml, first.Text, first.Paragraph, first.Run);
        first.Should().Be(second).And.Be(manual); first.GetHashCode().Should().Be(second.GetHashCode()).And.Be(manual.GetHashCode());
        var (index, kind, author, date, text, paragraph, run) = first;
        index.Should().Be(0); kind.Should().Be(first.Kind); author.Should().Be(first.Author); date.Should().Be(first.DateXml);
        text.Should().Be(first.Text); paragraph.Should().BeSameAs(first.Paragraph); run.Should().BeSameAs(first.Run);
        Required(document, manual).IsCurrent(document).Should().BeTrue();
    }

    [Theory]
    [InlineData("run")]
    [InlineData("mark")]
    [InlineData("properties")]
    public void WithEditsCannotReuseCapturedAuthority(string role)
    {
        var document = new TextDocument(); document.Blocks.Add(Revised(role));
        var entry = RevisionList.Enumerate(document).Single(); Required(document, entry);
        var other = Revised(role);
        RevisionList.ResolveNavigationTarget(document, entry with { Run = new Run(entry.Text) }).Should().BeNull();
        RevisionList.ResolveNavigationTarget(document, entry with { Paragraph = other }).Should().BeNull();
        RevisionList.ResolveNavigationTarget(document, entry with { BlockIndex = 99 }).Should().BeNull();
        RevisionList.ResolveNavigationTarget(document, entry with { Text = "tampered" }).Should().BeNull();
        RevisionList.ResolveNavigationTarget(document, entry with { Author = "other" }).Should().BeNull();
        RevisionList.ResolveNavigationTarget(document, entry with { DateXml = "other" }).Should().BeNull();
        RevisionList.ResolveNavigationTarget(document, entry with { Kind = RevisionEntryKind.Deletion }).Should().BeNull();
        RevisionList.ResolveNavigationTarget(document, entry with { Target = entry.Target == RevisionEntryTarget.ParagraphMark ? RevisionEntryTarget.Run : RevisionEntryTarget.ParagraphMark }).Should().BeNull();
        Required(document, entry).IsCurrent(document).Should().BeTrue();
    }

    [Fact]
    public void DuplicateBodyParagraphOccurrencesHaveIndependentPhysicalPaths()
    {
        var document = new TextDocument(); var source = Revised("run"); document.Blocks.Add(source); document.Blocks.Add(source);
        var entries = RevisionList.Enumerate(document); entries.Should().HaveCount(2);
        var first = Required(document, entries[0]); var second = Required(document, entries[1]);
        first.RootIndex.Should().Be(0); second.RootIndex.Should().Be(1);
        document.Blocks[0] = new Paragraph("Replacement");
        first.IsCurrent(document).Should().BeFalse(); second.IsCurrent(document).Should().BeTrue();
        RevisionList.ResolveNavigationTarget(document, entries[0]).Should().BeNull();
        Required(document, entries[1]).RootIndex.Should().Be(1);
    }

    [Fact]
    public void DuplicateRunOccurrencesHaveIndependentCapturedSlots()
    {
        var document = new TextDocument(); var source = Revised("run"); var run = source.Runs.Single(); source.Runs.Add(run); document.Blocks.Add(source);
        var entries = RevisionList.Enumerate(document); entries.Should().HaveCount(2);
        var first = Required(document, entries[0]); var second = Required(document, entries[1]);
        source.Runs[0] = new Run("replacement");
        first.IsCurrent(document).Should().BeFalse(); second.IsCurrent(document).Should().BeTrue();
    }

    [Fact]
    public void StampedMovedBodyEntryNeverFallsBackToItsOldOrdinal()
    {
        var document = new TextDocument(); var source = Revised("run"); document.Blocks.Add(source);
        var entry = RevisionList.Enumerate(document).Single(); var packet = Required(document, entry);
        document.Blocks.Insert(0, new Paragraph("before"));
        packet.IsCurrent(document).Should().BeFalse(); RevisionList.ResolveNavigationTarget(document, entry).Should().BeNull();
        Required(document, RevisionList.Enumerate(document).Single()).RootIndex.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedHeaderRowsKeepEachAuthoredDisplayAttachment(bool mark)
    {
        var document = new TextDocument(); var source = Revised(mark ? "mark" : "run");
        var story = new HeaderFooter(); story.Paragraphs.Add(source);
        var section = new Section(new PageSettings()); section.HeadersFooters.Header = story;
        document.Blocks.Add(new Paragraph("boundary") { SectionBreak = section });
        document.FinalSectionHeadersFooters.Header = story;
        var entries = RevisionList.Enumerate(document); entries.Should().HaveCount(2);
        var first = Required(document, entries[0]); var last = Required(document, entries[1]);
        first.HeaderFooter!.SectionIndex.Should().Be(0); first.HeaderFooter!.Section.Should().BeSameAs(section);
        last.HeaderFooter!.SectionIndex.Should().Be(1); last.HeaderFooter!.Section.Should().BeNull();
        first.HeaderFooter!.Story.Should().BeSameAs(story); last.HeaderFooter!.Story.Should().BeSameAs(story);
        var replacement = new Section(section.Page, section.BreakKind) { HeadersFooters = section.HeadersFooters };
        ((Paragraph)document.Blocks[0]).SectionBreak = replacement;
        first.IsCurrent(document).Should().BeFalse(); last.IsCurrent(document).Should().BeFalse();
        Required(document, RevisionList.Enumerate(document)[1]).HeaderFooter!.SectionIndex.Should().Be(1);
    }

    [Fact]
    public void ManualNonBodyEntryCannotAcquireAuthorityAndStaleHeaderCannotFallBack()
    {
        var document = new TextDocument(); var source = Revised("run"); var story = new HeaderFooter(); story.Paragraphs.Add(source);
        document.FinalSectionHeadersFooters.Header = story;
        var entry = RevisionList.Enumerate(document).Single(); var packet = Required(document, entry);
        var manual = new RevisionEntry(entry.BlockIndex, entry.Kind, entry.Author, entry.DateXml, entry.Text, source, entry.Run);
        RevisionList.ResolveNavigationTarget(document, manual).Should().BeNull();
        document.FinalSectionHeadersFooters.Header = null; document.Blocks.Add(source);
        packet.IsCurrent(document).Should().BeFalse(); RevisionList.ResolveNavigationTarget(document, entry).Should().BeNull();
        Required(document, manual).IsBody.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrderedNotePacketCarriesCanonicalOwnerAndNestedPhysicalTablePath(bool footnote)
    {
        var source = Revised("run"); var nested = TableWith(source); var outer = TableWith(new Paragraph("host"));
        var cell = outer.Rows[0].Cells[0]; cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(0);
        var document = new TextDocument();
        if (footnote) document.Footnotes.Add(7, Footnote.FromOrderedBlocks(7, [outer]));
        else document.Endnotes.Add(7, Endnote.FromOrderedBlocks(7, [outer]));
        var entry = RevisionList.Enumerate(document).Single(); var packet = Required(document, entry);
        packet.Note!.IsFootnote.Should().Be(footnote); packet.Note!.Id.Should().Be(7);
        packet.Note!.Address!.Paragraph.Should().BeSameAs(source); packet.TablePath.Should().HaveCount(2);
        packet.TablePath[0].Table.Should().BeSameAs(outer); packet.TablePath[1].Table.Should().BeSameAs(nested);
        packet.TablePath[0].NestedTableIndex.Should().BeNull(); packet.TablePath[1].NestedTableIndex.Should().Be(0);
        var old = cell.NestedTables[0]; cell.NestedTables[0] = TableWith(new Paragraph("foreign"));
        packet.IsCurrent(document).Should().BeFalse(); cell.NestedTables[0] = old;
        packet.IsCurrent(document).Should().BeTrue();
    }

    [Fact]
    public void BodyTableRouteCopiesLogicalAndPhysicalCoordinatesAndRejectsSpanChanges()
    {
        var source = Revised("mark"); var table = TableWith(source); var row = table.Rows[0]; row.GridBefore = 1;
        row.Cells.Insert(0, new TableCell()); row.Cells[0].Paragraphs.Add(new Paragraph("earlier")); row.Cells[0].GridSpan = 2;
        var document = new TextDocument(); document.Blocks.Add(table);
        var packet = Required(document, RevisionList.Enumerate(document).Single());
        packet.RootIndex.Should().Be(0); packet.TablePath.Should().ContainSingle();
        packet.TablePath[0].CellIndex.Should().Be(1); packet.TablePath[0].LogicalColumn.Should().Be(3);
        var collection = (IList<RevisionNavigationTableCell>)packet.TablePath;
        Action mutate = () => collection.Clear(); mutate.Should().Throw<NotSupportedException>();
        row.Cells[0].GridSpan = 3; packet.IsCurrent(document).Should().BeFalse(); packet.TablePath[0].LogicalColumn.Should().Be(3);
    }

    [Fact]
    public void GroupedPropertiesPacketHasFullChildChainAndDoesNotInventLegacyRows()
    {
        var source = Revised("properties"); var shape = new Shape(ShapeKind.TextBox, 100, 40, "#FFFFFF"); shape.TextParagraphs.Add(source);
        var inner = new DrawingGroup(); inner.Children.Add(shape); var outer = new DrawingGroup(); outer.Children.Add(inner);
        var anchorRun = Run.FromDrawingGroup(outer); var host = new Paragraph { Runs = { anchorRun } };
        var document = new TextDocument(); document.Blocks.Add(host);
        var entry = RevisionList.Enumerate(document).Single(); entry.Target.Should().Be(RevisionEntryTarget.ParagraphProperties);
        var packet = Required(document, entry); packet.Shape!.AnchorRun.Should().BeSameAs(anchorRun);
        packet.Shape!.ChildPath.Should().Equal(0, 0); packet.Shape!.Shape.Should().BeSameAs(shape);
        inner.Children[0] = new Shape(ShapeKind.TextBox, 100, 40, "#FFFFFF"); packet.IsCurrent(document).Should().BeFalse();
    }

    [Fact]
    public void HeaderShapePacketKeepsHostAndExplicitEmptyDirectChildPath()
    {
        var source = Revised("run"); var shape = new Shape(ShapeKind.TextBox, 100, 40, "#FFFFFF"); shape.TextParagraphs.Add(source);
        var host = new Paragraph { Runs = { Run.FromShape(shape) } }; var story = HeaderFooter.FromOrderedBlocks([host]);
        var document = new TextDocument(); document.FinalSectionHeadersFooters.FirstHeader = story;
        var packet = Required(document, RevisionList.Enumerate(document).Single());
        packet.HeaderFooter!.Slot.Should().Be(StoryHeaderFooterSlot.FirstHeader); packet.Shape!.ChildPath.Should().BeEmpty();
        packet.Shape!.AnchorParagraph.Should().BeSameAs(host); packet.Shape!.AnchorRunIndex.Should().Be(0);
    }

    [Fact]
    public void StoredNoteTextboxKeepsLegacyListingButHasNoNavigationSurface()
    {
        var source = Revised("run"); var shape = new Shape(ShapeKind.TextBox, 100, 40, "#FFFFFF"); shape.TextParagraphs.Add(source);
        var note = new Footnote(7); note.Content.Add(new Paragraph { Runs = { Run.FromShape(shape) } });
        var document = new TextDocument(); document.Footnotes.Add(7, note);
        var entry = RevisionList.Enumerate(document).Single(); entry.Paragraph.Should().BeSameAs(source);
        RevisionList.ResolveNavigationTarget(document, entry).Should().BeNull();
        source.Runs.Single().Revision.Should().Be(RevisionKind.Inserted);
    }

    [Fact]
    public void EarlierTableDoesNotTurnLegacyOrdinalIntoBodyRootIndex()
    {
        var document = new TextDocument(); var earlier = TableWith(new Paragraph("first"));
        earlier.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("second")); document.Blocks.Add(earlier);
        var source = Revised("properties"); document.Blocks.Add(source);
        var entry = RevisionList.Enumerate(document).Single(); entry.BlockIndex.Should().Be(2);
        Required(document, entry).RootIndex.Should().Be(1); entry.BlockIndex.Should().Be(2);
    }

    [Fact]
    public void LegacyHeaderTableDuplicateAliasesJoinTheirFullPhysicalProjection()
    {
        var source = Revised("run"); var table = TableWith(source); table.Rows[0].Cells[0].Paragraphs.Add(source);
        var story = new HeaderFooter { Table = table }; story.Paragraphs.Add(source); story.Paragraphs.Add(source);
        var document = new TextDocument(); document.FinalSectionHeadersFooters.Header = story;
        var entries = RevisionList.Enumerate(document); entries.Should().HaveCount(2);
        var first = Required(document, entries[0]); var second = Required(document, entries[1]);
        first.ParagraphIndex.Should().Be(0); second.ParagraphIndex.Should().Be(1);
        first.HeaderFooter!.DisplayParagraphIndex.Should().Be(0); second.HeaderFooter!.DisplayParagraphIndex.Should().Be(1);
        table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("replacement");
        first.IsCurrent(document).Should().BeFalse(); second.IsCurrent(document).Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void MixedCellOffsetsPreserveLegacyPhysicalOrderAndUnrelatedBodySentinel(int offset)
    {
        var first = new Paragraph("first"); var second = new Paragraph("second"); var nestedSource = Revised("run");
        var nested = TableWith(nestedSource); var outer = TableWith(first); var cell = outer.Rows[0].Cells[0];
        cell.Paragraphs.Add(second); cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(offset);
        var sentinel = Revised("mark"); var document = new TextDocument(); document.Blocks.Add(outer); document.Blocks.Add(sentinel);
        var legacy = TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.All,
            TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes | TextDocumentStoryTraversalOptions.IncludeNestedTables
            | TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs).ToArray();
        legacy.Should().Equal(first, second, nestedSource, sentinel);
        var entries = RevisionList.Enumerate(document); entries.Select(entry => entry.Paragraph).Should().Equal(nestedSource, sentinel);
        entries.Select(entry => entry.BlockIndex).Should().Equal(2, 3);
        var packet = Required(document, entries[0]); packet.RootIndex.Should().Be(0); packet.ParagraphIndex.Should().Be(0);
        packet.TablePath.Select(step => step.Table).Should().Equal(outer, nested);
        packet.TablePath[1].NestedTableIndex.Should().Be(0);
        var outside = Required(document, entries[1]); outside.RootIndex.Should().Be(1); outside.TablePath.Should().BeEmpty();
        packet.IsCurrent(document).Should().BeTrue(); outside.IsCurrent(document).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyNoteDuplicateParagraphsExposeIndexedOccurrencesWithoutOrderedAddress(bool footnote)
    {
        var source = Revised("run"); var document = new TextDocument();
        var foot = new Footnote(7); var end = new Endnote(7);
        var content = footnote ? foot.Content : end.Content; content.Add(source); content.Add(source);
        if (footnote) document.Footnotes.Add(7, foot); else document.Endnotes.Add(7, end);
        var entries = RevisionList.Enumerate(document); entries.Should().HaveCount(2);
        var first = Required(document, entries[0]); var second = Required(document, entries[1]);
        first.Note!.Address.Should().BeNull(); second.Note!.Address.Should().BeNull();
        first.Note!.LegacyParagraphIndex.Should().Be(0); second.Note!.LegacyParagraphIndex.Should().Be(1);
        first.RootIndex.Should().Be(0); second.RootIndex.Should().Be(1);
        if (footnote) first.Note!.Footnote.Should().BeSameAs(foot); else first.Note!.Endnote.Should().BeSameAs(end);
        content[0] = new Paragraph("replacement"); first.IsCurrent(document).Should().BeFalse(); second.IsCurrent(document).Should().BeTrue();
        RevisionList.ResolveNavigationTarget(document, entries[0]).Should().BeNull();
        Required(document, entries[1]).Note!.LegacyParagraphIndex.Should().Be(1);
    }

    [Theory]
    [InlineData(0, StoryHeaderFooterSlot.Header)]
    [InlineData(1, StoryHeaderFooterSlot.Footer)]
    [InlineData(2, StoryHeaderFooterSlot.EvenHeader)]
    [InlineData(3, StoryHeaderFooterSlot.EvenFooter)]
    [InlineData(4, StoryHeaderFooterSlot.FirstHeader)]
    [InlineData(5, StoryHeaderFooterSlot.FirstFooter)]
    public void EveryHeaderFooterSlotMapsExplicitlyAcrossEnumOrders(int authoredSlot, StoryHeaderFooterSlot expected)
    {
        var source = Revised("run"); var story = new HeaderFooter(); story.Paragraphs.Add(source);
        var document = new TextDocument(); var store = document.FinalSectionHeadersFooters;
        switch (authoredSlot)
        {
            case 0: store.Header = story; break; case 1: store.Footer = story; break;
            case 2: store.EvenHeader = story; break; case 3: store.EvenFooter = story; break;
            case 4: store.FirstHeader = story; break; case 5: store.FirstFooter = story; break;
        }
        var packet = Required(document, RevisionList.Enumerate(document).Single());
        packet.HeaderFooter!.Slot.Should().Be(expected); packet.HeaderFooter!.Story.Should().BeSameAs(story);
        packet.HeaderFooter!.Store.Should().BeSameAs(store); packet.HeaderFooter!.DisplayParagraphIndex.Should().Be(0);
    }

    [Fact]
    public void HeaderTableDisplayAliasReplacementCannotReusePhysicalSourcePacket()
    {
        var source = Revised("run"); var story = new HeaderFooter { Table = TableWith(source) }; story.Paragraphs.Add(source);
        var document = new TextDocument(); document.FinalSectionHeadersFooters.Header = story;
        var entry = RevisionList.Enumerate(document).Single(); var packet = Required(document, entry);
        var replacement = Revised("run"); story.Paragraphs[0] = replacement;
        packet.IsCurrent(document).Should().BeFalse(); RevisionList.ResolveNavigationTarget(document, entry).Should().BeNull();
        story.Table!.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(source); story.Paragraphs[0].Should().BeSameAs(replacement);
    }

    [Theory]
    [InlineData(false, "container")]
    [InlineData(true, "container")]
    [InlineData(false, "flat")]
    [InlineData(true, "flat")]
    public void UnrelatedInvalidOrderedNoteStructureRefusesWithoutThrowingOrRepair(bool footnote, string damage)
    {
        var source = Revised("run"); var sourceRun = source.Runs.Single(); var formatting = source.Formatting;
        var other = new Paragraph("other"); var unrelated = TableWith(other); var cell = unrelated.Rows[0].Cells[0];
        var document = new TextDocument(); List<Paragraph> aliases; NoteOrderedStory ordered;
        if (footnote)
        {
            var note = Footnote.FromOrderedBlocks(7, [source, unrelated]); document.Footnotes.Add(7, note);
            aliases = note.Content; ordered = note.OrderedStory!;
        }
        else
        {
            var note = Endnote.FromOrderedBlocks(7, [source, unrelated]); document.Endnotes.Add(7, note);
            aliases = note.Content; ordered = note.OrderedStory!;
        }
        var entry = RevisionList.Enumerate(document).Single(); var packet = Required(document, entry);
        packet.IsCurrent(document).Should().BeTrue(); packet.Note!.Address!.Paragraph.Should().BeSameAs(source);
        aliases.Should().Equal(source, other);
        var foreign = new Paragraph("foreign");
        if (damage == "container") cell.Paragraphs[0] = foreign; else aliases[1] = foreign;
        Action validate = () => ordered.EnsureValidStructure(); validate.Should().Throw<NoteStoryIntegrityException>();
        packet.IsCurrent(document).Should().BeFalse();
        RevisionNavigationTarget? result = packet;
        Action resolve = () => result = RevisionList.ResolveNavigationTarget(document, entry);
        resolve.Should().NotThrow(); result.Should().BeNull();
        // Queries keep both the original revision and the exact malformed fixture unchanged.
        source.Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRun);
        sourceRun.Revision.Should().Be(RevisionKind.Inserted); source.Formatting.Should().BeSameAs(formatting);
        aliases[0].Should().BeSameAs(source);
        aliases[1].Should().BeSameAs(damage == "flat" ? foreign : other);
        cell.Paragraphs[0].Should().BeSameAs(damage == "container" ? foreign : other);
    }

    private static RevisionNavigationTarget Required(TextDocument document, RevisionEntry entry)
    {
        var packet = RevisionList.ResolveNavigationTarget(document, entry); packet.Should().NotBeNull(); return packet!;
    }
    private static Paragraph Revised(string role)
    {
        var paragraph = new Paragraph("source"); var run = paragraph.Runs.Single();
        if (role == "run") { run.Revision = RevisionKind.Inserted; run.RevisionAuthor = "Review"; run.RevisionDateXml = "2026-01-01T00:00:00Z"; }
        if (role == "format") run.FormatRevision = new(RunFormatting.Default, "Review", "2026-01-01T00:00:00Z");
        if (role == "mark") { paragraph.MarkRevision = RevisionKind.Inserted; paragraph.MarkRevisionAuthor = "Review"; paragraph.MarkRevisionDateXml = "2026-01-01T00:00:00Z"; }
        if (role == "properties") paragraph.ParagraphFormatRevision = new(ParagraphFormatting.Default, "Review", "2026-01-01T00:00:00Z");
        return paragraph;
    }
    private static Table TableWith(Paragraph paragraph)
    {
        var table = new Table(); var row = new TableRow(); var cell = new TableCell(); cell.Paragraphs.Add(paragraph);
        row.Cells.Add(cell); table.Rows.Add(row); return table;
    }
}
