namespace FreeW.Core.Model.Tests;

public sealed class NoteBoundCommandBusTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OwnerHasTheOnlyChronologicalHistoryAndChildrenKeepTheirCapturedContext(bool footnote)
    {
        var f = Create(footnote); var append = new Append("A");
        f.Note.Execute(append);
        f.Content.Single().PlainText.Should().Be("NOTEA");
        f.Document.Paragraphs.Single().PlainText.Should().Be("BODY");
        f.Owner.Execute(new Append("B"));
        f.Note.HistoryAuthority.Should().BeSameAs(f.Owner);
        f.Note.Undo().Should().BeTrue();
        f.Document.Paragraphs.Single().PlainText.Should().Be("BODY");
        f.Content.Single().PlainText.Should().Be("NOTEA");
        f.Owner.Undo().Should().BeTrue(); f.Content.Single().PlainText.Should().Be("NOTE");
        f.ProjectionContext.Document = new TextDocument(); f.ProjectionContext.Author = "later-author";
        f.Owner.Redo().Should().BeTrue(); f.Owner.Redo().Should().BeTrue();
        f.Content.Single().PlainText.Should().Be("NOTEA");
        f.Document.Paragraphs.Single().PlainText.Should().Be("BODYB");
        append.Documents.Should().OnlyContain(document => ReferenceEquals(document, f.Projection));
        append.Authors.Should().OnlyContain(author => author == "original-author");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StructuralSplitPublishesExactParagraphMembershipBeforeNotificationsAndOnReplay(bool footnote)
    {
        var f = Create(footnote); var source = f.Content.Single();
        var split = StoryParagraphRunEditPlanner.PlanSplit(source, 2)!;
        var observations = new List<string[]>();
        f.Note.Changed += () =>
        {
            f.Projection.Blocks.Should().Equal(f.Content);
            observations.Add(f.Content.Select(paragraph => paragraph.PlainText).ToArray());
        };
        f.Note.Execute(new ReplaceBlocksCommand(0, 1, split));
        f.Content.Select(p => p.PlainText).Should().Equal("NO", "TE");
        f.Content[0].MarkFormatting.Should().Be(source.MarkFormatting);
        f.Content.SelectMany(p => p.Runs).Count(run => run.NoteReferenceMark is not null).Should().Be(1);
        f.Owner.Undo(); f.Content.Should().ContainSingle().Which.Should().BeSameAs(source);
        f.Note.Redo(); f.Content.Select(p => p.PlainText).Should().Equal("NO", "TE");
        observations.Should().HaveCount(3);
    }

    [Fact]
    public void NoOpKeepsOwnerRedoAndMutationAvailabilityIsShared()
    {
        var f = Create(); f.Note.Execute(new Append("A", DocumentCommandMutationKind.BodyFormatting));
        f.Note.NextUndoMutationKind.Should().Be(DocumentCommandMutationKind.BodyFormatting);
        f.Owner.Undo(); f.Note.NextRedoMutationKind.Should().Be(DocumentCommandMutationKind.BodyFormatting);
        var notifications = 0; f.Owner.Changed += () => notifications++;
        f.Note.Execute(new Append(string.Empty));
        f.Owner.CanRedo.Should().BeTrue(); f.Note.CanRedo.Should().BeTrue(); notifications.Should().Be(0);
        f.Note.Redo(); f.Content.Single().PlainText.Should().Be("NOTEA");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BoundGroupsCommitOrRollbackThroughTheOwnerWithoutASecondEntry(bool rollback)
    {
        var f = Create(); f.Note.BeginUndoGroup(); f.Owner.IsUndoGroupOpen.Should().BeTrue();
        f.Note.Execute(new Append("A")); f.Note.Execute(new Append("B"));
        if (rollback)
        {
            f.Note.RollbackUndoGroup().Should().BeEmpty(); f.Content.Single().PlainText.Should().Be("NOTE");
            f.Owner.CanUndo.Should().BeFalse();
        }
        else
        {
            f.Note.CommitUndoGroup("AB"); f.Owner.Undo().Should().BeTrue();
            f.Content.Single().PlainText.Should().Be("NOTE"); f.Owner.CanUndo.Should().BeFalse();
            f.Owner.Redo(); f.Content.Single().PlainText.Should().Be("NOTEAB");
        }
        f.Note.IsUndoGroupOpen.Should().BeFalse();
    }

    [Fact]
    public void ScopeRollbackPreservesAnExistingOuterGroupAndCallbacksCannotMutateOwnerHistory()
    {
        var f = Create(); f.Owner.BeginUndoGroup(); f.Owner.Execute(new Append("B"));
        Exception? refused = null;
        using (var scope = f.Note.BeginCommandScope(() => refused = Record.Exception(() => f.Note.Undo())))
        {
            f.Note.Execute(new Append("A"));
            refused.Should().BeOfType<InvalidOperationException>();
            scope.Rollback().Should().BeEmpty();
        }
        f.Content.Single().PlainText.Should().Be("NOTE"); f.Owner.IsUndoGroupOpen.Should().BeTrue();
        f.Owner.CommitUndoGroup("body"); f.Owner.Undo();
        f.Document.Paragraphs.Single().PlainText.Should().Be("BODY"); f.Owner.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ScopeDecoratorWrapsAlreadyAppliedBoundChildrenWithoutReapplyingThem()
    {
        var f = Create(); var command = new Append("A"); var restored = new List<string>();
        using (var scope = f.Note.BeginCommandScope())
        {
            f.Note.Execute(command);
            scope.Commit("note gesture", inner => new Decoration(inner, restored)).Should().BeTrue();
        }
        command.ApplyCount.Should().Be(1); f.Owner.Undo(); f.Note.Redo();
        command.ApplyCount.Should().Be(2); restored.Should().Equal("before", "after");
        f.Document.Paragraphs.Single().PlainText.Should().Be("BODY");
        f.Content.Single().PlainText.Should().Be("NOTEA");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WrongRootOrSameIdReplacementIsRefusedBeforeApplyAndUndoKeepsItsStack(bool footnote, bool replaceRoot)
    {
        var f = Create(footnote); f.Note.Execute(new Append("A"));
        var original = f.ExpectedNote;
        if (replaceRoot) f.OwnerContext.Document = new TextDocument(); else f.ReplaceNote();
        f.Note.IsNoteBindingCurrent.Should().BeFalse();
        Record.Exception(() => f.Note.Execute(new Append("X"))).Should().BeOfType<InvalidOperationException>();
        Record.Exception(() => f.Owner.Undo()).Should().BeOfType<InvalidOperationException>();
        f.Owner.CanUndo.Should().BeTrue(); f.Owner.CanRedo.Should().BeFalse();
        if (replaceRoot) f.OwnerContext.Document = f.Document; else f.RestoreNote(original);
        f.Owner.Undo().Should().BeTrue(); f.Content.Single().PlainText.Should().Be("NOTE");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StaleRedoRetainsRedoUntilTheOriginalNoteOwnerReturns(bool footnote)
    {
        var f = Create(footnote); f.Note.Execute(new Append("A")); f.Owner.Undo();
        var original = f.ExpectedNote; f.ReplaceNote();
        Record.Exception(() => f.Owner.Redo()).Should().BeOfType<InvalidOperationException>();
        f.Owner.CanRedo.Should().BeTrue(); f.Owner.CanUndo.Should().BeFalse();
        f.RestoreNote(original); f.Owner.Redo(); f.Content.Single().PlainText.Should().Be("NOTEA");
    }

    [Fact]
    public void DetachingStopsNotificationsButRecordedCommandsKeepTheirModelContext()
    {
        var f = Create(); var notifications = 0; f.Note.Changed += () => notifications++;
        f.Note.Execute(new Append("A")); notifications.Should().Be(1);
        f.Note.DetachNoteBinding(); f.Note.IsNoteBindingCurrent.Should().BeFalse();
        f.Owner.Undo(); f.Owner.Redo(); notifications.Should().Be(1);
        f.Content.Single().PlainText.Should().Be("NOTEA");
    }

    [Fact]
    public void OwnerSessionLifetimeWitnessCanInvalidateAnOtherwiseIdenticalDocumentAndNote()
    {
        var f = Create(); var live = true;
        var bound = DocumentCommandBus.CreateNoteBound(f.Owner, f.Document, 47, true, f.ProjectionContext, () => live);
        bound.Execute(new Append("A")); live = false;
        bound.IsNoteBindingCurrent.Should().BeFalse();
        Record.Exception(() => f.Owner.Undo()).Should().BeOfType<InvalidOperationException>();
        f.Owner.CanUndo.Should().BeTrue(); live = true; f.Owner.Undo();
        f.Content.Single().PlainText.Should().Be("NOTE"); bound.DetachNoteBinding();
    }

    [Fact]
    public void UnsupportedTableIsRolledBackWholeAndDoesNotClearRedo()
    {
        var f = Create(); f.Note.Execute(new Append("A")); f.Owner.Undo();
        Record.Exception(() => f.Note.Execute(new ReplaceBlocksCommand(0, 1, [new Table()])))
            .Should().BeOfType<InvalidOperationException>();
        f.Content.Single().PlainText.Should().Be("NOTE"); f.Projection.Blocks.Should().Equal(f.Content);
        f.Owner.CanRedo.Should().BeTrue(); f.Owner.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ChildOwnershipPreflightUsesProjectionAndPrecedesEveryCompositeMutation()
    {
        var f = Create(); var paragraph = f.Content.Single();
        var foreign = new TextDocument();
        var guarded = new SetParagraphMarkFormattingCommand(foreign, paragraph, _ => paragraph,
            RunFormatting.Default with { FontSizePt = 28 });
        var first = new Append("MUST_NOT_APPEAR");
        Record.Exception(() => f.Note.Execute(new CompositeDocumentCommand("guarded", [first, guarded])))
            .Should().BeOfType<InvalidOperationException>();
        first.ApplyCount.Should().Be(0); f.Content.Single().PlainText.Should().Be("NOTE");
        f.Owner.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyNoteKeepsAnEditableProjectionButUndoRestoresActuallyEmptyContent(bool footnote)
    {
        var f = Create(footnote); f.Content.Clear();
        var context = new Context(new TextDocument());
        var bound = DocumentCommandBus.CreateNoteBound(f.Owner, f.Document, 47, footnote, context);
        context.Document.Paragraphs.Should().ContainSingle(); f.Content.Should().BeEmpty();
        bound.Execute(new Append("first"));
        f.Content.Should().ContainSingle().Which.PlainText.Should().Be("first");
        f.Owner.Undo(); f.Content.Should().BeEmpty();
        context.Document.Paragraphs.Should().ContainSingle().Which.PlainText.Should().BeEmpty();
        bound.Redo(); f.Content.Should().ContainSingle().Which.PlainText.Should().Be("first");
        bound.DetachNoteBinding();
    }

    [Fact]
    public void ChildAvailabilityPreflightAndCurrentAvailabilityUseTheProjectionGraph()
    {
        var f = Create(); var shape = new Shape(); shape.TextParagraphs.Add(new Paragraph("BOX"));
        f.Content.Single().Runs.Add(new Run(string.Empty) { Shape = shape });
        var story = Assert.Single(DocumentStories.Enumerate(f.Projection), entry => entry.Kind == DocumentStoryKind.TextBox);
        var available = true;
        var guarded = new EditStoryParagraphCommand(f.Projection, story.Address,
            paragraph => paragraph.Runs.Add(new Run("!")), applyAvailability: _ => available);
        var switchOff = new AvailabilitySwitch(() => available = false, () => available = true);
        Record.Exception(() => f.Note.Execute(new CompositeDocumentCommand("availability", [switchOff, guarded])))
            .Should().BeOfType<InvalidOperationException>();
        available.Should().BeTrue(); story.Paragraph.PlainText.Should().Be("BOX");
        f.Document.Paragraphs.Single().PlainText.Should().Be("BODY"); f.Owner.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void AbortedBoundGroupInsideScopeRollsBackWithoutConsumingExistingRedo()
    {
        var f = Create(); f.Note.Execute(new Append("earlier")); f.Owner.Undo();
        using var scope = f.Note.BeginCommandScope();
        f.Note.BeginUndoGroup(); f.Note.Execute(new Append("abort")); f.Note.AbortUndoGroup();
        Record.Exception(() => scope.Commit("must refuse")).Should().BeOfType<InvalidOperationException>();
        f.Content.Single().PlainText.Should().Be("NOTE"); f.Owner.CanRedo.Should().BeTrue();
        f.Owner.CanUndo.Should().BeFalse(); f.Owner.IsUndoGroupOpen.Should().BeFalse();
    }

    private sealed class AvailabilitySwitch(Action apply, Action revert) : IDocumentCommand
    {
        public string Label => "availability";
        public bool HasEffect(IDocumentCommandContext context) => true;
        public void Apply(IDocumentCommandContext context) => apply();
        public void Revert(IDocumentCommandContext context) => revert();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UndoOfRemovingTheLastParagraphDoesNotPublishTheDisplayPlaceholder(bool footnote)
    {
        var f = Create(footnote); var original = f.Content.Single();
        f.Note.Execute(new ReplaceBlocksCommand(0, 1, [])); f.Content.Should().BeEmpty();
        f.Projection.Paragraphs.Should().ContainSingle();
        f.Owner.Undo(); f.Content.Should().ContainSingle().Which.Should().BeSameAs(original);
        f.Owner.Redo(); f.Content.Should().BeEmpty();
        f.Owner.Undo(); f.Content.Should().ContainSingle().Which.PlainText.Should().Be("NOTE");
    }

    [Fact]
    public void SwitchingTheViewBindingKeepsAcceptedHistoryOnTheOriginalNoteOnly()
    {
        var f = Create(); var command = new Append("A"); var oldEvents = 0;
        f.Note.Changed += () => oldEvents++; f.Note.Execute(command); oldEvents.Should().Be(1);
        f.Note.DetachNoteBinding();
        var other = new Footnote(48); other.Content.Add(new Paragraph("OTHER")); f.Document.Footnotes.Add(48, other);
        var otherProjection = new TextDocument();
        var current = DocumentCommandBus.CreateNoteBound(f.Owner, f.Document, 48, true, new Context(otherProjection));
        Record.Exception(() => f.Note.Execute(new Append("forbidden"))).Should().BeOfType<InvalidOperationException>();
        f.Owner.Undo(); f.Content.Single().PlainText.Should().Be("NOTE");
        other.Content.Single().PlainText.Should().Be("OTHER");
        f.Owner.Redo(); f.Content.Single().PlainText.Should().Be("NOTEA");
        otherProjection.Paragraphs.Single().PlainText.Should().Be("OTHER"); oldEvents.Should().Be(1);
        command.Documents.Should().OnlyContain(document => ReferenceEquals(document, f.Projection));
        current.DetachNoteBinding();
    }

    [Fact]
    public void BindingRefusesAnUnsupportedProjectionInsteadOfDiscardingItsPayload()
    {
        var f = Create(); var projection = new TextDocument(); var table = new Table(); projection.Blocks.Add(table);
        Record.Exception(() => DocumentCommandBus.CreateNoteBound(f.Owner, f.Document, 47, true, new Context(projection)))
            .Should().BeOfType<InvalidOperationException>();
        projection.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
        f.Content.Single().PlainText.Should().Be("NOTE"); f.Owner.CanUndo.Should().BeFalse();
    }

    private sealed class Context(TextDocument document, string? author = null) : IDocumentCommandContext
    {
        public TextDocument Document { get; set; } = document;
        public string? Author { get; set; } = author;
        public string? RevisionAuthor => Author;
    }
    private sealed class Append(string text, DocumentCommandMutationKind kind = DocumentCommandMutationKind.BodyText) : IDocumentCommand
    {
        private Run[]? _before;
        public int ApplyCount { get; private set; }
        public List<TextDocument> Documents { get; } = [];
        public List<string?> Authors { get; } = [];
        public string Label => "Append";
        public DocumentCommandMutationKind MutationKind => kind;
        public bool HasEffect(IDocumentCommandContext context) => text.Length > 0;
        public void Apply(IDocumentCommandContext context)
        {
            ApplyCount++; Documents.Add(context.Document); Authors.Add(context.RevisionAuthor);
            var paragraph = context.Document.Paragraphs.Single(); _before = paragraph.Runs.ToArray();
            paragraph.Runs.Add(new Run(text));
        }
        public void Revert(IDocumentCommandContext context)
        {
            if (_before is null) return;
            var paragraph = context.Document.Paragraphs.Single(); paragraph.Runs.Clear(); paragraph.Runs.AddRange(_before);
        }
    }
    private sealed class Decoration(IDocumentCommand inner, List<string> restored) : IDocumentCommand
    {
        public string Label => inner.Label;
        public bool HasEffect(IDocumentCommandContext context) => inner.HasEffect(context);
        public void Apply(IDocumentCommandContext context) { inner.Apply(context); restored.Add("after"); }
        public void Revert(IDocumentCommandContext context) { inner.Revert(context); restored.Add("before"); }
    }
    private static Fixture Create(bool footnote = true) => new(footnote);
    private sealed class Fixture
    {
        public TextDocument Document { get; } = new();
        public TextDocument Projection { get; } = new();
        public Context OwnerContext { get; }
        public Context ProjectionContext { get; }
        public DocumentCommandBus Owner { get; }
        public DocumentCommandBus Note { get; }
        private readonly bool _footnote;
        public object ExpectedNote { get; }
        public List<Paragraph> Content => _footnote ? Document.Footnotes[47].Content : Document.Endnotes[47].Content;
        public Fixture(bool footnote)
        {
            _footnote = footnote; Document.Blocks.Add(new Paragraph("BODY"));
            if (footnote) { var note = new Footnote(47); Document.Footnotes.Add(47, note); ExpectedNote = note; }
            else { var note = new Endnote(47); Document.Endnotes.Add(47, note); ExpectedNote = note; }
            var paragraph = new Paragraph { MarkFormatting = RunFormatting.Default with { FontSizePt = 20 } };
            paragraph.Runs.Add(new Run(string.Empty, RunFormatting.Default with { FontSizePt = 7 })
                { NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
            paragraph.Runs.Add(new Run("NOTE")); Content.Add(paragraph);
            OwnerContext = new Context(Document); ProjectionContext = new Context(Projection, "original-author");
            Owner = new DocumentCommandBus(OwnerContext);
            Note = DocumentCommandBus.CreateNoteBound(Owner, Document, 47, footnote, ProjectionContext);
        }
        public void ReplaceNote()
        {
            if (_footnote) Document.Footnotes[47] = new Footnote(47); else Document.Endnotes[47] = new Endnote(47);
        }
        public void RestoreNote(object original)
        {
            if (_footnote) Document.Footnotes[47] = (Footnote)original; else Document.Endnotes[47] = (Endnote)original;
        }
    }
}
