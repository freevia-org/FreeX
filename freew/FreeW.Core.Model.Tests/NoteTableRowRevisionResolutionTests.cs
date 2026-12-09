namespace FreeW.Core.Model.Tests;

public sealed class NoteTableRowRevisionResolutionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ProjectionRowMapsToOnlyItsCanonicalNoteAndOneReplayableHistory(bool footnote, bool accept)
    {
        using var f = new Fixture(footnote); var entry = f.Entry(); var state = f.Owner.GetCommittedState();
        var roots = f.Projection.Blocks.ToArray(); var rows = f.Table.Rows.ToArray(); var anchor = entry.Paragraph;
        var notifications = 0; f.Owner.Changed += () => notifications++;
        f.Note.TryResolveNoteTableRowRevision(entry, accept).Should().BeTrue();
        if (accept) { f.Table.Rows.Should().Equal(rows); f.Row.RowRevision.Should().Be(RevisionKind.None); }
        else f.Table.Rows.Should().Equal(rows[0]);
        f.Projection.Blocks.Should().Equal(roots); f.AssertDormant();
        RevisionList.Enumerate(f.Projection).Should().BeEmpty(); f.Owner.CanUndo.Should().BeTrue();
        var accepted = f.Owner.GetCommittedState(); accepted.Identity.Should().NotBe(state.Identity);
        f.Owner.Undo().Should().BeTrue(); f.Table.Rows.Should().Equal(rows);
        f.Row.Cells[0].Paragraphs[0].Should().BeSameAs(anchor); f.Row.RowRevision.Should().Be(RevisionKind.Inserted);
        f.Owner.GetCommittedState().Identity.Should().Be(state.Identity); f.Owner.CanUndo.Should().BeFalse();
        f.Note.Redo().Should().BeTrue(); f.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
        notifications.Should().Be(3); f.AssertDormant(); f.Projection.Blocks.Should().Equal(roots);
    }

    [Theory]
    [InlineData("read-only")]
    [InlineData("required-tracking")]
    [InlineData("content-lock")]
    public void CanonicalPolicyAndSelectedRowLocksRefuseWithoutChangingHistory(string policy)
    {
        using var f = new Fixture(true); var entry = f.Entry();
        if (policy == "content-lock") f.Row.Cells[0].Paragraphs[0].Runs[0].Control = new(ContentControlKind.RichText,
            LockMode: ContentControlLockMode.ContentLocked);
        else f.Document.Protection = new(policy == "read-only" ? ProtectionMode.ReadOnly : ProtectionMode.TrackChangesOnly);
        f.Owner.RecordExternalMutation(); var state = f.Owner.GetCommittedState();
        var notifications = 0; f.Owner.Changed += () => notifications++;
        f.Note.TryResolveNoteTableRowRevision(entry, false).Should().BeFalse();
        f.Table.Rows[1].Should().BeSameAs(f.Row); f.Row.RowRevision.Should().Be(RevisionKind.Inserted);
        f.Owner.GetCommittedState().Should().Be(state); notifications.Should().Be(0);
        f.Owner.CanUndo.Should().BeFalse(); f.Owner.CanRedo.Should().BeFalse(); f.AssertDormant();
    }

    [Fact]
    public void CanonicalOrOtherNoteEntriesCannotBeBorrowedAsProjectionAuthority()
    {
        using var f = new Fixture(false); var state = f.Owner.GetCommittedState();
        var entries = RevisionList.Enumerate(f.Document); entries.Should().HaveCount(3);
        foreach (var entry in entries) f.Note.TryResolveNoteTableRowRevision(entry, false).Should().BeFalse();
        f.Table.Rows[1].Should().BeSameAs(f.Row); f.Row.RowRevision.Should().Be(RevisionKind.Inserted);
        f.Owner.GetCommittedState().Should().Be(state); f.Owner.CanUndo.Should().BeFalse(); f.AssertDormant();
    }

    [Fact]
    public void LateAuthorSourceMutationCannotPublishThePreparedCanonicalRowOrUncertainHistory()
    {
        using var f = new Fixture(true); var entry = f.Entry(); var calls = 0;
        DocumentCommittedStateSnapshot? providerState = null;
        f.ProjectionContext.OnAuthor = () =>
        {
            calls++; f.Row.RowRevisionAuthor = "Provider";
            f.Owner.RecordExternalMutation(); providerState = f.Owner.GetCommittedState(); return "Unused";
        };
        Action apply = () => f.Note.TryResolveNoteTableRowRevision(entry, false);
        apply.Should().Throw<InvalidOperationException>(); calls.Should().Be(1);
        f.Table.Rows[1].Should().BeSameAs(f.Row); f.Row.RowRevision.Should().Be(RevisionKind.Inserted);
        f.Row.RowRevisionAuthor.Should().Be("Provider"); providerState.Should().NotBeNull();
        f.Owner.GetCommittedState().Should().Be(providerState!.Value);
        f.Owner.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        f.Owner.CanUndo.Should().BeFalse(); f.Owner.CanRedo.Should().BeFalse(); f.AssertDormant();
    }

    [Fact]
    public void AcceptedRowCannotReplayIntoAnEqualReplacementNoteOwner()
    {
        using var f = new Fixture(true);
        f.Note.TryResolveNoteTableRowRevision(f.Entry(), true).Should().BeTrue();
        var replacement = Footnote.FromOrderedBlocks(7, NoteStoryPayload.Clone(f.Projection.Blocks));
        f.Document.Footnotes[7] = replacement; f.Owner.RecordExternalMutation(); var state = f.Owner.GetCommittedState();
        Action undo = () => f.Owner.Undo(); undo.Should().Throw<InvalidOperationException>();
        f.Document.Footnotes[7].Should().BeSameAs(replacement); f.Row.RowRevision.Should().Be(RevisionKind.None);
        f.Owner.GetCommittedState().Should().Be(state); f.Owner.CanUndo.Should().BeTrue(); f.Owner.CanRedo.Should().BeFalse();
    }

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
        public Table Table { get; } = PendingTable("NOTE");
        public TableRow Row { get; }
        public Context ProjectionContext { get; }
        public DocumentCommandBus Owner { get; }
        public DocumentCommandBus Note { get; }
        private readonly Table _body = PendingTable("BODY");
        private readonly Table _other = PendingTable("OTHER");
        public Fixture(bool footnote)
        {
            Row = Table.Rows[1]; Document.Blocks.Add(_body);
            if (footnote)
            { Document.Footnotes[7] = Footnote.FromOrderedBlocks(7, [Table]); Document.Footnotes[8] = Footnote.FromOrderedBlocks(8, [_other]); }
            else
            { Document.Endnotes[7] = Endnote.FromOrderedBlocks(7, [Table]); Document.Endnotes[8] = Endnote.FromOrderedBlocks(8, [_other]); }
            Owner = new(new Context(Document)); ProjectionContext = new(Projection);
            Note = DocumentCommandBus.CreateNoteBound(Owner, Document, 7, footnote, ProjectionContext);
        }
        public RevisionEntry Entry()
        {
            Note.IsNoteBindingCurrent.Should().BeTrue(); var entry = RevisionList.Enumerate(Projection).Should().ContainSingle().Which;
            entry.Target.Should().Be(RevisionEntryTarget.TableRow); entry.Paragraph.Should().BeSameAs(Row.Cells[0].Paragraphs[0]);
            return entry;
        }
        public void AssertDormant()
        {
            Document.Blocks.Single().Should().BeSameAs(_body); _body.Rows[1].RowRevision.Should().Be(RevisionKind.Inserted);
            _body.Rows[1].Cells[0].PlainText.Should().Be("BODY_CHANGE");
            _other.Rows[1].RowRevision.Should().Be(RevisionKind.Inserted); _other.Rows[1].Cells[0].PlainText.Should().Be("OTHER_CHANGE");
        }
        public void Dispose() => Note.DetachNoteBinding();
    }
    private static Table PendingTable(string prefix)
    {
        var table = Table.Create(2, 1); table.Rows[0].Cells[0] = new TableCell(prefix + "_KEEP");
        table.Rows[1].Cells[0] = new TableCell(prefix + "_CHANGE");
        table.Rows[1].RowRevision = RevisionKind.Inserted; table.Rows[1].RowRevisionAuthor = "Review";
        table.Rows[1].RowRevisionDateXml = "2026-01-01T00:00:00Z"; return table;
    }
}
