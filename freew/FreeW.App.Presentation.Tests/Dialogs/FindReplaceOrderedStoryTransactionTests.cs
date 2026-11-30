using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceOrderedStoryTransactionTests
{
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document { get; } = document; }

    [Fact]
    public void StaleLastUndoOwnerMustRefuseBeforeAnyEarlierOwnerIsReverted()
    {
        var header = new Paragraph("cat"); var footer = new Paragraph("cat");
        var document = new TextDocument
        {
            Header = HeaderFooter.FromOrderedBlocks([header]),
            Footer = HeaderFooter.FromOrderedBlocks([footer]),
        };
        var bus = new DocumentCommandBus(new Context(document));
        bus.BeginUndoGroup();
        FindReplaceStoryPlanner.ReplaceAll(document,
            new FindReplaceReplaceRequest("cat", "dog", new()), bus.Execute).Should().Be(2);
        bus.CommitUndoGroup("Replace All");
        header.PlainText.Should().Be("dog"); footer.PlainText.Should().Be("dog");
        document.Header = HeaderFooter.FromOrderedBlocks([new Paragraph("replacement")]);

        var exception = Record.Exception(() => bus.Undo());

        footer.PlainText.Should().Be("dog", "a later stale owner must be found before reverting any member");
        exception.Should().BeOfType<HeaderFooterIntegrityException>();
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        header.PlainText.Should().Be("dog"); document.Header.PlainText.Should().Be("replacement");
    }
}
