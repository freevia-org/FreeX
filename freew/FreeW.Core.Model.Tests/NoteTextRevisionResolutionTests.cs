using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class NoteTextRevisionResolutionTests
{
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    public void LiteralReviewRetainsRawStyleFormattingAndOneCanonicalHistory(bool footnote, bool deletion, bool accept)
    {
        using var f = new Fixture(footnote, deletion); var entry = f.Entry(); var before = Snapshot(f);
        var runs = f.Paragraph.Runs.ToArray(); var raw = f.Run.Formatting; var state = f.Owner.GetCommittedState();
        var count = 0; f.Owner.Changed += () => count++;
        f.View.TryResolveNoteTextRevision(entry, accept).Should().BeTrue();
        f.Paragraph.PlainText.Should().Be(accept != deletion ? "KEEPCHANGETAIL" : "KEEPTAIL");
        if (accept != deletion)
        { f.Run.Revision.Should().Be(RevisionKind.None); f.Run.StyleId.Should().Be("NoteCharacter"); f.Run.Formatting.Should().BeSameAs(raw); }
        else f.Paragraph.Runs.Should().NotContain(f.Run);
        var after = Snapshot(f); var committed = f.Owner.GetCommittedState(); committed.Identity.Should().NotBe(state.Identity);
        f.Owner.Undo().Should().BeTrue(); Snapshot(f).Should().Be(before); f.Paragraph.Runs.Should().Equal(runs);
        f.Owner.GetCommittedState().Identity.Should().Be(state.Identity); f.Owner.CanUndo.Should().BeFalse();
        f.View.Redo().Should().BeTrue(); Snapshot(f).Should().Be(after); f.Owner.GetCommittedState().Identity.Should().Be(committed.Identity);
        count.Should().Be(3); f.AssertDormant();
    }

    [Theory]
    [InlineData("metadata")]
    [InlineData("replacement")]
    [InlineData("alias")]
    [InlineData("nested-alias")]
    public void StaleOrAliasedLiteralTargetsCannotBorrowCanonicalAuthority(string change)
    {
        using var f = new Fixture(true, false); var entry = f.Entry();
        if (change == "metadata") f.Run.RevisionAuthor = "Changed";
        if (change == "replacement") f.Paragraph.Runs[1] = RevisionEditPlanner.CloneRunWithText(f.Run, f.Run.Text);
        if (change == "alias") ((Paragraph)f.Document.Blocks[0]).Runs.Add(f.Run);
        if (change == "nested-alias")
        {
            var shape = new Shape(ShapeKind.Rectangle, 80, 40);
            shape.TextParagraphs.Add(new Paragraph { Runs = { f.Run } });
            var inner = new DrawingGroup(); inner.Children.Add(shape); inner.ChildOffsets.Add((0, 0));
            var outer = new DrawingGroup(); outer.Children.Add(inner); outer.ChildOffsets.Add((0, 0));
            ((Paragraph)f.Document.Blocks[0]).Runs.Add(Run.FromDrawingGroup(outer));
        }
        f.Owner.RecordExternalMutation(); var state = f.Owner.GetCommittedState(); var raw = Snapshot(f);
        f.View.TryResolveNoteTextRevision(entry, true).Should().BeFalse();
        Snapshot(f).Should().Be(raw); f.Owner.GetCommittedState().Should().Be(state);
        f.Owner.CanUndo.Should().BeFalse(); f.Owner.CanRedo.Should().BeFalse();
    }

    [Theory]
    [InlineData("readonly")]
    [InlineData("tracking")]
    [InlineData("final")]
    [InlineData("run-lock")]
    [InlineData("ancestor-lock")]
    public void ReviewRefusesCanonicalProtectionOrContentLocksWithoutHistory(string policy)
    {
        using var f = new Fixture(false, false, ancestorLocked: policy == "ancestor-lock"); var entry = f.Entry();
        if (policy == "readonly") f.Document.Protection = new(ProtectionMode.ReadOnly);
        if (policy == "tracking") f.Document.Protection = new(ProtectionMode.TrackChangesOnly);
        if (policy == "final") f.Document.MarkedAsFinal = true;
        if (policy == "run-lock") f.Run.Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        f.Owner.RecordExternalMutation(); var state = f.Owner.GetCommittedState(); var raw = Snapshot(f);
        f.View.TryResolveNoteTextRevision(entry, false).Should().BeFalse();
        Snapshot(f).Should().Be(raw); f.Owner.GetCommittedState().Should().Be(state);
        f.Owner.CanUndo.Should().BeFalse(); f.Owner.CanRedo.Should().BeFalse(); f.AssertDormant();
    }

    [Fact]
    public void LateAuthorCallbackCannotPublishPreparedRawSourceOrMakeHistoryUncertain()
    {
        using var f = new Fixture(true, false); var entry = f.Entry(); var calls = 0;
        DocumentCommittedStateSnapshot? callbackState = null;
        f.Context.OnAuthor = () =>
        {
            calls++; f.Run.Formatting = f.Run.Formatting with { FontSizePt = 31 };
            f.Owner.RecordExternalMutation(); callbackState = f.Owner.GetCommittedState(); return "Unused";
        };
        Action apply = () => f.View.TryResolveNoteTextRevision(entry, false);
        apply.Should().Throw<InvalidOperationException>(); calls.Should().Be(1);
        f.Paragraph.Runs.Should().Contain(f.Run); f.Run.Formatting.FontSizePt.Should().Be(31);
        f.Run.Revision.Should().Be(RevisionKind.Inserted); f.Owner.GetCommittedState().Should().Be(callbackState!.Value);
        f.Owner.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        f.Owner.CanUndo.Should().BeFalse(); f.Owner.CanRedo.Should().BeFalse(); f.AssertDormant();
    }

    [Fact]
    public void ARemovedRunCannotUndoOverExternalMutationOfItsRetainedSource()
    {
        using var f = new Fixture(true, false);
        f.View.TryResolveNoteTextRevision(f.Entry(), false).Should().BeTrue(); f.Paragraph.Runs.Should().NotContain(f.Run);
        f.Run.Text = "EXTERNAL"; f.Owner.RecordExternalMutation(); var state = f.Owner.GetCommittedState(); var raw = Snapshot(f);
        Action undo = () => f.Owner.Undo(); undo.Should().Throw<InvalidOperationException>();
        Snapshot(f).Should().Be(raw); f.Run.Text.Should().Be("EXTERNAL"); f.Owner.GetCommittedState().Should().Be(state);
        f.Owner.CanUndo.Should().BeTrue(); f.Owner.CanRedo.Should().BeFalse(); f.AssertDormant();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrackedTypingAndBoundReviewReplayAsOneOwnerGroup(bool accept)
    {
        using var f = new Fixture(true, false);
        f.Run.Revision = RevisionKind.None; f.Run.RevisionAuthor = null; f.Run.RevisionDateXml = null;
        f.Document.TrackRevisions = true; f.Owner.RecordExternalMutation(); var before = Snapshot(f);
        var address = NoteStoryOwner.Capture(f.Document, 7, true).ParagraphAddress(f.Paragraph);
        var point = new NoteTextPoint(f.Paragraph.Runs[0], 0, 1);
        var plan = NoteEditorPlanner.TrackedLiteral(address, point, point, "NEW", "Review", "2026-01-01T00:00:00Z");
        plan.Should().NotBeNull();
        f.View.BeginUndoGroup(); plan!.Execute(f.View, "Type note");
        f.View.TryResolveNoteTextRevision(f.Entry(), accept).Should().BeTrue(); f.View.CommitUndoGroup("Type and review note");
        var after = Snapshot(f);
        for (var cycle = 0; cycle < 2; cycle++)
        {
            f.Owner.Undo().Should().BeTrue(); Snapshot(f).Should().Be(before); f.Owner.CanUndo.Should().BeFalse();
            f.Owner.Redo().Should().BeTrue(); Snapshot(f).Should().Be(after); RevisionList.Enumerate(f.Projection).Should().BeEmpty();
        }
        f.AssertDormant();
    }

    private static string Snapshot(Fixture f) => JsonSerializer.Serialize(new { paragraph = f.Paragraph,
        body = f.Document.Blocks.Cast<object>().ToArray(), styles = f.Document.Styles });
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
        public Func<string?>? OnAuthor { get; set; }
        public string? RevisionAuthor => OnAuthor?.Invoke();
    }
    private sealed class Fixture : IDisposable
    {
        public TextDocument Document { get; } = new();
        public TextDocument Projection { get; } = new();
        public Paragraph Paragraph { get; }
        public Run Run { get; }
        public DocumentCommandBus Owner { get; }
        public DocumentCommandBus View { get; }
        public Context Context { get; }
        public Fixture(bool footnote, bool deletion, bool ancestorLocked = false)
        {
            Document.Blocks.Add(new Paragraph("BODY_TRAP"));
            Document.Styles["NoteCharacter"] = new DocumentStyle { Id = "NoteCharacter", Name = "Note character", Type = StyleType.Character,
                Run = new() { Underline = true } };
            Run = new Run("CHANGE", new() { ColorHex = "#235F91" }) { StyleId = "NoteCharacter",
                Revision = deletion ? RevisionKind.Deleted : RevisionKind.Inserted, RevisionAuthor = "Review", RevisionDateXml = "2026-01-01T00:00:00Z" };
            Paragraph = new Paragraph { MarkFormatting = new() { FontSizePt = 17 }, Runs = { new Run("KEEP"), Run, new Run("TAIL") } };
            if (ancestorLocked) Paragraph.BlockContentControl = new(BlockContentControlKind.RichText,
                LockMode: ContentControlLockMode.ContentLocked);
            var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(Paragraph);
            if (footnote) Document.Footnotes[7] = Footnote.FromOrderedBlocks(7, [table]);
            else Document.Endnotes[7] = Endnote.FromOrderedBlocks(7, [table]);
            Owner = new(new Context(Document)); Context = new(Projection);
            View = DocumentCommandBus.CreateNoteBound(Owner, Document, 7, footnote, Context);
        }
        public RevisionEntry Entry() => RevisionList.Enumerate(Projection).Should().ContainSingle().Which;
        public void AssertDormant() => ((Paragraph)Document.Blocks[0]).PlainText.Should().Be("BODY_TRAP");
        public void Dispose() => View.DetachNoteBinding();
    }
}
