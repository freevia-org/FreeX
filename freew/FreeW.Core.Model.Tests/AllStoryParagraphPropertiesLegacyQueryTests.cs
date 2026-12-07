namespace FreeW.Core.Model.Tests;

// Query-only compatibility: invalid NEW properties authority must not suppress or throw over
// the existing run/mark stream. Mutation validation remains an independent, strict contract.
public sealed class AllStoryParagraphPropertiesLegacyQueryTests
{
    [Fact]
    public void BodyAndOrderedHeaderAliasKeepsLegacyOccurrencesWithoutGrantingPropertiesAuthority()
    {
        var document = new TextDocument(); var source = Source(); var run = source.Runs.Single();
        var revision = source.ParagraphFormatRevision; var formatting = source.Formatting;
        var story = HeaderFooter.FromOrderedBlocks([source]); story.EnsureValidStructure();
        document.Blocks.Add(source); document.FinalSectionHeadersFooters.Header = story;
        Action ownership = () => HeaderFooter.ValidateOrderedDocumentOwnership(document);
        ownership.Should().Throw<HeaderFooterIntegrityException>();

        var entries = RevisionList.Enumerate(document);
        entries.Select(entry => entry.Target).Should().Equal(RevisionEntryTarget.Run, RevisionEntryTarget.ParagraphMark,
            RevisionEntryTarget.Run, RevisionEntryTarget.ParagraphMark);
        entries.Select(entry => entry.BlockIndex).Should().Equal(0, 0, 1, 1);
        entries.Should().OnlyContain(entry => ReferenceEquals(entry.Paragraph, source));
        entries.Where(entry => entry.Target == RevisionEntryTarget.Run).Should().OnlyContain(entry => ReferenceEquals(entry.Run, run));
        entries.Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties).Should().BeEmpty();
        TrackChanges.HasRevisions(document).Should().BeTrue();
        source.ParagraphFormatRevision.Should().BeSameAs(revision); source.Formatting.Should().BeSameAs(formatting);
        source.StyleId.Should().Be("Heading1"); source.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
        run.Revision.Should().Be(RevisionKind.Inserted); source.MarkRevision.Should().Be(RevisionKind.Deleted);
        document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(source);
        document.FinalSectionHeadersFooters.Header.Should().BeSameAs(story); story.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(source);
    }

    [Fact]
    public void CyclicGroupKeepsLegacyBodyRowsAndDoesNotExpandTheRevisionQueryScope()
    {
        var document = new TextDocument(); var source = Source(); var run = source.Runs.Single();
        var properties = source.ParagraphFormatRevision; var formatting = source.Formatting;
        var grouped = Source(); var groupedRevision = grouped.ParagraphFormatRevision;
        var shape = new Shape(ShapeKind.TextBox, 120, 40, "#FFFFFF"); shape.TextParagraphs.Add(grouped);
        var group = new DrawingGroup(); group.Children.Add(shape); group.Children.Add(group);
        var anchor = Run.FromDrawingGroup(group); source.Runs.Add(anchor); document.Blocks.Add(source);

        var entries = RevisionList.Enumerate(document);
        entries.Select(entry => entry.Target).Should().Equal(RevisionEntryTarget.Run, RevisionEntryTarget.ParagraphMark);
        entries.Should().OnlyContain(entry => ReferenceEquals(entry.Paragraph, source) && entry.BlockIndex == 0);
        entries[0].Run.Should().BeSameAs(run); entries[1].Run.Should().BeNull();
        entries.Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties).Should().BeEmpty();
        TrackChanges.HasRevisions(document).Should().BeTrue();
        source.Formatting.Should().BeSameAs(formatting); source.ParagraphFormatRevision.Should().BeSameAs(properties);
        source.Runs.Should().Equal(run, anchor); source.MarkRevision.Should().Be(RevisionKind.Deleted);
        grouped.ParagraphFormatRevision.Should().BeSameAs(groupedRevision); grouped.StyleId.Should().Be("Heading1");
        group.Children.Should().Equal(shape, group); shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(grouped);

        // The old query ignores groups completely, even when they carry actual imported pPr.
        // Force its no-legacy-revision fallback too; it must not throw or invent new authority.
        var unmarkedDocument = new TextDocument(); var host = new Paragraph("Unmarked body");
        host.Runs.Add(Run.FromDrawingGroup(group)); unmarkedDocument.Blocks.Add(host);
        TrackChanges.HasRevisions(unmarkedDocument).Should().BeFalse(); RevisionList.Enumerate(unmarkedDocument).Should().BeEmpty();
        grouped.ParagraphFormatRevision.Should().BeSameAs(groupedRevision); group.Children.Should().Equal(shape, group);
        host.PlainText.Should().Be("Unmarked body");
    }

    private static Paragraph Source()
    {
        var previous = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true };
        var paragraph = new Paragraph("Legacy source")
        {
            StyleId = "Heading1", Formatting = previous with { SpaceAfterPt = 24 },
            ParagraphFormatRevision = new(previous, "Review source", "2026-01-01T00:00:00Z") { PreviousStyle = new("Normal") },
            MarkRevision = RevisionKind.Deleted,
        };
        paragraph.Runs.Single().Revision = RevisionKind.Inserted; return paragraph;
    }
}
