using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceOrderedStoryStructuralLockTests
{
    private static readonly FindReplaceSearchOptions Options = new();
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document { get; } = document;
    }
    private sealed record Fixture(TextDocument Document, HeaderFooter Story, Paragraph Target);

    [Theory]
    [InlineData("row", ContentControlLockMode.ContentLocked)]
    [InlineData("row", ContentControlLockMode.ControlAndContentLocked)]
    [InlineData("cell", ContentControlLockMode.ContentLocked)]
    [InlineData("cell", ContentControlLockMode.ControlAndContentLocked)]
    [InlineData("outer-row", ContentControlLockMode.ContentLocked)]
    [InlineData("outer-row", ContentControlLockMode.ControlAndContentLocked)]
    [InlineData("outer-cell", ContentControlLockMode.ContentLocked)]
    [InlineData("outer-cell", ContentControlLockMode.ControlAndContentLocked)]
    public void ContentLockedAncestorRefusesReplacementButTextRemainsSearchable(string owner, ContentControlLockMode mode)
    {
        var fixture = Build(owner, mode);
        var search = new FindReplaceSearchRequest("cat", Options);
        FindReplaceStoryPlanner.FindNext(fixture.Document, search)!.MatchedText.Should().Be("cat");
        FindReplaceDialogPlanner.CountMatches(fixture.Document, "cat", Options).Should().Be(1);
        var original = fixture.Target.Runs.ToArray();
        var commands = new List<IDocumentCommand>();

        Replace(fixture.Document, new FindReplaceReplaceRequest("cat", "dog", Options), commands).Should().Be(0);

        commands.Should().BeEmpty(); fixture.Target.PlainText.Should().Be("cat");
        fixture.Target.Runs.Should().Equal(original);
        FindReplaceStoryPlanner.FindNext(fixture.Document, search).Should().NotBeNull();
    }

    [Theory]
    [InlineData("format")]
    [InlineData("tracked")]
    [InlineData("object")]
    public void AncestorContentLockAlsoRefusesFormattingTrackedAndObjectReplacements(string operation)
    {
        var fixture = Build("cell", ContentControlLockMode.ContentLocked);
        var request = operation == "format"
            ? new FindReplaceReplaceRequest("cat", "", Options, ReplaceFormat: new FindFormat { Bold = true })
            : new FindReplaceReplaceRequest("cat", "dog", Options);
        if (operation == "object")
        {
            fixture.Target.Runs.Clear();
            fixture.Target.Runs.Add(new Run("A"));
            fixture.Target.Runs.Add(Run.FromImage(new InlineImage([1, 2, 3], 10, 10)));
            fixture.Target.Runs.Add(new Run("B"));
            request = new FindReplaceReplaceRequest("^g", "[x]", Options);
        }
        var originalText = fixture.Target.PlainText; var originalRuns = fixture.Target.Runs.ToArray();
        var commands = new List<IDocumentCommand>();
        var tracked = operation == "tracked" ? new FindReplaceRevisionContext("Reviewer", "2026-01-01T00:00:00Z") : null;

        Replace(fixture.Document, request, commands, tracked).Should().Be(0);

        commands.Should().BeEmpty(); fixture.Target.PlainText.Should().Be(originalText);
        fixture.Target.Runs.Should().Equal(originalRuns);
        fixture.Target.Runs.Should().OnlyContain(run => !run.Formatting.Bold && run.Revision == RevisionKind.None);
    }

    [Theory]
    [InlineData("outer-row", ContentControlLockMode.ContentLocked)]
    [InlineData("outer-cell", ContentControlLockMode.ControlAndContentLocked)]
    public void EditableInlineChildCannotOverrideItsStructuralAncestorForFormatOnlyReplacement(string owner, ContentControlLockMode mode)
    {
        var fixture = Build(owner, mode);
        var run = fixture.Target.Runs.Single();
        run.Control = new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.Unlocked);
        var commands = new List<IDocumentCommand>();

        Replace(fixture.Document, new FindReplaceReplaceRequest("cat", "", Options,
            ReplaceFormat: new FindFormat { Bold = true }), commands).Should().Be(0);

        run.Formatting.Bold.Should().BeFalse(); commands.Should().BeEmpty();
        run.Control.LockMode.Should().Be(ContentControlLockMode.Unlocked);
    }

    [Theory]
    [InlineData("row", ContentControlLockMode.NotSpecified)]
    [InlineData("row", ContentControlLockMode.Unlocked)]
    [InlineData("row", ContentControlLockMode.ControlLocked)]
    [InlineData("cell", ContentControlLockMode.NotSpecified)]
    [InlineData("cell", ContentControlLockMode.Unlocked)]
    [InlineData("cell", ContentControlLockMode.ControlLocked)]
    public void UnlockedAndControlOnlyLocksAllowContentReplacementAndOrdinaryUndo(string owner, ContentControlLockMode mode)
    {
        var fixture = Build(owner, mode);
        var commands = new List<IDocumentCommand>();
        Replace(fixture.Document, new FindReplaceReplaceRequest("cat", "dog", Options), commands).Should().Be(1);
        fixture.Target.PlainText.Should().Be("dog");
        commands.Should().ContainSingle().Which.Revert(new Context(fixture.Document));
        fixture.Target.PlainText.Should().Be("cat");
    }

    [Fact]
    public void ReplaceAllSkipsLockedMatchAndContinuesToUnlockedMatchWithoutChangingFindCounts()
    {
        var fixture = Build("row", ContentControlLockMode.ContentLocked);
        fixture.Story.PrepareSplice(fixture.Story.RootRange(1, 0), [new Paragraph("cat")]).Apply();
        FindReplaceDialogPlanner.CountMatches(fixture.Document, "cat", Options).Should().Be(2);
        var commands = new List<IDocumentCommand>();

        Replace(fixture.Document, new FindReplaceReplaceRequest("cat", "dog", Options), commands).Should().Be(1);

        fixture.Target.PlainText.Should().Be("cat");
        fixture.Story.Paragraphs.Last().PlainText.Should().Be("dog"); commands.Should().ContainSingle();
        FindReplaceDialogPlanner.CountMatches(fixture.Document, "cat", Options).Should().Be(1);
    }

    [Fact]
    public void DirectStoryReplacementAtUsesTheSameStructuralLockGate()
    {
        var fixture = Build("cell", ContentControlLockMode.ContentLocked);
        var replacement = FindReplaceStoryPlanner.PlanReplacementAt(fixture.Document, fixture.Target, 0, 3,
            new FindReplaceReplaceRequest("cat", "dog", Options));
        replacement.Should().NotBeNull(); replacement!.Value.Command.Should().BeNull();
        replacement.Value.Resume().Offset.Should().Be(3); fixture.Target.PlainText.Should().Be("cat");
    }

    [Theory]
    [InlineData(StoryHeaderFooterSlot.Header)]
    [InlineData(StoryHeaderFooterSlot.Footer)]
    [InlineData(StoryHeaderFooterSlot.FirstHeader)]
    [InlineData(StoryHeaderFooterSlot.FirstFooter)]
    [InlineData(StoryHeaderFooterSlot.EvenHeader)]
    [InlineData(StoryHeaderFooterSlot.EvenFooter)]
    public void EveryOrderedSlotUsesTheResolvedStructuralOwner(StoryHeaderFooterSlot slot)
    {
        var fixture = Build("cell", ContentControlLockMode.ContentLocked);
        fixture.Document.Header = null;
        SetSlot(fixture.Document.FinalSectionHeadersFooters, slot, fixture.Story);
        Replace(fixture.Document, new FindReplaceReplaceRequest("cat", "dog", Options), []).Should().Be(0);
        fixture.Target.PlainText.Should().Be("cat");
    }

    [Fact]
    public void NonfinalSectionUsesItsOwnStructuralOwner()
    {
        var fixture = Build("row", ContentControlLockMode.ContentLocked);
        fixture.Document.Header = null;
        var section = new Section(new PageSettings(), SectionBreakKind.NextPage);
        section.HeadersFooters.EvenFooter = fixture.Story;
        fixture.Document.Blocks.Insert(0, new Paragraph("Section") { SectionBreak = section });
        Replace(fixture.Document, new FindReplaceReplaceRequest("cat", "dog", Options), []).Should().Be(0);
        fixture.Target.PlainText.Should().Be("cat");
    }

    [Fact]
    public void StaleMatchDisplayMetadataCannotBypassTheCurrentlyResolvedOwner()
    {
        var fixture = Build("row", ContentControlLockMode.ContentLocked);
        var match = FindReplaceStoryPlanner.FindNext(fixture.Document, new FindReplaceSearchRequest("cat", Options))!;
        var staleMetadata = match with { StoryNumber = 999, Slot = StoryHeaderFooterSlot.Footer };
        var replacement = FindReplaceStoryPlanner.PlanReplacement(fixture.Document, staleMetadata,
            new FindReplaceReplaceRequest("cat", "dog", Options));
        replacement.Command.Should().BeNull(); fixture.Target.PlainText.Should().Be("cat");
    }

    [Fact]
    public void GlobalStoryOrdinalIsNotUsedAsALocalHeaderFooterParagraphIndex()
    {
        var fixture = Build("cell", ContentControlLockMode.ContentLocked);
        fixture.Document.Footer = fixture.Story;
        fixture.Document.Header = new HeaderFooter("Earlier story");
        var match = FindReplaceStoryPlanner.FindNext(fixture.Document, new FindReplaceSearchRequest("cat", Options))!;
        match.Address.Ordinal.Should().Be(1); match.Slot.Should().Be(StoryHeaderFooterSlot.Footer);
        Replace(fixture.Document, new FindReplaceReplaceRequest("cat", "dog", Options), []).Should().Be(0);
        fixture.Target.PlainText.Should().Be("cat");
    }

    [Fact]
    public void OrdinaryOrderedRootLegacyStoryAndNoteBehaviorIsUnchanged()
    {
        var document = new TextDocument { Header = HeaderFooter.FromOrderedBlocks([new Paragraph("cat")]), Footer = new HeaderFooter("cat") };
        document.Blocks.Add(new Paragraph("cat")); document.Footnotes[1] = new Footnote(1, "cat");
        Replace(document, new FindReplaceReplaceRequest("cat", "dog", Options), []).Should().Be(3);
        document.Header!.PlainText.Should().Be("dog"); document.Footer!.PlainText.Should().Be("dog");
        document.Footnotes[1].PlainText.Should().Be("dog"); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("cat");
    }

    [Fact]
    public void ControlOnlyAncestorAllowsAnEditableInlineChildFormattingChange()
    {
        var fixture = Build("row", ContentControlLockMode.ControlLocked);
        fixture.Target.Runs[0].Control = new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.Unlocked);
        var commands = new List<IDocumentCommand>();
        Replace(fixture.Document, new FindReplaceReplaceRequest("cat", "", Options,
            ReplaceFormat: new FindFormat { Bold = true }), commands).Should().Be(1);
        fixture.Target.Runs.Single().Formatting.Bold.Should().BeTrue();
        commands.Single().Revert(new Context(fixture.Document)); fixture.Target.Runs.Single().Formatting.Bold.Should().BeFalse();
    }

    private static int Replace(TextDocument document, FindReplaceReplaceRequest request, List<IDocumentCommand> commands,
        FindReplaceRevisionContext? tracked = null) => FindReplaceStoryPlanner.ReplaceAll(document, request, command =>
        {
            command.Apply(new Context(document)); commands.Add(command);
        }, tracked);

    private static Fixture Build(string owner, ContentControlLockMode mode)
    {
        var target = new Paragraph("cat");
        var inner = Table.Create(1, 1); inner.Rows[0].Cells[0].Paragraphs[0] = target;
        var table = inner;
        if (owner.StartsWith("outer-", StringComparison.Ordinal))
        {
            table = Table.Create(1, 1);
            table.Rows[0].Cells[0].NestedTables.Add(inner); table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
            table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("after nested");
            inner.Rows[0].RowContentControl = Control(ContentControlLockMode.Unlocked);
            inner.Rows[0].Cells[0].CellContentControl = Control(ContentControlLockMode.Unlocked);
        }
        if (owner is "row" or "outer-row") table.Rows[0].RowContentControl = Control(mode);
        else table.Rows[0].Cells[0].CellContentControl = Control(mode);
        var story = HeaderFooter.FromOrderedBlocks([table]);
        var document = new TextDocument { Header = story }; document.Blocks.Add(new Paragraph("Body"));
        return new(document, story, target);
    }

    private static TableContentControl Control(ContentControlLockMode mode) =>
        new(new ContentControl(ContentControlKind.RichText, LockMode: mode));

    private static void SetSlot(SectionHeadersFooters slots, StoryHeaderFooterSlot slot, HeaderFooter story)
    {
        switch (slot)
        {
            case StoryHeaderFooterSlot.Header: slots.Header = story; break;
            case StoryHeaderFooterSlot.Footer: slots.Footer = story; break;
            case StoryHeaderFooterSlot.FirstHeader: slots.FirstHeader = story; break;
            case StoryHeaderFooterSlot.FirstFooter: slots.FirstFooter = story; break;
            case StoryHeaderFooterSlot.EvenHeader: slots.EvenHeader = story; break;
            case StoryHeaderFooterSlot.EvenFooter: slots.EvenFooter = story; break;
        }
    }
}
