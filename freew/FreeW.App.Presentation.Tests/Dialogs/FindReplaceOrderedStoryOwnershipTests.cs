using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceOrderedStoryOwnershipTests
{
    private static readonly FindReplaceSearchOptions Options = new();
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document { get; } = document;
    }
    private sealed record Fixture(TextDocument Document, HeaderFooter Story, Paragraph Target, Table? Outer);

    [Theory]
    [InlineData(false, "apply")]
    [InlineData(false, "undo")]
    [InlineData(false, "redo")]
    [InlineData(true, "apply")]
    [InlineData(true, "undo")]
    [InlineData(true, "redo")]
    public void EarlierRootInsertionKeepsTheOriginalParagraphOwner(bool nested, string phase)
    {
        var fixture = Build(nested);
        var command = Plan(fixture);
        Prepare(command, fixture.Document, phase);
        var earlier = new Paragraph("earlier root");
        fixture.Story.PrepareSplice(fixture.Story.RootRange(0, 0), [earlier]).Apply();

        Act(command, fixture.Document, phase);

        earlier.PlainText.Should().Be("earlier root");
        fixture.Target.PlainText.Should().Be(phase == "undo" ? "cat" : "dog");
        fixture.Story.EnsureValidStructure();
    }

    [Theory]
    [InlineData("apply")]
    [InlineData("undo")]
    [InlineData("redo")]
    public void SlotReplacementRefusesBeforeTouchingEitherStory(string phase)
    {
        var fixture = Build(false);
        var command = Plan(fixture);
        Prepare(command, fixture.Document, phase);
        var replacement = HeaderFooter.FromOrderedBlocks([new Paragraph("replacement")]);
        fixture.Document.Header = replacement;
        var previous = fixture.Target.PlainText;

        Action action = () => Act(command, fixture.Document, phase);

        action.Should().Throw<HeaderFooterIntegrityException>();
        fixture.Target.PlainText.Should().Be(previous);
        replacement.PlainText.Should().Be("replacement");
        fixture.Story.EnsureValidStructure(); replacement.EnsureValidStructure();
    }

    [Theory]
    [InlineData(true, "apply")]
    [InlineData(true, "undo")]
    [InlineData(true, "redo")]
    [InlineData(false, "apply")]
    [InlineData(false, "undo")]
    [InlineData(false, "redo")]
    public void EqualValuedReplacementOfAncestorGroupRefusesTheOldOwner(bool rows, string phase)
    {
        var fixture = Build(true);
        var outer = fixture.Outer!;
        var original = Control();
        var assign = rows
            ? fixture.Story.SetRowContentControlRequest(fixture.Story.ResolveTable(outer), 0, 1, original)
            : fixture.Story.SetCellContentControlRequest(fixture.Story.ResolveRow(outer.Rows[0]), 0, 1, original);
        fixture.Story.PrepareBatch([assign]).Apply();
        var command = Plan(fixture);
        Prepare(command, fixture.Document, phase);
        var replace = rows
            ? fixture.Story.SetRowContentControlRequest(fixture.Story.ResolveTable(outer), 0, 1, Control())
            : fixture.Story.SetCellContentControlRequest(fixture.Story.ResolveRow(outer.Rows[0]), 0, 1, Control());
        fixture.Story.PrepareBatch([replace]).Apply();
        var before = fixture.Target.PlainText;

        Action action = () => Act(command, fixture.Document, phase);

        action.Should().Throw<HeaderFooterIntegrityException>();
        fixture.Target.PlainText.Should().Be(before);
        fixture.Story.EnsureValidStructure();
    }

    private static IDocumentCommand Plan(Fixture fixture)
    {
        var match = FindReplaceStoryPlanner.FindNext(fixture.Document, new FindReplaceSearchRequest("cat", Options));
        match.Should().NotBeNull();
        return FindReplaceStoryPlanner.PlanReplacement(fixture.Document, match!,
            new FindReplaceReplaceRequest("cat", "dog", Options)).Command!;
    }

    private static void Prepare(IDocumentCommand command, TextDocument document, string phase)
    {
        if (phase == "apply") return;
        command.Apply(new Context(document));
        if (phase == "redo") command.Revert(new Context(document));
    }

    private static void Act(IDocumentCommand command, TextDocument document, string phase)
    {
        if (phase == "undo") command.Revert(new Context(document));
        else command.Apply(new Context(document));
    }

    private static Fixture Build(bool nested)
    {
        var target = new Paragraph("cat");
        Table? outer = null;
        Block root = target;
        if (nested)
        {
            var inner = Table.Create(1, 1); inner.Rows[0].Cells[0].Paragraphs[0] = target;
            outer = Table.Create(1, 1);
            var cell = outer.Rows[0].Cells[0];
            cell.NestedTables.Add(inner); cell.NestedTableParagraphOffsets.Add(0);
            cell.Paragraphs[0] = new Paragraph("after nested");
            root = outer;
        }
        var story = HeaderFooter.FromOrderedBlocks([root, new Paragraph("tail")]);
        var document = new TextDocument { Header = story };
        document.Blocks.Add(new Paragraph("Body"));
        return new(document, story, target, outer);
    }

    private static TableContentControl Control() =>
        new(new ContentControl(ContentControlKind.RichText, Tag: "group", LockMode: ContentControlLockMode.Unlocked));
}
