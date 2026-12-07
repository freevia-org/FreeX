namespace FreeW.Core.Model.Tests;

public sealed class SelectiveParagraphRevisionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActualTrackedStyleOrDirectPropertiesProduceOneParagraphFormattingEntry(bool styleOnly)
    {
        var document = new TextDocument { TrackRevisions = true, DoNotTrackFormatting = false };
        var paragraph = new Paragraph("Review paragraph") { StyleId = "Normal" }; document.Blocks.Add(paragraph);
        var bus = new DocumentCommandBus(new Context(document)); var run = paragraph.Runs.Single();
        bus.Execute(styleOnly ? new SetParagraphStyleCommand(0, "Heading1")
            : new SetParagraphFormattingCommand(0, paragraph.Formatting with { SpaceAfterPt = 24, SpaceAfterIsSet = true }));
        paragraph.ParagraphFormatRevision.Should().NotBeNull();
        var entry = ParagraphEntry(document, paragraph);
        entry.Kind.Should().Be(RevisionEntryKind.Formatting); entry.Run.Should().BeNull();
        entry.Author.Should().Be("Review source"); entry.DateXml.Should().NotBeNullOrWhiteSpace();
        entry.Paragraph.Should().BeSameAs(paragraph); paragraph.Runs.Single().Should().BeSameAs(run);
        RevisionList.Enumerate(document).Should().ContainSingle();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectivePropertiesLeaveSimultaneousRunAndMarkRevisionsUntouched(bool accept)
    {
        var (document, paragraph, context, bus) = Create(); var run = paragraph.Runs.Single();
        paragraph.MarkRevision = RevisionKind.Inserted; paragraph.MarkRevisionAuthor = "Mark source";
        run.Revision = RevisionKind.Deleted; run.RevisionAuthor = "Run source";
        var runRevision = new FormatRevision(RunFormatting.Default, "Run format source", "2026-01-01T00:00:00Z");
        run.FormatRevision = runRevision; var rawRunFormat = run.Formatting;
        var entry = ParagraphEntry(document, paragraph); var revision = paragraph.ParagraphFormatRevision;
        RevisionList.Enumerate(document).Should().HaveCount(4);
        RevisionList.Enumerate(document).Where(e => e.Run is null).Select(e => e.Kind)
            .Should().BeEquivalentTo(new[] { RevisionEntryKind.Insertion, RevisionEntryKind.Formatting });
        (accept ? RevisionResolutionCoordinator.Accept(bus, document, entry)
            : RevisionResolutionCoordinator.Reject(bus, document, entry)).Should().BeTrue();
        paragraph.ParagraphFormatRevision.Should().BeNull(); paragraph.StyleId.Should().Be(accept ? "Heading1" : "Normal");
        run.Revision.Should().Be(RevisionKind.Deleted); run.FormatRevision.Should().BeSameAs(runRevision);
        run.Formatting.Should().BeSameAs(rawRunFormat); paragraph.MarkRevision.Should().Be(RevisionKind.Inserted);
        document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(paragraph); paragraph.Runs.Single().Should().BeSameAs(run);
        RevisionList.Enumerate(document).Should().HaveCount(3);
        bus.Undo().Should().BeTrue(); paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
        paragraph.StyleId.Should().Be("Heading1"); paragraph.MarkRevision.Should().Be(RevisionKind.Inserted);
        bus.Redo().Should().BeTrue(); paragraph.ParagraphFormatRevision.Should().BeNull();
        run.Revision.Should().Be(RevisionKind.Deleted); run.FormatRevision.Should().BeSameAs(runRevision);
        paragraph.MarkRevision.Should().Be(RevisionKind.Inserted);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ResolutionAndHistoryPreserveLegacyUnknownVersusCapturedAbsence(bool accept, bool capturedNull)
    {
        var (document, paragraph, _, bus) = Create(); var current = paragraph.Formatting;
        var revision = paragraph.ParagraphFormatRevision! with { PreviousStyle = capturedNull ? new ParagraphStyleSnapshot(null) : null };
        paragraph.ParagraphFormatRevision = revision; var previous = revision.PreviousParagraphFormatting;
        var entry = ParagraphEntry(document, paragraph);
        (accept ? RevisionResolutionCoordinator.Accept(bus, document, entry)
            : RevisionResolutionCoordinator.Reject(bus, document, entry)).Should().BeTrue();
        paragraph.StyleId.Should().Be(accept || !capturedNull ? "Heading1" : null);
        paragraph.Formatting.Should().BeSameAs(accept ? current : previous); paragraph.ParagraphFormatRevision.Should().BeNull();
        bus.Undo().Should().BeTrue(); paragraph.StyleId.Should().Be("Heading1");
        paragraph.Formatting.Should().BeSameAs(current); paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
        bus.Redo().Should().BeTrue(); paragraph.ParagraphFormatRevision.Should().BeNull();
        paragraph.StyleId.Should().Be(accept || !capturedNull ? "Heading1" : null);
    }

    [Theory]
    [InlineData("different-revision")]
    [InlineData("equal-revision")]
    [InlineData("removed-revision")]
    [InlineData("replacement-paragraph")]
    [InlineData("reparented")]
    [InlineData("foreign-document")]
    [InlineData("old-slot")]
    [InlineData("current-style")]
    [InlineData("current-format")]
    [InlineData("current-tabs")]
    [InlineData("previous-tabs")]
    public void StaleEntryCannotResolveAReplacementOrMutatedSource(string mutation)
    {
        var (document, paragraph, context, bus) = Create(); var entry = ParagraphEntry(document, paragraph);
        var revision = paragraph.ParagraphFormatRevision!; var originalFormat = paragraph.Formatting;
        var run = paragraph.Runs.Single();
        switch (mutation)
        {
            case "different-revision": paragraph.ParagraphFormatRevision = revision with { Author = "Replacement" }; break;
            case "equal-revision": paragraph.ParagraphFormatRevision = revision with { }; break;
            case "removed-revision": paragraph.ParagraphFormatRevision = null; break;
            case "replacement-paragraph": document.Blocks[0] = DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve); break;
            case "reparented":
                document.Blocks.Clear(); var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
                table.Rows[0].Cells[0].Paragraphs.Add(paragraph); document.Blocks.Add(table); break;
            case "foreign-document":
                var foreign = new TextDocument(); foreign.Blocks.Add(paragraph); context.Document = foreign; break;
            case "old-slot": document.Blocks.Insert(0, new Paragraph("Earlier")); break;
            case "current-style": paragraph.StyleId = "Quote"; break;
            case "current-format": paragraph.Formatting = paragraph.Formatting with { SpaceAfterPt = 42, SpaceAfterIsSet = true }; break;
            case "current-tabs": ((List<TabStop>)paragraph.Formatting.TabStops)[0] = new(72); break;
            case "previous-tabs": ((List<TabStop>)revision.PreviousParagraphFormatting.TabStops)[0] = new(72); break;
        }
        var actualRevision = paragraph.ParagraphFormatRevision; var actualStyle = paragraph.StyleId; var actualFormatting = paragraph.Formatting;
        var notifications = 0; bus.Changed += () => notifications++;
        RevisionResolutionCoordinator.Reject(bus, context.Document, entry).Should().BeFalse();
        paragraph.StyleId.Should().Be(actualStyle); paragraph.Formatting.Should().BeSameAs(actualFormatting);
        paragraph.ParagraphFormatRevision.Should().BeSameAs(actualRevision); paragraph.Runs.Single().Should().BeSameAs(run);
        run.Text.Should().Be("Review paragraph"); notifications.Should().Be(0); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
        if (mutation == "current-tabs") paragraph.Formatting.TabStops[0].PositionPt.Should().Be(72);
        if (mutation == "previous-tabs") revision.PreviousParagraphFormatting.TabStops[0].PositionPt.Should().Be(72);
        if (mutation == "replacement-paragraph")
        {
            var replacement = (Paragraph)document.Blocks[0]; replacement.StyleId.Should().Be("Heading1");
            replacement.ParagraphFormatRevision.Should().BeSameAs(revision);
        }
    }

    [Fact]
    public void UnrelatedAcceptedParagraphEditDoesNotRetargetOrInvalidateTheOriginalRevision()
    {
        var (document, paragraph, _, bus) = Create(); var other = new Paragraph("Unrelated"); document.Blocks.Add(other);
        var entry = ParagraphEntry(document, paragraph);
        var changed = other.Formatting with { SpaceAfterPt = 30, SpaceAfterIsSet = true };
        bus.Execute(new SetParagraphFormattingCommand(1, changed));
        RevisionResolutionCoordinator.Reject(bus, document, entry).Should().BeTrue();
        paragraph.StyleId.Should().Be("Normal"); paragraph.ParagraphFormatRevision.Should().BeNull();
        other.Formatting.Should().BeSameAs(changed); other.Runs.Single().Text.Should().Be("Unrelated");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExistingSevenPositionRunAndMarkEntriesRemainManualAndDeconstructable(bool mark)
    {
        var document = new TextDocument(); var paragraph = new Paragraph("Compatibility"); document.Blocks.Add(paragraph);
        var run = paragraph.Runs.Single();
        if (mark) paragraph.MarkRevision = RevisionKind.Inserted; else run.Revision = RevisionKind.Inserted;
        var entry = new RevisionEntry(0, RevisionEntryKind.Insertion, null, null,
            mark ? FormattingMarks.Pilcrow.ToString() : run.Text, paragraph, mark ? null : run);
        var (index, kind, author, date, text, source, selectedRun) = entry;
        index.Should().Be(0); kind.Should().Be(RevisionEntryKind.Insertion); author.Should().BeNull(); date.Should().BeNull();
        source.Should().BeSameAs(paragraph); selectedRun.Should().BeSameAs(mark ? null : run); text.Should().NotBeEmpty();
        var bus = new DocumentCommandBus(new Context(document));
        RevisionResolutionCoordinator.Accept(bus, document, entry).Should().BeTrue();
        paragraph.MarkRevision.Should().Be(RevisionKind.None); run.Revision.Should().Be(RevisionKind.None);
        bus.Undo().Should().BeTrue(); (mark ? paragraph.MarkRevision : run.Revision).Should().Be(RevisionKind.Inserted);
        bus.Redo().Should().BeTrue(); (mark ? paragraph.MarkRevision : run.Revision).Should().Be(RevisionKind.None);
    }

    private static RevisionEntry ParagraphEntry(TextDocument document, Paragraph paragraph)
    {
        var matches = RevisionList.Enumerate(document).Where(entry => ReferenceEquals(entry.Paragraph, paragraph)
            && entry.Kind == RevisionEntryKind.Formatting && entry.Run is null).ToArray();
        matches.Should().ContainSingle("an actual paragraph-properties revision must have its own review entry before selective resolution is exercised");
        return matches[0];
    }
    private static (TextDocument, Paragraph, Context, DocumentCommandBus) Create()
    {
        var document = new TextDocument();
        var old = ParagraphFormatting.Default with { TabStops = new List<TabStop> { new(18) } };
        var current = old with { SpaceAfterPt = 24, SpaceAfterIsSet = true, TabStops = new List<TabStop> { new(36) } };
        var paragraph = new Paragraph("Review paragraph") { StyleId = "Heading1", Formatting = current,
            ParagraphFormatRevision = new ParagraphFormatRevision(old, "Review source", "2026-01-01T00:00:00Z")
                { PreviousStyle = new("Normal") } };
        document.Blocks.Add(paragraph); var context = new Context(document);
        return (document, paragraph, context, new DocumentCommandBus(context));
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document { get; set; } = document;
        public string? RevisionAuthor => "Review source";
    }
}
