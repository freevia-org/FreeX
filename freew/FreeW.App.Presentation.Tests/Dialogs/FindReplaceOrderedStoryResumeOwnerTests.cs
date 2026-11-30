using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceOrderedStoryResumeOwnerTests
{
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document { get; } = document; }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResumeAfterDelayedApplyUsesTheOriginalSourcesCurrentOrdinal(bool objectMark)
    {
        var (document, story, target, replacement) = Plan(objectMark);
        var earlier = new Paragraph("earlier");
        story.PrepareSplice(story.RootRange(0, 0), [earlier]).Apply();
        replacement.Command!.Apply(new Context(document));
        target.PlainText.Should().Be(objectMark ? "A[x]B" : "dog");
        var current = DocumentStories.Enumerate(document).Single(item => ReferenceEquals(item.Paragraph, target));

        var resume = replacement.Resume();

        resume.Address.Should().Be(current.Address);
        resume.Offset.Should().Be(objectMark ? 4 : 3);
        earlier.PlainText.Should().Be("earlier"); story.EnsureValidStructure();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResumeRefusesAReplacedOwnerRatherThanReturningItsOldOrdinal(bool objectMark)
    {
        var (document, story, target, replacement) = Plan(objectMark);
        replacement.Command!.Apply(new Context(document));
        var original = target.PlainText;
        document.Header = HeaderFooter.FromOrderedBlocks([new Paragraph("replacement")]);

        Action action = () => replacement.Resume();

        action.Should().Throw<HeaderFooterIntegrityException>();
        target.PlainText.Should().Be(original); document.Header.PlainText.Should().Be("replacement");
        story.EnsureValidStructure(); document.Header.EnsureValidStructure();
    }

    private static (TextDocument Document, HeaderFooter Story, Paragraph Target, FindReplaceStoryReplacement Replacement) Plan(bool objectMark)
    {
        var target = new Paragraph("cat");
        if (objectMark)
        {
            target.Runs.Clear(); target.Runs.Add(new Run("A"));
            target.Runs.Add(Run.FromImage(new InlineImage([1, 2, 3], 10, 10))); target.Runs.Add(new Run("B"));
        }
        var story = HeaderFooter.FromOrderedBlocks([target]);
        var document = new TextDocument { Header = story };
        var request = new FindReplaceReplaceRequest(objectMark ? "^g" : "cat", objectMark ? "[x]" : "dog", new());
        var match = FindReplaceStoryPlanner.FindNext(document, request.ToSearchRequest())!;
        var replacement = FindReplaceStoryPlanner.PlanReplacement(document, match, request);
        replacement.Command.Should().NotBeNull();
        return (document, story, target, replacement);
    }
}
