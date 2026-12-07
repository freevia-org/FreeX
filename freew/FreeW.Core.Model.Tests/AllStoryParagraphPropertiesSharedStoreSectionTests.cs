namespace FreeW.Core.Model.Tests;

public sealed class AllStoryParagraphPropertiesSharedStoreSectionTests
{
    [Fact]
    public void AuthoredSectionSharingFinalStoreStillPinsItsOriginalSectionIdentity()
    {
        var document = new TextDocument();
        var previous = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true };
        var current = previous with { SpaceAfterPt = 24 };
        var revision = new ParagraphFormatRevision(previous, "Review source", "2026-01-01T00:00:00Z") { PreviousStyle = new("Normal") };
        var source = new Paragraph("Shared header source") { StyleId = "Heading1", Formatting = current, ParagraphFormatRevision = revision };
        var sourceRun = source.Runs.Single(); var runFormat = sourceRun.Formatting;
        var story = HeaderFooter.FromOrderedBlocks([source]); var store = document.FinalSectionHeadersFooters;
        store.Header = story;
        var original = new Section(new PageSettings()) { HeadersFooters = store };
        var boundary = new Paragraph("Section boundary") { SectionBreak = original }; document.Blocks.Add(boundary);
        document.Blocks.Add(new Paragraph("Final section body"));
        story.EnsureValidStructure(); HeaderFooter.ValidateOrderedDocumentOwnership(document);
        document.Sections.Should().HaveCount(2); document.Sections[0].Should().BeSameAs(original);
        document.Sections[0].HeadersFooters.Should().BeSameAs(store); document.Sections[1].HeadersFooters.Should().BeSameAs(store);
        var entry = RevisionList.Enumerate(document).Should().ContainSingle(item => item.Target == RevisionEntryTarget.ParagraphProperties).Which;
        entry.Paragraph.Should().BeSameAs(source); RevisionList.IsCurrent(document, entry).Should().BeTrue();
        var commands = new DocumentCommandBus(new Context(document)); var before = commands.GetCommittedState(); var changed = 0;
        commands.Changed += () => changed++; var receipts = new List<DocumentCommittedTransition>();
        using var observer = commands.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);

        var replacement = new Section(original.Page, original.BreakKind) { HeadersFooters = store };
        replacement.Should().NotBeSameAs(original); replacement.Page.Should().BeSameAs(original.Page);
        replacement.BreakKind.Should().Be(original.BreakKind); boundary.SectionBreak = replacement;
        RevisionList.IsCurrent(document, entry).Should().BeFalse();
        RevisionResolutionCoordinator.Reject(commands, document, entry).Should().BeFalse();
        source.ParagraphFormatRevision.Should().BeSameAs(revision); source.Formatting.Should().BeSameAs(current); source.StyleId.Should().Be("Heading1");
        source.Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRun); sourceRun.Formatting.Should().BeSameAs(runFormat);
        boundary.SectionBreak.Should().BeSameAs(replacement); replacement.HeadersFooters.Should().BeSameAs(store);
        document.FinalSectionHeadersFooters.Should().BeSameAs(store); store.Header.Should().BeSameAs(story);
        story.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(source);
        commands.GetCommittedState().Identity.Should().Be(before.Identity); commands.CanUndo.Should().BeFalse(); commands.CanRedo.Should().BeFalse();
        changed.Should().Be(0); receipts.Should().BeEmpty();

        var fresh = RevisionList.Enumerate(document).Should().ContainSingle(item => item.Target == RevisionEntryTarget.ParagraphProperties).Which;
        RevisionList.IsCurrent(document, fresh).Should().BeTrue(); RevisionList.IsSameTarget(entry, fresh).Should().BeFalse();
        RevisionResolutionCoordinator.Accept(commands, document, fresh).Should().BeTrue(); source.ParagraphFormatRevision.Should().BeNull();
        source.Formatting.Should().BeSameAs(current); source.StyleId.Should().Be("Heading1");
        commands.Undo().Should().BeTrue(); source.ParagraphFormatRevision.Should().BeSameAs(revision);
        boundary.SectionBreak.Should().BeSameAs(replacement);

        boundary.SectionBreak = original; RevisionList.IsCurrent(document, entry).Should().BeTrue(); RevisionList.IsCurrent(document, fresh).Should().BeFalse();
        RevisionResolutionCoordinator.Reject(commands, document, entry).Should().BeTrue();
        source.ParagraphFormatRevision.Should().BeNull(); source.Formatting.Should().BeSameAs(previous); source.StyleId.Should().Be("Normal");
        commands.Undo().Should().BeTrue(); source.ParagraphFormatRevision.Should().BeSameAs(revision); source.Formatting.Should().BeSameAs(current); source.StyleId.Should().Be("Heading1");
        commands.Redo().Should().BeTrue(); source.ParagraphFormatRevision.Should().BeNull(); source.Formatting.Should().BeSameAs(previous); source.StyleId.Should().Be("Normal");
        boundary.SectionBreak.Should().BeSameAs(original); source.Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRun); sourceRun.Formatting.Should().BeSameAs(runFormat);
        original.HeadersFooters.Should().BeSameAs(store); store.Header.Should().BeSameAs(story); changed.Should().Be(5);
        receipts.Select(receipt => receipt.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
