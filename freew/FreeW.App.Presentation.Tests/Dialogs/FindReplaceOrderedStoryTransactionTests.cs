using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceOrderedStoryTransactionTests
{
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document { get; } = document; }
    private sealed record Fixture(TextDocument Document, Paragraph Header, Paragraph Footer, DocumentCommandBus Bus);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StaleUndoOwnerRefusesBeforeAnyOtherOwnerIsRevertedAndKeepsTheStack(bool staleHeader)
    {
        var f = ReplaceBoth(); var unaffected = staleHeader ? f.Footer : f.Header;
        var run = unaffected.Runs.Single();
        var originalStory = staleHeader ? f.Document.Header : f.Document.Footer;
        ReplaceSlot(f, staleHeader);
        var notifications = 0; f.Bus.Changed += () => notifications++;

        var exception = Record.Exception(() => f.Bus.Undo());

        unaffected.PlainText.Should().Be("dog", "all owners must be checked before the first revert");
        unaffected.Runs.Single().Should().BeSameAs(run);
        exception.Should().BeOfType<HeaderFooterIntegrityException>();
        f.Bus.CanUndo.Should().BeTrue(); f.Bus.CanRedo.Should().BeFalse();
        f.Header.PlainText.Should().Be("dog"); f.Footer.PlainText.Should().Be("dog");
        notifications.Should().Be(0);
        RestoreSlot(f, staleHeader, originalStory!);
        f.Bus.Undo().Should().BeTrue();
        f.Header.PlainText.Should().Be("cat"); f.Footer.PlainText.Should().Be("cat");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StaleRedoOwnerRefusesBeforeAnyOtherOwnerIsAppliedAndKeepsTheStack(bool staleHeader)
    {
        var f = ReplaceBoth(); f.Bus.Undo().Should().BeTrue();
        f.Header.PlainText.Should().Be("cat"); f.Footer.PlainText.Should().Be("cat");
        var unaffected = staleHeader ? f.Footer : f.Header; var run = unaffected.Runs.Single();
        var originalStory = staleHeader ? f.Document.Header : f.Document.Footer;
        ReplaceSlot(f, staleHeader);
        var notifications = 0; f.Bus.Changed += () => notifications++;

        var exception = Record.Exception(() => f.Bus.Redo());

        unaffected.Runs.Single().Should().BeSameAs(run, "rollback after an apply is too late to preserve source references");
        unaffected.PlainText.Should().Be("cat");
        exception.Should().BeOfType<HeaderFooterIntegrityException>();
        f.Bus.CanUndo.Should().BeFalse(); f.Bus.CanRedo.Should().BeTrue();
        f.Header.PlainText.Should().Be("cat"); f.Footer.PlainText.Should().Be("cat");
        notifications.Should().Be(0);
        RestoreSlot(f, staleHeader, originalStory!);
        f.Bus.Redo().Should().BeTrue();
        f.Header.PlainText.Should().Be("dog"); f.Footer.PlainText.Should().Be("dog");
    }

    [Fact]
    public void UnchangedReplaceAllGroupKeepsNormalUndoAndRedo()
    {
        var f = ReplaceBoth();
        f.Bus.Undo().Should().BeTrue();
        f.Header.PlainText.Should().Be("cat"); f.Footer.PlainText.Should().Be("cat");
        f.Bus.CanUndo.Should().BeFalse(); f.Bus.CanRedo.Should().BeTrue();
        f.Bus.Redo().Should().BeTrue();
        f.Header.PlainText.Should().Be("dog"); f.Footer.PlainText.Should().Be("dog");
        f.Bus.CanUndo.Should().BeTrue(); f.Bus.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void NestedCompositePreflightsItsBoundOwnersBeforeItsOuterSiblingIsReverted()
    {
        var f = Create(); var request = new FindReplaceReplaceRequest("cat", "dog", new());
        var header = FindReplaceStoryPlanner.PlanReplacementAt(f.Document, f.Header, 0, 3, request)!.Value.Command!;
        var footer = FindReplaceStoryPlanner.PlanReplacementAt(f.Document, f.Footer, 0, 3, request)!.Value.Command!;
        f.Bus.Execute(new CompositeDocumentCommand("outer", [header, new CompositeDocumentCommand("inner", [footer])]));
        ReplaceSlot(f, false); var run = f.Header.Runs.Single();

        var exception = Record.Exception(() => f.Bus.Undo());

        f.Header.PlainText.Should().Be("dog"); f.Header.Runs.Single().Should().BeSameAs(run);
        exception.Should().BeOfType<HeaderFooterIntegrityException>();
        f.Bus.CanUndo.Should().BeTrue(); f.Bus.CanRedo.Should().BeFalse();
    }

    private static Fixture Create()
    {
        var header = new Paragraph("cat"); var footer = new Paragraph("cat");
        var document = new TextDocument
        {
            Header = HeaderFooter.FromOrderedBlocks([header]),
            Footer = HeaderFooter.FromOrderedBlocks([footer]),
        };
        return new(document, header, footer, new DocumentCommandBus(new Context(document)));
    }
    private static Fixture ReplaceBoth()
    {
        var f = Create(); f.Bus.BeginUndoGroup();
        FindReplaceStoryPlanner.ReplaceAll(f.Document,
            new FindReplaceReplaceRequest("cat", "dog", new()), f.Bus.Execute).Should().Be(2);
        f.Bus.CommitUndoGroup("Replace All");
        f.Header.PlainText.Should().Be("dog"); f.Footer.PlainText.Should().Be("dog");
        return f;
    }
    private static void ReplaceSlot(Fixture f, bool header)
    {
        var replacement = HeaderFooter.FromOrderedBlocks([new Paragraph("replacement")]);
        RestoreSlot(f, header, replacement);
    }
    private static void RestoreSlot(Fixture f, bool header, HeaderFooter story)
    {
        if (header) f.Document.Header = story; else f.Document.Footer = story;
    }
}
