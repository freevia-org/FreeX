namespace FreeW.Core.Model.Tests;

public sealed class DocumentBoundCommandBusTests
{
    [Fact]
    public void BodySplitAndNoteShareChronologyAndEveryAcceptedCommandRetainsItsContext()
    {
        var f = Create();
        var noteDocument = TextDocument.CreateEmpty();
        f.Document.Footnotes[47] = new Footnote(47, "NOTE");
        var note = DocumentCommandBus.CreateNoteBound(f.Owner, f.Document, 47, true, new Context(noteDocument, "note"));
        var bodyEdit = new Append("B"); var splitEdit = new Append("S"); var noteEdit = new Append("N");
        f.Owner.Execute(bodyEdit); f.Split.Execute(splitEdit); note.Execute(noteEdit);
        f.Document.PlainText.Should().Be("BODYBS");
        f.Document.Footnotes[47].PlainText.Should().Be("NOTEN");
        f.Split.HistoryAuthority.Should().BeSameAs(f.Owner);
        note.Undo().Should().BeTrue(); f.Document.Footnotes[47].PlainText.Should().Be("NOTE");
        note.Undo().Should().BeTrue(); f.Document.PlainText.Should().Be("BODYB");
        f.Split.Undo().Should().BeTrue(); f.Document.PlainText.Should().Be("BODY");
        f.Owner.CanUndo.Should().BeFalse(); note.CanUndo.Should().BeFalse();
        f.Owner.Redo(); f.Split.Redo(); note.Redo();
        f.Document.PlainText.Should().Be("BODYBS");
        f.Document.Footnotes[47].PlainText.Should().Be("NOTEN");
        splitEdit.Documents.Should().OnlyContain(doc => ReferenceEquals(doc, f.Document));
        splitEdit.Authors.Should().OnlyContain(author => author == "split");
        noteEdit.Documents.Should().OnlyContain(doc => ReferenceEquals(doc, noteDocument));
    }

    [Fact]
    public void DetachedOrReboundViewCannotEditButItsAcceptedHistorySurvivesClosingAndReopening()
    {
        var f = Create(); var command = new Append("S"); var notifications = 0;
        f.Split.Changed += () => notifications++;
        f.Split.Execute(command); notifications.Should().Be(1);
        f.Split.DetachBinding();
        f.Split.IsDocumentBindingCurrent.Should().BeFalse(); f.Split.CanUndo.Should().BeFalse();
        Action stale = () => f.Split.Execute(new Append("WRONG")); stale.Should().Throw<InvalidOperationException>();
        f.ViewContext.Document = TextDocument.CreateEmpty(); f.ViewContext.Author = "later";
        var reopened = DocumentCommandBus.CreateDocumentBound(f.Owner, f.Document, new Context(f.Document, "reopened"));
        reopened.Undo().Should().BeTrue(); f.Document.PlainText.Should().Be("BODY");
        reopened.Redo().Should().BeTrue(); f.Document.PlainText.Should().Be("BODYS");
        notifications.Should().Be(1);
        command.Documents.Should().OnlyContain(doc => ReferenceEquals(doc, f.Document));
        command.Authors.Should().OnlyContain(author => author == "split");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacingTheOriginalOwnerRefusesNewAndHistoryMutationsWithoutPoppingTheStack(bool replaceRoot)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY"));
        var ownerContext = new Context(document, "body"); var owner = new DocumentCommandBus(ownerContext);
        var current = true;
        var split = DocumentCommandBus.CreateDocumentBound(owner, document, new Context(document, "split"), () => current);
        split.Execute(new Append("S"));
        if (replaceRoot) ownerContext.Document = TextDocument.CreateEmpty();
        else current = false;
        split.CanUndo.Should().BeFalse();
        Action execute = () => split.Execute(new Append("WRONG")); execute.Should().Throw<InvalidOperationException>();
        Action undo = () => owner.Undo(); undo.Should().Throw<InvalidOperationException>();
        owner.CanUndo.Should().BeTrue(); document.PlainText.Should().Be("BODYS");
        ownerContext.Document = document; current = true;
        owner.Undo().Should().BeTrue(); document.PlainText.Should().Be("BODY");
    }

    [Fact]
    public void AViewContextReplacementRefusesTheViewWithoutRetargetingAcceptedOwnerHistory()
    {
        var f = Create(); var accepted = new Append("S"); f.Split.Execute(accepted);
        var replacement = TextDocument.CreateEmpty(); f.ViewContext.Document = replacement;
        f.Split.IsDocumentBindingCurrent.Should().BeFalse(); f.Split.CanUndo.Should().BeFalse();
        Action stale = () => f.Split.Execute(new Append("WRONG")); stale.Should().Throw<InvalidOperationException>();
        f.Owner.Undo().Should().BeTrue(); f.Document.PlainText.Should().Be("BODY");
        f.Owner.Redo().Should().BeTrue(); f.Document.PlainText.Should().Be("BODYS");
        replacement.PlainText.Should().BeEmpty();
        accepted.Documents.Should().OnlyContain(doc => ReferenceEquals(doc, f.Document));
    }

    [Fact]
    public void SharedNoOpRetainsRedoWhileAnEditInAnotherViewInvalidatesIt()
    {
        var f = Create(); f.Split.Execute(new Append("S", DocumentCommandMutationKind.BodyFormatting));
        f.Owner.NextUndoMutationKind.Should().Be(DocumentCommandMutationKind.BodyFormatting);
        f.Owner.Undo(); f.Split.NextRedoMutationKind.Should().Be(DocumentCommandMutationKind.BodyFormatting);
        f.Split.Execute(new Append(string.Empty)); f.Owner.CanRedo.Should().BeTrue();
        f.Owner.Execute(new Append("B")); f.Split.CanRedo.Should().BeFalse();
        f.Split.NextRedoMutationKind.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedGroupsHaveOneOwnerEntryAndRollbackRestoresEveryAppliedChild(bool rollback)
    {
        var f = Create(); f.Split.BeginUndoGroup(); f.Owner.IsUndoGroupOpen.Should().BeTrue();
        f.Split.Execute(new Append("S")); f.Owner.Execute(new Append("B"));
        if (rollback)
        {
            f.Split.RollbackUndoGroup().Should().BeEmpty(); f.Document.PlainText.Should().Be("BODY");
            f.Owner.CanUndo.Should().BeFalse();
        }
        else
        {
            f.Split.CommitUndoGroup("shared"); f.Owner.Undo().Should().BeTrue();
            f.Document.PlainText.Should().Be("BODY"); f.Split.CanUndo.Should().BeFalse();
            f.Split.Redo(); f.Document.PlainText.Should().Be("BODYSB");
        }
    }

    [Fact]
    public void SharedScopeRollsBackPartialFailuresOnceAndBlocksHistoryReentrancy()
    {
        var f = Create(); var failed = new Append("FAIL", throwAfterApply: true); Exception? refused = null;
        using (var scope = f.Split.BeginCommandScope(() => refused = Record.Exception(() => f.Split.Undo())))
        {
            f.Split.Execute(new Append("S")); refused.Should().BeOfType<InvalidOperationException>();
            Action execute = () => f.Split.Execute(failed); execute.Should().Throw<InvalidOperationException>();
            scope.Rollback().Should().BeEmpty();
        }
        failed.RevertCount.Should().Be(1); f.Document.PlainText.Should().Be("BODY");
        f.Owner.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void SharedBindingRequiresTheOriginalDocumentAndAnUnboundOwner()
    {
        var f = Create();
        Action different = () => DocumentCommandBus.CreateDocumentBound(f.Owner, f.Document, new Context(new TextDocument(), "wrong"));
        different.Should().Throw<ArgumentException>();
        Action nested = () => DocumentCommandBus.CreateDocumentBound(f.Split, f.Document, new Context(f.Document, "nested"));
        nested.Should().Throw<ArgumentException>();
        f.Split.IsDocumentBound.Should().BeTrue(); f.Split.IsNoteBound.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DecoratedBoundScopesKeepTheirOwnershipPreflightVisibleToTheOuterGroup(bool note)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY"));
        document.Footnotes[47] = new Footnote(47, "NOTE");
        var owner = new DocumentCommandBus(new Context(document, "body"));
        var current = true;
        var view = note
            ? DocumentCommandBus.CreateNoteBound(owner, document, 47, true, new Context(TextDocument.CreateEmpty(), "note"), () => current)
            : DocumentCommandBus.CreateDocumentBound(owner, document, new Context(document, "split"), () => current);
        owner.BeginUndoGroup();
        using (var scope = view.BeginCommandScope())
        {
            view.Execute(new Append("S"));
            scope.Commit("view gesture", command => new OpaqueDecorator(command)).Should().BeTrue();
        }
        owner.Execute(new Append("B"));
        owner.CommitUndoGroup("outer");
        var bodyBefore = document.PlainText;
        var noteBefore = document.Footnotes[47].PlainText;
        current = false;

        Action undo = () => owner.Undo();
        undo.Should().Throw<InvalidOperationException>("all ownership must be checked before reverting any sibling");
        document.PlainText.Should().Be(bodyBefore);
        document.Footnotes[47].PlainText.Should().Be(noteBefore);
        owner.CanUndo.Should().BeTrue(); owner.CanRedo.Should().BeFalse();

        current = true;
        owner.Undo().Should().BeTrue();
        document.PlainText.Should().Be("BODY"); document.Footnotes[47].PlainText.Should().Be("NOTE");
        owner.Redo().Should().BeTrue();
        document.PlainText.Should().Be(bodyBefore); document.Footnotes[47].PlainText.Should().Be(noteBefore);
    }

    // UI state decorators implement the public command protocol; core ownership interfaces
    // must not disappear merely because a caller wraps an already-applied gesture.
    private sealed class OpaqueDecorator(IDocumentCommand inner) : IDocumentCommand
    {
        public string Label => inner.Label;
        public DocumentCommandMutationKind MutationKind => inner.MutationKind;
        public int EstimatedBytes => inner.EstimatedBytes;
        public bool HasEffect(IDocumentCommandContext context) => inner.HasEffect(context);
        public void Apply(IDocumentCommandContext context) => inner.Apply(context);
        public void Revert(IDocumentCommandContext context) => inner.Revert(context);
    }

    private static (TextDocument Document, Context OwnerContext, Context ViewContext, DocumentCommandBus Owner, DocumentCommandBus Split) Create()
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY"));
        var ownerContext = new Context(document, "body"); var owner = new DocumentCommandBus(ownerContext);
        var viewContext = new Context(document, "split");
        return (document, ownerContext, viewContext, owner, DocumentCommandBus.CreateDocumentBound(owner, document, viewContext));
    }

    private sealed class Context(TextDocument document, string author) : IDocumentCommandContext
    {
        public TextDocument Document { get; set; } = document;
        public string Author { get; set; } = author;
        public string? RevisionAuthor => Author;
    }

    private sealed class Append(string text, DocumentCommandMutationKind kind = DocumentCommandMutationKind.BodyText,
        bool throwAfterApply = false) : IDocumentCommand
    {
        private Run? _inserted;
        public string Label => "Append";
        public DocumentCommandMutationKind MutationKind => kind;
        public int RevertCount { get; private set; }
        public List<TextDocument> Documents { get; } = [];
        public List<string?> Authors { get; } = [];
        public bool HasEffect(IDocumentCommandContext context) => text.Length > 0;
        public void Apply(IDocumentCommandContext context)
        {
            Documents.Add(context.Document); Authors.Add(context.RevisionAuthor);
            _inserted = new Run(text); context.Document.Paragraphs.Single().Runs.Add(_inserted);
            if (throwAfterApply) throw new InvalidOperationException("Partial apply");
        }
        public void Revert(IDocumentCommandContext context)
        {
            Documents.Add(context.Document); Authors.Add(context.RevisionAuthor); RevertCount++;
            context.Document.Paragraphs.Single().Runs.Remove(_inserted!);
        }
    }
}
