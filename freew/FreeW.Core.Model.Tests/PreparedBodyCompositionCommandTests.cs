namespace FreeW.Core.Model.Tests;

public sealed class PreparedBodyCompositionCommandTests
{
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    private static TextDocument Source(out Paragraph paragraph)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        paragraph = new Paragraph(); paragraph.Runs.Add(new("LEFT", RunFormatting.Default with { Bold = true }));
        paragraph.Runs.Add(new("target", RunFormatting.Default with { Italic = true }) { HyperlinkUrl = "https://example.invalid/" });
        paragraph.Runs.Add(new("RIGHT", RunFormatting.Default)); document.Blocks.Add(paragraph); return document;
    }
    private static PreparedBodyComposition Draft(TextDocument document) => PreparedBodyComposition.Create(document, 0, new(4, 6))!;
    private static PreparedBodyCompositionCommand Accept(PreparedBodyComposition draft)
    {
        draft.SetMarked(0, "WIDE", new(2, 0), new(RunFormatting.Default with { Italic = true }, HyperlinkUrl: "https://example.invalid/"))
            .Status.Should().Be(StoryParagraphCompositionLedger.OperationStatus.Updated);
        draft.Accept(draft.Current.Version).Status.Should().Be(StoryParagraphCompositionLedger.OperationStatus.Accepted);
        return draft.CreateCommand()!;
    }
    [Fact]
    public void DraftIsDetachedAndAcceptedCommandRestoresExactRunOwnersAndSavedIdentity()
    {
        var document = Source(out var paragraph); var original = paragraph.Runs.ToArray(); var bus = new DocumentCommandBus(new Context(document));
        var saved = bus.GetCommittedState(); var draft = Draft(document); var command = Accept(draft);
        paragraph.Runs.Should().Equal(original); paragraph.PlainText.Should().Be("LEFTtargetRIGHT"); bus.CanUndo.Should().BeFalse();
        bus.Execute(command); var after = paragraph.Runs.ToArray(); var accepted = bus.GetCommittedState();
        paragraph.PlainText.Should().Be("LEFTWIDERIGHT"); command.Receipt.Should().NotBeNull(); command.Receipt!.IsCurrent.Should().BeTrue();
        paragraph.Runs.Single(run => run.Text == "WIDE").HyperlinkUrl.Should().Be("https://example.invalid/");
        bus.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(original); bus.GetCommittedState().Identity.Should().Be(saved.Identity);
        bus.Redo().Should().BeTrue(); paragraph.Runs.Should().Equal(after); bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
    }
    [Fact]
    public void EmptyLiteralAfterStateRemainsEmptyAndReplaysOriginalRunOwners()
    {
        var document = Source(out var paragraph);
        var originalRuns = paragraph.Runs.ToArray();
        var prepared = Draft(document);
        var empty = prepared.Current.ToParagraph(); empty.Runs.Clear();
        var bus = new DocumentCommandBus(new Context(document)); var saved = bus.GetCommittedState();
        var command = prepared.CreateLiteralEdit(empty, new(0, 0));
        command.Should().NotBeNull(); paragraph.Runs.Should().Equal(originalRuns);
        bus.Execute(command!);
        paragraph.Runs.Should().BeEmpty(); paragraph.PlainText.Should().BeEmpty();
        command!.Receipt.Should().NotBeNull(); command.Receipt!.IsCurrent.Should().BeTrue();
        command.Receipt.CaretOffset.Should().Be(0); command.Receipt.SelectionLength.Should().Be(0);
        bus.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(originalRuns);
        bus.GetCommittedState().Identity.Should().Be(saved.Identity);
        bus.Redo().Should().BeTrue(); paragraph.Runs.Should().BeEmpty();
        paragraph.PlainText.Should().BeEmpty(); command.Receipt.IsCurrent.Should().BeTrue();
    }

    [Theory]
    [InlineData("run")] [InlineData("value")] [InlineData("catalog")] [InlineData("policy")]
    public void ForeignChangesBeforeAcceptanceRefuseWithoutWritesOrHistory(string change)
    {
        var document = Source(out var paragraph); var command = Accept(Draft(document));
        switch (change)
        {
            case "run": paragraph.Runs[1] = new(paragraph.Runs[1].Text, paragraph.Runs[1].Formatting); break;
            case "value": paragraph.Runs[1].HyperlinkTooltip = "foreign"; break;
            case "catalog": document.Styles.Add("foreign", new DocumentStyle { Id = "foreign", Name = "Foreign" }); break;
            case "policy": document.Protection = new(ProtectionMode.ReadOnly); break;
        }
        var current = paragraph.Runs.ToArray(); var text = paragraph.PlainText; var bus = new DocumentCommandBus(new Context(document)); var state = bus.GetCommittedState();
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        paragraph.Runs.Should().Equal(current); paragraph.PlainText.Should().Be(text); bus.CanUndo.Should().BeFalse();
        bus.GetCommittedState().Identity.Should().Be(state.Identity); command.Receipt.Should().BeNull();
    }
    [Fact]
    public void ChangedObserverRebindDoesNotEraseAcceptedReceiptOrRetargetHistory()
    {
        var document = Source(out var paragraph); var command = Accept(Draft(document)); var context = new MutableContext(document);
        var bus = new DocumentCommandBus(context); var replacement = TextDocument.CreateEmpty();
        bus.Changed += () => context.Document = replacement; bus.Execute(command);
        command.Receipt.Should().NotBeNull(); command.Receipt!.Document.Should().BeSameAs(document);
        paragraph.PlainText.Should().Be("LEFTWIDERIGHT"); replacement.Blocks.OfType<Paragraph>().Single().PlainText.Should().BeEmpty();
    }
    private sealed class MutableContext(TextDocument document) : IDocumentCommandContext { public TextDocument Document { get; set; } = document; }
    [Fact]
    public void SameScopeFormattingReplaysAndForeignBoundaryMutationRefusesBeforeSiblingUndo()
    {
        var document = Source(out var paragraph); var bus = new DocumentCommandBus(new Context(document)); var command = Accept(Draft(document));
        using (var scope = bus.BeginCommandScope())
        { bus.Execute(command); bus.Execute(new FormatParagraphRunsCommand(0, formatting => formatting with { Italic = true })); scope.Commit("Composition and format"); }
        bus.Undo().Should().BeTrue(); paragraph.PlainText.Should().Be("LEFTtargetRIGHT"); bus.Redo().Should().BeTrue();
        paragraph.PlainText.Should().Be("LEFTWIDERIGHT"); paragraph.Runs[0].HyperlinkTooltip = "foreign";
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        paragraph.PlainText.Should().Be("LEFTWIDERIGHT"); paragraph.Runs.Should().OnlyContain(run => run.Formatting.Italic);
    }
    [Theory]
    [InlineData("style")] [InlineData("tracked")] [InlineData("break")]
    public void UnsupportedSourceIsExplicitAndNeverChangesOrdinarySource(string kind)
    {
        var document = Source(out var paragraph);
        if (kind == "style") paragraph.Runs[1].StyleId = "Strong";
        if (kind == "tracked") document.TrackRevisions = true;
        if (kind == "break") paragraph.Runs[1].Text = "line\nbreak";
        var runs = paragraph.Runs.ToArray(); PreparedBodyComposition.Create(document, 0, new(0, 0)).Should().BeNull(); paragraph.Runs.Should().Equal(runs);
    }
    [Fact]
    public void NativeComposedSelectionAndExactScalarReplacementRemainDistinct()
    {
        var document = Source(out var paragraph); var draft = Draft(document);
        var marked = draft.SetMarked(0, "Ae\u0301Z", new(2, 1), new(RunFormatting.Default));
        marked.Status.Should().Be(StoryParagraphCompositionLedger.OperationStatus.Updated);
        // Native raw bb2878e5: selected partial combining scalar expands to the full cluster.
        marked.State.Selection.Should().Be(new StoryParagraphCompositionLedger.TextRange(5, 2));
        var replaced = draft.SetMarked(1, "Q", new(1, 0), new(RunFormatting.Default), new(6, 1));
        replaced.State.Text.Should().Be("LEFTAeQZRIGHT");
        var before = draft.Current; draft.SetMarked(before.Version, "A\U0001F600Z", new(2, 0), new(RunFormatting.Default))
            .Status.Should().Be(StoryParagraphCompositionLedger.OperationStatus.Refused);
        draft.Current.Should().BeSameAs(before); paragraph.PlainText.Should().Be("LEFTtargetRIGHT");
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void EmbeddedFaceIdentityAndByteMutationInvalidatePreparation(bool replaceArray)
    {
        var document = Source(out var paragraph); var bytes = new byte[] { 1, 2, 3 };
        document.EmbeddedFonts.Add(new("Fixture", bytes)); var command = Accept(Draft(document));
        if (replaceArray) document.EmbeddedFonts[0] = document.EmbeddedFonts[0] with { Regular = bytes.ToArray() };
        else bytes[0] = 9;
        var bus = new DocumentCommandBus(new Context(document)); var before = paragraph.Runs.ToArray();
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        paragraph.Runs.Should().Equal(before); bus.CanUndo.Should().BeFalse();
    }
    [Fact]
    public void BoundPureRefusalPreservesAvailableHistoryAndCanRetryAfterExactOwnerRestoration()
    {
        var document = Source(out var paragraph); var context = new Context(document); var owner = new DocumentCommandBus(context);
        var bound = DocumentCommandBus.CreateDocumentBound(owner, document, context);
        var command = Accept(Draft(document)); bound.Execute(command); var after = paragraph.Runs.ToArray();
        var foreign = new Run(after[0].Text, after[0].Formatting); paragraph.Runs[0] = foreign;
        Action undo = () => bound.Undo(); undo.Should().Throw<InvalidOperationException>();
        paragraph.Runs[0].Should().BeSameAs(foreign); owner.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        paragraph.Runs[0] = after[0]; bound.Undo().Should().BeTrue(); paragraph.PlainText.Should().Be("LEFTtargetRIGHT");
        bound.Redo().Should().BeTrue(); paragraph.Runs.Should().Equal(after);
        bound.DetachBinding();
    }
    [Fact]
    public void QuietRollbackRestoresOriginalRunOwnersAndDoesNotPublishAcceptanceHistory()
    {
        var document = Source(out var paragraph); var before = paragraph.Runs.ToArray(); var bus = new DocumentCommandBus(new Context(document));
        var saved = bus.GetCommittedState(); var changed = 0; bus.Changed += () => changed++;
        using (var scope = bus.BeginCommandScope())
        { bus.Execute(Accept(Draft(document))); paragraph.PlainText.Should().Be("LEFTWIDERIGHT"); scope.Rollback().Should().BeEmpty(); }
        paragraph.Runs.Should().Equal(before); bus.GetCommittedState().Identity.Should().Be(saved.Identity); changed.Should().Be(0); bus.CanUndo.Should().BeFalse();
    }
    [Fact]
    public void ApplyReadsCallerContextOnlyBeforeItsFinalRawSourceWitness()
    {
        var document = Source(out var paragraph); var command = Accept(Draft(document)); var context = new ReentrantContext(document, paragraph);
        command.Apply(context); context.Reads.Should().Be(1); context.ForeignMutationRan.Should().BeFalse();
        paragraph.PlainText.Should().Be("LEFTWIDERIGHT"); command.Receipt!.IsCurrent.Should().BeTrue();
    }
    private sealed class ReentrantContext(TextDocument document, Paragraph paragraph) : IDocumentCommandContext
    {
        internal int Reads; internal bool ForeignMutationRan;
        public TextDocument Document
        {
            get
            {
                if (++Reads == 2) { ForeignMutationRan = true; paragraph.Runs[1].HyperlinkTooltip = "foreign getter"; }
                return document;
            }
        }
    }
    [Fact]
    public void ContinuationUsesOwnedAfterValuesAndRefusesForeignDataBeforeItsSecondStep()
    {
        var document = Source(out var paragraph); var bus = new DocumentCommandBus(new Context(document));
        var first = Accept(Draft(document)); bus.Execute(first); var firstOwners = paragraph.Runs.ToArray();
        var continuation = first.Receipt!.PrepareContinuation()!; var detached = continuation.Current.ToParagraph();
        detached.Runs.Single(run => run.Text == "WIDE").Formatting = RunFormatting.Default;
        var second = continuation.CreateLiteralEdit(detached, new(first.CaretOffset, 0))!;
        var target = paragraph.Runs.Single(run => run.Text == "WIDE"); target.HyperlinkTooltip = "foreign";
        Action apply = () => bus.Execute(second); apply.Should().Throw<InvalidOperationException>();
        paragraph.Runs.Should().Equal(firstOwners); target.HyperlinkTooltip.Should().Be("foreign");
        target.HyperlinkTooltip = null; bus.Execute(second); target = paragraph.Runs.Single(run => run.Text == "WIDE"); target.Formatting.Italic.Should().BeFalse();
        bus.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(firstOwners); paragraph.Runs.Single(run => run.Text == "WIDE").Formatting.Italic.Should().BeTrue();
        bus.Undo().Should().BeTrue(); paragraph.PlainText.Should().Be("LEFTtargetRIGHT");
    }
    [Fact]
    public void CancelNeverCreatesACommandAndRepeatedAcceptDoesNotCreateAnotherEdit()
    {
        var document = Source(out _); var draft = Draft(document);
        draft.Cancel(0).Status.Should().Be(StoryParagraphCompositionLedger.OperationStatus.Canceled); draft.CreateCommand().Should().BeNull();
        var accepted = Draft(document); var command = Accept(accepted); accepted.Accept(accepted.Current.Version).Status.Should().Be(StoryParagraphCompositionLedger.OperationStatus.NoChange);
        command.Should().NotBeNull();
    }
}
