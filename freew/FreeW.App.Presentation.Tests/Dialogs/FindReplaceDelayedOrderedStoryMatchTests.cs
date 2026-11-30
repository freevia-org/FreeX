using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceDelayedOrderedStoryMatchTests
{
    private static readonly FindReplaceSearchOptions Options = new();
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document { get; } = document; }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MatchFollowsTheOriginalSourceAfterAnEarlierRootWasInserted(bool nested, bool objectMark)
    {
        var fixture = Build(nested, objectMark);
        var request = Request(objectMark);
        var match = FindReplaceStoryPlanner.FindNext(fixture.Document, request.ToSearchRequest())!;
        var originalText = fixture.Target.PlainText;
        var earlier = new Paragraph("earlier");
        fixture.Story.PrepareSplice(fixture.Story.RootRange(0, 0), [earlier]).Apply();

        var replacement = FindReplaceStoryPlanner.PlanReplacement(fixture.Document, match, request);
        replacement.Command.Should().NotBeNull();
        replacement.Command!.Apply(new Context(fixture.Document));

        earlier.PlainText.Should().Be("earlier");
        fixture.Target.PlainText.Should().Be(objectMark ? "A[x]B" : "dog");
        replacement.Command.Revert(new Context(fixture.Document));
        fixture.Target.PlainText.Should().Be(originalText);
        fixture.Story.EnsureValidStructure();
    }

    [Theory]
    [InlineData("slot")]
    [InlineData("row")]
    [InlineData("cell")]
    public void PlanningAStoredMatchRefusesReplacedSlotOrEqualValuedGroup(string drift)
    {
        var fixture = Build(true, false);
        if (drift != "slot") Assign(fixture, drift, Control());
        var match = FindReplaceStoryPlanner.FindNext(fixture.Document, Request(false).ToSearchRequest())!;
        if (drift == "slot") fixture.Document.Header = HeaderFooter.FromOrderedBlocks([new Paragraph("cat")]);
        else Assign(fixture, drift, Control());
        var replacementStory = fixture.Document.Header!;

        Action action = () => FindReplaceStoryPlanner.PlanReplacement(fixture.Document, match, Request(false));

        action.Should().Throw<HeaderFooterIntegrityException>();
        fixture.Target.PlainText.Should().Be("cat"); replacementStory.PlainText.Should().Contain("cat");
        fixture.Story.EnsureValidStructure(); replacementStory.EnsureValidStructure();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IsCurrentChecksTheOriginalSourceRatherThanItsOldOrdinal(bool replaceSlot)
    {
        var fixture = Build(false, false);
        var search = Request(false).ToSearchRequest();
        var match = FindReplaceStoryPlanner.FindNext(fixture.Document, search)!;
        if (replaceSlot) fixture.Document.Header = HeaderFooter.FromOrderedBlocks([new Paragraph("cat")]);
        else fixture.Story.PrepareSplice(fixture.Story.RootRange(0, 0), [new Paragraph("earlier")]).Apply();

        FindReplaceStoryPlanner.IsCurrent(fixture.Document, search, match).Should().Be(!replaceSlot);
    }

    private sealed record Fixture(TextDocument Document, HeaderFooter Story, Paragraph Target, Table? Outer);
    private static Fixture Build(bool nested, bool objectMark)
    {
        var target = new Paragraph("cat");
        if (objectMark)
        {
            target.Runs.Clear(); target.Runs.Add(new Run("A"));
            target.Runs.Add(Run.FromImage(new InlineImage([1, 2, 3], 10, 10))); target.Runs.Add(new Run("B"));
        }
        Table? outer = null; Block root = target;
        if (nested)
        {
            var inner = Table.Create(1, 1); inner.Rows[0].Cells[0].Paragraphs[0] = target;
            outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0];
            cell.NestedTables.Add(inner); cell.NestedTableParagraphOffsets.Add(0);
            cell.Paragraphs[0] = new Paragraph("after nested"); root = outer;
        }
        var story = HeaderFooter.FromOrderedBlocks([root]);
        var document = new TextDocument { Header = story }; document.Blocks.Add(new Paragraph("Body"));
        return new(document, story, target, outer);
    }
    private static FindReplaceReplaceRequest Request(bool objectMark) =>
        new(objectMark ? "^g" : "cat", objectMark ? "[x]" : "dog", Options);
    private static TableContentControl Control() =>
        new(new ContentControl(ContentControlKind.RichText, Tag: "group", LockMode: ContentControlLockMode.Unlocked));
    private static void Assign(Fixture fixture, string drift, TableContentControl control)
    {
        var outer = fixture.Outer!;
        var request = drift == "row"
            ? fixture.Story.SetRowContentControlRequest(fixture.Story.ResolveTable(outer), 0, 1, control)
            : fixture.Story.SetCellContentControlRequest(fixture.Story.ResolveRow(outer.Rows[0]), 0, 1, control);
        fixture.Story.PrepareBatch([request]).Apply();
    }
}
