namespace FreeW.Core.Model.Tests;

public sealed class SetParagraphMarkFormattingCommandTests
{
    [Fact]
    public void EqualRawValue_IsANoOpWithoutReplacingTheRawSlotOrAddingHistory()
    {
        var (document, paragraph) = Document();
        var before = paragraph.MarkFormatting!;
        var equal = before with { };
        equal.Should().NotBeSameAs(before);
        var context = new Context(document);
        var command = Command(document, paragraph, equal);
        var bus = new DocumentCommandBus(context);
        var changes = 0;
        bus.Changed += () => changes++;

        command.HasEffect(context).Should().BeFalse();
        bus.Execute(command);

        paragraph.MarkFormatting.Should().BeSameAs(before);
        changes.Should().Be(0);
        bus.CanUndo.Should().BeFalse();
        bus.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void EqualRawValue_PreservesAnExistingRedoEntry()
    {
        var (document, paragraph) = Document();
        var before = paragraph.MarkFormatting!;
        var after = RawFormatting("after");
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(Command(document, paragraph, after));
        bus.Undo().Should().BeTrue();
        var changes = 0;
        bus.Changed += () => changes++;

        bus.Execute(Command(document, paragraph, before with { }));

        paragraph.MarkFormatting.Should().BeSameAs(before);
        changes.Should().Be(0);
        bus.CanUndo.Should().BeFalse();
        bus.CanRedo.Should().BeTrue();
        bus.Redo().Should().BeTrue();
        paragraph.MarkFormatting.Should().BeSameAs(after);
    }

    [Fact]
    public void NullToExplicitDefault_IsARealRawMaterializationWithUndoAndRedo()
    {
        var (document, paragraph) = Document();
        paragraph.MarkFormatting = null;
        var context = new Context(document);
        var command = Command(document, paragraph, RunFormatting.Default);
        var bus = new DocumentCommandBus(context);

        command.HasEffect(context).Should().BeTrue();
        bus.Execute(command);

        paragraph.MarkFormatting.Should().BeSameAs(RunFormatting.Default);
        bus.CanUndo.Should().BeTrue();
        bus.Undo().Should().BeTrue();
        paragraph.MarkFormatting.Should().BeNull();
        bus.Redo().Should().BeTrue();
        paragraph.MarkFormatting.Should().BeSameAs(RunFormatting.Default);
    }

    [Fact]
    public void HasEffect_WrongDocumentIsRefusedBeforeResolvingAnEqualRawValue()
    {
        var (document, paragraph) = Document();
        var (otherDocument, otherParagraph) = Document();
        var before = paragraph.MarkFormatting!;
        var otherBefore = otherParagraph.MarkFormatting;
        var calls = 0;
        var command = new SetParagraphMarkFormattingCommand(document, paragraph,
            _ => { calls++; return paragraph; }, before with { });

        var inspect = () => command.HasEffect(new Context(otherDocument));

        inspect.Should().Throw<InvalidOperationException>();
        calls.Should().Be(0);
        paragraph.MarkFormatting.Should().BeSameAs(before);
        otherParagraph.MarkFormatting.Should().BeSameAs(otherBefore);
    }

    [Fact]
    public void HasEffect_StaleOwnerIsRefusedEvenWhenItsRawValueEqualsTheRequestedValue()
    {
        var (document, paragraph) = Document();
        var before = paragraph.MarkFormatting!;
        var command = Command(document, paragraph, before with { });
        var replacement = (Paragraph)DocumentMerge.CloneBlock(paragraph);
        document.Blocks[0] = replacement;
        var replacementBefore = replacement.MarkFormatting;

        var inspect = () => command.HasEffect(new Context(document));

        inspect.Should().Throw<InvalidOperationException>();
        paragraph.MarkFormatting.Should().BeSameAs(before);
        replacement.MarkFormatting.Should().BeSameAs(replacementBefore);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplyUndoRedo_PreservesTheRawMarkAndUnrelatedMetadata(bool hasOriginalMark)
    {
        var (document, paragraph) = Document();
        var before = hasOriginalMark ? RawFormatting("before") : null;
        paragraph.MarkFormatting = before;
        var after = RawFormatting("after");
        var run = paragraph.Runs.Single();
        var runFormatting = run.Formatting;
        var paragraphFormatting = paragraph.Formatting;
        var command = Command(document, paragraph, after);
        var bus = new DocumentCommandBus(new Context(document));

        command.Label.Should().Be("Character Formatting");
        command.MutationKind.Should().Be(DocumentCommandMutationKind.BodyFormatting);
        bus.Execute(command);
        paragraph.MarkFormatting.Should().BeSameAs(after);
        bus.Undo().Should().BeTrue();
        paragraph.MarkFormatting.Should().BeSameAs(before);
        bus.Redo().Should().BeTrue();
        paragraph.MarkFormatting.Should().BeSameAs(after);

        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
        run.Formatting.Should().BeSameAs(runFormatting);
        run.CommentId.Should().Be(17);
        run.HyperlinkUrl.Should().Be("https://example.invalid/mark");
        paragraph.Formatting.Should().BeSameAs(paragraphFormatting);
        paragraph.StyleId.Should().Be("SourceStyle");
        paragraph.BookmarkName.Should().Be("source-mark");
    }

    [Fact]
    public void WrongDocument_IsRefusedBeforeResolvingOrMutatingEitherGraph()
    {
        var (document, paragraph) = Document();
        var (otherDocument, otherParagraph) = Document();
        var calls = 0;
        var after = RawFormatting("after");
        var command = new SetParagraphMarkFormattingCommand(document, paragraph,
            _ => { calls++; return paragraph; }, after);
        var wrong = new Context(otherDocument);
        var before = paragraph.MarkFormatting;
        var otherBefore = otherParagraph.MarkFormatting;

        var apply = () => command.Apply(wrong);
        apply.Should().Throw<InvalidOperationException>();
        calls.Should().Be(0);
        paragraph.MarkFormatting.Should().BeSameAs(before);
        command.Apply(new Context(document));
        calls.Should().Be(1);
        var revert = () => command.Revert(wrong);
        revert.Should().Throw<InvalidOperationException>();
        calls.Should().Be(1);
        paragraph.MarkFormatting.Should().BeSameAs(after);
        otherParagraph.MarkFormatting.Should().BeSameAs(otherBefore);
    }

    [Fact]
    public void EqualValuedReplacement_IsRefusedOnApplyWithoutAHistoryEntry()
    {
        var (document, paragraph) = Document();
        var command = Command(document, paragraph, RawFormatting("after"));
        var replacement = (Paragraph)DocumentMerge.CloneBlock(paragraph);
        replacement.PlainText.Should().Be(paragraph.PlainText);
        replacement.MarkFormatting.Should().Be(paragraph.MarkFormatting);
        document.Blocks[0] = replacement;
        var before = paragraph.MarkFormatting;
        var replacementBefore = replacement.MarkFormatting;
        var bus = new DocumentCommandBus(new Context(document));

        var apply = () => bus.Execute(command);
        apply.Should().Throw<InvalidOperationException>();
        paragraph.MarkFormatting.Should().BeSameAs(before);
        replacement.MarkFormatting.Should().BeSameAs(replacementBefore);
        bus.CanUndo.Should().BeFalse();
        bus.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void StaleUndoAndRedo_KeepTheirHistoryEntriesAndCanResumeWithTheOriginalOwner()
    {
        var (document, paragraph) = Document();
        var before = paragraph.MarkFormatting;
        var after = RawFormatting("after");
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(Command(document, paragraph, after));
        var replacement = (Paragraph)DocumentMerge.CloneBlock(paragraph);
        document.Blocks[0] = replacement;
        var replacementBefore = replacement.MarkFormatting;

        var undo = () => bus.Undo();
        undo.Should().Throw<InvalidOperationException>();
        bus.CanUndo.Should().BeTrue();
        bus.CanRedo.Should().BeFalse();
        paragraph.MarkFormatting.Should().BeSameAs(after);
        replacement.MarkFormatting.Should().BeSameAs(replacementBefore);
        document.Blocks[0] = paragraph;
        bus.Undo().Should().BeTrue();
        paragraph.MarkFormatting.Should().BeSameAs(before);

        replacement = (Paragraph)DocumentMerge.CloneBlock(paragraph);
        replacementBefore = replacement.MarkFormatting;
        document.Blocks[0] = replacement;
        var redo = () => bus.Redo();
        redo.Should().Throw<InvalidOperationException>();
        bus.CanUndo.Should().BeFalse();
        bus.CanRedo.Should().BeTrue();
        paragraph.MarkFormatting.Should().BeSameAs(before);
        replacement.MarkFormatting.Should().BeSameAs(replacementBefore);
        document.Blocks[0] = paragraph;
        bus.Redo().Should().BeTrue();
        paragraph.MarkFormatting.Should().BeSameAs(after);
    }

    [Fact]
    public void CompositeApply_PreflightsALateMarkOwnerBeforeMutatingAnEarlierSibling()
    {
        var (document, first) = Document();
        var second = new Paragraph { MarkFormatting = RawFormatting("second") };
        document.Blocks.Add(second);
        var firstBefore = first.MarkFormatting;
        var secondBefore = second.MarkFormatting;
        var composite = new CompositeDocumentCommand("Character Formatting",
        [
            Command(document, first, RawFormatting("first-after")),
            new SetParagraphMarkFormattingCommand(document, second, d => d.Blocks[1] as Paragraph, RawFormatting("second-after")),
        ]);
        var replacement = (Paragraph)DocumentMerge.CloneBlock(second);
        document.Blocks[1] = replacement;
        var replacementBefore = replacement.MarkFormatting;
        var bus = new DocumentCommandBus(new Context(document));

        var apply = () => bus.Execute(composite);
        apply.Should().Throw<InvalidOperationException>();
        first.MarkFormatting.Should().BeSameAs(firstBefore);
        second.MarkFormatting.Should().BeSameAs(secondBefore);
        replacement.MarkFormatting.Should().BeSameAs(replacementBefore);
        bus.CanUndo.Should().BeFalse();
        bus.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void CompositeUndo_PreflightsAllMarkOwnersBeforeRevertingAndKeepsValidHistory()
    {
        var (document, first) = Document();
        var second = new Paragraph { MarkFormatting = RawFormatting("second") };
        document.Blocks.Add(second);
        var firstBefore = first.MarkFormatting;
        var secondBefore = second.MarkFormatting;
        var firstAfter = RawFormatting("first-after");
        var secondAfter = RawFormatting("second-after");
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new CompositeDocumentCommand("Character Formatting",
        [
            Command(document, first, firstAfter),
            new SetParagraphMarkFormattingCommand(document, second, d => d.Blocks[1] as Paragraph, secondAfter),
        ]));
        document.Blocks[0] = DocumentMerge.CloneBlock(first);

        var undo = () => bus.Undo();
        undo.Should().Throw<InvalidOperationException>();
        second.MarkFormatting.Should().BeSameAs(secondAfter,
            "the later child must not revert before the stale earlier owner is checked");
        bus.CanUndo.Should().BeTrue();
        bus.CanRedo.Should().BeFalse();
        document.Blocks[0] = first;
        bus.Undo().Should().BeTrue();
        first.MarkFormatting.Should().BeSameAs(firstBefore);
        second.MarkFormatting.Should().BeSameAs(secondBefore);
        bus.Redo().Should().BeTrue();
        first.MarkFormatting.Should().BeSameAs(firstAfter);
        second.MarkFormatting.Should().BeSameAs(secondAfter);
    }

    [Fact]
    public void RevertBeforeApply_DoesNotClearAnExistingRawMark()
    {
        var (document, paragraph) = Document();
        var before = paragraph.MarkFormatting;
        Command(document, paragraph, RawFormatting("after")).Revert(new Context(document));
        paragraph.MarkFormatting.Should().BeSameAs(before);
    }

    [Fact]
    public void NullArgumentsAndContexts_AreRejected()
    {
        var (document, paragraph) = Document();
        var after = RawFormatting("after");
        var noDocument = () => new SetParagraphMarkFormattingCommand(null!, paragraph, _ => paragraph, after);
        var noParagraph = () => new SetParagraphMarkFormattingCommand(document, null!, _ => paragraph, after);
        var noResolver = () => new SetParagraphMarkFormattingCommand(document, paragraph, null!, after);
        var noAfter = () => new SetParagraphMarkFormattingCommand(document, paragraph, _ => paragraph, null!);
        noDocument.Should().Throw<ArgumentNullException>();
        noParagraph.Should().Throw<ArgumentNullException>();
        noResolver.Should().Throw<ArgumentNullException>();
        noAfter.Should().Throw<ArgumentNullException>();
        var command = Command(document, paragraph, after);
        var hasEffect = () => command.HasEffect(null!);
        var apply = () => command.Apply(null!);
        var revert = () => command.Revert(null!);
        hasEffect.Should().Throw<ArgumentNullException>();
        apply.Should().Throw<ArgumentNullException>();
        revert.Should().Throw<ArgumentNullException>();
        var seed = () => ParagraphMarkFormatting.GetRawSeed(null!);
        seed.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void RawSeed_ExplicitMarkWinsWithoutInspectingOrResolvingRunFormatting()
    {
        var (_, paragraph) = Document();
        var mark = paragraph.MarkFormatting;
        ParagraphMarkFormatting.GetRawSeed(paragraph).Should().BeSameAs(mark);
    }

    [Fact]
    public void RawSeed_EmptyParagraphUsesTheRawDefaultWithoutResolvingItsStyle()
    {
        var paragraph = new Paragraph { StyleId = "SourceStyle" };
        ParagraphMarkFormatting.GetRawSeed(paragraph).Should().BeSameAs(RunFormatting.Default);
        paragraph.MarkFormatting.Should().BeNull();
        paragraph.Runs.Should().BeEmpty();
    }

    [Fact]
    public void RawSeed_EmptyLiteralRunsUseTheLastRawFormattingWithoutChangingThem()
    {
        var first = new Run(string.Empty, RawFormatting("first"));
        var last = new Run(string.Empty, RawFormatting("last"));
        var paragraph = new Paragraph();
        paragraph.Runs.AddRange([first, last]);

        ParagraphMarkFormatting.GetRawSeed(paragraph).Should().BeSameAs(last.Formatting);
        paragraph.MarkFormatting.Should().BeNull();
        paragraph.Runs.Should().Equal(first, last);
    }

    [Theory]
    [InlineData("text")]
    [InlineData(" ")]
    public void RawSeed_AnyNonemptyTextPreventsTheEmptyLiteralFallback(string text)
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run(text, RawFormatting("text")));
        paragraph.Runs.Add(new Run(string.Empty, RawFormatting("last")));
        ParagraphMarkFormatting.GetRawSeed(paragraph).Should().BeSameAs(RunFormatting.Default);
    }

    [Fact]
    public void RawSeed_AnEmptyAtomicFieldPreventsTheEmptyLiteralFallback()
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run(string.Empty, RawFormatting("field")) { FieldKind = RunFieldKind.PageNumber });
        paragraph.Runs.Add(new Run(string.Empty, RawFormatting("last")));
        ParagraphMarkFormatting.GetRawSeed(paragraph).Should().BeSameAs(RunFormatting.Default);
    }

    [Fact]
    public void RawSeed_AnEmptyControlledRunPreventsTheEmptyLiteralFallback()
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run(string.Empty, RawFormatting("control"))
        { Control = new ContentControl(ContentControlKind.PlainText) });
        paragraph.Runs.Add(new Run(string.Empty, RawFormatting("last")));
        ParagraphMarkFormatting.GetRawSeed(paragraph).Should().BeSameAs(RunFormatting.Default);
    }

    private static SetParagraphMarkFormattingCommand Command(TextDocument document, Paragraph paragraph, RunFormatting after) =>
        new(document, paragraph, d => d.Blocks[0] as Paragraph, after);

    private static RunFormatting RawFormatting(string source) => new()
    {
        Bold = true,
        TextEffects = new RunTextEffects { ContextualAlternates = " opaque raw " + source, Props3D = "<raw />\r\n" },
    };

    private static (TextDocument Document, Paragraph Paragraph) Document()
    {
        var document = TextDocument.CreateEmpty();
        var paragraph = (Paragraph)document.Blocks[0];
        paragraph.MarkFormatting = RawFormatting("original");
        paragraph.StyleId = "SourceStyle";
        paragraph.BookmarkName = "source-mark";
        paragraph.Runs.Add(new Run("source", RawFormatting("run"))
        { CommentId = 17, HyperlinkUrl = "https://example.invalid/mark" });
        return (document, paragraph);
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }
}
